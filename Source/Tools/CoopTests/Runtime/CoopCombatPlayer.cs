using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using HorsingAround.Networking;
using UnityEngine;
using UnityEngine.SceneManagement;

// Injected only into owned test projects/players, never the shipping Assets folder.
public sealed class CoopCombatPlayer : MonoBehaviour
{
    const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    bool host, initialized, tracking; string folder; NetworkManager manager; NetworkEntity victim;
    uint shotId; int visibleFrames, particleFrames, exceptions, motionShots, spawnBytes, spawnCount;
    readonly HashSet<ParticleSystem> bursts = new();
    readonly List<float> proxyErrors = new(), visualErrors = new();
    Vector2 arena; bool measuringProxy; DateTime motionStart;
    bool captureThis, capturedFlight, capturedImpact, checkedGround; string captureName;
    RenderTexture effectReviewTarget;
    string Own => host ? "host" : "guest";
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        var args = Environment.GetCommandLineArgs();
        if (!args.Contains("-coopCombatHost") && !args.Contains("-coopCombatGuest")) return;
        if (FindFirstObjectByType<CoopCombatPlayer>()) return;
        new GameObject("Isolated co-op combat review").AddComponent<CoopCombatPlayer>().Initialize(args.Contains("-coopCombatHost"));
    }
    public void Initialize(bool value) { host = value; initialized = true; }
    void Check(bool success, string detail) { if (!success) throw new Exception(detail); Debug.Log("COOP_COMBAT_CHECK: " + Own + " " + detail); }
    string FileFor(string name) => Path.Combine(folder, name + ".txt");
    void Write(string name, string value = "ready") => File.WriteAllText(FileFor(name), value);
    IEnumerator Until(Func<bool> done, string detail, float seconds = 90)
    {
        double end = Time.realtimeSinceStartupAsDouble + seconds;
        while (!done() && Time.realtimeSinceStartupAsDouble < end) yield return null;
        Check(done(), detail);
    }
    IEnumerator Barrier(string name) { Write(Own + name); yield return Until(() => File.Exists(FileFor((host ? "guest" : "host") + name)), name); }
    IEnumerator Start()
    {
        if (!initialized) yield break;
        DontDestroyOnLoad(gameObject); AudioListener.volume = 0;
        Application.targetFrameRate = 60; QualitySettings.vSyncCount = 0;
        var args = Environment.GetCommandLineArgs(); folder = args[Array.IndexOf(args, "-coopTestDirectory") + 1];
        var stack = new Stack<IEnumerator>(); stack.Push(Test());
        while (stack.Count > 0)
        {
            object step;
            try { var work = stack.Peek(); if (!work.MoveNext()) { stack.Pop(); continue; } step = work.Current; if (step is IEnumerator nested) { stack.Push(nested); continue; } }
            catch (Exception e) { Debug.LogError("COOP_COMBAT_FAIL: " + Own + " " + e); Quit(1); yield break; }
            yield return step;
        }
        Check(exceptions == 0, "No unhandled gameplay exceptions");
        Debug.Log("COOP_COMBAT_PASS: " + Own + " three projectile types in both directions, local effects, single damage, compact traffic, NPC attacks and responsive P2 collision proxy");
        Quit(0);
    }
    static void Quit(int code)
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.Exit(code);
#else
        Application.Quit(code);
#endif
    }
    void LateUpdate()
    {
        AudioListener.volume = 0;
        if (!tracking) return;
        // A hidden batch Game View does not necessarily render particle systems.
        // Render the actual arena so visibility/culling matches the real player.
        var reviewCamera = Camera.main;
        if (reviewCamera && effectReviewTarget)
        {
            var oldTarget = reviewCamera.targetTexture;
            reviewCamera.targetTexture = effectReviewTarget; reviewCamera.Render(); reviewCamera.targetTexture = oldTarget;
        }
        foreach (var e in FindObjectsByType<NetworkEntity>())
            if (e.Target.Kind == NetworkTargetKind.Projectile && e.NetworkId == shotId)
            {
                var image = e.VisualRenderer;
                if (!checkedGround)
                {
                    var depth = e.GetComponent<ActorDepthSorting>();
                    Check(depth && Mathf.Abs(e.transform.position.y - depth.GroundPoint.y - .4f) < .001f,
                        "Projectile keeps its hammer ground projection in every direction");
                    checkedGround = true;
                }
                if (image && image.enabled && image.sprite && image.color.a > .1f) visibleFrames++;
                if (captureThis && visibleFrames >= 2 && !capturedFlight) { capturedFlight = true; Capture(captureName + "-flight"); }
                if (!e.IsOwner) Check(e.GetComponentsInChildren<Collider2D>().All(c => !c.enabled), "Remote projectile has no active damage collider");
            }
        foreach (var effect in FindObjectsByType<ParticleSystem>())
            if (!effect.useAutoRandomSeed && effect.randomSeed == ItemProjectile.ImpactSeed(shotId) && effect.particleCount > 0)
            {
                bursts.Add(effect); particleFrames++;
                if (captureThis && !capturedImpact) { capturedImpact = true; Capture(captureName + "-impact"); }
            }
    }
    void Update()
    {
        if (!measuringProxy || !manager) return;
        double elapsed = (DateTime.UtcNow - motionStart).TotalSeconds;
        if (elapsed < 0 || elapsed > 3) return;
        Vector2 expected = arena + Vector2.up * 4 + Vector2.right * Mathf.Sin((float)elapsed * 3);
        if (!host)
        {
            var body = manager.LocalPlayer.GetComponent<Rigidbody2D>(); body.position = expected;
            manager.LocalPlayer.transform.position = expected; body.linearVelocity = Vector2.right * (3 * Mathf.Cos((float)elapsed * 3));
        }
        else if (elapsed > .5)
        {
            var remote = manager.Entities[new NetworkTarget(NetworkTargetKind.Player, 2)];
            proxyErrors.Add(Vector2.Distance(remote.transform.position, expected));
            visualErrors.Add(Vector2.Distance(remote.PresentationPosition, expected));
        }
    }
    IEnumerator Test()
    {
        yield return SceneManager.LoadSceneAsync(GameFlow.MainMenuScenePath);
        yield return Barrier("-boot");
        var session = FindFirstObjectByType<P2PSession>();
        if (host)
        {
            var offer = CoopIceTestConfiguration.CreateOffer(session); while (!offer.IsCompleted) yield return null; Write("offer", offer.GetAwaiter().GetResult());
            yield return Until(() => File.Exists(FileFor("answer")), "Answer received");
            var accept = session.AcceptAnswer(File.ReadAllText(FileFor("answer"))); while (!accept.IsCompleted) yield return null; accept.GetAwaiter().GetResult();
        }
        else
        {
            yield return Until(() => File.Exists(FileFor("offer")), "Offer received");
            var answer = session.AcceptOffer(File.ReadAllText(FileFor("offer"))); while (!answer.IsCompleted) yield return null; Write("answer", answer.GetAwaiter().GetResult());
        }
        yield return Until(() => NetworkManager.Instance && NetworkManager.Instance.Lobby.CanReady, "Connected lobby");
        if (host) yield return CoopIceTestConfiguration.VerifyHostPath();
        manager = NetworkManager.Instance; manager.Lobby.ReadyUp();
        yield return Until(() => manager.IsRunning && manager.LocalPlayer && !SceneTransition.IsTransitioning && !GameplayInputGate.IsBlocked, "Stage intro complete");
        Application.logMessageReceived += (_, _, type) => { if (type == LogType.Exception) exceptions++; };
        foreach (var enemy in manager.Entities.Values.Where(e => e && e.Target.Kind == NetworkTargetKind.Enemy))
            foreach (var behaviour in enemy.GetComponents<MonoBehaviour>())
                if (behaviour is EnemyNavigationAgent || behaviour is Stage1EnemyWorkPost || behaviour.GetType().Name.EndsWith("Movement") || behaviour.GetType().Name.EndsWith("Attack"))
                { behaviour.StopAllCoroutines(); behaviour.enabled = false; }
        victim = manager.Entities.Values.Where(e => e && e.GetComponent<TrowelManiacHealth>()).OrderBy(e => e.NetworkId).First();
        if (host)
        {
            var world = FindFirstObjectByType<Stage1NavigationWorld>(); bool clear = false;
            for (int i = 0; i < 225; i++) { arena = new Vector2((i % 15 - 7) * 4, (i / 15 - 7) * 4); if (world.PositionClear(arena, new Vector2(8, 8), ~0)) { clear = true; break; } }
            Check(clear, "Clear arena uses the real map geometry"); Write("arena", JsonUtility.ToJson(arena));
            int iEnemy = 0;
            foreach (var enemy in manager.Entities.Values.Where(e => e && e.Target.Kind == NetworkTargetKind.Enemy))
            {
                Vector2 place = enemy == victim ? arena : arena + new Vector2(30 + iEnemy++ * 2, 30);
                enemy.transform.position = place; var body = enemy.GetComponent<Rigidbody2D>(); if (body) { body.position = place; body.linearVelocity = Vector2.zero; }
            }
            victim.GetComponent<TrowelManiacHealth>().ApplyNetworkHealth(100000, 100000);
        }
        yield return Until(() => File.Exists(FileFor("arena")), "Arena shared"); arena = JsonUtility.FromJson<Vector2>(File.ReadAllText(FileFor("arena")));
        manager.LocalPlayer.GetComponent<PlayerMovement>().enabled = false;
        manager.LocalPlayer.GetComponent<PlayerAttack>().enabled = false;
        manager.LocalPlayer.GetComponent<PlayerHealthFunctionality>().ApplyNetworkHealth(10000, 10000);
        foreach (var follow in FindObjectsByType<CameraFollow>()) follow.enabled = false;
        Camera.main.transform.position = (Vector3)arena + new Vector3(0, 0, -10); Camera.main.orthographicSize = 8;
        effectReviewTarget = new RenderTexture(1280, 720, 24); effectReviewTarget.Create();
        PlacePlayer(arena + Vector2.down * 6);
        var transport = (WebRtcTransport)typeof(NetworkManager).GetField("transport", Hidden).GetValue(manager);
        transport.Message += bytes => {
            var packet = JsonUtility.FromJson<NetworkMessage>(Encoding.UTF8.GetString(bytes));
            if (packet.Event == NetworkEventKind.ProjectileSpawn && JsonUtility.FromJson<NetworkProjectileStart>(packet.Payload).Prefab > 0)
            { spawnBytes += Encoding.UTF8.GetByteCount(packet.Payload); spawnCount++; }
        };
        transport.StateMessage += bytes => {
            var packet = JsonUtility.FromJson<NetworkStatePacket>(Encoding.UTF8.GetString(bytes));
            if (packet.Entities != null) motionShots += packet.Entities.Count(e => e.Target.Kind == NetworkTargetKind.Projectile && e.Prefab != "__sprite");
        };
        yield return new WaitForSecondsRealtime(.5f); yield return Barrier("-prepared");
        foreach (uint shooter in new uint[] { 1, 2 })
        foreach (string type in new[] { "FireBall", "MudProjectile", "NailProjectile" })
        foreach (Vector2 direction in new[] { Vector2.right, Vector2.down, Vector2.up, new Vector2(1, 1).normalized })
        {
            string label = shooter + "-" + type + "-" + direction.x.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + "-" + direction.y.ToString("F2", System.Globalization.CultureInfo.InvariantCulture);
            int before = victim.GetComponent<TrowelManiacHealth>().CurrentHealth;
            yield return Barrier("-shot-" + label);
            if ((uint)manager.LocalPeer == shooter)
            {
                var prefab = manager.Catalog.Prefabs.Select(p => p.Prefab).First(p => p.name == type);
                var items = manager.LocalPlayer.GetComponent<ItemSystem>(); int index = items.ProjectileCount;
                Check(items.EquipProjectileWeapon(prefab, 18, 0), "Equip " + type);
                Vector3 start = victim.GetComponent<Collider2D>().bounds.center - (Vector3)(direction * 4);
                PlacePlayer((Vector2)start + Vector2.down * .4f);
                Check(items.TryFireProjectile(direction, index, start), "Release " + label);
                var shot = manager.Entities.Values.Where(e => e && e.IsOwner && e.HasAnalyticFlight).OrderByDescending(e => e.NetworkId).First();
                Check(shot.GetComponent<Rigidbody2D>().simulated && shot.GetComponent<Collider2D>().enabled && shot.GetComponent<ItemProjectile>().enabled, "Owner projectile collision simulation is active");
                Write("shot-" + label, shot.NetworkId + "," + manager.LocalPlayer.GetComponent<PlayerAttack>().AttackDamage);
            }
            yield return Until(() => File.Exists(FileFor("shot-" + label)), "Shot ID available");
            var data = File.ReadAllText(FileFor("shot-" + label)).Split(','); shotId = uint.Parse(data[0]); int damage = int.Parse(data[1]);
            visibleFrames = particleFrames = 0; bursts.Clear(); tracking = true; checkedGround = false;
            captureThis = direction == Vector2.right; capturedFlight = capturedImpact = false; captureName = label + "-" + Own;
            double impactDeadline = Time.realtimeSinceStartupAsDouble + 4;
            while ((particleFrames == 0 || manager.Entities.ContainsKey(new NetworkTarget(NetworkTargetKind.Projectile, shotId))) && Time.realtimeSinceStartupAsDouble < impactDeadline) yield return null;
            Check(particleFrames > 0 && !manager.Entities.ContainsKey(new NetworkTarget(NetworkTargetKind.Projectile, shotId)),
                "Visible local impact " + label + "; frames=" + visibleFrames + "; effectFrames=" + particleFrames + "; targetHP=" + victim.GetComponent<TrowelManiacHealth>().CurrentHealth + "; expectedHP=" + (before - damage));
            if ((uint)manager.LocalPeer != shooter) Check(visibleFrames >= 2, "Peer shot is visible for at least two frames: " + label);
            yield return Until(() => victim.GetComponent<TrowelManiacHealth>().CurrentHealth <= before - damage, "Authoritative hit received " + label, 2);
            yield return new WaitForSecondsRealtime(.1f);
            Check(bursts.Count == 1, "One inferred impact burst, no duplicate confirmation: " + label);
            Check(victim.GetComponent<TrowelManiacHealth>().CurrentHealth == before - damage, "Damage applied exactly once: " + label);
            tracking = false; yield return Barrier("-shot-finished-" + label);
        }
        Check(spawnCount == 12 && motionShots == 0, "Twelve peer releases, zero periodic straight-projectile snapshots");
        Check(spawnBytes / spawnCount < 180, "Compact spawn payload averages " + spawnBytes / spawnCount + " bytes; no transmitted art/effect settings");
        // Compare an actual moving P2's gameplay proxy and delayed artwork using
        // the shared computer clock only as the test's independent position oracle.
        if (host) Write("motion-start", DateTime.UtcNow.AddSeconds(.5).Ticks.ToString());
        yield return Until(() => File.Exists(FileFor("motion-start")), "Motion phase timestamp");
        motionStart = new DateTime(long.Parse(File.ReadAllText(FileFor("motion-start"))), DateTimeKind.Utc);
        measuringProxy = true; yield return new WaitForSecondsRealtime(3.6f); measuringProxy = false;
        manager.LocalPlayer.GetComponent<Rigidbody2D>().linearVelocity = Vector2.zero;
        if (host)
        {
            proxyErrors.Sort(); visualErrors.Sort(); float proxy = proxyErrors[(int)(proxyErrors.Count * .9f)], visual = visualErrors[(int)(visualErrors.Count * .9f)];
            Check(proxy < visual && proxy < .65f, "P2 physical target is more current than its artwork: proxyP90=" + proxy + ", visualP90=" + visual);
        }
        // Both player roles can be attacked by the same real regular-enemy brain.
        for (uint target = 1; target <= 2; target++)
        {
            if (host)
            {
                victim.transform.position = arena; victim.GetComponent<Rigidbody2D>().position = arena;
                victim.GetComponent<TrowelManiacMovement>().enabled = true; victim.GetComponent<EnemyNavigationAgent>().enabled = true;
                var attack = victim.GetComponent<TrowelManiacAttack>(); typeof(TrowelManiacAttack).GetField("nextAttackTime", Hidden).SetValue(attack, Time.time); attack.enabled = true;
            }
            PlacePlayer(arena + ((uint)manager.LocalPeer == target ? Vector2.right * 1.25f : Vector2.up * 7));
            var hp = manager.LocalPlayer.GetComponent<PlayerHealthFunctionality>(); hp.ApplyNetworkHealth(10000, 10000);
            yield return Barrier("-attack-" + target);
            if ((uint)manager.LocalPeer == target) yield return Until(() => hp.CurrentHealth < 10000, "Regular enemy hits P" + target, 4);
            yield return Barrier("-attack-finished-" + target);
            if (host) victim.GetComponent<TrowelManiacAttack>().enabled = false;
        }
        yield return Barrier("-finished");
    }
    void PlacePlayer(Vector2 place)
    {
        var body = manager.LocalPlayer.GetComponent<Rigidbody2D>(); body.position = place; body.linearVelocity = Vector2.zero;
        manager.LocalPlayer.transform.position = place; Physics2D.SyncTransforms();
    }
    void Capture(string name)
    {
        var camera = Camera.main; var previous = camera.targetTexture; var active = RenderTexture.active;
        var target = new RenderTexture(1280, 720, 24); var image = new Texture2D(1280, 720, TextureFormat.RGB24, false);
        camera.targetTexture = target; camera.Render(); RenderTexture.active = target;
        image.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0); image.Apply();
        File.WriteAllBytes(Path.Combine(folder, name + ".png"), image.EncodeToPNG());
        RenderTexture.active = active; camera.targetTexture = previous;
        target.Release(); Destroy(target); Destroy(image);
    }
    void OnDestroy()
    {
        if (effectReviewTarget) { effectReviewTarget.Release(); Destroy(effectReviewTarget); }
    }
}
