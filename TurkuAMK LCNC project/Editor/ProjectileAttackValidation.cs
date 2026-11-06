// Local-only integration validation; run from Assets/Editor in the isolated project.
using System;
using System.Collections;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

[InitializeOnLoad]
public static class ProjectileAttackValidation
{
    static bool finished;
    static ProjectileAttackValidation() { EditorApplication.playModeStateChanged += Changed; }
    public static void Run()
    {
        Application.logMessageReceived += Log;
        SessionState.SetBool("ProjectileAttackValidation", true);
        double deadline = EditorApplication.timeSinceStartup + 90;
        EditorApplication.update += () => { if (!finished && EditorApplication.timeSinceStartup > deadline) Finish(false, "Timeout"); };
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        EditorSceneManager.playModeStartScene = null;
        EditorWindow.GetWindow(typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView")).Focus();
        EditorApplication.EnterPlaymode();
    }
    static void Changed(PlayModeStateChange state)
    {
        if (state == PlayModeStateChange.EnteredPlayMode && SessionState.GetBool("ProjectileAttackValidation", false))
            new GameObject("Projectile attack validation").AddComponent<ProjectileAttackRunner>();
    }
    static void Log(string message, string stack, LogType type)
    {
        if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
        if (message.StartsWith("Curl error 42:") || (message.StartsWith("ArgumentOutOfRangeException") && stack.Contains("UnityEditor.Search"))) return;
        Finish(false, message + "\n" + stack);
    }
    public static void Check(bool value, string message) { if (!value) throw new Exception(message); }
    public static void Finish(bool pass, string detail)
    {
        if (finished) return;
        finished = true;
        SessionState.SetBool("ProjectileAttackValidation", false);
        Application.logMessageReceived -= Log;
        Debug.Log((pass ? "PROJECTILE_ATTACK_VALIDATION_PASS: " : "PROJECTILE_ATTACK_VALIDATION_FAIL: ") + detail);
        EditorApplication.Exit(pass ? 0 : 1);
    }
}

public sealed class ProjectileAttackRunner : MonoBehaviour
{
    static void Check(bool value, string message) => ProjectileAttackValidation.Check(value, message);
    IEnumerator Start()
    {
        Application.runInBackground = true;
        var test = Test();
        while (true)
        {
            object current;
            try { if (!test.MoveNext()) yield break; current = test.Current; }
            catch (Exception e) { ProjectileAttackValidation.Finish(false, e.ToString()); yield break; }
            yield return current;
        }
    }
    IEnumerator Test()
    {
        yield return null;
        var camera = new GameObject("Camera").AddComponent<Camera>(); camera.tag = "MainCamera";
        camera.orthographic = true; camera.orthographicSize = 8;
        var player = Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Player/Prefabs/Player.prefab"));
        player.GetComponent<PlayerMovement>().enabled = false;
        var attack = player.GetComponent<PlayerAttack>();
        var settings = new SerializedObject(attack);
        settings.FindProperty("attackCooldown").floatValue = .2f;
        settings.ApplyModifiedPropertiesWithoutUndo();
        var items = player.GetComponent<ItemSystem>();
        var body = player.GetComponent<Rigidbody2D>();
        var playerCollider = player.GetComponent<Collider2D>();
        var enemyPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/1Stage/TrowelManiac/TrowelManiac.prefab");
        var meleeEnemy = Instantiate(enemyPrefab, playerCollider.bounds.center + Vector3.right, Quaternion.identity);
        meleeEnemy.GetComponent<TrowelManiacMovement>().enabled = false;
        meleeEnemy.GetComponent<TrowelManiacAttack>().enabled = false;
        meleeEnemy.GetComponent<Rigidbody2D>().constraints = RigidbodyConstraints2D.FreezeAll;
        Physics2D.SyncTransforms();
        Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
        yield return null;

        InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.RightArrow));
        yield return null; yield return null;
        Check(attack.IsAttacking && attack.AttackDirection == Vector2.right, "Arrow input drives existing attack animation");
        Check(meleeEnemy.GetComponent<TrowelManiacHealth>().CurrentHealth == 100 - attack.AttackDamage, "Trigger hitbox still deals melee damage exactly once");
        Check(FindObjectsByType<ItemProjectile>().Length == 0, "Unarmed player retains melee only");
        InputSystem.QueueStateEvent(keyboard, new KeyboardState());
        Destroy(meleeEnemy);
        yield return new WaitForSeconds(.3f);

        var pickupPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Player/Scripts/ItemPickup/ProjectileWeaponPickup.prefab");
        var pickup = Instantiate(pickupPrefab, new Vector3(4, 0, 0), Quaternion.identity);
        var pickupSettings = new SerializedObject(pickup.GetComponent<ItemPickup>());
        Check(pickupSettings.FindProperty("projectileDamage").intValue == 20 && pickupSettings.FindProperty("projectileSpeed").floatValue == 8
            && pickupSettings.FindProperty("projectileDuration").floatValue == 0, "Pickup has practical permanent weapon settings");
        body.position = new Vector2(4, 0); Physics2D.SyncTransforms();
        yield return new WaitForFixedUpdate(); yield return new WaitForFixedUpdate(); yield return null;
        Check(items.HasProjectileWeapon && !pickup, "Physics pickup equips projectile weapon and removes collectible");
        yield return new WaitForSeconds(1.2f);
        Check(items.HasProjectileWeapon, "Weapon remains after former one-second expiration");

        Vector2[] directions = { Vector2.up, Vector2.down, Vector2.left, Vector2.right };
        Key[] keys = { Key.UpArrow, Key.DownArrow, Key.LeftArrow, Key.RightArrow };
        for (int i = 0; i < directions.Length; i++)
        {
            Vector2 origin = playerCollider.bounds.center;
            var enemy = Instantiate(enemyPrefab, origin + directions[i] * 4, Quaternion.identity);
            enemy.GetComponent<TrowelManiacMovement>().enabled = false;
            enemy.GetComponent<TrowelManiacAttack>().enabled = false;
            var enemyBody = enemy.GetComponent<Rigidbody2D>(); enemyBody.constraints = RigidbodyConstraints2D.FreezeAll;
            Physics2D.SyncTransforms();
            var health = enemy.GetComponent<TrowelManiacHealth>();
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys[i]));
            yield return null; yield return null;
            var shot = FindObjectsByType<ItemProjectile>().Single();
            Check(attack.IsAttacking && attack.AttackDirection == directions[i], "Equipped weapon keeps directional melee animation");
            var renderers = shot.GetComponentsInChildren<SpriteRenderer>();
            Check(renderers.All(r => r.sprite && r.sharedMaterial && r.enabled), "Projectile renderers have visible sprites and materials");
            Vector2 shotStart = shot.transform.position;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return new WaitForSeconds(.1f);
            Check(shot && Vector2.Dot((Vector2)shot.transform.position - shotStart, directions[i]) > .4f, "Projectile physically travels in requested direction");
            yield return new WaitForSeconds(.5f);
            Check(health.CurrentHealth <= 80 && health.CurrentHealth >= 70, "Ranged hit damages TrowelManiac beyond melee range: " + health.CurrentHealth);
            Check(FindObjectsByType<ItemProjectile>().Length == 0, "Projectile is removed after hit");
            Destroy(enemy); yield return null;
        }

        InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.RightArrow));
        yield return null; yield return null;
        Check(FindObjectsByType<ItemProjectile>().Length == 1, "First held attack fires once");
        yield return new WaitForSeconds(.07f);
        Check(FindObjectsByType<ItemProjectile>().Length == 1, "Cooldown prevents firing every frame");
        yield return new WaitForSeconds(.45f);
        Check(FindObjectsByType<ItemProjectile>().Length >= 3, "Holding attack repeats projectile shots after cooldown");
        InputSystem.QueueStateEvent(keyboard, new KeyboardState()); yield return null;
        foreach (var projectile in FindObjectsByType<ItemProjectile>()) Destroy(projectile.gameObject);
        yield return null;
        var projectilePrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Player/Scripts/ItemPickup/ItemProjectile.prefab");
        Check(items.EquipProjectileWeapon(projectilePrefab, 20, 8, .15f), "Optional timed weapon remains supported");
        yield return new WaitForSeconds(.25f);
        Check(!items.HasProjectileWeapon, "Inspector-configured temporary weapon still expires");
        InputSystem.RemoveDevice(keyboard);
        ProjectileAttackValidation.Finish(true, "Actual physics pickup, permanent effect, arrow-key attacks in all four directions, visible moving projectiles, ranged enemy damage, cooldown, held-key repeat and optional timed expiry.");
    }
}
