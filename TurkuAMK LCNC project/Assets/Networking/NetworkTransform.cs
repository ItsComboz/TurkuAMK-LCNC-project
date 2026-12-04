using UnityEngine;
using System.Collections.Generic;

namespace HorsingAround.Networking
{
    [DisallowMultipleComponent]
    public sealed class NetworkTransform : MonoBehaviour
    {
        [SerializeField, Min(.01f)] private float interpolationDelay = .1f;
        [SerializeField, Min(.1f)] private float teleportDistance = 6;
        private readonly List<(double Time, NetworkPose Pose)> samples = new List<(double, NetworkPose)>();
        private Rigidbody2D body;
        private NetworkEntity entity;
        private void Awake()
        {
            body = GetComponent<Rigidbody2D>();
            entity = GetComponent<NetworkEntity>();
            if (body) body.interpolation = RigidbodyInterpolation2D.None;
        }
        public void Receive(NetworkPose pose, bool snap)
        {
            if (pose == null || !pose.IsFinite || (samples.Count > 0 && pose.Sequence <= samples[samples.Count - 1].Pose.Sequence && !snap)) return;
            if (snap || Vector2.Distance(transform.position, new Vector2(pose.X, pose.Y)) > teleportDistance)
            { samples.Clear(); Apply(new Vector3(pose.X, pose.Y, pose.Z), pose); }
            samples.Add((Time.unscaledTimeAsDouble, pose.Copy()));
            if (samples.Count > 32) samples.RemoveAt(0);
        }
        private void Update()
        {
            if (samples.Count == 0) return;
            double renderAt = Time.unscaledTimeAsDouble - interpolationDelay;
            while (samples.Count > 2 && samples[1].Time <= renderAt) samples.RemoveAt(0);
            var before = samples[0]; var after = samples[samples.Count > 1 ? 1 : 0];
            float t = after.Time <= before.Time ? 1 : Mathf.Clamp01((float)((renderAt - before.Time) / (after.Time - before.Time)));
            // Art frame, tool offset and facing use the same timeline as the
            // interpolated body. Never combine a future swing with old feet.
            Apply(Vector3.Lerp(new Vector3(before.Pose.X, before.Pose.Y, before.Pose.Z), new Vector3(after.Pose.X, after.Pose.Y, after.Pose.Z), t), t < 1 ? before.Pose : after.Pose);
        }
        private void Apply(Vector3 point, NetworkPose pose)
        {
            if (body) { if (body.position != (Vector2)point) body.position = point; body.linearVelocity = Vector2.zero; }
            if (transform.position != point) transform.position = point;
            entity.RenderPose(pose);
        }
    }
}
