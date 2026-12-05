using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HorsingAround.Networking;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

[InitializeOnLoad]
public static class CoopPresentationValidation
{
    static CoopPresentationValidation()
    {
        EditorApplication.playModeStateChanged += s =>
        {
            if (s == PlayModeStateChange.EnteredPlayMode && SessionState.GetBool("PresentationReview", false))
            {
                SessionState.SetBool("PresentationReview", false);
                new GameObject("Presentation review").AddComponent<CoopPresentationRunner>();
            }
        };
    }
    public static void Run()
    {
        if (!Application.dataPath.Contains("LCNC-MergeVerification-")) throw new Exception("Owned clone only");
        CoopExpansionValidation.ProjectileAssist();
        CoopExpansionValidation.BossBalance();
        HorsingAround.Networking.Editor.NetworkCatalogBuilder.Rebuild();
        SessionState.SetBool("PresentationReview", true);
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        EditorSceneManager.playModeStartScene = null;
        EditorApplication.EnterPlaymode();
    }
}
public sealed class CoopPresentationRunner : MonoBehaviour
{
    const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    static void Check(bool success, string detail)
    {
        if (!success) throw new Exception(detail);
        Debug.Log("COOP_PRESENTATION_CHECK: " + detail);
    }
    IEnumerator Start()
    {
        AudioListener.volume = 0;
        gameObject.AddComponent<AudioListener>();
        var stack = new Stack<IEnumerator>(); stack.Push(Test());
        while (stack.Count > 0)
        {
            object step;
            try
            {
                var test = stack.Peek();
                if (!test.MoveNext()) { stack.Pop(); continue; }
                step = test.Current;
                if (step is IEnumerator nested) { stack.Push(nested); continue; }
            }
            catch (Exception e) { Debug.LogError("COOP_PRESENTATION_FAIL: " + e); EditorApplication.Exit(1); yield break; }
            yield return step;
        }
        Debug.Log("COOP_PRESENTATION_PASS"); EditorApplication.Exit(0);
    }
    IEnumerator Test()
    {
        var catalog = Resources.Load<NetworkCatalog>("CoopNetworkCatalog");
        var root = new GameObject("Guest scene item seed");
        root.transform.position = new Vector3(12, -9, 0); root.transform.localScale = Vector3.one * .17f;
        var child = new GameObject("Visual"); child.transform.SetParent(root.transform, false);
        child.transform.localPosition = new Vector3(.3f, .8f, 0); child.transform.localScale = Vector3.one * .72f;
        var image = child.AddComponent<SpriteRenderer>(); image.sprite = catalog.Sprites.First(s => s);
        var before = image.bounds;
        var entity = root.AddComponent<NetworkEntity>();
        entity.Initialize(new NetworkEntityState { Target = new NetworkTarget(NetworkTargetKind.Item, 999), Owner = NetworkPeer.Player1 }, catalog, false, true);
        Check(Vector2.Distance(image.bounds.center, before.center) < .00001f && Vector2.Distance(image.bounds.size, before.size) < .00001f,
            $"Guest item preserves generated world bounds immediately during registration: before={before}, after={image.bounds}, root={root.transform.localScale}, child={child.transform.localScale}");
        yield return null;
        Check(Vector3.Distance(root.transform.position, new Vector3(12, -9, 0)) < .00001f && Mathf.Abs(root.transform.localScale.x - .17f) < .00001f,
            "No origin/unit-scale item appears on the first rendered frame before the baseline");
        var baseline = entity.State.Copy(); baseline.Pose.Sequence += 20; baseline.Pose.SampleTime = 500;
        baseline.Pose.RootScaleX = baseline.Pose.RootScaleY = .19f;
        entity.Apply(baseline);
        Check(Mathf.Abs(root.transform.localScale.x - .19f) < .00001f, "First host baseline establishes its clock and full pose immediately");
        Destroy(root); yield return null;

        root = new GameObject("Jitter simulation"); entity = root.AddComponent<NetworkEntity>();
        entity.Initialize(new NetworkEntityState { Target = new NetworkTarget(NetworkTargetKind.Enemy, 999), Owner = NetworkPeer.Player1, Health = 100, MaxHealth = 100 }, catalog, false);
        var interpolation = root.GetComponent<NetworkTransform>();
        var receive = typeof(NetworkTransform).GetMethod("ReceiveAt", Hidden);
        var render = typeof(NetworkTransform).GetMethod("RenderAt", Hidden);
        var packets = new List<(double Arrival, NetworkPose Pose)>();
        for (int i = 0; i <= 160; i++)
        {
            if (i > 0 && i % 17 == 0) continue; // occasional unreliable loss
            double time = i * .05;
            double jitter = i % 8 == 3 ? .045 : i % 8 == 4 ? .015 : 0;
            packets.Add((time + .04 + jitter, new NetworkPose { Sequence = (ulong)i + 1, SampleTime = 100 + time, X = (float)time * 3, VelocityX = 3 }));
        }
        packets.Sort((a, b) => a.Arrival.CompareTo(b.Arrival));
        int next = 0; float prior = 0, maxStep = 0; var speeds = new List<float>();
        for (int frame = 0; frame < 480; frame++)
        {
            double now = frame / 60d;
            while (next < packets.Count && packets[next].Arrival <= now)
            {
                var packet = packets[next++];
                receive.Invoke(interpolation, new object[] { packet.Pose, packet.Pose.Sequence == 1, packet.Arrival });
            }
            render.Invoke(interpolation, new object[] { now, 1f / 60 });
            float step = root.transform.position.x - prior;
            if (frame > 60) { maxStep = Mathf.Max(maxStep, Mathf.Abs(step)); speeds.Add(step * 60); }
            prior = root.transform.position.x;
        }
        speeds.Sort(); float p90 = speeds[(int)(speeds.Count * .9)], p99 = speeds[(int)(speeds.Count * .99)];
        Check(maxStep < .09f && speeds[0] > 1.8f && p99 < 4.5f,
            $"20 Hz jitter/loss remains continuous at 60 Hz: stepMax={maxStep:F4}, speedP90={p90:F3}, speedP99={p99:F3}");
        var stale = new NetworkPose { Sequence = 1, SampleTime = 999, X = -50 };
        receive.Invoke(interpolation, new object[] { stale, false, 8d });
        render.Invoke(interpolation, new object[] { 8d, 1f / 60 });
        Check(root.transform.position.x > 20, "Out-of-order stale samples cannot rewind the actor");
        for (int frame = 0; frame < 120; frame++) render.Invoke(interpolation, new object[] { 8d + frame / 60d, 1f / 60 });
        Check(root.transform.position.x <= 24.226f, "Prediction stays bounded and freezes after prolonged packet loss");
        var stopped = new NetworkPose { Sequence = 1000, SampleTime = 110, X = 24, VelocityX = 0 };
        receive.Invoke(interpolation, new object[] { stopped, false, 10.04d });
        for (int frame = 0; frame < 90; frame++) render.Invoke(interpolation, new object[] { 10.04d + frame / 60d, 1f / 60 });
        Check(Mathf.Abs(root.transform.position.x - 24) < .001f, "A stopped actor settles exactly without drift");
        var teleport = new NetworkPose { Sequence = 1001, SampleTime = 112, X = 80 };
        receive.Invoke(interpolation, new object[] { teleport, false, 12.04d });
        Check(Mathf.Abs(root.transform.position.x - 80) < .00001f, "Teleports snap once instead of trailing across the map");
        Destroy(root); yield return null;

        root = new GameObject("Prediction safety footprint"); root.transform.position = new Vector3(100, 0, 0);
        root.AddComponent<Rigidbody2D>().bodyType = RigidbodyType2D.Kinematic;
        root.AddComponent<BoxCollider2D>().size = Vector2.one;
        entity = root.AddComponent<NetworkEntity>();
        entity.Initialize(new NetworkEntityState { Target = new NetworkTarget(NetworkTargetKind.Enemy, 998), Owner = NetworkPeer.Player1, Health = 100, MaxHealth = 100, Pose = new NetworkPose { X = 100 } }, catalog, false);
        var wall = new GameObject("Prediction test wall"); wall.transform.position = new Vector3(101.2f, 0, 0);
        wall.AddComponent<BoxCollider2D>().size = new Vector2(.2f, 3);
        Physics2D.SyncTransforms();
        var clip = typeof(NetworkTransform).GetMethod("ClipPrediction", Hidden);
        var safeStep = (Vector2)clip.Invoke(root.GetComponent<NetworkTransform>(), new object[] { new Vector3(100.5f, 0, 0), new Vector2(.225f, 0) });
        Check(safeStep.x > 0 && safeStep.x < .1f && Mathf.Abs(safeStep.y) < .00001f, "Prediction clips the full body footprint at static walls");
        Destroy(wall); Destroy(root); yield return null;

        // The real prepared player has a tall trigger on its root and a separate
        // child foot collider; a root-only lookup used to predict through props.
        root = new GameObject("Prepared player prediction");
        root.transform.position = new Vector3(100, 0, 0);
        root.AddComponent<Rigidbody2D>().bodyType = RigidbodyType2D.Kinematic;
        var hurt = root.AddComponent<BoxCollider2D>(); hurt.isTrigger = true; hurt.size = new Vector2(1,3);
        var feetRoot = new GameObject("Ground body"); feetRoot.transform.SetParent(root.transform, false);
        var feet = feetRoot.AddComponent<BoxCollider2D>(); feet.size = new Vector2(1,.3f);
        entity = root.AddComponent<NetworkEntity>();
        entity.Initialize(new NetworkEntityState { Target = new NetworkTarget(NetworkTargetKind.Player, 997), Owner = NetworkPeer.Player1,
            Health = 100, MaxHealth = 100, Pose = new NetworkPose { X = 100 } }, catalog, false);
        wall = new GameObject("Prepared player wall"); wall.transform.position = new Vector3(101.2f, 0, 0);
        wall.AddComponent<BoxCollider2D>().size = new Vector2(.2f,3);
        Physics2D.SyncTransforms();
        interpolation = root.GetComponent<NetworkTransform>();
        var selectedFeet = (Collider2D)typeof(NetworkTransform).GetField("footprint", Hidden).GetValue(interpolation);
        Check(selectedFeet == feet, "Remote prepared players predict with their actual child ground body");
        safeStep = (Vector2)clip.Invoke(interpolation, new object[] { new Vector3(100.5f,0,0), new Vector2(.225f,0) });
        Check(safeStep.x > 0 && safeStep.x < .1f, "Remote player foot prediction stops at a prop instead of slipping underneath it");
        Destroy(wall); Destroy(root); yield return null;

        var player = Instantiate(catalog.Player); player.transform.position = new Vector3(1000, 1000, 0);
        var body = player.GetComponent<Rigidbody2D>(); if (body) body.simulated = false;
        var items = player.GetComponent<ItemSystem>(); var scale = player.transform.localScale;
        var steroids = Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Player/Scripts/ItemPickup/ItemsFolder/HorseSteroids.prefab"));
        Check(steroids.GetComponent<ItemPickup>().TryCollect(items), "Real Horse Steroids pickup succeeds with its existing stat boosts");
        yield return new WaitForSeconds(.25f);
        Check(player.transform.localScale.x > scale.x && player.transform.localScale.x < scale.x * 1.08f, "Growth animates gently instead of snapping");
        yield return new WaitForSeconds(.6f);
        Check(Vector3.Distance(player.transform.localScale, new Vector3(scale.x * 1.05f, scale.y * 1.05f, scale.z)) < .0001f, "Steroid settles at precisely +5 percent and keeps depth scale");
        items.Grow(1.05f); yield return new WaitForSeconds(.15f); items.Grow(1.05f);
        yield return new WaitForSeconds(.8f);
        Check(Mathf.Abs(player.transform.localScale.x / scale.x - Mathf.Pow(1.05f, 3)) < .0001f, "Rapid pickups compound permanent targets without compounding animation overshoot");
        foreach (var name in new[] { "FireBall", "NailProjectile", "MudProjectile" })
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Player/Scripts/ItemPickup/ItemsFolder/ItemProjectiles/" + name + ".prefab");
            var shot = Instantiate(prefab); shot.transform.position = new Vector3(2000, 0, 0);
            var original = prefab.GetComponent<CapsuleCollider2D>(); var collider = shot.GetComponent<CapsuleCollider2D>();
            Check(Vector2.Distance(collider.size, original.size * 1.15f) < .0001f && shot.transform.localScale == prefab.transform.localScale,
                name + " has +15 percent hit forgiveness without enlarging its artwork");
            Destroy(shot);
        }
        yield return BossChecks(player);
        Destroy(player);
    }

    IEnumerator BossChecks(GameObject player)
    {
        var health = player.GetComponent<PlayerHealthFunctionality>();
        player.GetComponent<PlayerMovement>().enabled = false; player.GetComponent<PlayerAttack>().enabled = false;
        var playerBody = player.GetComponent<Rigidbody2D>(); playerBody.simulated = true; playerBody.bodyType = RigidbodyType2D.Kinematic;
        var boss = Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Stage1/SlabMihail/SlabMihail.prefab"), Vector3.zero, Quaternion.identity);
        var movement = boss.GetComponent<SlabMihailMovement>(); movement.enabled = false;
        var attack = boss.GetComponent<SlabMihailAttack>(); attack.enabled = false;
        typeof(SlabMihailMovement).GetField("target", Hidden).SetValue(movement, player.transform);
        void Set(string field, object value) => typeof(SlabMihailAttack).GetField(field, Hidden).SetValue(attack, value);
        void Place(float distance)
        {
            var offset = player.GetComponent<Collider2D>().bounds.center - player.transform.position;
            player.transform.position = (Vector3)(movement.BodyCenter + Vector2.right * distance) - offset;
            playerBody.position = player.transform.position; playerBody.linearVelocity = Vector2.zero; Physics2D.SyncTransforms();
        }
        Place(2.3f); health.ApplyNetworkHealth(100, 100);
        attack.enabled = true; yield return null;
        Set("nextAttackTime", Time.time + 99f); Set("nextMeleeTime", 0f); Set("nearbyTime", 0f);
        yield return new WaitForSeconds(1.35f);
        Check(health.CurrentHealth == 65, "Staying close takes one 35 HP hammer hit despite a pending ranged cooldown");
        attack.enabled = false; Place(2.3f); health.ApplyNetworkHealth(100, 100);
        attack.enabled = true; Set("nextAttackTime", Time.time + 99f); Set("nextMeleeTime", 0f); Set("nearbyTime", 0f);
        yield return new WaitForSeconds(.32f); Place(12f);
        yield return new WaitForSeconds(1.1f);
        Check(health.CurrentHealth == 100, "Moving out promptly still evades the committed close strike");
        attack.enabled = false;
        Set("nextUltimateTime", Time.time + 100f); Set("retreatTime", 1f);
        var choose = typeof(SlabMihailAttack).GetMethod("ChoosePattern", Hidden);
        var random = UnityEngine.Random.state;
        try
        {
            for (int i = 0; i < 1000; i++) CheckPattern((int)choose.Invoke(attack, null) == 2);
            Place(7f); Set("nextUltimateTime", 0f); Set("retreatTime", 0f);
            int charge = 0, sludge = 0, slam = 0, last = -1, repeats = 0;
            for (int i = 0; i < 10000; i++)
            {
                int pattern = (int)choose.Invoke(attack, null);
                if (pattern == 0) charge++; else if (pattern == 1) slam++; else if (pattern == 2) sludge++;
                repeats = last == pattern ? repeats + 1 : 1; last = pattern;
                if (repeats > 2) throw new Exception("Repeated eligible pattern more than twice");
            }
            Check(charge > sludge && sludge > slam && slam > 0, $"Mid-range choices favor charges with occasional ultimate: charge={charge}, mud={sludge}, ultimate={slam}");
        }
        finally { UnityEngine.Random.state = random; }
        Set("patternWeights", Vector3.zero);
        Check((int)choose.Invoke(attack, null) == -1, "Disabling all Inspector pattern weights cannot trigger an invalid fallback attack");
        Place(12f); playerBody.linearVelocity = Vector2.up * 3;
        var lead=(Vector2)typeof(SlabMihailAttack).GetMethod("PredictSlamTarget",Hidden).Invoke(attack,new object[]{player.transform,2f})-(Vector2)player.transform.position;
        Check(lead.y>2&&lead.magnitude<=3.0001f,"Ultimate leads steady retreat within a bounded distance before its visible target locks");
        Set("patternWeights", new Vector3(0, 0, 1)); Set("nextAttackTime", 0f);
        attack.enabled = true;
        double deadline = Time.realtimeSinceStartupAsDouble + 2;
        SlabMihailConcreteSludge ball = null;
        while (!ball && Time.realtimeSinceStartupAsDouble < deadline) { ball = FindAnyObjectByType<SlabMihailConcreteSludge>(); yield return null; }
        Check(ball, "Ranged attack really releases a mud ball at a distant moving player");
        var direction = (Vector2)typeof(SlabMihailConcreteSludge).GetField("direction", Hidden).GetValue(ball);
        Check(direction.x > 0 && direction.y > 0, "Mud ball anticipates the moving target instead of aiming at its old position");
        attack.enabled = false; Destroy(ball.gameObject); playerBody.linearVelocity = Vector2.zero;

        var cameraRoot = new GameObject("Rescue text review camera"); cameraRoot.tag = "MainCamera";
        var camera = cameraRoot.AddComponent<Camera>(); camera.orthographic = true; camera.orthographicSize = 4;
        cameraRoot.transform.position = player.transform.position + new Vector3(0, 1, -10);
        var view = RevivePromptView.Create(gameObject.scene, player.transform, 3.2f, .1f, .1f);
        view.Set(true, false, 0, .6f); yield return new WaitForSeconds(.3f);
        var title = view.GetComponentsInChildren<TMPro.TextMeshProUGUI>().Single(t => t.name == "Title");
        Check(title.fontSharedMaterial.HasProperty("_PixelSize") && title.fontSharedMaterial.GetFloat("_WeightBold") > 1 && (title.fontStyle & TMPro.FontStyles.Bold) != 0 && title.textInfo.characterCount == 6,
            "REVIVE renders all six bold glyphs with the item-card pixel shader");
        var args = Environment.GetCommandLineArgs(); int index = Array.IndexOf(args, "-coopTestDirectory");
        if (index >= 0)
        {
            System.IO.Directory.CreateDirectory(args[index + 1]);
            CoopVisualCapture.Save(args[index + 1], "revive-pixel-text.png");
        }
        Destroy(view.gameObject); Destroy(cameraRoot); Destroy(boss);
    }
    static void CheckPattern(bool success)
    {
        if (!success) throw new Exception("Long-range retreat chose an ineligible lunge/ultimate, or exhausted the only valid pattern");
    }
}
