// Local-only Unity integration and rendering validation.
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
public static class MapBoundaryForestValidation
{
    static bool finished;
    static MapBoundaryForestValidation() { EditorApplication.playModeStateChanged += Changed; }
    public static void RunPreview()
    {
        SessionState.SetBool("MapWallPreviewOnly", true);
        Run();
    }
    public static void Run()
    {
        Application.logMessageReceived += Log; SessionState.SetBool("MapBoundaryForestValidation", true);
        double deadline = EditorApplication.timeSinceStartup + 150;
        EditorApplication.update += () => { if (!finished && EditorApplication.timeSinceStartup > deadline) Finish(false, "Timeout"); };
        EditorSceneManager.OpenScene(GameFlow.FirstStageScenePath);
        EditorSceneManager.playModeStartScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(GameFlow.FirstStageScenePath);
        EditorWindow.GetWindow(typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView")).Focus();
        EditorApplication.EnterPlaymode();
    }
    static void Changed(PlayModeStateChange state)
    {
        if (state == PlayModeStateChange.EnteredPlayMode && SessionState.GetBool("MapBoundaryForestValidation", false))
            new GameObject("Boundary forest validation").AddComponent<MapBoundaryForestRunner>();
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
        finished = true; SessionState.SetBool("MapBoundaryForestValidation", false); Application.logMessageReceived -= Log;
        Debug.Log((pass ? "MAP_BOUNDARY_FOREST_PASS: " : "MAP_BOUNDARY_FOREST_FAIL: ") + detail); EditorApplication.Exit(pass ? 0 : 1);
    }
}
public sealed class MapBoundaryForestRunner : MonoBehaviour
{
    static void Check(bool value, string message) => MapBoundaryForestValidation.Check(value, message);
    static void Set(object target, string field, object value) => target.GetType().GetField(field, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(target, value);
    static Transform Root(MapGenerationLogic map) => map.transform.Cast<Transform>().Single(t => t.name == "Generated Map" && t.gameObject.activeSelf);
    static void Near(float a, float b, string message) => Check(Mathf.Abs(a - b) < .003f, message + ": " + a + " vs " + b);
    IEnumerator Start()
    {
        Application.runInBackground = true; var test = Test();
        while (true)
        {
            object step;
            try { if (!test.MoveNext()) yield break; step = test.Current; }
            catch (Exception e) { MapBoundaryForestValidation.Finish(false, e.ToString()); yield break; }
            yield return step;
        }
    }
    void Validate(MapGenerationLogic map, bool enemiesExpected)
    {
        Color expectedBackdrop = new SerializedObject(map).FindProperty("forestBackdropColor").colorValue;
        Check(Camera.main.clearFlags == CameraClearFlags.SolidColor && Camera.main.backgroundColor == expectedBackdrop,
            "Camera clear color exactly matches forest backdrop");
        var root = Root(map); var barriers = root.Find("Generated Barriers"); float half = map.PlayableHalfExtent;
        Check(barriers && barriers.childCount == 4, "Four sides close playable bounds");
        Check(!root.GetComponentsInChildren<Transform>().Any(t => t.name == "5_0(Clone)"), "No numbered test boundary objects");
        int floorCount = root.Cast<Transform>().Count(t => t.name.StartsWith("Stage 1 Ground"));
        int cells = map.MapSize - 2 * map.PlayableInsetTiles;
        Check(floorCount == cells * cells, "Complete playable ground coverage: " + floorCount);
        foreach (Transform row in barriers)
        {
            var collision = row.GetComponent<BoxCollider2D>(); Check(collision && !collision.isTrigger, "Solid boundary collider");
            bool horizontal = row.name.StartsWith("North") || row.name.StartsWith("South");
            if (!horizontal)
            {
                Near(Mathf.Abs(row.localPosition.x), half, "Side at ground edge");
                var sides = row.GetComponentsInChildren<SpriteRenderer>().OrderBy(r => r.transform.localPosition.y).ToArray();
                Check(sides.Length > 0 && row.GetComponent<MapBarrierEndMask>(), "Whole side sprites and end clip");
                for (int i = 0; i < sides.Length; i++)
                {
                    var wall = sides[i];
                    Check(wall.sprite.name == "SideBarrier_0" && wall.sprite.rect.width == 209 && wall.sprite.rect.height == 1144,
                        "Complete side art, no stray automatic slices");
                    Check(wall.drawMode == SpriteDrawMode.Simple && !wall.flipY && wall.flipX == row.name.StartsWith("East"),
                        "West uses original art, east uses horizontal mirror");
                    Near(wall.transform.localScale.x, wall.transform.localScale.y, "Side art aspect preserved");
                    Check(wall.maskInteraction == SpriteMaskInteraction.VisibleInsideMask && wall.sharedMaterial, "Side clipping/material");
                    if (i > 0)
                    {
                        Check(wall.transform.localPosition.y - sides[i-1].transform.localPosition.y < wall.sprite.bounds.size.y * wall.transform.localScale.y,
                            "Side sections overlap continuously");
                        Check(sides[i-1].sortingOrder > wall.sortingOrder, "Lower side wall overlays the upper post front, matching the reference");
                        float join = sides[i-1].transform.localPosition.y + wall.sprite.bounds.max.y * wall.transform.localScale.y - wall.transform.localPosition.y;
                        Near(join, 286 / wall.sprite.pixelsPerUnit * wall.transform.localScale.y, "Tip starts under the lower edge of the white collar");
                    }
                    Near(wall.transform.localPosition.x, 0, "Side wall boundary anchor follows the map edge");
                }
                var northWall = barriers.Find("North Barrier").GetComponent<UnityEngine.Rendering.SortingGroup>();
                var southWall = barriers.Find("South Barrier").GetComponent<UnityEngine.Rendering.SortingGroup>();
                var sideWall = row.GetComponent<UnityEngine.Rendering.SortingGroup>();
                Check(northWall.sortingOrder < sideWall.sortingOrder && sideWall.sortingOrder < southWall.sortingOrder,
                    "North behind sides, south in front of sides");
                float topJoin = sides[sides.Length - 1].transform.localPosition.y + sides[0].sprite.bounds.max.y * sides[0].transform.localScale.y;
                Near(topJoin, half + 586 * (map.TileSpacing * .8f / 1024), "Side tip starts under north column collar");
                continue;
            }
            Near(Mathf.Abs(row.localPosition.y), half, "Wall directly on ground edge"); Near(collision.size.x, 2 * half, "Wall collision width");
            var walls = row.GetComponentsInChildren<SpriteRenderer>().OrderBy(r => r.transform.localPosition.x).ToArray();
            Check(walls.Length >= 2 && row.GetComponent<MapBarrierEndMask>() && row.GetComponentInChildren<SpriteMask>(), "Complete original wall and end silhouette");
            var art = walls[0].sprite;
            float spacing = walls[1].transform.localPosition.x - walls[0].transform.localPosition.x;
            for (int i = 0; i < walls.Length; i++)
            {
                var wall = walls[i];
                Check(wall.sprite == art && wall.sprite.rect.width > 1200 && wall.sprite.rect.height > 1000, "Whole original art at every post");
                Check(wall.drawMode == SpriteDrawMode.Simple && !wall.flipX && !wall.flipY, "No tiling, slicing, or mirroring");
                Check(wall.maskInteraction == SpriteMaskInteraction.VisibleInsideMask, "Only exterior wall extensions are hidden");
                Near(wall.transform.localScale.x, wall.transform.localScale.y, "Art proportions preserved");
                Near(wall.sprite.bounds.size.y * wall.transform.localScale.y, map.TileSpacing * .8f, "Fixed sprite size across all map dimensions");
                if (i > 0)
                {
                    Near(wall.transform.localPosition.x - walls[i-1].transform.localPosition.x, spacing, "Equal post spacing, including ends");
                    Check(spacing < wall.sprite.bounds.size.x * wall.transform.localScale.x, "Whole sections overlap without any gap");
                }
            }
            for (int i = 0; i <= 100; i++)
                Check(collision.OverlapPoint(row.TransformPoint(new Vector3(Mathf.Lerp(-half + .001f, half - .001f, i / 100f), 0))), "Continuous collision at joins");
        }
        var forest = root.Find("Generated Forest"); Check(forest && forest.GetComponentsInChildren<Collider2D>().Length == 0, "Forest is scenery only");
        var trees = forest.GetComponentsInChildren<SpriteRenderer>().OrderBy(t => t.transform.localPosition.x).ToArray();
        Check(trees.Length >= (map.MapSize >= 8 ? 2 : 1) && forest.localPosition.y > half, "Forest repeats beyond north wall");
        float lastRight = float.NegativeInfinity;
        foreach (var tree in trees)
        {
            Check(tree.sprite && tree.sharedMaterial && tree.sortingOrder < -1, "Forest behind ground and wall");
            float width = tree.sprite.bounds.size.x * tree.transform.localScale.x, left = tree.transform.localPosition.x - width / 2;
            if (!float.IsNegativeInfinity(lastRight)) Check(left < lastRight, "Forest sections overlap");
            lastRight = left + width;
            Check(tree.transform.localPosition.y + tree.sprite.bounds.min.y * tree.transform.localScale.y >= -.001f,
                "Forest never extends below its north-wall base");
        }
        var enemies = root.GetComponentsInChildren<TrowelManiacHealth>(); Check(!enemiesExpected || enemies.Length == map.MapSize * map.MapSize / 10, "Enemy count preserved: " + enemies.Length);
        foreach (var enemy in enemies)
        {
            Bounds bounds = enemy.GetComponent<Collider2D>().bounds;
            for (int sx = -1; sx <= 1; sx += 2)
            for (int sy = -1; sy <= 1; sy += 2)
            {
                var p = map.transform.InverseTransformPoint(bounds.center + new Vector3(bounds.extents.x * sx, bounds.extents.y * sy));
                Check(Mathf.Abs(p.x) < half && Mathf.Abs(p.y) < half, "Enemy body inside true playable bounds");
            }
            foreach (var wall in barriers.GetComponentsInChildren<BoxCollider2D>())
                Check(!enemy.GetComponent<Collider2D>().Distance(wall).isOverlapped, "Enemy clear of wall");
        }
    }
    void Capture(Camera camera, Vector2 local, string filename)
    {
        camera.transform.position = new Vector3(local.x, local.y, -10); camera.orthographic = true; camera.orthographicSize = 12;
        var rt = new RenderTexture(1920, 1080, 24); camera.targetTexture = rt; camera.aspect = 1920f / 1080;
        foreach (var forest in FindObjectsByType<MapForestBackground>())
            typeof(MapForestBackground).GetMethod("Refresh", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(forest, null);
        camera.Render(); RenderTexture.active = rt; var tex = new Texture2D(1920, 1080, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, 1920, 1080), 0, 0); tex.Apply();
        System.IO.File.WriteAllBytes(Application.dataPath + "/../" + filename, tex.EncodeToPNG());
        RenderTexture.active = null; camera.targetTexture = null; Destroy(rt); Destroy(tex);
    }
    void CheckForestViewport(Camera camera, Vector2 position, int width, int height)
    {
        camera.transform.position = new Vector3(position.x, position.y, -10); camera.orthographicSize = 12;
        var rt = new RenderTexture(width, height, 24); camera.targetTexture = rt; camera.aspect = (float)width / height;
        foreach (var forest in FindObjectsByType<MapForestBackground>())
            typeof(MapForestBackground).GetMethod("Refresh", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(forest, null);
        camera.Render(); RenderTexture.active = rt; var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, width, height), 0, 0); tex.Apply();
        var pixels = tex.GetPixels32(); int sky = 0;
        float forestStart = FindObjectsByType<MapForestBackground>().Single().transform.position.y;
        for (int y = 0; y < height; y++)
        {
            float worldY = camera.transform.position.y + ((y + .5f) / height - .5f) * camera.orthographicSize * 2;
            if (worldY < forestStart) continue;
            for (int x = 0; x < width; x++)
            {
                var p = pixels[y * width + x];
                if (p.b > 70 && p.b > p.r * 1.35f && p.b > p.g * 1.35f) sky++;
            }
        }
        RenderTexture.active = null; camera.targetTexture = null; Destroy(rt); Destroy(tex);
        Check(sky == 0, "North forest has no blue sky at " + width + "x" + height + "; blue pixels=" + sky);
    }
    IEnumerator Test()
    {
        yield return null; var map = FindObjectsByType<MapGenerationLogic>().Single();
        if (SessionState.GetBool("MapWallPreviewOnly", false))
        {
            SessionState.SetBool("MapWallPreviewOnly", false);
            Validate(map, true);
            var previewCamera = Camera.main; previewCamera.GetComponent<CameraFollow>().enabled = false;
            float previewHalf = map.PlayableHalfExtent;
            Capture(previewCamera, (Vector2)map.transform.position + new Vector2(-previewHalf + 8, 0), "reference-west.png");
            Capture(previewCamera, (Vector2)map.transform.position + new Vector2(previewHalf - 8, 0), "reference-east.png");
            Capture(previewCamera, (Vector2)map.transform.position + new Vector2(-previewHalf + 8, previewHalf + 4), "reference-northwest.png");
            Capture(previewCamera, (Vector2)map.transform.position + new Vector2(previewHalf - 8, previewHalf + 4), "reference-northeast.png");
            Capture(previewCamera, (Vector2)map.transform.position + new Vector2(-previewHalf + 8, -previewHalf + 7), "reference-southwest.png");
            Capture(previewCamera, (Vector2)map.transform.position + new Vector2(previewHalf - 8, -previewHalf + 7), "reference-southeast.png");
            MapBoundaryForestValidation.Finish(true, "North behind sides behind south; lower side strips overlay upper post fronts; tips below white collars; edge-aligned pivots; six rendered detail views.");
            yield break;
        }
        for (int seed = 0; seed < 1; seed++)
        {
            UnityEngine.Random.InitState(seed); map.GenerateMap(); Validate(map, true);
            Check(map.GetComponent<ItemGenerationLogic>().SpawnedItemCount >= 2, "Items still spawn inside smaller true playable area");
            foreach (var enemy in map.GetComponentsInChildren<TrowelManiacHealth>())
            { enemy.GetComponent<TrowelManiacMovement>().enabled = false; enemy.GetComponent<TrowelManiacAttack>().enabled = false; }
            yield return null;
        }
        var player = FindObjectsByType<PlayerMovement>().Single(); var body = player.GetComponent<Rigidbody2D>(); var collider = player.GetComponent<Collider2D>();
        Keyboard keyboard = InputSystem.AddDevice<Keyboard>(); float half = map.PlayableHalfExtent;
        Vector2[] directions = { Vector2.up, Vector2.down, Vector2.left, Vector2.right };
        Key[] keys = { Key.W, Key.S, Key.A, Key.D };
        for (int i = 0; i < 4; i++)
        {
            body.position = directions[i] * (half - 5); Physics2D.SyncTransforms();
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys[i])); yield return new WaitForSeconds(8 / Mathf.Max(.1f, player.moveSpeed));
            Check(collider.bounds.min.x >= -half && collider.bounds.max.x <= half && collider.bounds.min.y >= -half && collider.bounds.max.y <= half,
                "Actual movement stays inside ground on side " + i);
            InputSystem.QueueStateEvent(keyboard, new KeyboardState()); yield return null;
        }
        body.position = new Vector2(0, half - 3); Physics2D.SyncTransforms();
        InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.W)); yield return new WaitForSeconds(.3f);
        float startX = body.position.x;
        InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.W, Key.D)); yield return new WaitForSeconds(.6f);
        Check(body.position.x > startX + player.moveSpeed * .6f * .707f * .7f,
            "Player retains tangential speed along wall; x=" + body.position.x);
        InputSystem.QueueStateEvent(keyboard, new KeyboardState()); yield return null; InputSystem.RemoveDevice(keyboard);
        var camera = Camera.main; camera.GetComponent<CameraFollow>().enabled = false;
        Capture(camera, (Vector2)map.transform.position + new Vector2(0, half + 4), "boundary-forest-center.png");
        Capture(camera, (Vector2)map.transform.position + new Vector2(-half + 8, half + 4), "boundary-forest-corner.png");
        Capture(camera, (Vector2)map.transform.position + new Vector2(half - 8, half + 4), "boundary-forest-right-corner.png");
        Capture(camera, (Vector2)map.transform.position + new Vector2(0, -half + 4), "boundary-south-ground.png");
        Capture(camera, (Vector2)map.transform.position + new Vector2(-half + 8, -half + 7), "boundary-south-left-corner.png");
        Capture(camera, (Vector2)map.transform.position + new Vector2(half - 8, -half + 7), "boundary-south-right-corner.png");
        Capture(camera, (Vector2)map.transform.position + new Vector2(-half + 8, 0), "boundary-west.png");
        foreach (var size in new[] { new Vector2Int(640, 360), new Vector2Int(640, 270), new Vector2Int(640, 180), new Vector2Int(360, 640) })
        {
            CheckForestViewport(camera, (Vector2)map.transform.position + new Vector2(0, half + 8), size.x, size.y);
            CheckForestViewport(camera, (Vector2)map.transform.position + new Vector2(-half + 2, half + 4), size.x, size.y);
        }
        foreach (int size in new[] { 8, 12, 1, 2, 3 })
        { Set(map, "mapSize", size); map.GenerateMap(); Validate(map, size >= 8); yield return null; }
        Set(map, "mapSize", 10); map.transform.SetPositionAndRotation(new Vector3(1000, 1000), Quaternion.Euler(0, 0, 31));
        map.transform.localScale = new Vector3(1.2f, .8f, 1); map.GenerateMap(); Validate(map, true); yield return null;
        MapBoundaryForestValidation.Finish(true, "Whole original wall sprites, equal scale/spacing, native pixel proportions, end silhouette; no debug borders; overlapping forest behind north wall; movement blocked on all four sides and slides along joins; regeneration, map sizes 1/2/3/8/10/12 and transformed map.");
    }
}
