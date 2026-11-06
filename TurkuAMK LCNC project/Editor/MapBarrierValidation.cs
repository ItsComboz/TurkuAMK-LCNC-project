// Local validation, run from Assets/Editor in the isolated Unity project.
using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

[InitializeOnLoad]
public static class MapBarrierValidation
{
    static bool finished;
    static MapBarrierValidation() { EditorApplication.playModeStateChanged += Changed; }
    public static void Run()
    {
        Application.logMessageReceived += Log;
        SessionState.SetBool("MapBarrierValidation", true);
        double deadline = EditorApplication.timeSinceStartup + 150;
        EditorApplication.update += () => { if (!finished && EditorApplication.timeSinceStartup > deadline) Finish(false, "Timeout"); };
        EditorSceneManager.OpenScene(GameFlow.FirstStageScenePath);
        EditorSceneManager.playModeStartScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(GameFlow.FirstStageScenePath);
        EditorWindow.GetWindow(typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView")).Focus();
        EditorApplication.EnterPlaymode();
    }
    static void Changed(PlayModeStateChange state)
    {
        if (state == PlayModeStateChange.EnteredPlayMode && SessionState.GetBool("MapBarrierValidation", false))
            new GameObject("Barrier validation").AddComponent<MapBarrierRunner>();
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
        finished = true; SessionState.SetBool("MapBarrierValidation", false); Application.logMessageReceived -= Log;
        Debug.Log((pass ? "MAP_BARRIER_VALIDATION_PASS: " : "MAP_BARRIER_VALIDATION_FAIL: ") + detail);
        EditorApplication.Exit(pass ? 0 : 1);
    }
}
public sealed class MapBarrierRunner : MonoBehaviour
{
    static void Check(bool value, string message) => MapBarrierValidation.Check(value, message);
    static void Set(object target, string field, object value) => target.GetType().GetField(field, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(target, value);
    static Transform Root(MapGenerationLogic map) => map.transform.Cast<Transform>().Single(t => t.name == "Generated Map" && t.gameObject.activeSelf);
    static void Near(float value, float expected, string message) => Check(Mathf.Abs(value - expected) < .002f, message + ": " + value + " vs " + expected);
    IEnumerator Start()
    {
        Application.runInBackground = true; var test = Test();
        while (true)
        {
            object step;
            try { if (!test.MoveNext()) yield break; step = test.Current; }
            catch (Exception e) { MapBarrierValidation.Finish(false, e.ToString()); yield break; }
            yield return step;
        }
    }
    void Validate(MapGenerationLogic map, bool expectEnemies)
    {
        var root = Root(map); var barriers = root.Find("Generated Barriers");
        Check(barriers && barriers.childCount == 2, "Exactly two active barrier rows");
        float half = map.MapSize * map.TileSpacing * .5f;
        foreach (Transform row in barriers)
        {
            bool north = row.name.StartsWith("North"); Near(row.localPosition.y, north ? half : -half, "Row at map edge");
            var collider = row.GetComponent<BoxCollider2D>(); Check(collider && !collider.isTrigger, "Continuous solid collision");
            Near(collider.size.x, half * 2, "Collision covers complete width");
            var sprites = row.GetComponentsInChildren<SpriteRenderer>().OrderBy(s => s.transform.localPosition.x).ToArray();
            Check(sprites.Length >= 2, "End pieces present, including tiny maps");
            float previousMax = -half;
            for (int i = 0; i < sprites.Length; i++)
            {
                var sprite = sprites[i]; Check(sprite.sprite && sprite.sharedMaterial, "No missing art/material");
                Check(sprite.sprite.texture.filterMode == FilterMode.Point, "Point-filtered pixel art");
                float width = sprite.sprite.bounds.size.x * sprite.transform.localScale.x;
                float min = sprite.transform.localPosition.x - width * .5f, max = min + width;
                if (i == 0) Near(min, -half, "Left edge alignment");
                else Check(min <= previousMax + .0001f, "No gap between art pieces");
                previousMax = max;
                Near(sprite.transform.localScale.x, sprite.transform.localScale.y, "Preserve art aspect ratio");
                Check(sprite.sortingOrder == (north ? 0 : 30000), "North behind / south in front of actors");
            }
            Near(previousMax, half, "Right edge alignment");
            for (int i = 0; i <= 200; i++)
                Check(collider.OverlapPoint(row.TransformPoint(new Vector3(Mathf.Lerp(-half + .001f, half - .001f, i / 200f), 0))), "Solid collision without seams");
        }
        var enemies = root.GetComponentsInChildren<TrowelManiacHealth>();
        Check(!expectEnemies || enemies.Length == 10, "Default enemy count preserved: " + enemies.Length);
        foreach (var enemy in enemies)
        {
            Vector3 local = map.transform.InverseTransformPoint(enemy.transform.position);
            float x = local.x / map.TileSpacing + (map.MapSize - 1) * .5f;
            float y = local.y / map.TileSpacing + (map.MapSize - 1) * .5f;
            Check(x >= .6f && x <= map.MapSize - 1.6f && y >= .6f && y <= map.MapSize - 1.6f, "Enemy spawns on interior cells");
            var body = enemy.GetComponent<Collider2D>(); Bounds b = body.bounds;
            for (int sx = -1; sx <= 1; sx += 2)
            for (int sy = -1; sy <= 1; sy += 2)
            {
                var p = map.transform.InverseTransformPoint(b.center + new Vector3(b.extents.x * sx, b.extents.y * sy));
                Check(Mathf.Abs(p.x) < half && Mathf.Abs(p.y) < half, "Whole enemy collision body is inside map");
            }
            foreach (var wall in barriers.GetComponentsInChildren<BoxCollider2D>())
                Check(!body.Distance(wall).isOverlapped, "Enemy does not overlap barrier");
            foreach (var other in enemies)
                if (other != enemy) Check(!body.Distance(other.GetComponent<Collider2D>()).isOverlapped, "Enemies do not start overlapped");
        }
        Check(root.Cast<Transform>().Count(t => !t.GetComponent<TrowelManiacHealth>() && t.name != "Generated Items" && t.name != "Generated Barriers") == map.MapSize * map.MapSize,
            "Ground coverage unchanged");
    }
    IEnumerator Test()
    {
        yield return null;
        var map = FindObjectsByType<MapGenerationLogic>().Single();
        for (int seed = 0; seed < 24; seed++)
        {
            UnityEngine.Random.InitState(seed); map.GenerateMap(); Validate(map, true);
            Check(map.GetComponent<ItemGenerationLogic>().SpawnedItemCount >= 2, "Items still generate with barriers");
            foreach (var enemy in map.GetComponentsInChildren<TrowelManiacHealth>())
            { enemy.GetComponent<TrowelManiacMovement>().enabled = false; enemy.GetComponent<TrowelManiacAttack>().enabled = false; }
            yield return null;
        }
        var player = FindObjectsByType<PlayerMovement>().Single(); var playerBody = player.GetComponent<Rigidbody2D>();
        var playerCollider = player.GetComponent<Collider2D>(); Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
        float half = map.MapSize * map.TileSpacing * .5f;
        for (int side = -1; side <= 1; side += 2)
        {
            playerBody.position = new Vector2(0, side * (half - 5)); Physics2D.SyncTransforms();
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(side > 0 ? Key.W : Key.S));
            yield return new WaitForSeconds(.6f);
            Check(playerCollider.bounds.max.y <= half && playerCollider.bounds.min.y >= -half, "Real movement stops inside barrier");
            Check(Mathf.Abs(playerBody.position.y) > half - 4, "Movement reached boundary");
            InputSystem.QueueStateEvent(keyboard, new KeyboardState()); yield return null;
        }
        InputSystem.RemoveDevice(keyboard);
        var camera = Camera.main; var follow = camera.GetComponent<CameraFollow>(); if (follow) follow.enabled = false;
        camera.orthographic = true; camera.orthographicSize = 10;
        foreach (bool north in new[] { true, false })
        {
            camera.transform.position = new Vector3(0, (north ? half : -half) + 3, -10);
            var rt = new RenderTexture(3072, 512, 24); camera.targetTexture = rt; camera.aspect = 6;
            camera.Render(); RenderTexture.active = rt; var tex = new Texture2D(3072, 512, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, 3072, 512), 0, 0); tex.Apply();
            System.IO.File.WriteAllBytes(Application.dataPath + "/../" + (north ? "north" : "south") + "-barrier-preview.png", tex.EncodeToPNG());
            RenderTexture.active = null; camera.targetTexture = null; Destroy(rt); Destroy(tex);
        }
        map.transform.SetPositionAndRotation(new Vector3(1000, 1000), Quaternion.Euler(0, 0, 31)); map.transform.localScale = new Vector3(1.2f, .8f, 1);
        map.GenerateMap(); Validate(map, true); yield return null;
        map.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity); map.transform.localScale = Vector3.one;
        foreach (int size in new[] { 1, 2, 3 })
        { Set(map, "mapSize", size); map.GenerateMap(); Validate(map, false); yield return null; }
        Set(map, "mapSize", 10); Set(map, "generateBarriers", false); map.GenerateMap();
        Check(!Root(map).Find("Generated Barriers"), "Optional barrier toggle"); yield return null;
        MapBarrierValidation.Finish(true, "24 seeds; full-width joined art and solid collision; 240 interior enemy spawns without overlaps; ground/items preserved; real player movement blocked; north/south rendering; regeneration, transformed map, tiny maps and disable toggle.");
    }
}
