using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;

// Editor play-mode regression checks; never included in the shipped player.
[InitializeOnLoad]
public static class CombatFairnessValidation
{
    static CombatFairnessValidation()
    {
        EditorApplication.playModeStateChanged += state => {
            if (state != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool("CombatFairness", false)) return;
            SessionState.SetBool("CombatFairness", false);
            new GameObject("Combat fairness validation").AddComponent<CombatFairnessRunner>();
        };
    }
    public static void Run()
    {
        if (!Application.dataPath.Contains("LCNC-MergeVerification-")) throw new Exception("Owned validation clone only");
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        EditorSceneManager.playModeStartScene = null;
        SessionState.SetBool("CombatFairness", true); EditorApplication.EnterPlaymode();
    }
}

public sealed class CombatFairnessRunner : MonoBehaviour
{
    const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    static void Set(object o, string name, object value) => o.GetType().GetField(name, Hidden).SetValue(o, value);
    static T Get<T>(object o, string name) => (T)o.GetType().GetField(name, Hidden).GetValue(o);
    readonly List<string> failures = new();
    int checks;
    Keyboard keyboard;
    PlayerMovement player;
    PlayerAttack playerAttack;
    PlayerHealthFunctionality playerHealth;
    SlabMihailMovement movement;
    SlabMihailAttack attack;
    SlabMihailHealth health;
    Vector2 arena;

    void Check(bool success, string detail)
    {
        checks++;
        if (!success) failures.Add(detail);
        Debug.Log("COMBAT_FAIRNESS_CHECK: " + success + " " + detail);
    }
    IEnumerator Until(Func<bool> done, string detail, float seconds = 10)
    {
        double end = Time.realtimeSinceStartupAsDouble + seconds;
        while (!done() && Time.realtimeSinceStartupAsDouble < end) yield return null;
        if (!done()) throw new Exception(detail);
    }
    IEnumerator Start()
    {
        DontDestroyOnLoad(gameObject); AudioListener.volume = 0;
        QualitySettings.vSyncCount = 0; Application.targetFrameRate = 240;
        InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
        InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
        keyboard = InputSystem.AddDevice<Keyboard>();
        var stack = new Stack<IEnumerator>(); stack.Push(Test());
        while (stack.Count > 0)
        {
            object value;
            try
            {
                var test = stack.Peek(); if (!test.MoveNext()) { stack.Pop(); continue; }
                value = test.Current;
                if (value is IEnumerator nested) { stack.Push(nested); continue; }
            }
            catch (Exception e) { Debug.LogError("COMBAT_FAIRNESS_FAIL: " + e); EditorApplication.Exit(1); yield break; }
            yield return value;
        }
        Time.captureDeltaTime = 0;
        if (failures.Count > 0) { Debug.LogError("COMBAT_FAIRNESS_FAIL: " + string.Join("; ", failures)); EditorApplication.Exit(1); }
        else { Debug.Log("COMBAT_FAIRNESS_PASS: " + checks + " checks"); EditorApplication.Exit(0); }
    }
    IEnumerator Test()
    {
        UnityEngine.Random.InitState(20261207);
        yield return SceneManager.LoadSceneAsync(GameFlow.FirstStageScenePath);
        yield return Until(() => FindAnyObjectByType<StagePresentation>()?.MusicReady == true, "Stage intro finishes", 60);
        yield return Until(() => !GameplayInputGate.IsBlocked, "Stage controls unlock");
        player = FindAnyObjectByType<PlayerMovement>(); playerAttack = player.GetComponent<PlayerAttack>();
        playerHealth = player.GetComponent<PlayerHealthFunctionality>();
        health = FindAnyObjectByType<SlabMihailHealth>(); movement = health.GetComponent<SlabMihailMovement>(); attack = health.GetComponent<SlabMihailAttack>();
        attack.enabled = movement.enabled = false;
        Set(health, "regenerationEnabled", false); Set(movement, "autoFindPlayers", false); Set(movement, "idleWander", false);
        foreach (var enemy in FindObjectsByType<EnemyNavigationAgent>()) if (!enemy.GetComponent<SlabMihailHealth>()) enemy.gameObject.SetActive(false);
        var world = FindAnyObjectByType<Stage1NavigationWorld>();
        bool clear = false;
        for (int i = 0; i < 625; i++)
        {
            arena = new Vector2((i % 25 - 12) * 4, (i / 25 - 12) * 4);
            if (world.PositionClear(arena, new Vector2(12, 12), ~0)) { clear = true; break; }
        }
        if (!clear) throw new Exception("Need a clear Stage1 arena");
        Time.captureDeltaTime = 1f / 120;
        yield return MeleeHitbox();
        foreach (bool enraged in new[] { false, true })
        {
            yield return CloseStrike(enraged, false, false, true);
            yield return CloseStrike(enraged, true, true, true);
            yield return CloseStrike(enraged, true, false, true);
            yield return CloseStrike(enraged, true, true, false);
            for (int sector = 0; sector < 8; sector++)
                yield return Sprint(enraged, true, sector, true);
            yield return Sprint(enraged, false, 2, true);
            yield return Sprint(enraged, true, 2, false);
        }
        foreach (int fps in new[] { 20, 30, 60 })
        {
            Time.captureDeltaTime = 1f / fps;
            Debug.Log("COMBAT_FAIRNESS_FRAME_SCHEDULE: " + fps);
            yield return CloseStrike(true, true, true, true);
            yield return CloseStrike(true, false, false, true);
            yield return Sprint(true, true, 2, true);
        }
        Check(Get<int>(attack, "meleeDamage") == 35 && Get<int>(attack, "sludgeDamage") == 20
            && Get<int>(attack, "slamDamage") == 100 && Get<float>(health, "lifeStealMultiplier") == 8,
            "Boss damage, ultimate and lifesteal retain their existing strength");
        Time.captureDeltaTime = 1f / 120;
        yield return StationaryFullLoadout();
    }
    static void TeleportCenter(Rigidbody2D body, Collider2D shape, Vector2 center)
    {
        Vector2 position = body.position + center - (Vector2)shape.bounds.center;
        body.position = position; body.transform.position = new Vector3(position.x, position.y, 0);
        body.linearVelocity = Vector2.zero; Physics2D.SyncTransforms();
    }
    IEnumerator Prepare(bool enraged, bool boosted, bool copperFirst, Vector2 direction, float distance)
    {
        InputSystem.QueueStateEvent(keyboard, new KeyboardState());
        attack.enabled = movement.enabled = false; movement.CancelAttackMovement(); playerAttack.CancelAttack(); player.EndScriptedMovement();
        player.moveSpeed = 5; Set(player, "minimumMoveSpeed", 3f); Set(player, "accelerationProgress", 1f); Set(player, "stoppedSince", double.NaN);
        Set(playerAttack, "attackDamage", 10); Set(playerAttack, "nextAttackTime", 0f);
        playerHealth.ApplyNetworkHealth(100, 100); Set(playerHealth, "nextDamageTime", 0f);
        var order = boosted ? (copperFirst ? new[] { "CopperThief", "BigSwing" } : new[] { "BigSwing", "CopperThief" }) : new[] { "BigSwing" };
        foreach (string item in order)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Player/Scripts/ItemPickup/ItemsFolder/" + item + ".prefab");
            var instance = Instantiate(asset, new Vector3(10000, 10000), Quaternion.identity);
            if (!instance.GetComponent<ItemPickup>().TryCollect(player.GetComponent<ItemSystem>())) throw new Exception("Item pickup failed " + item);
            player.GetComponent<PlayerPickupPresentation>()?.CancelPresentation(); Destroy(instance);
        }
        health.ApplyNetworkHealth(enraged ? 150 : 1500, 1500);
        Set(movement, "knockbackTimer", 0f);
        TeleportCenter(movement.GetComponent<Rigidbody2D>(), movement.GetComponent<CapsuleCollider2D>(), arena);
        movement.SetHomePosition(movement.transform.position); Set(movement, "target", player.transform);
        TeleportCenter(player.GetComponent<Rigidbody2D>(), player.GetComponent<Collider2D>(), arena + direction * distance);
        player.GetComponent<PlayerAnimator>().Face(-direction, true); health.GetComponent<SlabMihailAnimator>().Face(direction);
        yield return Until(() => !health.GetComponent<SlabMihailAnimator>().IsTurning, "Boss faces test direction");
        Set(attack, "nextAttackTime", Time.time + 1000); Set(attack, "nextMeleeTime", Time.time + 1000);
        Set(attack, "nearbyTime", 0f); Set(attack, "nearbyTarget", player.transform);
        yield return null;
    }
    void Walk(Vector2 direction)
    {
        var keys = new List<Key>();
        if (direction.x > .1f) keys.Add(Key.D); if (direction.x < -.1f) keys.Add(Key.A);
        if (direction.y > .1f) keys.Add(Key.W); if (direction.y < -.1f) keys.Add(Key.S);
        InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys.ToArray()));
    }
    IEnumerator CloseStrike(bool enraged, bool boosted, bool copperFirst, bool flee)
    {
        yield return Prepare(enraged, boosted, copperFirst, Vector2.up, 1.75f);
        float hp = playerHealth.CurrentHealth, started = Time.time;
        movement.enabled = attack.enabled = true; Set(attack, "nextMeleeTime", 0f);
        if (flee)
        {
            if (!playerAttack.TryAttack(Vector2.down)) throw new Exception("Player cannot begin close attack");
            Walk(Vector2.up);
        }
        bool warned = false; float warningAt = 0, contactAt = -1, distanceAtContact = -1, impactAt = -1, releasedAt = -1;
        var visual = health.GetComponent<SlabMihailAnimator>();
        while (Time.time - started < 1.8f)
        {
            if (!warned && movement.State == SlabMihailMovement.MovementState.Attacking) { warned = true; warningAt = Time.time; }
            if (releasedAt < 0 && !playerAttack.IsAttacking) releasedAt = Time.time - started;
            if (impactAt < 0 && Get<bool>(visual, "basicAttack") && Time.time >= Get<float>(visual, "attackStarted") + Get<float>(visual, "attackWindup"))
            { impactAt = Time.time - started; distanceAtContact = Vector2.Distance(movement.BodyCenter, movement.TargetCenter); }
            if (contactAt < 0 && playerHealth.CurrentHealth < hp) contactAt = Time.time - started;
            yield return null;
        }
        float damage = hp - playerHealth.CurrentHealth;
        string label = $"close enrage={enraged} boost={boosted} copperFirst={copperFirst} flee={flee} speed={player.moveSpeed} damage={damage} firstContact={contactAt:F3} distance={Vector2.Distance(movement.BodyCenter, movement.TargetCenter):F3} impactAt={impactAt:F3} distanceAtImpact={distanceAtContact:F3} releasedAt={releasedAt:F3} range={Get<float>(attack, "meleeRange")}";
        Check(warned, "Close warning starts: " + label);
        Check(boosted && flee ? damage == 0 : damage > 0, label);
        if (contactAt >= 0) Check(started + contactAt - warningAt >= Get<float>(attack, "meleeWindup") - .03f, "Enrage preserves close warning");
    }
    IEnumerator Sprint(bool enraged, bool boosted, int sector, bool flee)
    {
        Vector2 direction = Quaternion.Euler(0, 0, sector * 45) * Vector2.right;
        yield return Prepare(enraged, boosted, true, direction, 4.8f);
        if (flee) Walk(direction);
        movement.enabled = attack.enabled = true;
        var method = typeof(SlabMihailAttack).GetMethod("PerformAttack", Hidden);
        object pattern = Enum.ToObject(method.GetParameters()[0].ParameterType, 0);
        Set(attack, "attackRoutine", attack.StartCoroutine((IEnumerator)method.Invoke(attack, new[] { pattern })));
        float hp = playerHealth.CurrentHealth, started = Time.time, sprintTime = 0, maximumSpeed = 0;
        bool sprinted = false;
        while (Time.time - started < 2.5f)
        {
            if (movement.State == SlabMihailMovement.MovementState.Lunge)
            { sprinted = true; sprintTime += Time.deltaTime; maximumSpeed = Mathf.Max(maximumSpeed, movement.Velocity.magnitude); }
            yield return null;
        }
        float damage = hp - playerHealth.CurrentHealth;
        string label = $"sprint enrage={enraged} boost={boosted} sector={sector} flee={flee} speed={player.moveSpeed} damage={damage} duration={sprintTime:F3} maxSpeed={maximumSpeed:F3}";
        Check(sprinted && sprintTime <= Get<float>(attack, "lungeDuration") + .04f, "Bounded sprint: " + label);
        Check(maximumSpeed <= Get<float>(attack, "lungeSpeed") + .05f, "No enrage speed spike: " + label);
        Check(boosted && flee ? damage == 0 : damage > 0, label);
    }
    IEnumerator MeleeHitbox()
    {
        yield return Prepare(false, false, false, Vector2.up, 10);
        for (int sector = 0; sector < 8; sector++)
        {
            playerAttack.CancelAttack(); Set(playerAttack, "nextAttackTime", 0f);
            Vector2 direction = Quaternion.Euler(0, 0, sector * 45) * Vector2.right;
            player.GetComponent<PlayerAnimator>().Face(direction, true);
            if (!playerAttack.TryAttack(direction)) throw new Exception("Hitbox test attack blocked");
            yield return Until(() => Get<GameObject>(playerAttack, "activeHitbox"), "Player melee contact opens");
            var active = Get<GameObject>(playerAttack, "activeHitbox"); var shape = active.GetComponent<CapsuleCollider2D>();
            var target = new GameObject("Melee margin target"); var hp = target.AddComponent<CombatFairnessTarget>();
            var collider = target.AddComponent<CircleCollider2D>(); collider.isTrigger = true; collider.radius = .015f;
            target.AddComponent<CircleCollider2D>().isTrigger = true; target.GetComponents<CircleCollider2D>()[1].radius = .015f;
            target.transform.position = active.transform.TransformPoint(shape.offset + Vector2.up * shape.size.y * .46f);
            Physics2D.SyncTransforms();
            Check(Mathf.Abs(active.transform.localScale.x - 1.2f) < .001f && Mathf.Abs(active.transform.localScale.y - 1.2f) < .001f,
                "Ordinary melee 20% wider/taller in sector " + sector);
            yield return Until(() => hp.Hits > 0, "Expanded contact reaches margin target");
            var shield = new GameObject("Solid melee obstruction");
            shield.transform.position = Vector2.Lerp(player.GetComponent<Collider2D>().bounds.center, target.transform.position, .5f);
            shield.AddComponent<CircleCollider2D>().radius = .15f;
            var blocked = new GameObject("Blocked melee margin target"); blocked.transform.position = target.transform.position;
            var blockedHealth = blocked.AddComponent<CombatFairnessTarget>();
            var blockedCollider = blocked.AddComponent<CircleCollider2D>(); blockedCollider.isTrigger = true; blockedCollider.radius = .015f;
            Physics2D.SyncTransforms();
            yield return Until(() => !Get<GameObject>(playerAttack, "activeHitbox"), "Player contact closes");
            Check(hp.Hits == 1, "New melee margin hits once despite duplicate hurtboxes in sector " + sector);
            Check(blockedHealth.Hits == 0, "Expanded melee cannot damage through a wall in sector " + sector);
            Destroy(target); Destroy(shield); Destroy(blocked);
        }
    }
    IEnumerator StationaryFullLoadout()
    {
        yield return Prepare(false, false, false, Vector2.left, 2.6f);
        int collected = 1; // Prepare already collected Big Swing once.
        foreach (string path in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/Player/Scripts/ItemPickup/ItemsFolder" })
            .Select(AssetDatabase.GUIDToAssetPath).OrderBy(path => path, StringComparer.Ordinal))
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (!asset.GetComponent<ItemPickup>() || asset.name == "BigSwing") continue;
            var item = Instantiate(asset, new Vector3(10000, 10000), Quaternion.identity);
            if (!item.GetComponent<ItemPickup>().TryCollect(player.GetComponent<ItemSystem>())) throw new Exception("Full loadout pickup failed " + path);
            player.GetComponent<PlayerPickupPresentation>()?.CancelPresentation(); Destroy(item); collected++;
        }
        yield return new WaitForSeconds(1);
        Check(collected == 12, "All current items equipped exactly once for stationary boss balance");
        playerHealth.ApplyNetworkHealth(playerHealth.MaxHealth, playerHealth.MaxHealth); Set(playerHealth, "nextDamageTime", 0f);
        health.ApplyNetworkHealth(1500, 1500);
        TeleportCenter(player.GetComponent<Rigidbody2D>(), player.GetComponent<Collider2D>(), arena);
        TeleportCenter(movement.GetComponent<Rigidbody2D>(), movement.GetComponent<CapsuleCollider2D>(), arena + Vector2.right * 2.6f);
        movement.SetHomePosition(movement.transform.position); Set(movement, "target", player.transform);
        Set(attack, "nextMeleeTime", 0f); Set(attack, "nextAttackTime", Time.time + 1000);
        player.enabled = false; movement.enabled = attack.enabled = true;
        InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.RightArrow));
        float started = Time.time; int minimumBoss = health.CurrentHealth;
        while (playerHealth.CurrentHealth > 0 && health.IsAlive && Time.time - started < 25)
        { minimumBoss = Mathf.Min(minimumBoss, health.CurrentHealth); yield return null; }
        InputSystem.QueueStateEvent(keyboard, new KeyboardState());
        Debug.Log($"COMBAT_FAIRNESS_FULL_LOADOUT: elapsed={Time.time - started:F3} player={playerHealth.CurrentHealth} boss={health.CurrentHealth} minimumBoss={minimumBoss}");
        Check(playerHealth.CurrentHealth <= 0 && health.IsAlive && minimumBoss < 1500,
            "Boss still beats a stationary player using every item and the enlarged melee hitbox");
    }
}

public sealed class CombatFairnessTarget : MonoBehaviour, IItemDamageable
{
    public int Hits;
    public bool IsAlive => true;
    public int TakeItemDamage(int damage, Vector2 origin, bool knockback = true) { Hits++; return damage; }
}
