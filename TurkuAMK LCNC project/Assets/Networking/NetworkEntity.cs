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
        private void Awake() => block = new MaterialPropertyBlock();
        public void Initialize(NetworkEntityState state, NetworkCatalog assets, bool locallyOwned)
        {
            State = state.Copy(); catalog = assets;
            image = GetComponent<PlayerAnimator>()?.Renderer;
            if (!image) image = GetComponentInChildren<SpriteRenderer>();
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
                        || behaviour is EnemyNavigationAgent || behaviour is Stage1EnemyWorkPost) behaviour.enabled = false;
                var body = GetComponent<Rigidbody2D>();
                if (body) { body.bodyType = RigidbodyType2D.Kinematic; body.linearVelocity = Vector2.zero; }
                interpolation = gameObject.AddComponent<NetworkTransform>();
                Apply(state, true);
            }
        }
        public NetworkEntityState Capture()
        {
            var next = State.Copy(); var p = transform.position; var body = GetComponent<Rigidbody2D>();
            next.Pose.X = p.x; next.Pose.Y = p.y; next.Pose.Z = p.z;
            next.Pose.Sequence = ++poseSequence;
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
            if (TryGetComponent<SlabMihailMovement>(out var boss)) next.Engaged = boss.IsEngaged;
            if (next.Health != State.Health || next.MaxHealth != State.MaxHealth || next.Alive != State.Alive || next.Collected != State.Collected || next.Engaged != State.Engaged) next.Revision++;
            State = next; return next.Copy();
        }
        private void ReadHealth(out float hp, out float max)
        {
            hp = State.Health; max = State.MaxHealth;
            if (TryGetComponent<PlayerHealthFunctionality>(out var player)) { hp = player.CurrentHealth; max = player.MaxHealth; }
            else if (TryGetComponent<TrowelManiacHealth>(out var trowel)) { hp = trowel.CurrentHealth; max = trowel.NetworkMaxHealth; }
            else if (TryGetComponent<PourGuyHealth>(out var pour)) { hp = pour.CurrentHealth; max = pour.NetworkMaxHealth; }
            else if (TryGetComponent<NailGunnerHealth>(out var nail)) { hp = nail.CurrentHealth; max = nail.NetworkMaxHealth; }
            else if (TryGetComponent<SlabMihailHealth>(out var boss)) { hp = boss.CurrentHealth; max = boss.NetworkMaxHealth; }
        }
        public void Apply(NetworkEntityState state, bool snap = false)
        {
            if (IsOwner) return;
            State = state.Copy(); interpolation?.Receive(state.Pose, snap);
            if (TryGetComponent<PlayerHealthFunctionality>(out var player)) player.ApplyNetworkHealth(state.Health, state.MaxHealth);
            if (TryGetComponent<TrowelManiacHealth>(out var trowel)) trowel.ApplyNetworkHealth((int)state.Health, (int)state.MaxHealth);
            if (TryGetComponent<PourGuyHealth>(out var pour)) pour.ApplyNetworkHealth((int)state.Health, (int)state.MaxHealth);
            if (TryGetComponent<NailGunnerHealth>(out var nail)) nail.ApplyNetworkHealth((int)state.Health, (int)state.MaxHealth);
            if (TryGetComponent<SlabMihailHealth>(out var boss)) boss.ApplyNetworkHealth((int)state.Health, (int)state.MaxHealth);
            if (!state.Alive) foreach (var collider in GetComponentsInChildren<Collider2D>()) collider.enabled = false;
        }
        internal void RenderPose(NetworkPose pose)
        {
            transform.localScale = new Vector3(pose.RootScaleX, pose.RootScaleY, 1);
            transform.rotation = Quaternion.Euler(0, 0, pose.Rotation);
            if (image)
            {
                var sprite = catalog.Sprite(pose.Sprite); if (sprite) image.sprite = sprite;
                var material = catalog.Material(pose.Material); if (material) image.sharedMaterial = material;
                image.flipX = pose.FlipX; image.flipY = pose.FlipY;
                if (image.transform != transform)
                {
                    var p = image.transform.localPosition; p.x = pose.VisualX; p.y = pose.VisualY; image.transform.localPosition = p;
                    image.transform.localScale = new Vector3(pose.VisualScaleX, pose.VisualScaleY, 1);
                    image.transform.localRotation = Quaternion.Euler(0, 0, pose.VisualRotation);
                }
                image.color = new Color(pose.Red, pose.Green, pose.Blue, pose.Alpha);
                image.GetPropertyBlock(block); block.SetFloat("_DeathFade", pose.Fade); block.SetFloat("_DeathBlur", pose.Blur); image.SetPropertyBlock(block);
                if (State.GroundSprite) image.sortingOrder = State.SortingOrder;
            }
        }
        private void OnDestroy()
        {
            var manager = NetworkManager.Instance;
            if (manager && manager.LocalPlayer) manager.LocalPlayer.GetComponent<MovementSlowdown>()?.RemoveSlowdown(this);
            if (IsOwner) manager.NotifyDespawn(this);
        }
    }
}
