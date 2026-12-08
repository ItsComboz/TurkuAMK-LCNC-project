using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HorsingAround.Networking;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

[InitializeOnLoad]
public static class CoopHudLocalityValidation
{
    static CoopHudLocalityValidation() { EditorApplication.playModeStateChanged += Changed; }
    public static void Host() => Run(true);
    public static void Guest() => Run(false);
    public static void SinglePlayer() { SessionState.SetBool("HudLocalitySingle", true); Run(true); }
    static void Run(bool host)
    {
        if (!Application.dataPath.Contains("LCNC-MergeVerification-")) throw new Exception("Owned clone only");
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single); EditorSceneManager.playModeStartScene = null;
        SessionState.SetBool("HudLocalityReview", true); SessionState.SetBool("HudLocalityHost", host); EditorApplication.EnterPlaymode();
    }
    static void Changed(PlayModeStateChange state)
    {
        if (state != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool("HudLocalityReview", false)) return;
        SessionState.SetBool("HudLocalityReview", false); new GameObject("Local co-op HUD review").AddComponent<CoopHudLocalityRunner>();
    }
}
public sealed class CoopHudLocalityRunner : MonoBehaviour
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    bool host;
    string directory, captures;
    NetworkManager manager;
    ItemPickup pickup;
    Vector3 center;
    string Own => host ? "host" : "guest";
    string Other => host ? "guest" : "host";
    static T Get<T>(object value, string name) => (T)value.GetType().GetField(name, Private).GetValue(value);
    static void Set(object value, string name, object data) => value.GetType().GetField(name, Private).SetValue(value, data);
    static void Check(bool success, string detail)
    {
        if (!success) throw new Exception(detail);
        Debug.Log("COOP_HUD_CHECK: " + detail);
    }
    void Write(string name, string text = "ready") => File.WriteAllText(Path.Combine(directory, name + ".txt"), text);
    IEnumerator Until(Func<bool> done, string detail, float seconds = 60)
    {
        double end = Time.realtimeSinceStartupAsDouble + seconds;
        while (!done() && Time.realtimeSinceStartupAsDouble < end) yield return null;
        Check(done(), detail);
    }
    IEnumerator Barrier(string label)
    {
        Write(Own + "-" + label);
        yield return Until(() => File.Exists(Path.Combine(directory, Other + "-" + label + ".txt")), "Barrier " + label);
    }
    IEnumerator Start()
    {
        DontDestroyOnLoad(gameObject); AudioListener.volume = 0;
        host = SessionState.GetBool("HudLocalityHost", false);
        var args = Environment.GetCommandLineArgs(); int location = Array.IndexOf(args, "-coopTestDirectory");
        directory = location >= 0 ? args[location + 1] : Path.Combine(Path.GetDirectoryName(Application.dataPath), "ValidationCaptures");
        captures = Path.Combine(directory, "Captures"); Directory.CreateDirectory(captures);
        bool single = SessionState.GetBool("HudLocalitySingle", false); SessionState.SetBool("HudLocalitySingle", false);
        var stack = new Stack<IEnumerator>(); stack.Push(single ? TestSinglePlayer() : Test());
        while (stack.Count > 0)
        {
            object step;
            try
            {
                var test = stack.Peek();
                if (!test.MoveNext()) { (stack.Pop() as IDisposable)?.Dispose(); continue; }
                step = test.Current;
                if (step is IEnumerator nested) { stack.Push(nested); continue; }
            }
            catch (Exception error) { Debug.LogError("COOP_HUD_FAIL: " + error); EditorApplication.Exit(1); yield break; }
            yield return step;
        }
        Debug.Log(single ? "SINGLE_HUD_PASS: ordinary minimap icon, local proximity, collected-item fade and overlay cleanup"
            : "COOP_HUD_PASS: role-colored minimap silhouettes, actual local/remote physics proximity, reversible unscaled fades, lobby suppression, pickup fade disposal and scene cleanup");
        EditorApplication.Exit(0);
    }
    IEnumerator TestSinglePlayer()
    {
        yield return SceneManager.LoadSceneAsync(GameFlow.FirstStageScenePath);
        yield return new WaitForSecondsRealtime(1.7f);
        foreach (var behaviour in FindObjectsByType<MonoBehaviour>())
            if (behaviour is EnemyNavigationAgent || behaviour is Stage1EnemyWorkPost || behaviour.GetType().Name.EndsWith("Movement"))
            { behaviour.StopAllCoroutines(); behaviour.enabled = false; }
        foreach (var sensor in FindObjectsByType<ItemPedestalProximity>()) sensor.GetComponent<Collider2D>().enabled = false;
        var player = FindFirstObjectByType<PlayerHealthFunctionality>(); player.ApplyNetworkHealth(100000, 100000);
        pickup = FindObjectsByType<ItemPickup>().First(); center = Get<Transform>(pickup, "previewProximity").position;
        var body = player.GetComponent<Rigidbody2D>();
        body.position = player.transform.position = center + Vector3.down * 2.2f;
        Physics2D.SyncTransforms(); Camera.main.GetComponent<CameraFollow>().SnapToTarget();
        yield return new WaitForSecondsRealtime(.5f);
        var sign = Get<ItemPreviewSign>(pickup, "previewSign");
        Check(sign && sign.Visibility == 1, "Single-player proximity still shows the card");
        var minimap = FindFirstObjectByType<MapMinimap>();
        var image = Get<List<RectTransform>>(minimap, "playerMarkers").Single().GetComponent<Image>();
        Check(image.material == image.defaultMaterial, "Single-player head retains its ordinary uncolored material");
        Check(pickup.TryCollect(player.GetComponent<ItemSystem>()), "Real item collected");
        yield return null;
        Check(sign && sign.IsVisible, "Collected item card remains alive for its fade-out");
        // The collected card follows the one-second pickup presentation before
        // fading. It must remain visible during that presentation, then clean up.
        yield return Until(() => !sign, "Collected item card is disposed after pickup and fade-out", 2);
        yield return SceneManager.LoadSceneAsync(GameFlow.MainMenuScenePath);
        yield return Until(() => FindObjectsByType<ItemPreviewSign>().Length == 0 && !FindObjectsByType<Canvas>().Any(c => c.name == "Item info (overlay)"), "Single-player overlay cleanup", 2);
    }
    IEnumerator Test()
    {
        yield return SceneManager.LoadSceneAsync(GameFlow.MainMenuScenePath);
        var peer = FindFirstObjectByType<P2PSession>();
        if (host)
        {
            var offer = peer.CreateOffer(); while (!offer.IsCompleted) yield return null; Write("offer", offer.GetAwaiter().GetResult());
            yield return Until(() => File.Exists(Path.Combine(directory, "answer.txt")), "Answer received");
            var accepted = peer.AcceptAnswer(File.ReadAllText(Path.Combine(directory, "answer.txt"))); while (!accepted.IsCompleted) yield return null; accepted.GetAwaiter().GetResult();
        }
        else
        {
            yield return Until(() => File.Exists(Path.Combine(directory, "offer.txt")), "Offer received");
            var answer = peer.AcceptOffer(File.ReadAllText(Path.Combine(directory, "offer.txt"))); while (!answer.IsCompleted) yield return null; Write("answer", answer.GetAwaiter().GetResult());
        }
        yield return Until(() => NetworkManager.Instance && NetworkManager.Instance.Lobby.CanReady, "Real connected ready lobby");
        manager = NetworkManager.Instance; manager.Lobby.ReadyUp();
        yield return Until(() => manager.IsRunning && manager.LocalPlayer, "Both peers running the actual stage");
        yield return new WaitForSecondsRealtime(1.7f);
        foreach (var e in manager.Entities.Values)
        {
            if (e.Target.Kind == NetworkTargetKind.Player)
            {
                e.GetComponent<PlayerMovement>().enabled = false;
                e.GetComponent<PlayerHealthFunctionality>().ApplyNetworkHealth(100000, 100000);
            }
            else if (e.Target.Kind == NetworkTargetKind.Enemy)
                foreach (var behaviour in e.GetComponents<MonoBehaviour>())
                    if (behaviour is EnemyNavigationAgent || behaviour is Stage1EnemyWorkPost || behaviour.GetType().Name.EndsWith("Movement") || behaviour.GetType().Name.EndsWith("Attack"))
                    { behaviour.StopAllCoroutines(); behaviour.enabled = false; }
            if (e.TryGetComponent<Rigidbody2D>(out var body)) body.linearVelocity = Vector2.zero;
        }
        foreach (var sensor in FindObjectsByType<ItemPedestalProximity>()) sensor.GetComponent<Collider2D>().enabled = false;
        pickup = manager.Entities.Values.Where(e => e && e.Target.Kind == NetworkTargetKind.Item).OrderBy(e => e.NetworkId).First().GetComponent<ItemPickup>();
        center = Get<Transform>(pickup, "previewProximity").position;
        yield return VerifyFade();
        yield return ProximityPhase("only-p2", center + Vector3.right * 8, center + Vector3.down * 2.2f, !host);
        Capture("only-p2-" + Own + ".png");
        yield return ProximityPhase("only-p1", center + Vector3.down * 2.2f, center + Vector3.right * 8, host);
        yield return ProximityPhase("both", center + new Vector3(-.6f, -2.2f), center + new Vector3(.6f, -2.2f), true);
        yield return ProximityPhase("neither", center + Vector3.left * 8, center + Vector3.right * 8, false);

        var map = FindFirstObjectByType<MapGenerationLogic>();
        MoveLocal(map.transform.position + (host ? Vector3.left : Vector3.right) * 20);
        yield return Barrier("markers-spread"); yield return new WaitForSecondsRealtime(.6f);
        var minimap = FindFirstObjectByType<MapMinimap>();
        var players = Get<List<PlayerHealthFunctionality>>(minimap, "players");
        var markers = Get<List<RectTransform>>(minimap, "playerMarkers");
        Check(markers.Count == 2, "Two live minimap heads");
        for (int i = 0; i < markers.Count; i++)
        {
            var color = markers[i].GetComponent<Image>().material.GetColor("_OutlineColor");
            var owner = players[i].GetComponent<NetworkEntity>().OwnerId;
            Check(owner == NetworkPeer.Player1 ? color.b > .9f && color.r < .3f : color.r > .9f && color.b < .3f,
                "P1 stays blue and P2 stays red on " + Own + " (" + owner + ")");
        }
        Capture("minimap-" + Own + ".png");
        yield return ProximityPhase("before-lobby", center + Vector3.right * 8, center + Vector3.down * 2.2f, !host);
        if (host) manager.Lobby.ReturnToLobby();
        yield return Until(() => manager.Lobby.State.IsPresent(NetworkPeer.Player1) && (!host || FindFirstObjectByType<MainMenuBackground>() && !SceneTransition.IsTransitioning), "Host in lobby, P2 remains near item");
        yield return new WaitForSecondsRealtime(.4f);
        var sign = Get<ItemPreviewSign>(pickup, "previewSign");
        Check(host ? !sign || sign.Visibility == 0 : sign && sign.Visibility > .99f, "Lobby host sees no remote player's card; P2 still sees its local card");
        yield return Barrier("lobby-checked");
        if (host) manager.Lobby.Leave();
        if (!host)
        {
            yield return Until(() => !NetworkManager.Instance, "P2 continues solo after host leaves");
            yield return new WaitForSecondsRealtime(.4f);
            Check(sign && sign.Visibility > .99f, "Local item card survives conversion to solo");
            yield return SceneManager.LoadSceneAsync(GameFlow.MainMenuScenePath);
        }
        yield return Until(() => !NetworkManager.Instance && FindFirstObjectByType<MainMenuBackground>() && !SceneTransition.IsTransitioning
            && !SceneManager.GetSceneByPath(GameFlow.FirstStageScenePath).isLoaded, "Disconnected stage fully unloaded");
        yield return Until(() => FindObjectsByType<ItemPreviewSign>().Length == 0 && !FindObjectsByType<Canvas>().Any(c => c.name == "Item info (overlay)"),
            "No orphan item cards after scene teardown", 2);
        yield return Barrier("done");
        Write(host ? "offer" : "answer", "");
    }
    void MoveLocal(Vector3 position)
    {
        var player = manager.LocalPlayer.transform; player.position = position;
        var body = player.GetComponent<Rigidbody2D>(); body.position = position; body.linearVelocity = Vector2.zero;
        Physics2D.SyncTransforms(); Camera.main.GetComponent<CameraFollow>().SnapToTarget();
    }
    IEnumerator ProximityPhase(string label, Vector3 p1, Vector3 p2, bool visible)
    {
        MoveLocal(host ? p1 : p2);
        yield return Barrier(label); yield return new WaitForSecondsRealtime(.7f);
        Check(pickup, "Test item remains uncollected");
        var sign = Get<ItemPreviewSign>(pickup, "previewSign");
        if (label == "only-p2" && host)
            Check(Get<Dictionary<ItemSystem, int>>(pickup, "nearbyPlayers").Keys.Any(p => p && p.GetComponent<NetworkEntity>() && !p.GetComponent<NetworkEntity>().IsOwner),
                "Remote avatar really entered the host's physics sensor");
        Check(visible ? sign && sign.Visibility > .99f : !sign || sign.Visibility == 0, "Local-only preview: " + label + " on " + Own);
        if (sign) Check(!Get<CanvasGroup>(sign, "opacity").blocksRaycasts, "Info card never blocks input");
    }
    IEnumerator VerifyFade()
    {
        var sign = Instantiate(Resources.Load<GameObject>("ItemPreviewSign")).GetComponent<ItemPreviewSign>();
        sign.transform.position = manager.LocalPlayer.transform.position + Vector3.up * 3;
        sign.SetContent("Local preview", "Smooth, local information", new Vector2(2.6f, 1.3f), 3.2f, 1.2f, 2.2f, .8f);
        Set(sign, "fadeInDuration", .6f); Set(sign, "fadeOutDuration", .6f);
        sign.SetVisible(false, true); sign.SetVisible(true);
        yield return new WaitForSecondsRealtime(.15f);
        Check(sign.Visibility > 0 && sign.Visibility < 1, "Fade-in has intermediate opacity");
        float before = sign.Visibility; sign.SetVisible(false);
        Check(Mathf.Abs(sign.Visibility - before) < .00001f, "Reversing a fade does not jump opacity");
        yield return new WaitForSecondsRealtime(.7f); Check(sign.Visibility == 0, "Fade-out completes");
        Time.timeScale = 0; sign.SetVisible(true); yield return new WaitForSecondsRealtime(.7f);
        Check(sign.Visibility == 1, "Fades use unscaled time"); Time.timeScale = 1;
        var canvas = Get<Canvas>(sign, "overlay"); sign.HideAndDestroy();
        yield return new WaitForSecondsRealtime(.15f); Check(sign && sign.Visibility > 0 && sign.Visibility < 1, "Owner removal preserves fade-out");
        yield return new WaitForSecondsRealtime(.7f); Check(!sign && !canvas, "Finished fade releases the overlay and materials");
    }
    void Capture(string name)
    {
        const int width = 1920, height = 1080;
        var camera = Camera.main; var target = new RenderTexture(width, height, 24);
        var oldTarget = camera.targetTexture; camera.targetTexture = target;
        var canvases = FindObjectsByType<Canvas>().Where(c => c.isRootCanvas && c.enabled && c.renderMode == RenderMode.ScreenSpaceOverlay).ToArray();
        foreach (var canvas in canvases) { canvas.renderMode = RenderMode.ScreenSpaceCamera; canvas.worldCamera = camera; canvas.planeDistance = 1; }
        Canvas.ForceUpdateCanvases();
        var draws = new List<(Mesh mesh, Matrix4x4 matrix, Material material)>();
        foreach (var graphic in FindObjectsByType<Graphic>().Where(g => g.isActiveAndEnabled && g.canvas && g.canvas.rootCanvas.enabled)
            .OrderBy(g => g.canvas.sortingOrder).ThenBy(g => g.canvasRenderer.absoluteDepth))
        {
            var source = graphic.canvasRenderer.GetMesh(); if (!source || source.vertexCount == 0) continue;
            var mesh = Instantiate(source); var material = new Material(graphic.materialForRendering);
            material.SetTexture("_MainTex", graphic.mainTexture); material.DisableKeyword("UNITY_UI_CLIP_RECT");
            draws.Add((mesh, graphic.transform.localToWorldMatrix, material));
        }
        foreach (var canvas in canvases) canvas.enabled = false;
        camera.Render(); var commands = new CommandBuffer(); commands.SetRenderTarget(target); commands.SetViewport(new Rect(0, 0, width, height));
        commands.SetViewProjectionMatrices(camera.worldToCameraMatrix, camera.projectionMatrix);
        commands.SetGlobalFloat("unity_GUIZTestMode", (float)CompareFunction.Always);
        foreach (var draw in draws) commands.DrawMesh(draw.mesh, draw.matrix, draw.material);
        Graphics.ExecuteCommandBuffer(commands); commands.Release();
        foreach (var canvas in canvases) { canvas.enabled = true; canvas.renderMode = RenderMode.ScreenSpaceOverlay; }
        var active = RenderTexture.active; RenderTexture.active = target;
        var image = new Texture2D(width, height, TextureFormat.RGB24, false); image.ReadPixels(new Rect(0, 0, width, height), 0, 0); image.Apply();
        File.WriteAllBytes(Path.Combine(captures, name), image.EncodeToPNG());
        var crop = new Texture2D(480, 380, TextureFormat.RGB24, false); crop.ReadPixels(new Rect(0, height - 380, 480, 380), 0, 0); crop.Apply();
        File.WriteAllBytes(Path.Combine(captures, "hud-" + name), crop.EncodeToPNG());
        RenderTexture.active = active; camera.targetTexture = oldTarget;
        foreach (var draw in draws) { Destroy(draw.mesh); Destroy(draw.material); }
        Destroy(image); Destroy(crop); target.Release(); Destroy(target);
    }
}
