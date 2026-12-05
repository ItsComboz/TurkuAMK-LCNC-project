using UnityEngine;
using System.Collections.Generic;

namespace HorsingAround.Networking
{
    [DisallowMultipleComponent]
    public sealed class NetworkTransform : MonoBehaviour
    {
        [SerializeField, Min(.01f)] private float interpolationDelay = .075f;
        [SerializeField, Min(.1f)] private float teleportDistance = 6;
        [Header("Short packet gaps (presentation only)")]
        [SerializeField, Range(0, .15f)] private float maximumPredictionTime = .075f;
        [SerializeField, Min(0)] private float maximumPredictionDistance = .3f;
        [SerializeField, Range(.01f, .1f)] private float correctionSmoothTime = .035f;
        private readonly List<(double Time, NetworkPose Pose)> samples = new List<(double, NetworkPose)>();
        private readonly RaycastHit2D[] predictionHits = new RaycastHit2D[32];
        private Rigidbody2D body;
        private NetworkEntity entity;
        private Collider2D footprint;
        private double clockOffset;
        private Vector3 smoothVelocity;
        private void Awake()
        {
            body = GetComponent<Rigidbody2D>();
            entity = GetComponent<NetworkEntity>();
            // Stage1 players keep their feet on a child and their tall hurt trigger
            // on the root. Prediction must use the same physical body as movement.
            foreach (var collider in GetComponentsInChildren<Collider2D>())
                if (!collider.isTrigger && collider.attachedRigidbody == body) { footprint = collider; break; }
            if (body) body.interpolation = RigidbodyInterpolation2D.None;
        }
        public void Receive(NetworkPose pose, bool snap)
            => ReceiveAt(pose, snap, Time.unscaledTimeAsDouble);
        private void ReceiveAt(NetworkPose pose, bool snap, double now)
        {
            if (pose == null || !pose.IsFinite || (samples.Count > 0 && pose.Sequence <= samples[samples.Count - 1].Pose.Sequence && !snap)) return;
            double stamp = pose.SampleTime > 0 ? pose.SampleTime : now;
            double offset = now - stamp;
            if (snap || samples.Count == 0 || Vector2.Distance(transform.position, new Vector2(pose.X, pose.Y)) > teleportDistance)
            {
                samples.Clear(); clockOffset = offset; smoothVelocity = Vector3.zero;
                Apply(new Vector3(pose.X, pose.Y, pose.Z), pose);
            }
            else
            {
                // Arrival jitter/batched packets must not change playback speed.
                // Only ease towards a better observed clock offset, never add
                // queueing delay to the sender's sampling timeline.
                clockOffset = System.Math.Min(clockOffset, System.Math.Max(offset, clockOffset - .002));
            }
            samples.Add((stamp, pose.Copy()));
            if (samples.Count > 32) samples.RemoveAt(0);
        }
        private void Update()
        {
            if (samples.Count == 0) return;
            RenderAt(Time.unscaledTimeAsDouble, Time.unscaledDeltaTime);
        }
        private void RenderAt(double now, float deltaTime)
        {
            if (samples.Count == 0) return;
            double renderAt = now - clockOffset - interpolationDelay;
            while (samples.Count > 2 && samples[1].Time <= renderAt) samples.RemoveAt(0);
            var before = samples[0]; var after = samples[samples.Count > 1 ? 1 : 0];
            float t = after.Time <= before.Time ? 1 : Mathf.Clamp01((float)((renderAt - before.Time) / (after.Time - before.Time)));
            var pose = t < 1 ? before.Pose : after.Pose;
            var point = Vector3.Lerp(new Vector3(before.Pose.X, before.Pose.Y, before.Pose.Z), new Vector3(after.Pose.X, after.Pose.Y, after.Pose.Z), t);
            double age = renderAt - after.Time;
            if (age > 0 && entity.State.Alive && !entity.State.Downed && samples.Count > 1)
            {
                var velocity = new Vector2(pose.VelocityX, pose.VelocityY);
                var displacement = new Vector2(after.Pose.X - before.Pose.X, after.Pose.Y - before.Pose.Y);
                // No invention of a direction for stopped/turning actors.
                if (Vector2.Dot(velocity, displacement) > 0)
                {
                    var step = Vector2.ClampMagnitude(velocity * (float)System.Math.Min(age, maximumPredictionTime), maximumPredictionDistance);
                    point += (Vector3)ClipPrediction(point, step);
                }
            }
            // Retain a continuous presentation when a corrected packet follows
            // a short prediction. Physics/health/attacks remain owner-authoritative.
            if (deltaTime > 0)
                point = Vector3.SmoothDamp(transform.position, point, ref smoothVelocity, correctionSmoothTime, Mathf.Infinity, Mathf.Min(deltaTime, .1f));
            Apply(point, pose);
        }
        private Vector2 ClipPrediction(Vector3 point, Vector2 step)
        {
            if (!footprint || !footprint.enabled || step.sqrMagnitude < .000001f) return step;
            var bounds = footprint.bounds;
            var filter = new ContactFilter2D { useTriggers = false };
            filter.SetLayerMask(Physics2D.GetLayerCollisionMask(gameObject.layer));
            int count = Physics2D.BoxCast((Vector2)point + (Vector2)(bounds.center - transform.position), bounds.size,
                0, step.normalized, filter, predictionHits, step.magnitude + .02f);
            float distance = step.magnitude;
            for (int i = 0; i < count; i++)
            {
                var hit = predictionHits[i]; var collider = hit.collider;
                if (!collider || collider.attachedRigidbody == body || collider.GetComponentInParent<NetworkEntity>()) continue;
                distance = Mathf.Min(distance, Mathf.Max(0, hit.distance - .02f));
            }
            return step.normalized * distance;
        }
        private void Apply(Vector3 point, NetworkPose pose)
        {
            if (body) { if (body.position != (Vector2)point) body.position = point; body.linearVelocity = Vector2.zero; }
            if (transform.position != point) transform.position = point;
            entity.RenderPose(pose);
        }
    }
}
