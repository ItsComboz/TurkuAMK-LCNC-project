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
        [Header("Responsive actor presentation (seconds)")]
        [SerializeField, Range(0, .1f)] private float playerInterpolationDelay = .045f;
        [SerializeField, Range(0, .1f)] private float enemyInterpolationDelay = .045f;
        [SerializeField, Range(0, .2f)] private float enemyPredictionTime = .12f;
        [SerializeField, Min(0)] private float enemyPredictionDistance = .8f;
        [Header("Remote player collision proxy (separate from artwork)")]
        [SerializeField, Range(0, .15f)] private float simulationPredictionTime = .1f;
        [SerializeField, Min(0)] private float simulationPredictionDistance = .6f;
        [Header("Flying projectiles")]
        [SerializeField, Range(0, .2f)] private float projectilePredictionTime = .15f;
        [SerializeField, Min(0)] private float projectilePredictionDistance = 3;
        [Header("Local melee anticipation (regular enemies only)")]
        [SerializeField, Min(0)] private float maximumKnockbackHold = .2f;
        private readonly List<(double Time, NetworkPose Pose)> samples = new List<(double, NetworkPose)>();
        private readonly RaycastHit2D[] predictionHits = new RaycastHit2D[32];
        private Rigidbody2D body;
        private NetworkEntity entity;
        private Collider2D footprint;
        private double clockOffset;
        private Vector3 smoothVelocity;
        private readonly NetworkPose blendedPose = new NetworkPose();
        private Vector3 correctionOffset, correctionVelocity;
        private bool wasPredicting, anticipatingHit, sawAuthorityKnockback, fatalHit;
        private Vector3 hitPoint;
        private Vector2 hitDirection;
        private float hitSpeed, hitDuration, predictedHitElapsed;
        private double hitStarted;
        private bool IsPlayer => entity.State.Target.Kind == NetworkTargetKind.Player;
        private bool IsEnemy => entity.State.Target.Kind == NetworkTargetKind.Enemy && !entity.State.Boss;
        private bool IsFlight => entity.State.Target.Kind == NetworkTargetKind.Projectile && !entity.State.GroundSprite;
        private float Delay => IsFlight ? 0 : IsPlayer ? playerInterpolationDelay : IsEnemy ? enemyInterpolationDelay : interpolationDelay;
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
            bool reconcile = wasPredicting && !IsFlight && !entity.State.Boss && !snap && samples.Count > 0;
            Vector3 oldExpected = reconcile ? Sample(now, out _, out _) + correctionOffset : Vector3.zero;
            double stamp = pose.SampleTime > 0 ? pose.SampleTime : now;
            double offset = now - stamp;
            if (snap || samples.Count == 0 || Vector2.Distance(transform.position, new Vector2(pose.X, pose.Y)) > teleportDistance)
            {
                samples.Clear(); clockOffset = offset; smoothVelocity = correctionOffset = correctionVelocity = Vector3.zero;
                anticipatingHit = wasPredicting = false; reconcile = false;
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
            if (reconcile) { correctionOffset = oldExpected - Sample(now, out _, out _); correctionVelocity = Vector3.zero; }
            if (anticipatingHit && pose.Knockback) sawAuthorityKnockback = true;
        }
        private void Update()
        {
            if (samples.Count == 0) return;
            RenderAt(Time.unscaledTimeAsDouble, Time.unscaledDeltaTime);
        }
        private void RenderAt(double now, float deltaTime)
        {
            if (samples.Count == 0) return;
            Vector3 point = Sample(now, out var pose, out bool predicted);
            wasPredicting = predicted;
            if (entity.State.Boss && deltaTime > 0)
                point = Vector3.SmoothDamp(transform.position, point, ref smoothVelocity, correctionSmoothTime, Mathf.Infinity, Mathf.Min(deltaTime, .1f));
            else if (!IsFlight)
            {
                // Smooth only a prediction error. Filtering an already interpolated
                // position again adds latency to every walk, strike and knockback.
                correctionOffset = Vector3.SmoothDamp(correctionOffset, Vector3.zero, ref correctionVelocity,
                    correctionSmoothTime, Mathf.Infinity, Mathf.Min(Mathf.Max(0, deltaTime), .1f));
                point += correctionOffset;
            }
            if (anticipatingHit)
            {
                double elapsed = now - hitStarted;
                if (predictedHitElapsed < hitDuration)
                {
                    float progress = Mathf.Clamp((float)elapsed, 0, hitDuration);
                    float strength = fatalHit || !entity.State.Alive ? Mathf.SmoothStep(0, 1, 1 - (progress + predictedHitElapsed) * .5f / hitDuration) : 1;
                    hitPoint += (Vector3)ClipPrediction(hitPoint, hitDirection * hitSpeed * strength * Mathf.Max(0, progress - predictedHitElapsed));
                    predictedHitElapsed = progress;
                }
                bool finished = sawAuthorityKnockback && !samples[samples.Count - 1].Pose.Knockback;
                if (elapsed >= hitDuration && (finished || elapsed >= hitDuration + maximumKnockbackHold))
                {
                    anticipatingHit = false;
                    var end = samples[samples.Count - 1].Pose;
                    if (samples.Count > 1) samples.RemoveRange(0, samples.Count - 1);
                    point = new Vector3(end.X, end.Y, end.Z);
                    correctionOffset = hitPoint - point; correctionVelocity = Vector3.zero; point = hitPoint;
                }
                else point = hitPoint;
            }
            Vector3 simulation = point;
            if (IsPlayer)
            {
                // AI and hitboxes use the latest owner pose, not the deliberately
                // delayed artwork. Remote feet remain clipped at solid props.
                var latest = samples[samples.Count - 1];
                simulation = new Vector3(latest.Pose.X, latest.Pose.Y, latest.Pose.Z);
                if (entity.State.Alive && !entity.State.Downed && !entity.State.Recovering)
                {
                    float age = Mathf.Clamp((float)(now - clockOffset - latest.Time), 0, simulationPredictionTime);
                    var step = Vector2.ClampMagnitude(new Vector2(latest.Pose.VelocityX, latest.Pose.VelocityY) * age, simulationPredictionDistance);
                    simulation += (Vector3)ClipPrediction(simulation, step);
                }
            }
            Apply(simulation, pose, point - simulation);
        }
        private Vector3 Sample(double now, out NetworkPose pose, out bool predicted)
        {
            double renderAt = now - clockOffset - Delay;
            while (samples.Count > 2 && samples[1].Time <= renderAt) samples.RemoveAt(0);
            var before = samples[0]; var after = samples[samples.Count > 1 ? 1 : 0];
            float t = after.Time <= before.Time ? 1 : Mathf.Clamp01((float)((renderAt - before.Time) / (after.Time - before.Time)));
            pose = BlendPose(before.Pose, after.Pose, t);
            var point = Vector3.Lerp(new Vector3(before.Pose.X, before.Pose.Y, before.Pose.Z), new Vector3(after.Pose.X, after.Pose.Y, after.Pose.Z), t);
            double age = renderAt - after.Time;
            predicted = false;
            if (age > 0 && !entity.State.Downed && (IsFlight || samples.Count > 1))
            {
                var velocity = new Vector2(pose.VelocityX, pose.VelocityY);
                var displacement = new Vector2(after.Pose.X - before.Pose.X, after.Pose.Y - before.Pose.Y);
                // No invention of a direction for stopped/turning actors.
                if (IsFlight || Vector2.Dot(velocity, displacement) > 0)
                {
                    float limit = IsFlight ? projectilePredictionTime : IsEnemy ? enemyPredictionTime : maximumPredictionTime;
                    float distance = IsFlight ? projectilePredictionDistance : IsEnemy ? enemyPredictionDistance : maximumPredictionDistance;
                    var step = Vector2.ClampMagnitude(velocity * (float)System.Math.Min(age, limit), distance);
                    point += (Vector3)ClipPrediction(point, step);
                    predicted = step.sqrMagnitude > .000001f;
                }
            }
            return point;
        }
        private NetworkPose BlendPose(NetworkPose a, NetworkPose b, float t)
        {
            var discrete = t < 1 ? a : b;
            var p = blendedPose;
            p.Sequence = discrete.Sequence; p.Sprite = discrete.Sprite; p.Material = discrete.Material;
            p.X = Mathf.Lerp(a.X, b.X, t); p.Y = Mathf.Lerp(a.Y, b.Y, t); p.Z = Mathf.Lerp(a.Z, b.Z, t);
            p.VelocityX = Mathf.Lerp(a.VelocityX, b.VelocityX, t); p.VelocityY = Mathf.Lerp(a.VelocityY, b.VelocityY, t);
            p.FlipX = discrete.FlipX; p.FlipY = discrete.FlipY; p.Knockback = discrete.Knockback;
            p.RootScaleX = Mathf.Lerp(a.RootScaleX, b.RootScaleX, t); p.RootScaleY = Mathf.Lerp(a.RootScaleY, b.RootScaleY, t);
            p.Rotation = Mathf.LerpAngle(a.Rotation, b.Rotation, t); p.VisualRotation = Mathf.LerpAngle(a.VisualRotation, b.VisualRotation, t);
            p.VisualX = Mathf.Lerp(a.VisualX, b.VisualX, t); p.VisualY = Mathf.Lerp(a.VisualY, b.VisualY, t);
            p.VisualScaleX = Mathf.Lerp(a.VisualScaleX, b.VisualScaleX, t); p.VisualScaleY = Mathf.Lerp(a.VisualScaleY, b.VisualScaleY, t);
            p.Alpha = Mathf.Lerp(a.Alpha, b.Alpha, t); p.Red = Mathf.Lerp(a.Red, b.Red, t);
            p.Green = Mathf.Lerp(a.Green, b.Green, t); p.Blue = Mathf.Lerp(a.Blue, b.Blue, t);
            p.Fade = Mathf.Lerp(a.Fade, b.Fade, t); p.Blur = Mathf.Lerp(a.Blur, b.Blur, t);
            return p;
        }
        public void PredictKnockback(Vector2 origin, float speed, float duration, bool fatal = false)
        {
            if (!IsEnemy || !entity.State.Alive || speed <= 0 || duration <= 0) return;
            var direction = (Vector2)transform.position - origin; if (direction.sqrMagnitude < .0001f) return;
            hitDirection = direction.normalized; hitSpeed = speed; hitDuration = Mathf.Clamp(duration, .01f, .5f);
            hitPoint = entity.PresentationPosition; hitStarted = Time.unscaledTimeAsDouble;
            anticipatingHit = true; sawAuthorityKnockback = false; fatalHit = fatal; predictedHitElapsed = 0;
            correctionOffset = correctionVelocity = Vector3.zero;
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
        private void Apply(Vector3 point, NetworkPose pose, Vector3 offset = default)
        {
            if (body) { if (body.position != (Vector2)point) body.position = point; body.linearVelocity = Vector2.zero; }
            if (transform.position != point) transform.position = point;
            entity.RenderPose(pose, offset);
        }
    }
}
