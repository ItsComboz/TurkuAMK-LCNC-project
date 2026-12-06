using System;
using System.Linq;
using System.Reflection;
using HorsingAround.Networking;
using UnityEngine;

public static class CoopMotionValidation
{
    const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    static void Check(bool success, string detail) { if (!success) throw new Exception(detail); Debug.Log("COOP_MOTION_CHECK: " + detail); }
    public static void Run()
    {
        var assets = Resources.Load<NetworkCatalog>("CoopNetworkCatalog");
        var catalog = ScriptableObject.CreateInstance<NetworkCatalog>();
        var material = new Material(Shader.Find("Sprites/TrowelManiacCorpseFade"));
        catalog.Sprites = new[] { assets.Sprites.First(s => s) }; catalog.Materials = new[] { material };
        var renderPose = typeof(NetworkEntity).GetMethod("RenderPose", Hidden);
        var receive = typeof(NetworkTransform).GetMethod("ReceiveAt", Hidden);
        var render = typeof(NetworkTransform).GetMethod("RenderAt", Hidden);
        GameObject Make(NetworkTargetKind kind, float x)
        {
            var root = new GameObject("Motion fixture"); root.transform.position = new Vector3(x, 500);
            root.AddComponent<Rigidbody2D>().bodyType = RigidbodyType2D.Kinematic;
            root.AddComponent<BoxCollider2D>().size = Vector2.one * .2f;
            root.AddComponent<ActorDepthSorting>().SetGroundOffset(Vector2.zero);
            var child = new GameObject("Visual"); child.transform.SetParent(root.transform, false);
            var image = child.AddComponent<SpriteRenderer>(); image.sprite = catalog.Sprites[0]; image.sharedMaterial = material;
            root.AddComponent<NetworkEntity>().Initialize(new NetworkEntityState { Target = new NetworkTarget(kind, kind == NetworkTargetKind.Player ? 1u : 999u),
                Owner = NetworkPeer.Player1, Health = 100, MaxHealth = 100, Pose = new NetworkPose { X = x, Y = 500, Sprite = 1, Material = 1 } }, catalog, false);
            return root;
        }
        var root = Make(NetworkTargetKind.Enemy, 100); var entity = root.GetComponent<NetworkEntity>();
        var image = root.GetComponentInChildren<SpriteRenderer>(); var block = new MaterialPropertyBlock(); image.GetPropertyBlock(block);
        Check(block.GetTexture("_MainTex") == image.sprite.texture, "Initial static sprite binds its texture even when the sprite reference already matches");
        block.Clear(); block.SetTexture("_MainTex", image.sprite.texture); image.SetPropertyBlock(block);
        Check(entity.Capture().Pose.Fade == 1, "A missing per-renderer fade inherits opaque material coverage instead of becoming invisible");
        var pose = entity.State.Pose.Copy(); pose.VisualX = .2f;
        renderPose.Invoke(entity, new object[] { pose, Vector3.zero }); pose.VisualX = .4f;
        renderPose.Invoke(entity, new object[] { pose, Vector3.zero });
        Check(Mathf.Abs(image.transform.localPosition.x - .4f) < .00001f, "Continuous artwork offsets update between sprite keyframes");
        UnityEngine.Object.DestroyImmediate(root);

        root = Make(NetworkTargetKind.Player, 100); entity = root.GetComponent<NetworkEntity>();
        var interpolation = root.GetComponent<NetworkTransform>(); double start = Time.unscaledTimeAsDouble + 1;
        for (int i = 0; i < 3; i++) receive.Invoke(interpolation, new object[] { new NetworkPose { Sequence = (ulong)i + 10, SampleTime = start + i * .05,
            X = 100 + i * .15f, Y = 500, VelocityX = 3, Sprite = 1, Material = 1 }, i == 0, start + i * .05 + .04 });
        render.Invoke(interpolation, new object[] { start + .18, 1f / 60 });
        image = root.GetComponentInChildren<SpriteRenderer>();
        Check(root.transform.position.x > image.transform.position.x + .08f, "Remote player hitboxes use the latest owner pose independently of delayed artwork");
        Check(Vector3.Distance(root.GetComponent<ActorDepthSorting>().GroundPoint, image.transform.position) < .0001f, "Depth sorting remains at the visible foot position");
        Check(Mathf.Abs(root.GetComponent<Rigidbody2D>().position.x - root.transform.position.x) < .0001f, "Remote physical proxy and collider root agree");
        UnityEngine.Object.DestroyImmediate(root);

        root = Make(NetworkTargetKind.Enemy, 500); entity = root.GetComponent<NetworkEntity>(); interpolation = root.GetComponent<NetworkTransform>();
        start = Time.unscaledTimeAsDouble + 1;
        receive.Invoke(interpolation, new object[] { new NetworkPose { Sequence = 10, SampleTime = start, X = 500, Y = 500, Sprite = 1, Material = 1 }, true, start + .04 });
        interpolation.PredictKnockback(new Vector2(499, 500), 8, .2f);
        typeof(NetworkTransform).GetField("hitStarted", Hidden).SetValue(interpolation, start + .04);
        int next = 1; float previous = 500, minimumStep = 0, maximumStep = 0;
        for (int frame = 1; frame <= 60; frame++)
        {
            double now = start + .04 + frame / 60d;
            while (next <= 12 && start + next * .05 + .04 <= now)
            {
                double phase = next * .05 - .04; bool recoil = phase >= 0 && phase < .2;
                receive.Invoke(interpolation, new object[] { new NetworkPose { Sequence = (ulong)next + 10, SampleTime = start + next * .05,
                    X = 500 + Mathf.Clamp((float)phase, 0, .2f) * 8, Y = 500, VelocityX = recoil ? 8 : 0, Knockback = recoil, Sprite = 1, Material = 1 }, false, start + next * .05 + .04 });
                next++;
            }
            render.Invoke(interpolation, new object[] { now, 1f / 60 });
            float step = root.transform.position.x - previous; minimumStep = Mathf.Min(minimumStep, step); maximumStep = Mathf.Max(maximumStep, step); previous = root.transform.position.x;
            if (frame == 1) Check(step > .1f, "P2 melee recoil responds within one rendered frame before the damage roundtrip");
            Check(entity.State.Health == 100, "Cosmetic recoil does not invent damage");
        }
        Check(minimumStep > -.015f && maximumStep < .2f && Mathf.Abs(previous - 501.6f) < .005f,
            "80 ms roundtrip recoil has no second kick/rewind and settles at the owner endpoint: minStep=" + minimumStep + ", maxStep=" + maximumStep + ", end=" + previous);
        UnityEngine.Object.DestroyImmediate(root);
        UnityEngine.Object.DestroyImmediate(material); UnityEngine.Object.DestroyImmediate(catalog);
        Debug.Log("COOP_MOTION_PASS");
    }
}
