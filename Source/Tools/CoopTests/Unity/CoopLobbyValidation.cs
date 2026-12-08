using System;
using System.Collections;
using System.IO;
using System.Linq;
using HorsingAround.Networking;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.EventSystems;

[InitializeOnLoad]
public static class CoopLobbyValidation
{
    static CoopLobbyValidation()
    {
        EditorApplication.playModeStateChanged += state => {
            if (state == PlayModeStateChange.EnteredPlayMode && SessionState.GetBool("CoopLobbyTest", false))
            { SessionState.SetBool("CoopLobbyTest", false); new GameObject("Lobby validation").AddComponent<CoopLobbyRunner>(); }
        };
    }
    public static void Host() => Begin(true);
    public static void Guest() => Begin(false);
    public static void SinglePlayer() { SessionState.SetBool("CoopSinglePlayerTest", true); Begin(true); }
    private static void Begin(bool host)
    {
        if (!Application.dataPath.Contains("LCNC-MergeVerification-")) throw new Exception("Isolated validation only");
        SessionState.SetBool("CoopLobbyHost", host); SessionState.SetBool("CoopLobbyTest", true);
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        EditorSceneManager.playModeStartScene = null; EditorApplication.EnterPlaymode();
    }
}
public sealed class CoopLobbyRunner : MonoBehaviour
{
    private bool host;
    private string directory, captures;
    private NetworkManager manager;
    private bool sawStartBlur, sawStartDissolve;
    private void Update()
    {
        if (!manager || manager.Stage == 0 || manager.Lobby.LocalInLobby || !SceneTransition.IsTransitioning) return;
        var transition = FindFirstObjectByType<SceneTransition>();
        var frame = transition ? transition.GetComponentInChildren<RawImage>() : null;
        if (!frame) return;
        sawStartBlur |= frame.material && frame.material.GetFloat("_Blur") > .01f;
        var group = frame.GetComponentInParent<CanvasGroup>();
        sawStartDissolve |= group && group.alpha > .01f && group.alpha < .99f;
    }
    private MainMenuBackground Menu => FindObjectsByType<MainMenuBackground>().FirstOrDefault();
    private string Own => host ? "host" : "guest";
    private string Other => host ? "guest" : "host";
    private static void Check(bool success, string detail)
    {
        if (!success) { Debug.LogError("COOP_LOBBY_FAIL: " + detail); EditorApplication.Exit(1); throw new Exception(detail); }
        Debug.Log("COOP_LOBBY_CHECK: " + detail);
    }
    private void Write(string name, string value = "ready")
    {
        string path = Path.Combine(directory, name + ".txt"); File.WriteAllText(path + ".tmp", value);
        if (File.Exists(path)) File.Delete(path); File.Move(path + ".tmp", path);
    }
    private IEnumerator Until(Func<bool> done, string detail, float timeout = 60)
    {
        float deadline = Time.realtimeSinceStartup + timeout;
        while (!done() && Time.realtimeSinceStartup < deadline) yield return null;
        Check(done(), detail);
    }
    private IEnumerator FileReady(string name) => Until(() => File.Exists(Path.Combine(directory, name + ".txt")), "Barrier " + name, 240);
    private Button Button(string name)
    {
        var buttons = Menu.GetComponentsInChildren<Button>();
        var button = buttons.SingleOrDefault(b => b.name == name);
        if (!button) throw new Exception("Missing " + name + "; lobby=" + Menu.IsLobbyVisible + "; status=" + (manager ? manager.Status : "single-player") + "; buttons=" + string.Join(",", Menu.GetComponentsInChildren<Button>(true).Select(b => b.name)));
        return button;
    }
    private void Click(string name)
    {
        var button = Button(name); Canvas.ForceUpdateCanvases();
        Check(button.IsInteractable() && EventSystem.current && EventSystem.current.isActiveAndEnabled, "Menu input is enabled for " + name);
        var rect = (RectTransform)button.transform;
        var pointer = new PointerEventData(EventSystem.current) { position = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center)), button = PointerEventData.InputButton.Left };
        var results = new System.Collections.Generic.List<RaycastResult>(); EventSystem.current.RaycastAll(pointer, results);
        Check(results.Count > 0 && results[0].gameObject.GetComponentInParent<Button>() == button, "Pointer reaches " + name + " through the actual menu raycasters");
        ExecuteEvents.Execute(button.gameObject, pointer, ExecuteEvents.pointerClickHandler);
    }
    private IEnumerator Start()
    {
        DontDestroyOnLoad(gameObject); host = SessionState.GetBool("CoopLobbyHost", false); AudioListener.volume = 0;
        CoopSessionExitRunner.VerifyPrevalidationHeartbeat();
        bool singlePlayer = SessionState.GetBool("CoopSinglePlayerTest", false); SessionState.SetBool("CoopSinglePlayerTest", false);
        var args = Environment.GetCommandLineArgs(); directory = singlePlayer ? Path.Combine(Application.temporaryCachePath, "CoopSinglePlayerValidation") : args[Array.IndexOf(args, "-coopTestDirectory") + 1];
        captures = Path.Combine(directory, "Captures"); Directory.CreateDirectory(captures);
        var work = singlePlayer ? TestSinglePlayer() : Test();
        while (true)
        {
            object step;
            try { if (!work.MoveNext()) break; step = work.Current; }
            catch (Exception error) { Debug.LogError("COOP_LOBBY_FAIL: " + error); EditorApplication.Exit(1); yield break; }
            yield return step;
        }
        Debug.Log(singlePlayer ? "COOP_SINGLE_PLAYER_PASS: main menu input, single-player scene transition, no co-op markers, Quit return and setup/back navigation remain interactive."
            : "COOP_LOBBY_PASS: automatic connection handoff, ready colors, independent Quit/death return, hidden host simulation, waiting UI, same-session rematch and leave cleanup.");
        EditorApplication.Exit(0);
    }
    private IEnumerator TestSinglePlayer()
    {
        yield return SceneManager.LoadSceneAsync(GameFlow.MainMenuScenePath);
        yield return new WaitForSecondsRealtime(1.7f);
        Check(Menu && !Menu.IsLobbyVisible && !NetworkManager.Instance, "Single-player main menu remains the default");
        Click("Single Player Button");
        yield return Until(() => SceneManager.GetActiveScene().path == GameFlow.FirstStageScenePath && !SceneTransition.IsTransitioning, "Single player still loads the stage with its existing transition");
        Check(!NetworkManager.Instance && FindObjectsByType<PlayerPeerIndicator>().Length == 0, "Standalone game has no co-op entities or badges");
        yield return new WaitForSecondsRealtime(1.8f);
        FindAnyObjectByType<StageQuitButton>().ReturnToMainMenu();
        yield return Until(() => Menu && !SceneTransition.IsTransitioning, "Standalone Quit returns to the ordinary main menu");
        yield return new WaitForSecondsRealtime(1.5f);
        Click("Co-op Button");
        yield return Until(() => Menu.IsP2PVisible && !SceneTransition.IsTransitioning, "Existing co-op setup navigation still works");
        Click("Return Button");
        yield return Until(() => !Menu.IsP2PVisible && !SceneTransition.IsTransitioning, "Existing setup Return remains interactive");
    }
    private IEnumerator Test()
    {
        yield return SceneManager.LoadSceneAsync(GameFlow.MainMenuScenePath);
        yield return new WaitForSecondsRealtime(1.7f);
        Write(Own + "-loaded"); yield return FileReady(Other + "-loaded");
        var peer = Menu.GetComponent<P2PSession>();
        if (host)
        {
            var offer = peer.CreateOffer(); while (!offer.IsCompleted) yield return null; Write("offer", offer.GetAwaiter().GetResult());
            yield return FileReady("answer"); var answer = peer.AcceptAnswer(File.ReadAllText(Path.Combine(directory, "answer.txt")));
            while (!answer.IsCompleted) yield return null; answer.GetAwaiter().GetResult();
        }
        else
        {
            yield return FileReady("offer"); var answer = peer.AcceptOffer(File.ReadAllText(Path.Combine(directory, "offer.txt")));
            while (!answer.IsCompleted) yield return null; Write("answer", answer.GetAwaiter().GetResult());
        }
        yield return Until(() => NetworkManager.Instance && NetworkManager.Instance.IsPeerValidated && Menu && Menu.IsLobbyVisible && NetworkManager.Instance.Lobby.CanReady,
            "Native connection automatically opens the same-scene lobby");
        manager = NetworkManager.Instance;
        string session = manager.Replicas.Session;
        Check(SceneManager.GetActiveScene().path == GameFlow.MainMenuScenePath && manager.Stage == 0, "Lobby uses existing MainMenu scene");
        Check(Menu.GetComponentsInChildren<Image>().Count(i => i.name == "Lobby P1 indicator" || i.name == "Lobby P2 indicator") == 2, "Two player markers in the menu");
        Check(Menu.GetComponentsInChildren<Image>().Where(i => i.name == "Lobby P1 indicator" || i.name == "Lobby P2 indicator").All(i => i.material.GetFloat("_Saturation") == 0), "Both indicators begin grayscale");
        var foreground = Menu.GetComponentInChildren<MainMenuHorseOcclusionImage>();
        var backHorse = Menu.GetComponentsInChildren<Image>().Single(i => i.name == "Lobby Player 2 horse");
        var breathing = Menu.GetComponentsInChildren<MainMenuLayerImage>().Single(i => i.name == "horse");
        Check(foreground && backHorse.transform.GetSiblingIndex() < foreground.transform.GetSiblingIndex()
            && foreground.transform.GetSiblingIndex() < breathing.transform.GetSiblingIndex(), "P2 draws behind P1's complete silhouette and its breathing layer");
        Canvas.ForceUpdateCanvases();
        Check(!CoversSourcePixel(foreground, new Vector2(1160,775)), "Foreground cutout excludes the sand wedge beside P2's leg");
        Check(!CoversSourcePixel(foreground, new Vector2(1152,757)), "Elbow contour does not fall back into the sand");
        Check(foreground.material.IsKeywordEnabled("MENU_SILHOUETTE_CLIP") && foreground.material.GetTexture("_SilhouetteMask"),
            "Pixel-grid sampling also clips the sampled texel, not only the mesh boundary");
        Check(breathing.material.IsKeywordEnabled("MENU_SILHOUETTE_CLIP")
            && breathing.material.GetTexture("_SilhouetteMask")==foreground.material.GetTexture("_SilhouetteMask"),
            "Opaque sand in the breathing patch uses the same silhouette mask");
        Check(!CoversSourcePixel(foreground, new Vector2(1214,820)), "Foreground cutout preserves the empty space between P1 boots");
        if (host) Capture("01-lobby-unready.png");
        Write(Own + "-unready"); yield return FileReady(Other + "-unready");
        if (host) Click("Ready Up Button");
        yield return Until(() => manager.Lobby.State.IsReady(NetworkPeer.Player1), "Player1 ready propagates"); yield return null;
        Check(!manager.Lobby.State.IsReady(NetworkPeer.Player2) && manager.Stage == 0, "One ready does not start the game");
        if (host) Check(Button("Ready Up Button").targetGraphic.material.GetFloat("_Saturation") == 0
            && Button("Ready Up Button").targetGraphic.color.a == 1, "Disabled Ready Up is opaque grayscale");
        if (host) { Capture("02-lobby-player-one-ready.png"); Write("one-ready-captured"); }
        yield return FileReady("one-ready-captured");
        if (!host) Click("Ready Up Button");
        yield return Until(() => manager.IsRunning && manager.Stage == 1 && !SceneTransition.IsTransitioning, "Both ready start Stage1");
        Check(sawStartBlur && sawStartDissolve, "Co-op startup renders both the blur and fade phases on this peer");
        var firstPlayer = manager.Entities[new NetworkTarget(NetworkTargetKind.Player,1)];
        var secondPlayer = manager.Entities[new NetworkTarget(NetworkTargetKind.Player,2)];
        Vector3 formation = secondPlayer.transform.position - firstPlayer.transform.position;
        Check(formation.x < -.5f && formation.y > .5f, "P2 starts northwest behind P1, matching the menu formation");
        yield return new WaitForSecondsRealtime(1.8f);
        FreezeCombat();
        Check(FindObjectsByType<PlayerPeerIndicator>().Length == 2, "Both player indicators follow their game avatars");
        CheckStableBadges();
        Check(firstPlayer.GetComponent<UnityEngine.Rendering.SortingGroup>().sortingOrder > secondPlayer.GetComponent<UnityEngine.Rendering.SortingGroup>().sortingOrder,
            "The front player's body draws above the player behind");
        if (host) Capture("03-coop-stage.png");
        Write(Own + "-playing"); yield return FileReady(Other + "-playing");
        if (!host) FindAnyObjectByType<StageQuitButton>().ReturnToMainMenu();
        yield return Until(() => manager.Lobby.State.IsPresent(NetworkPeer.Player2) && (host || Menu && Menu.IsLobbyVisible && !SceneTransition.IsTransitioning), "Quit returns only Player2 to lobby");
        if (host)
        {
            Check(!manager.Lobby.LocalInLobby && manager.LocalPlayer.gameObject.activeInHierarchy && Time.timeScale == 1, "Player1 continues in the stage");
        }
        else
        {
            Check(!Button("Ready Up Button").interactable, "Ready is disabled while peer remains in game");
            Check(Button("Ready Up Button").targetGraphic.material.GetFloat("_Saturation") == 0
                && Button("Ready Up Button").targetGraphic.color.a == 1, "Waiting Ready Up stays grayscale without fading through the artwork");
            Check(Menu.GetComponentsInChildren<Image>().Any(i => i.sprite == manager.Catalog.LobbyWaitTitle), "Waiting title replaces lobby title");
            Capture("04-lobby-waiting.png");
        }
        Write(Own + "-waiting-checked"); yield return FileReady(Other + "-waiting-checked");
        if (host)
        {
            manager.LocalPlayer.GetComponent<PlayerHealthFunctionality>().TakeDamage(1000, true);
            Check(!manager.LocalPlayer.GetComponent<CoopRevive>().IsDowned && manager.Lobby.LocalInLobby,
                "P1 dies straight into the lobby when P2 is already waiting; no rescue countdown");
        }
        yield return Until(() => manager.Lobby.State.BothPresent && Menu && Menu.IsLobbyVisible && manager.Lobby.CanReady && !SceneTransition.IsTransitioning,
            "Death returns Player1; both are back in the same live lobby");
        Check(manager.Replicas.Session == session && !manager.Lobby.State.BothReady, "Connection survives and rematch requires fresh ready states");
        if (host) Capture("05-lobby-returned.png");
        Write(Own + "-rematch"); yield return FileReady(Other + "-rematch");
        Click("Ready Up Button");
        yield return Until(() => manager.IsRunning && manager.Stage == 2, "Second run starts on the same connection");
        yield return new WaitForSecondsRealtime(1.8f); FreezeCombat();
        Check(manager.LocalPlayer.GetComponent<PlayerHealthFunctionality>().CurrentHealth > 0 && Camera.main && Camera.main.enabled, "New run restores health, camera and controls");
        Write(Own + "-rematch-playing"); yield return FileReady(Other + "-rematch-playing");
        if (host) FindAnyObjectByType<StageQuitButton>().ReturnToMainMenu();
        yield return Until(() => manager.Lobby.State.IsPresent(NetworkPeer.Player1) && (!host || Menu && Menu.IsLobbyVisible && !SceneTransition.IsTransitioning), "Host can return independently too");
        Check(Time.timeScale == 1 && (host || manager.LocalPlayer.gameObject.activeInHierarchy), "Host lobby does not pause Player2's game");
        if (host)
        {
            Check(SceneManager.GetSceneByPath(GameFlow.FirstStageScenePath).isLoaded, "Host keeps the authoritative stage alive behind the menu");
            var effect=new GameObject("Hidden host world effect",typeof(SpriteRenderer));
            effect.GetComponent<SpriteRenderer>().sprite=manager.Catalog.PlayerOneIndicator;
            manager.RegisterTransient(effect);
            Check(effect.scene.path==GameFlow.FirstStageScenePath,"New authoritative effects stay in Stage1 while the menu is the active scene");
            Destroy(effect);
            var enemy = manager.Entities.Values.First(e => e && e.Target.Kind == NetworkTargetKind.Enemy);
            enemy.transform.position += Vector3.right;
            Write("hidden-host-state", enemy.NetworkId + "," + enemy.transform.position.x.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
        }
        yield return FileReady("hidden-host-state");
        if (!host)
        {
            var data = File.ReadAllText(Path.Combine(directory,"hidden-host-state.txt")).Split(',');
            var enemy = manager.Entities[new NetworkTarget(NetworkTargetKind.Enemy,uint.Parse(data[0]))];
            float expected = float.Parse(data[1],System.Globalization.CultureInfo.InvariantCulture);
            yield return Until(() => Mathf.Abs(enemy.transform.position.x-expected)<.05f,"Hidden host continues sending authoritative enemy state");
            manager.LocalPlayer.GetComponent<PlayerHealthFunctionality>().TakeDamage(1000, true);
            Check(!manager.LocalPlayer.GetComponent<CoopRevive>().IsDowned && manager.Lobby.LocalInLobby,
                "P2 dies straight into the lobby when P1 is already waiting; no rescue countdown");
        }
        yield return Until(() => Menu && Menu.IsLobbyVisible && manager.Lobby.CanReady && !SceneTransition.IsTransitioning, "Both can return after rematch");
        Write(Own + "-leaving"); yield return FileReady(Other + "-leaving");
        double leaveStarted = Time.realtimeSinceStartupAsDouble;
        if (host) Click("Leave Lobby Button");
        yield return Until(() => !NetworkManager.Instance && Menu && !Menu.IsLobbyVisible && !SceneTransition.IsTransitioning, "Leave fades back to the original main menu on both peers", 4);
        Check(Time.realtimeSinceStartupAsDouble - leaveStarted < 4, "Explicit leave completes without waiting for ICE disconnect detection");
        Check(!Menu.GetComponentsInChildren<Image>().Any(i => i.name.StartsWith("Lobby P")), "Lobby horses and markers removed");
        Check(!Menu.GetComponentsInChildren<MainMenuLayerImage>().Single(i=>i.name=="horse").material.IsKeywordEnabled("MENU_SILHOUETTE_CLIP"),
            "Leaving the lobby restores the ordinary breathing material");
        yield return Until(() => !SceneManager.GetSceneByPath(GameFlow.FirstStageScenePath).isLoaded, "Hidden stage unloaded after leaving");
        if (host) Capture("06-main-menu-after-leaving.png");
        Write(Own + "-done"); yield return FileReady(Other + "-done");
    }
    private void FreezeCombat()
    {
        foreach (var e in manager.Entities.Values.Where(e => e && e.Target.Kind == NetworkTargetKind.Enemy))
        {
            foreach (var mb in e.GetComponents<MonoBehaviour>())
                if (mb is TrowelManiacMovement || mb is TrowelManiacAttack || mb is PourGuyMovement || mb is PourGuyAttack || mb is NailGunnerMovement || mb is NailGunnerAttack || mb is SlabMihailMovement || mb is SlabMihailAttack) mb.enabled = false;
            if (e.TryGetComponent<Rigidbody2D>(out var body)) body.linearVelocity = Vector2.zero;
        }
    }
    private void CheckStableBadges()
    {
        foreach (var indicator in FindObjectsByType<PlayerPeerIndicator>())
        {
            var renderer = indicator.GetComponent<PlayerAnimator>().Renderer;
            var original = renderer.sprite;
            var marker = (RectTransform)typeof(PlayerPeerIndicator).GetField("marker", System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance).GetValue(indicator);
            indicator.SendMessage("LateUpdate"); Vector2 resting = marker.anchoredPosition;
            var body = indicator.GetComponent<PlayerAnimator>();
            float helmetY = Camera.main.WorldToViewportPoint(body.BodyPointToWorld(new Vector2(0,.86f))).y
                * ((RectTransform)marker.parent).rect.height;
            Check(resting.y > helmetY, "Both local and remote badges sit above the configured helmet, including the first replicated visual scale");
            foreach (string guid in AssetDatabase.FindAssets("t:Sprite",new[]{"Assets/Player/SpriteFrames/Attack"}))
            {
                renderer.sprite = AssetDatabase.LoadAssetAtPath<Sprite>(AssetDatabase.GUIDToAssetPath(guid));
                indicator.SendMessage("LateUpdate");
                Check(Vector2.Distance(resting,marker.anchoredPosition)<1.1f,"Badge stays on the body across attack canvas changes: "+renderer.sprite.name);
            }
            renderer.sprite = original;
        }
    }
    private bool CoversSourcePixel(MainMenuHorseOcclusionImage image, Vector2 point)
    {
        var mesh = image.canvasRenderer.GetMesh(); var rect = image.rectTransform.rect;
        var p = new Vector2(rect.xMin+rect.width*point.x/1672f,rect.yMax-rect.height*point.y/941f);
        var vertices = mesh.vertices; var triangles = mesh.triangles;
        float Cross(Vector2 a,Vector2 b,Vector2 c)=>(b.x-a.x)*(c.y-a.y)-(b.y-a.y)*(c.x-a.x);
        for(int i=0;i<triangles.Length;i+=3)
        {
            Vector2 a=vertices[triangles[i]],b=vertices[triangles[i+1]],c=vertices[triangles[i+2]];
            float x=Cross(a,b,p),y=Cross(b,c,p),z=Cross(c,a,p);
            if((x>=0&&y>=0&&z>=0)||(x<=0&&y<=0&&z<=0))return true;
        }
        return false;
    }
    private void Capture(string name)
    {
        if(Menu && NetworkManager.Instance) Menu.RefreshLobby(NetworkManager.Instance);
        const int width = 1920, height = 1080;
        var camera = Camera.main; var target = new RenderTexture(width, height, 24);
        var oldTarget = camera.targetTexture; camera.targetTexture = target;
        var canvases = FindObjectsByType<Canvas>().Where(c => c.isRootCanvas && c.enabled && c.renderMode == RenderMode.ScreenSpaceOverlay).ToArray();
        foreach (var canvas in canvases) { canvas.renderMode = RenderMode.ScreenSpaceCamera; canvas.worldCamera = camera; canvas.planeDistance = 1; }
        Canvas.ForceUpdateCanvases();
        foreach (var menu in FindObjectsByType<MainMenuBackground>()) menu.Tick(Time.unscaledTimeAsDouble);
        foreach (var indicator in FindObjectsByType<PlayerPeerIndicator>()) indicator.SendMessage("LateUpdate", SendMessageOptions.DontRequireReceiver);
        Canvas.ForceUpdateCanvases();
        var draws = new System.Collections.Generic.List<(Mesh Mesh, Matrix4x4 Matrix, Material Material)>();
        foreach (var graphic in FindObjectsByType<Image>().Where(i => i.isActiveAndEnabled && i.canvas && i.canvas.rootCanvas.enabled && i.color.a > 0)
            .OrderBy(i => i.canvas.sortingOrder).ThenBy(i => i.canvasRenderer.absoluteDepth))
        {
            var sourceMesh = graphic.canvasRenderer.GetMesh();
            if (!sourceMesh) continue;
            var mesh = Instantiate(sourceMesh);
            if (mesh.vertexCount == 0) { Destroy(mesh); continue; }
            var material = new Material(graphic.materialForRendering); material.SetTexture("_MainTex", graphic.mainTexture); material.DisableKeyword("UNITY_UI_CLIP_RECT");
            draws.Add((mesh, graphic.transform.localToWorldMatrix, material));
        }
        foreach (var canvas in canvases) canvas.enabled = false;
        camera.Render(); var commands = new UnityEngine.Rendering.CommandBuffer(); commands.SetRenderTarget(target); commands.SetViewport(new Rect(0, 0, width, height));
        commands.SetViewProjectionMatrices(camera.worldToCameraMatrix, camera.projectionMatrix);
        commands.SetGlobalFloat("unity_GUIZTestMode", (float)UnityEngine.Rendering.CompareFunction.Always);
        foreach (var draw in draws) commands.DrawMesh(draw.Mesh, draw.Matrix, draw.Material);
        Graphics.ExecuteCommandBuffer(commands); commands.Release();
        foreach (var canvas in canvases) { canvas.enabled = true; canvas.renderMode = RenderMode.ScreenSpaceOverlay; }
        var active = RenderTexture.active; RenderTexture.active = target; var image = new Texture2D(width, height, TextureFormat.RGB24, false);
        image.ReadPixels(new Rect(0, 0, width, height), 0, 0); image.Apply(); File.WriteAllBytes(Path.Combine(captures, name), image.EncodeToPNG());
        RenderTexture.active = active; camera.targetTexture = oldTarget;
        foreach (var draw in draws) { Destroy(draw.Mesh); Destroy(draw.Material); }
        Destroy(image); target.Release(); Destroy(target);
    }
}
