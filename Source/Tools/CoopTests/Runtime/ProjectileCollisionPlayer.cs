using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HorsingAround.Networking;
using UnityEngine;
using UnityEngine.SceneManagement;

// Test-only bootstrap, injected into an isolated validation project.
public sealed class ProjectileCollisionPlayer : MonoBehaviour
{
    const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    static readonly MethodInfo Step = typeof(ItemProjectile).GetMethod("FixedUpdate", Hidden);
    static readonly FieldInfo Hit = typeof(ItemProjectile).GetField("hasHit", Hidden);
    int cases, misses, duplicateDamage;
    bool baseline;
    bool allocationTelemetry;
    readonly List<double> stepMicroseconds = new(65536);
    readonly List<long> stepBytes = new(65536);
    readonly List<long> spawnBytes = new(2304);
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (Environment.GetCommandLineArgs().Contains("-projectileCollisionTest"))
            new GameObject("Projectile collision validation").AddComponent<ProjectileCollisionPlayer>();
    }
    IEnumerator Start()
    {
        AudioListener.volume = 0;
        baseline = Environment.GetCommandLineArgs().Contains("-projectileBaseline");
        long probeBefore = GC.GetAllocatedBytesForCurrentThread();
        var probe = new byte[4096];
        allocationTelemetry = GC.GetAllocatedBytesForCurrentThread() - probeBefore >= 4096;
        GC.KeepAlive(probe);
        var catalog = Resources.Load<NetworkCatalog>("CoopNetworkCatalog");
        float priorStep = Time.fixedDeltaTime;
        try
        {
            foreach (float dt in new[] { 1f / 120, 1f / 60, 1f / 20 })
            foreach (float speed in new[] { 17.25f, 85f })
            foreach (string name in new[] { "FireBall", "MudProjectile", "NailProjectile" })
            foreach (int kind in new[] { 0, 1, 2, 3 }) // wall, static hurt trigger, kinematic enemy, dynamic enemy
            foreach (int direction in Enumerable.Range(0, 8))
            foreach (float phase in new[] { .1f, .4f, .7f, .95f })
            {
                Time.fixedDeltaTime = dt;
                var scene = SceneManager.CreateScene("Projectile case " + cases, new CreateSceneParameters(LocalPhysicsMode.Physics2D));
                var physics = scene.GetPhysicsScene2D();
                var target = new GameObject("Thin target"); SceneManager.MoveGameObjectToScene(target, scene);
                Vector2 heading = Quaternion.Euler(0, 0, direction * 45) * Vector2.right;
                target.transform.position = heading * (5 + phase * speed * dt);
                target.transform.rotation = Quaternion.Euler(0, 0, direction * 45);
                var collider = target.AddComponent<BoxCollider2D>(); collider.size = new Vector2(.025f, 5);
                ProjectileCollisionTarget health = null;
                if (kind > 0) health = target.AddComponent<ProjectileCollisionTarget>();
                if (kind == 1) collider.isTrigger = true;
                if (kind > 1)
                {
                    var body = target.AddComponent<Rigidbody2D>(); body.gravityScale = 0;
                    body.bodyType = kind == 2 ? RigidbodyType2D.Kinematic : RigidbodyType2D.Dynamic;
                    body.constraints = RigidbodyConstraints2D.FreezeAll;
                }
                var prefab = catalog.Prefabs.First(p => p.Prefab && p.Prefab.name == name).Prefab;
                long spawnStarted = GC.GetAllocatedBytesForCurrentThread();
                var shot = Instantiate(prefab, Vector3.zero, Quaternion.Euler(0, 0, direction * 45));
                if (cases >= 96) spawnBytes.Add(GC.GetAllocatedBytesForCurrentThread() - spawnStarted);
                SceneManager.MoveGameObjectToScene(shot, scene);
                var projectile = shot.GetComponent<ItemProjectile>();
                // Cosmetics are tested separately over real WebRTC. Keep this dense physics matrix allocation-bounded.
                typeof(ItemProjectile).GetField("enemyImpactEffect", Hidden).SetValue(projectile, null);
                typeof(ItemProjectile).GetField("areaOfEffect", Hidden).SetValue(projectile, false);
                projectile.Initialize(heading, 10, speed, 0, 1, 1, null, 0, 1, 1, null, null);
                Physics2D.SyncTransforms();
                for (int step = 0; step < 180 && !(bool)Hit.GetValue(projectile) &&
                    Vector2.Dot(shot.GetComponent<Rigidbody2D>().position, heading) < 10; step++)
                {
                    long allocated = GC.GetAllocatedBytesForCurrentThread();
                    long started = System.Diagnostics.Stopwatch.GetTimestamp();
                    Step.Invoke(projectile, null);
                    physics.Simulate(dt);
                    if (cases >= 96)
                    {
                        stepMicroseconds.Add((System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000000d / System.Diagnostics.Stopwatch.Frequency);
                        stepBytes.Add(GC.GetAllocatedBytesForCurrentThread() - allocated);
                    }
                }
                bool contacted = (bool)Hit.GetValue(projectile);
                cases++;
                if (!contacted || (health && health.Hits != 1))
                {
                    misses++;
                    if (misses <= 12) Debug.Log("PROJECTILE_MISS: " + name + " kind=" + kind + " dt=" + dt + " speed=" + speed + " direction=" + direction + " phase=" + phase);
                }
                if (health && health.Hits > 1) duplicateDamage++;
                DestroyImmediate(shot); DestroyImmediate(target);
                SceneManager.UnloadSceneAsync(scene);
                if (cases % 96 == 0) yield return null;
            }
        }
        finally { Time.fixedDeltaTime = priorStep; }
        Debug.Log("PROJECTILE_COLLISION_RESULT: cases=" + cases + " misses=" + misses + " duplicateDamage=" + duplicateDamage);
        stepMicroseconds.Sort(); stepBytes.Sort();
        Debug.Log("PROJECTILE_STEP_PROFILE: baseline=" + baseline + " samples=" + stepMicroseconds.Count +
            " meanUs=" + stepMicroseconds.Average() + " p90Us=" + stepMicroseconds[(int)(stepMicroseconds.Count*.9)] +
            " p99Us=" + stepMicroseconds[(int)(stepMicroseconds.Count*.99)] +
            (allocationTelemetry ? " meanBytes=" + stepBytes.Average() + " p99Bytes=" + stepBytes[(int)(stepBytes.Count*.99)] : " allocationTelemetry=unavailable"));
        if (allocationTelemetry) Debug.Log("PROJECTILE_SPAWN_PROFILE: meanBytes=" + spawnBytes.Average());
        if (!baseline) EdgeCases(catalog);
        if (!baseline && Environment.GetCommandLineArgs().Contains("-projectileTimingMatrix")) yield return TimingMatrix(catalog);
        bool success = baseline || (misses == 0 && duplicateDamage == 0);
        Debug.Log(baseline ? "PROJECTILE_BASELINE_COMPLETE" : success ? "PROJECTILE_COLLISION_PASS" : "PROJECTILE_COLLISION_FAIL");
        Quit(success ? 0 : 1);
    }
    void Check(bool success, string detail)
    {
        if (!success) { Debug.LogError("PROJECTILE_EDGE_FAIL: " + detail); Quit(1); throw new Exception(detail); }
        Debug.Log("PROJECTILE_EDGE_PASS: " + detail);
    }
    void EdgeCases(NetworkCatalog catalog)
    {
        Vector2 origin = new Vector2(7000, 7000);
        GameObject Target(float x, bool trigger = false)
        {
            var value = new GameObject("Collision edge target"); value.transform.position = origin + Vector2.right * x;
            var collider = value.AddComponent<BoxCollider2D>(); collider.size = new Vector2(.025f, 4); collider.isTrigger = trigger;
            return value;
        }
        ItemProjectile Shot()
        {
            var value = Instantiate(catalog.Prefabs.First(p => p.Prefab && p.Prefab.name == "MudProjectile").Prefab, origin, Quaternion.identity);
            var shot = value.GetComponent<ItemProjectile>();
            typeof(ItemProjectile).GetField("enemyImpactEffect", Hidden).SetValue(shot, null);
            shot.Initialize(Vector2.right, 10, 85, 0, 1, 1, null, 0, 1, 1, null, null);
            return shot;
        }
        foreach (bool trigger in new[] { false, true })
        {
            var target = Target(0, trigger); var health = target.AddComponent<ProjectileCollisionTarget>(); var shot = Shot();
            Physics2D.SyncTransforms(); Step.Invoke(shot, null);
            Check((bool)Hit.GetValue(shot) && health.Hits == 1, "A release already inside a target hits once, trigger=" + trigger);
            DestroyImmediate(shot.gameObject); DestroyImmediate(target);
        }
        {
            var wall = Target(.9f); var target = Target(1.3f); var health = target.AddComponent<ProjectileCollisionTarget>(); var shot = Shot();
            Physics2D.SyncTransforms(); Step.Invoke(shot, null);
            Check((bool)Hit.GetValue(shot) && health.Hits == 0, "The nearest wall stops the shot before the enemy behind it");
            DestroyImmediate(shot.gameObject); DestroyImmediate(target); DestroyImmediate(wall);
        }
        {
            var player = Target(.1f); player.tag = "Player";
            var pickup = Target(.3f, true);
            var corpse = Target(.5f); corpse.AddComponent<ProjectileCollisionTarget>().Alive = false;
            var target = Target(1); var health = target.AddComponent<ProjectileCollisionTarget>(); var shot = Shot();
            Physics2D.SyncTransforms(); Step.Invoke(shot, null);
            Check(health.Hits == 1, "Player, pickup triggers and dead bodies do not eat a shot");
            DestroyImmediate(shot.gameObject); DestroyImmediate(target); DestroyImmediate(corpse); DestroyImmediate(pickup); DestroyImmediate(player);
        }
        {
            var target = Target(.8f, true); var health = target.AddComponent<ProjectileCollisionTarget>();
            var entry = catalog.Prefabs.First(p => p.Prefab && p.Prefab.name == "MudProjectile");
            var value = Instantiate(entry.Prefab, origin, Quaternion.identity);
            var image = value.GetComponentInChildren<SpriteRenderer>();
            value.AddComponent<NetworkEntity>().Initialize(new NetworkEntityState {
                Target = new NetworkTarget(NetworkTargetKind.Projectile, 1000001), Owner = NetworkPeer.Player1, Prefab = entry.Id,
                Pose = new NetworkPose { X = origin.x, Y = origin.y, Sprite = catalog.SpriteId(image.sprite),
                    RootScaleX = value.transform.localScale.x, RootScaleY = value.transform.localScale.y, VelocityX = 17.25f }
            }, catalog, false);
            Physics2D.SyncTransforms();
            var visual = value.GetComponent<NetworkProjectileVisual>();
            object[] arguments = { Vector2.right * 2, default(RaycastHit2D) };
            Check((bool)typeof(NetworkProjectileVisual).GetMethod("Contact", Hidden).Invoke(visual, arguments),
                "A passive peer projectile detects a trigger hurtbox locally");
            typeof(ItemProjectile).GetMethod("OnTriggerEnter2D", Hidden).Invoke(value.GetComponent<ItemProjectile>(), new object[] { target.GetComponent<Collider2D>() });
            Check(health.Hits == 0, "A disabled peer controller cannot apply damage even if it receives a trigger callback");
            DestroyImmediate(value); DestroyImmediate(target);
        }
        {
            var wall = Target(2); var owner = new GameObject("Crowded source colliders"); owner.transform.position = origin;
            for (int i = 0; i < 80; i++)
            {
                var child = new GameObject("Ignored body"); child.transform.SetParent(owner.transform, false);
                child.transform.localPosition = Vector2.right * (.05f + i * .018f);
                child.AddComponent<CircleCollider2D>().radius = .006f;
            }
            var value = new GameObject("Mihail crowded cast"); value.transform.position = origin;
            value.AddComponent<CircleCollider2D>().radius = .24f;
            var shot = value.AddComponent<SlabMihailConcreteSludge>();
            shot.Initialize(Vector2.right, 85, 10, owner.transform);
            float previous = Time.fixedDeltaTime; Time.fixedDeltaTime = .05f;
            Physics2D.SyncTransforms(); typeof(SlabMihailConcreteSludge).GetMethod("FixedUpdate", Hidden).Invoke(shot, null);
            Time.fixedDeltaTime = previous;
            Check(!(bool)typeof(SlabMihailConcreteSludge).GetField("initialized", Hidden).GetValue(shot)
                && value.transform.position.x < origin.x + 2, "Mihail's shot still stops at a wall behind more than 32 ignored colliders");
            DestroyImmediate(value); DestroyImmediate(owner); DestroyImmediate(wall);
        }
        foreach (bool obstruction in new[] { false, true })
        {
            var player = Target(2, true); var health = player.AddComponent<PlayerHealthFunctionality>();
            var wall = obstruction ? Target(1) : null;
            var value = new GameObject("NailGunner sweep check"); value.transform.position = origin;
            var shot = value.AddComponent<NailGunnerProjectile>();
            shot.Initialize(Vector2.right, player.transform, 5 / Mathf.Max(.00001f, Time.deltaTime), 10, 4, .05f);
            Physics2D.SyncTransforms(); typeof(NailGunnerProjectile).GetMethod("Update", Hidden).Invoke(shot, null);
            Check(health.CurrentHealth == (obstruction ? 100 : 90), "NailGunner checks the full frame and respects the nearer wall, wall=" + obstruction);
            DestroyImmediate(value); DestroyImmediate(player); if (wall) DestroyImmediate(wall);
        }
    }
    IEnumerator TimingMatrix(NetworkCatalog catalog)
    {
        var root = new GameObject("Resolution and timing probe"); var camera = root.AddComponent<Camera>();
        camera.orthographic = true; camera.orthographicSize = 8; camera.enabled = false;
        Vector3 origin = new Vector3(9000, 9000, 0); camera.transform.position = origin + Vector3.back * 10;
        root.AddComponent<StagePixelCamera>();
        QualitySettings.vSyncCount = 0; Application.targetFrameRate = -1;
        foreach (var mode in new[] { new Vector3Int(1280,720,30), new Vector3Int(1920,1080,60),
            new Vector3Int(2560,1440,144), new Vector3Int(3840,2160,240), new Vector3Int(3440,1440,144) })
        {
            var texture = new RenderTexture(mode.x, mode.y, 24); camera.targetTexture = texture;
            Time.captureDeltaTime = 1f / mode.z;
            int checks = 0;
            foreach (string name in new[] { "FireBall", "MudProjectile", "NailProjectile" })
            foreach (bool enemy in new[] { false, true })
            foreach (Vector2 direction in new[] { Vector2.right, Vector2.down })
            {
                var target = new GameObject("Rendered collision target"); target.transform.position = origin + (Vector3)(direction * 3);
                target.transform.right = direction; var collider = target.AddComponent<BoxCollider2D>(); collider.size = new Vector2(.025f, 4); collider.isTrigger = enemy;
                var health = enemy ? target.AddComponent<ProjectileCollisionTarget>() : null;
                var prefab = catalog.Prefabs.First(p => p.Prefab && p.Prefab.name == name).Prefab;
                var value = Instantiate(prefab, origin, Quaternion.Euler(0,0,Mathf.Atan2(direction.y,direction.x)*Mathf.Rad2Deg));
                var shot = value.GetComponent<ItemProjectile>();
                typeof(ItemProjectile).GetField("enemyImpactEffect", Hidden).SetValue(shot, null);
                typeof(ItemProjectile).GetField("areaOfEffect", Hidden).SetValue(shot, false);
                var observer = value.AddComponent<ProjectileCollisionObserver>(); bool contacted = false, ended = false;
                observer.Projectile = shot; observer.Report = hit => { contacted = hit; ended = true; };
                shot.Initialize(direction, 10, 17.25f, 0,1,1,null,0,1,1,null,null);
                float deadline = Time.time + 2;
                while (!ended && Time.time < deadline) { camera.Render(); yield return null; }
                Check(ended && contacted && (!health || health.Hits == 1), "Rendered " + mode + " " + name + " enemy=" + enemy + " direction=" + direction);
                checks++; DestroyImmediate(target); if (value) DestroyImmediate(value);
            }
            camera.targetTexture = null; texture.Release(); Destroy(texture);
            Debug.Log("PROJECTILE_RENDER_TIMING_PASS: " + mode.x + "x" + mode.y + " simulationFPS=" + mode.z + " checks=" + checks);
        }
        Time.captureDeltaTime = 0; Destroy(root);
    }
    static void Quit(int code)
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.Exit(code);
#else
        Application.Quit(code);
#endif
    }
}
public sealed class ProjectileCollisionObserver : MonoBehaviour
{
    public ItemProjectile Projectile;
    public Action<bool> Report;
    void OnDestroy() => Report?.Invoke((bool)typeof(ItemProjectile).GetField("hasHit", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(Projectile));
}
public sealed class ProjectileCollisionTarget : MonoBehaviour, IItemDamageable
{
    public int Hits { get; private set; }
    public bool Alive = true;
    public bool IsAlive => Alive;
    public int TakeItemDamage(int damage, Vector2 origin, bool applyKnockback = true) { Hits++; return damage; }
}
