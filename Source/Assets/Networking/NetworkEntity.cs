using System;
using UnityEngine;

namespace HorsingAround.Networking
{
    [DisallowMultipleComponent]
    public sealed class NetworkEntity : MonoBehaviour
    {
        public NetworkEntityState State { get; private set; }
        public NetworkTarget Target => State.Target;
        public uint NetworkId => State.Target.Id;
        public NetworkPeer OwnerId => State.Owner;
        public uint OwnershipVersion => State.OwnershipVersion;
        public bool IsOwner => NetworkManager.Instance && State != null && State.Owner == NetworkManager.Instance.LocalPeer;
        public bool SupportsOwnershipTransfer => false; // Requires complete per-AI coroutine/status adapters before activation.
        private SpriteRenderer image;
        private NetworkTransform interpolation;
        private NetworkCatalog catalog;
        private ulong poseSequence;
        private MaterialPropertyBlock block;
        private static readonly int MainTexture = Shader.PropertyToID("_MainTex");
        private static readonly int MainTextureSize = Shader.PropertyToID("_MainTex_TexelSize");
        private Rigidbody2D body;
        private PlayerHealthFunctionality playerHealth;
        private TrowelManiacHealth trowelHealth;
        private PourGuyHealth pourHealth;
        private NailGunnerHealth nailHealth;
        private SlabMihailHealth bossHealth;
        private SlabMihailMovement bossMovement;
        private ulong renderedSequence;
        private bool hasRendered;
        private float renderedFade, renderedBlur;
        private readonly System.Collections.Generic.List<MonoBehaviour> suspended = new();
        private RigidbodyType2D originalBodyType;
        private RigidbodyInterpolation2D originalInterpolation;
        private bool wasWorker, wasReplica;
        private bool awaitingBaseline;
        private Color originalColor;
        private CoopRevive revive;
        private Collider2D[] replicaColliders;
        private bool[] colliderEnabled;
        internal IItemDamageable Damageable { get; private set; }
        private void Awake() => block = new MaterialPropertyBlock();
        public void Initialize(NetworkEntityState state, NetworkCatalog assets, bool locallyOwned, bool captureSceneState = false)
        {
            State = state.Copy(); catalog = assets;
            body = GetComponent<Rigidbody2D>();
            revive = GetComponent<CoopRevive>();
            replicaColliders = GetComponentsInChildren<Collider2D>(); colliderEnabled = new bool[replicaColliders.Length];
            for (int i = 0; i < replicaColliders.Length; i++) colliderEnabled[i] = replicaColliders[i].enabled;
            playerHealth = GetComponent<PlayerHealthFunctionality>(); trowelHealth = GetComponent<TrowelManiacHealth>();
            pourHealth = GetComponent<PourGuyHealth>(); nailHealth = GetComponent<NailGunnerHealth>();
            bossHealth = GetComponent<SlabMihailHealth>(); bossMovement = GetComponent<SlabMihailMovement>();
            foreach (var behaviour in GetComponents<MonoBehaviour>())
                if (behaviour is IItemDamageable damageable) { Damageable = damageable; break; }
            image = GetComponent<PlayerAnimator>()?.Renderer;
            if (!image) image = GetComponentInChildren<SpriteRenderer>();
            originalColor = image ? image.color : Color.white;
            if (body) { originalBodyType = body.bodyType; originalInterpolation = body.interpolation; }
            wasWorker = GetComponent<Stage1EnemyWorkPost>()?.IsOnDuty == true;
            wasReplica = !locallyOwned;
            // Deterministically generated scene objects already have their final
            // pose. Never snap a guest's item/actor to placeholder unit scales
            // while waiting for the host's first baseline.
            if (captureSceneState) state = Capture();
            if (!locallyOwned)
            {
                foreach (var behaviour in GetComponents<MonoBehaviour>())
                    if (behaviour is PlayerMovement || behaviour is PlayerAttack || behaviour is PlayerAnimator
                        || behaviour is TrowelManiacMovement || behaviour is TrowelManiacAttack || behaviour is TrowelManiacAnimator
                        || behaviour is PourGuyMovement || behaviour is PourGuyAttack || behaviour is PourGuyAnimator
                        || behaviour is NailGunnerMovement || behaviour is NailGunnerAttack || behaviour is NailGunnerAnimator
                        || behaviour is SlabMihailMovement || behaviour is SlabMihailAttack || behaviour is SlabMihailAnimator
                        || behaviour is ItemProjectile || behaviour is PourGuyProjectile || behaviour is NailGunnerProjectile
                        || behaviour is SlabMihailConcreteSludge || behaviour is PourGuyPuddle
                        || behaviour is EnemyNavigationAgent || behaviour is Stage1EnemyWorkPost
                        || behaviour is EnemyPushResistance)
                    {
                        if (behaviour.enabled) suspended.Add(behaviour);
                        behaviour.StopAllCoroutines();
                        behaviour.enabled = false;
                    }
                if (body) { body.bodyType = RigidbodyType2D.Kinematic; body.linearVelocity = Vector2.zero; }
                interpolation = gameObject.AddComponent<NetworkTransform>();
                Apply(state, true);
                // This scene seed uses our own clock. The first authoritative
                // pose establishes the sender's clock and baseline together.
                awaitingBaseline = captureSceneState;
            }
        }
        internal Action PrepareSolo()
        {
            if (interpolation) { interpolation.enabled = false; Destroy(interpolation); }
            bool alive = State.Alive || (State.Target.Kind == NetworkTargetKind.Player && revive && revive.IsDowned);
            var held = suspended.ToArray();
            var physics = body;
            var renderer = image;
            var root = gameObject;
            var bodyType = originalBodyType;
            var bodyInterpolation = originalInterpolation;
            var color = originalColor;
            bool replica = wasReplica, worker = wasWorker;
            var post = GetComponent<Stage1EnemyWorkPost>();
            // Network ownership guards must be gone before local components resume.
            Destroy(this);
            return () =>
            {
                if (!root) return;
                if (!alive)
                {
                    // Replica corpses no longer receive their owner's fade/despawn.
                    if (replica) SoloContinuation.FadeObject(root, .4f);
                    return;
                }
                if (physics) { physics.bodyType = bodyType; physics.interpolation = bodyInterpolation; physics.linearVelocity = Vector2.zero; }
                if (!replica) return;
                foreach (var behaviour in held) if (behaviour) behaviour.enabled = true;
                if (worker && post) post.ResumeAfterNetwork();
                if (renderer)
                {
                    renderer.color = color;
                    var properties = new MaterialPropertyBlock(); renderer.GetPropertyBlock(properties);
                    properties.SetFloat("_DeathFade", 0); properties.SetFloat("_DeathBlur", 0); renderer.SetPropertyBlock(properties);
                }
            };
        }
        public NetworkEntityState Capture()
        {
            var next = State.Copy(); var p = transform.position;
            next.Pose.X = p.x; next.Pose.Y = p.y; next.Pose.Z = p.z;
            next.Pose.Sequence = ++poseSequence;
            next.Pose.SampleTime = Time.unscaledTimeAsDouble;
            next.Pose.Rotation = transform.eulerAngles.z;
            next.Pose.RootScaleX = transform.localScale.x; next.Pose.RootScaleY = transform.localScale.y;
            if (body) { next.Pose.VelocityX = body.linearVelocity.x; next.Pose.VelocityY = body.linearVelocity.y; }
            if (image)
            {
                next.Pose.Sprite = catalog.SpriteId(image.sprite); var visual = image.transform;
                next.Pose.Material = catalog.MaterialId(image.sharedMaterial);
                next.Pose.VisualX = visual.localPosition.x; next.Pose.VisualY = visual.localPosition.y;
                next.Pose.VisualScaleX = visual.localScale.x; next.Pose.VisualScaleY = visual.localScale.y;
                next.Pose.FlipX = image.flipX; next.Pose.FlipY = image.flipY; next.Pose.Alpha = image.color.a;
                next.Pose.Red = image.color.r; next.Pose.Green = image.color.g; next.Pose.Blue = image.color.b;
                next.Pose.VisualRotation = visual.localEulerAngles.z;
                if (visual == transform)
                {
                    next.Pose.VisualX = next.Pose.VisualY = next.Pose.VisualRotation = 0;
                    next.Pose.VisualScaleX = next.Pose.VisualScaleY = 1;
                }
                image.GetPropertyBlock(block); next.Pose.Fade = block.GetFloat("_DeathFade"); next.Pose.Blur = block.GetFloat("_DeathBlur");
            }
            ReadHealth(out next.Health, out next.MaxHealth); next.Alive = next.Health > 0 || State.Target.Kind == NetworkTargetKind.Item || State.Target.Kind == NetworkTargetKind.Projectile;
            if (revive)
            {
                next.LifeVersion = revive.LifeVersion; next.Downed = revive.IsDowned; next.Recovering = revive.IsRecovering;
                next.DownSecondsRemaining = revive.RemainingSeconds; next.ReviveProgress = revive.Progress;
            }
            if (bossMovement) next.Engaged = bossMovement.IsEngaged;
            if (next.Health != State.Health || next.MaxHealth != State.MaxHealth || next.Alive != State.Alive || next.Collected != State.Collected || next.Engaged != State.Engaged || next.LifeVersion != State.LifeVersion) next.Revision++;
            // Captures are immutable snapshots. A later capture creates a new
            // object, so the sender does not need a second deep copy here.
            State = next; return next;
        }
        private void ReadHealth(out float hp, out float max)
        {
            hp = State.Health; max = State.MaxHealth;
            if (playerHealth) { hp = playerHealth.CurrentHealth; max = playerHealth.MaxHealth; }
            else if (trowelHealth) { hp = trowelHealth.CurrentHealth; max = trowelHealth.NetworkMaxHealth; }
            else if (pourHealth) { hp = pourHealth.CurrentHealth; max = pourHealth.NetworkMaxHealth; }
            else if (nailHealth) { hp = nailHealth.CurrentHealth; max = nailHealth.NetworkMaxHealth; }
            else if (bossHealth) { hp = bossHealth.CurrentHealth; max = bossHealth.NetworkMaxHealth; }
        }
        public void Apply(NetworkEntityState state, bool snap = false)
        {
            if (IsOwner) return;
            snap |= awaitingBaseline; awaitingBaseline = false;
            bool healthChanged = snap || State == null || State.Health != state.Health || State.MaxHealth != state.MaxHealth;
            bool died = !state.Alive && (snap || State == null || State.Alive);
            bool restored = state.Alive && !state.Recovering && (State == null || !State.Alive || State.Recovering);
            State = state.Copy(); interpolation?.Receive(state.Pose, snap);
            if (healthChanged)
            {
                if (playerHealth) playerHealth.ApplyNetworkHealth(state.Health, state.MaxHealth);
                if (trowelHealth) trowelHealth.ApplyNetworkHealth((int)state.Health, (int)state.MaxHealth);
                if (pourHealth) pourHealth.ApplyNetworkHealth((int)state.Health, (int)state.MaxHealth);
                if (nailHealth) nailHealth.ApplyNetworkHealth((int)state.Health, (int)state.MaxHealth);
                if (bossHealth) bossHealth.ApplyNetworkHealth((int)state.Health, (int)state.MaxHealth);
            }
            if (died) foreach (var collider in GetComponentsInChildren<Collider2D>()) collider.enabled = false;
            if (restored)
                for (int i = 0; i < replicaColliders.Length; i++) if (replicaColliders[i]) replicaColliders[i].enabled = colliderEnabled[i];
        }
        internal void RenderPose(NetworkPose pose)
        {
            if (hasRendered && pose.Sequence == renderedSequence) return;
            renderedSequence = pose.Sequence;
            transform.localScale = new Vector3(pose.RootScaleX, pose.RootScaleY, 1);
            transform.rotation = Quaternion.Euler(0, 0, pose.Rotation);
            if (image)
            {
                var sprite = catalog.Sprite(pose.Sprite);
                if (sprite && image.sprite != sprite)
                {
                    image.sprite = sprite;
                    // Actor animators bind textures per renderer to avoid
                    // shared-material batching artifacts. Replicas suspend
                    // those animators, so their texture binding must travel
                    // with the sprite too (including down and reverse death).
                    image.GetPropertyBlock(block);
                    var texture = sprite.texture;
                    block.SetTexture(MainTexture, texture);
                    block.SetVector(MainTextureSize, new Vector4(1f / texture.width, 1f / texture.height, texture.width, texture.height));
                    image.SetPropertyBlock(block);
                }
                var material = catalog.Material(pose.Material); if (material && image.sharedMaterial != material) image.sharedMaterial = material;
                image.flipX = pose.FlipX; image.flipY = pose.FlipY;
                if (image.transform != transform)
                {
                    var p = image.transform.localPosition; p.x = pose.VisualX; p.y = pose.VisualY; image.transform.localPosition = p;
                    image.transform.localScale = new Vector3(pose.VisualScaleX, pose.VisualScaleY, 1);
                    image.transform.localRotation = Quaternion.Euler(0, 0, pose.VisualRotation);
                }
                image.color = new Color(pose.Red, pose.Green, pose.Blue, pose.Alpha);
                if (!hasRendered || renderedFade != pose.Fade || renderedBlur != pose.Blur)
                {
                    image.GetPropertyBlock(block); block.SetFloat("_DeathFade", pose.Fade); block.SetFloat("_DeathBlur", pose.Blur); image.SetPropertyBlock(block);
                    renderedFade = pose.Fade; renderedBlur = pose.Blur;
                }
                if (State.GroundSprite) image.sortingOrder = State.SortingOrder;
            }
            hasRendered = true;
        }
        private void OnDestroy()
        {
            var manager = NetworkManager.Instance;
            if (manager && manager.LocalPlayer) manager.LocalPlayer.GetComponent<MovementSlowdown>()?.RemoveSlowdown(this);
            if (IsOwner) manager.NotifyDespawn(this);
        }
    }
}
