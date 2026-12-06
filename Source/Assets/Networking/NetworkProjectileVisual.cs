using UnityEngine;

namespace HorsingAround.Networking
{
    /// <summary>Local straight flight and cosmetic contact, inferred from the known projectile prefab.</summary>
    [DisallowMultipleComponent]
    public sealed class NetworkProjectileVisual : MonoBehaviour
    {
        [SerializeField, Min(0)] private float contactSkin = .005f;
        [Tooltip("Resume a cosmetic shot if a moving target's predicted contact is not confirmed.")]
        [SerializeField, Min(.05f)] private float contactConfirmationWindow = .25f;
        [SerializeField, Min(0)] private float expiryGrace = .25f;
        [SerializeField, Min(0)] private float minimumVisibleTime = .05f;
        [SerializeField, Min(1)] private int minimumVisibleFrames = 2;
        private readonly RaycastHit2D[] contacts = new RaycastHit2D[32];
        private NetworkEntity entity;
        private ItemProjectile source;
        private SpriteRenderer image;
        private Collider2D shape;
        private NetworkPose launch;
        private Vector3 origin;
        private Vector2 velocity;
        private float elapsed, contactAt;
        private int bornFrame;
        private NetworkProjectileEnd pendingEnd;
        private Component endSurface;
        private Vector3 endFrom;
        private float endElapsed, endDuration;
        private bool finished;
        public bool HasPredictedImpact { get; private set; }
        public bool ImpactWasShown { get; private set; }
        public void Initialize(NetworkEntity value)
        {
            entity = value; source = GetComponent<ItemProjectile>();
            image = value.VisualRenderer; shape = GetComponent<Collider2D>();
        }
        public void Receive(NetworkPose pose)
        {
            launch = pose.Copy(); origin = new Vector3(pose.X, pose.Y, pose.Z);
            velocity = new Vector2(pose.VelocityX, pose.VelocityY); elapsed = 0;
            HasPredictedImpact = ImpactWasShown = false; image.enabled = true;
            bornFrame = Time.frameCount;
            transform.position = origin; entity.RenderPose(launch);
        }
        private void Update()
        {
            if (launch == null) return;
            float delta = Time.frameCount == bornFrame ? 0 : Time.deltaTime;
            if (pendingEnd != null)
            {
                endElapsed += delta;
                var contact = new Vector3(pendingEnd.X, pendingEnd.Y, transform.position.z);
                transform.position = Vector3.Lerp(endFrom, contact, Mathf.Clamp01(endElapsed / Mathf.Max(.001f, endDuration)));
                if (endElapsed >= endDuration && Time.frameCount - bornFrame >= minimumVisibleFrames) CompleteEnd();
                return;
            }
            elapsed += delta;
            if (elapsed > source.Lifetime + expiryGrace) { image.enabled = false; return; }
            if (HasPredictedImpact)
            {
                if (elapsed - contactAt < contactConfirmationWindow) return;
                // Cosmetic prediction never owns a hit or damage result.
                HasPredictedImpact = false; image.enabled = true;
            }
            Vector3 next = origin + (Vector3)(velocity * elapsed);
            Vector2 step = next - transform.position;
            if (step.sqrMagnitude > .000001f && Contact(step, out var hit))
            {
                transform.position += (Vector3)(step.normalized * Mathf.Max(0, hit.distance - contactSkin));
                HasPredictedImpact = true; contactAt = elapsed; image.enabled = false;
                if (!ImpactWasShown && source.ImpactEffect) ItemProjectile.PlayImpact(source.ImpactEffect, transform.position, hit.collider,
                    ItemProjectile.ImpactSeed(entity.NetworkId), gameObject.scene);
                ImpactWasShown = true;
                return;
            }
            transform.position = next;
        }
        public void Finish(NetworkProjectileEnd ending, Component surface)
        {
            pendingEnd = ending; endSurface = surface; endFrom = transform.position; endElapsed = 0;
            endDuration = Mathf.Max(0, minimumVisibleTime - elapsed);
            if (!ending.Impact || ImpactWasShown || (endDuration <= 0 && Time.frameCount - bornFrame >= minimumVisibleFrames)) CompleteEnd();
        }
        private void CompleteEnd()
        {
            if (finished) return;
            finished = true; enabled = false; image.enabled = false;
            if (pendingEnd.Impact && !ImpactWasShown && source.ImpactEffect)
                ItemProjectile.PlayImpact(source.ImpactEffect, new Vector3(pendingEnd.X, pendingEnd.Y, transform.position.z), endSurface,
                    ItemProjectile.ImpactSeed(entity.NetworkId), gameObject.scene);
            ImpactWasShown |= pendingEnd.Impact;
            Destroy(gameObject);
        }
        private bool Contact(Vector2 step, out RaycastHit2D nearest)
        {
            var filter = new ContactFilter2D { useTriggers = false };
            filter.SetLayerMask(Physics2D.GetLayerCollisionMask(gameObject.layer));
            float angle = transform.eulerAngles.z;
            Vector2 center = transform.TransformPoint(shape.offset);
            Vector2 scale = new Vector2(Mathf.Abs(transform.lossyScale.x), Mathf.Abs(transform.lossyScale.y));
            int count;
            if (shape is CapsuleCollider2D capsule)
                count = Physics2D.CapsuleCast(center, Vector2.Scale(capsule.size, scale), capsule.direction, angle, step.normalized, filter, contacts, step.magnitude);
            else if (shape is BoxCollider2D box)
                count = Physics2D.BoxCast(center, Vector2.Scale(box.size, scale), angle, step.normalized, filter, contacts, step.magnitude);
            else
                count = Physics2D.CircleCast(center, shape is CircleCollider2D circle ? circle.radius * Mathf.Max(scale.x, scale.y) : .05f,
                    step.normalized, filter, contacts, step.magnitude);
            nearest = default; float distance = float.PositiveInfinity;
            for (int i = 0; i < count; i++)
            {
                var hit = contacts[i]; var collider = hit.collider;
                if (!collider || collider.transform.IsChildOf(transform) || collider.GetComponentInParent<PlayerHealthFunctionality>()) continue;
                var target = collider.GetComponentInParent<NetworkEntity>();
                if (target && (target.Target.Kind == NetworkTargetKind.Projectile || target.Target.Kind == NetworkTargetKind.Player
                    || (target.Target.Kind == NetworkTargetKind.Enemy && !target.State.Alive))) continue;
                if (hit.distance < distance) { nearest = hit; distance = hit.distance; }
            }
            return nearest.collider;
        }
    }
}
