// Local-only integration validation; use the isolated project with its own product name/prefs.
using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

[InitializeOnLoad]
public static class MasterVolumeValidation
{
    static bool finished;
    static MasterVolumeValidation() { EditorApplication.playModeStateChanged += Changed; }
    public static void Run()
    {
        Check(Application.productName == "LCNC Volume Validation", "Isolated PlayerPrefs product");
        PlayerPrefs.SetFloat(MasterVolumeControl.PreferenceKey, .37f); PlayerPrefs.Save();
        AudioListener.pause = true;
        Application.logMessageReceived += Log;
        SessionState.SetBool("MasterVolumeValidation", true);
        double timeout = EditorApplication.timeSinceStartup + 150;
        EditorApplication.update += () => { if (!finished && EditorApplication.timeSinceStartup > timeout) Finish(false, "Timeout"); };
        EditorSceneManager.OpenScene(GameFlow.MainMenuScenePath);
        EditorSceneManager.playModeStartScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(GameFlow.MainMenuScenePath);
        EditorWindow.GetWindow(typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView")).Focus();
        EditorApplication.EnterPlaymode();
    }
    static void Changed(PlayModeStateChange state)
    {
        if (state == PlayModeStateChange.EnteredPlayMode && SessionState.GetBool("MasterVolumeValidation", false))
            new GameObject("Volume validation").AddComponent<MasterVolumeRunner>();
    }
    static void Log(string message, string stack, LogType type)
    {
        if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
        if (message.StartsWith("Curl error 42:") || (message.StartsWith("ArgumentOutOfRangeException") && stack.Contains("UnityEditor.Search"))) return;
        Finish(false, message + "\n" + stack);
    }
    public static void Check(bool value, string message) { if (!value) throw new Exception(message); }
    public static void Finish(bool pass, string message)
    {
        if (finished) return; finished = true; SessionState.SetBool("MasterVolumeValidation", false);
        Application.logMessageReceived -= Log;
        Debug.Log((pass ? "MASTER_VOLUME_PASS: " : "MASTER_VOLUME_FAIL: ") + message);
        EditorApplication.Exit(pass ? 0 : 1);
    }
}
public sealed class MasterVolumeRunner : MonoBehaviour
{
    static void Check(bool value, string message) => MasterVolumeValidation.Check(value, message);
    static void Near(float a, float b, string message) => Check(Mathf.Abs(a - b) < .003f, message + ": " + a + " vs " + b);
    static void Invoke(object obj, string method) => obj.GetType().GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance).Invoke(obj, null);
    IEnumerator Start()
    {
        DontDestroyOnLoad(gameObject); Application.runInBackground = true; AudioListener.pause = true;
        var test = Test();
        while (true)
        {
            object step;
            try { if (!test.MoveNext()) yield break; step = test.Current; }
            catch (Exception e) { MasterVolumeValidation.Finish(false, e.ToString()); yield break; }
            yield return step;
        }
    }
    static Vector2 Point(RectTransform rect, float fraction)
    {
        var p = new Vector2(Mathf.Lerp(rect.rect.xMin, rect.rect.xMax, fraction), rect.rect.center.y);
        return RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(p));
    }
    void CheckRaycast(MasterVolumeControl master)
    {
        var pointer = new PointerEventData(EventSystem.current) { position = RectTransformUtility.WorldToScreenPoint(null, master.Slider.handleRect.position) };
        var hits = new System.Collections.Generic.List<RaycastResult>(); EventSystem.current.RaycastAll(pointer, hits);
        Check(hits.Count > 0 && hits[0].gameObject.transform.IsChildOf(master.transform), "Volume handle is the topmost clickable UI");
        pointer.position = new Vector2(Screen.width * .5f, Screen.height * .5f); hits.Clear(); EventSystem.current.RaycastAll(pointer, hits);
        Check(!hits.Any(h => h.gameObject.transform.IsChildOf(master.transform)), "Volume canvas does not block menu/game input elsewhere");
    }
    IEnumerator Test()
    {
        yield return null; yield return null;
        var master = FindObjectsByType<MasterVolumeControl>().Single(); var original = master;
        Check(master && master.gameObject.scene.name == "DontDestroyOnLoad", "Persistent singleton bootstrap");
        Near(master.Volume, .37f, "Saved master restored before scene audio"); Near(master.Slider.value, .37f, "Restored UI value");
        var sources = FindObjectsByType<AudioSource>(); var volumes = sources.Select(s => s.volume).ToArray();
        master.SetVolume(.62f);
        for (int i = 0; i < sources.Length; i++) Near(sources[i].volume, volumes[i], "Master preserves per-source balance/fades");
        var slider = master.Slider; var cursor = slider.handleRect.GetComponent<VolumeHandleCursor>();
        var pointer = new PointerEventData(EventSystem.current)
        {
            button = PointerEventData.InputButton.Left,
            position = RectTransformUtility.WorldToScreenPoint(null, slider.handleRect.position)
        };
        pointer.pressPosition = pointer.position;
        pointer.pointerPressRaycast = new RaycastResult { gameObject = slider.handleRect.gameObject, screenPosition = pointer.position };
        cursor.OnPointerEnter(pointer); cursor.OnPointerDown(pointer); slider.OnInitializePotentialDrag(pointer);
        Check(cursor.IsGrabbing, "Closed hand on press");
        foreach (float value in new[] { 0f, .25f, .7f, 1f })
        {
            pointer.position = Point((RectTransform)slider.handleRect.parent, value); slider.OnDrag(pointer);
            Near(master.Volume, value, "Pointer drag changes all audio"); Near(slider.fillRect.anchorMax.x, value, "Yellow fill follows drag");
        }
        cursor.OnPointerExit(pointer); Check(cursor.IsGrabbing, "Closed hand persists outside handle during drag");
        cursor.OnPointerUp(pointer); Check(!cursor.IsGrabbing, "Hand releases after pointer up outside");
        master.SetVolume(.53f); master.FlushSettings(); Near(PlayerPrefs.GetFloat(MasterVolumeControl.PreferenceKey), .53f, "Saved preference");
        Time.timeScale = 0; master.SetVolume(.42f); Near(master.Volume, .42f, "Works while game is paused"); Time.timeScale = 1;
        var canvas = master.GetComponent<Canvas>(); var scaler = master.GetComponent<CanvasScaler>();
        canvas.renderMode = RenderMode.WorldSpace; scaler.enabled = false;
        foreach (var size in new[] { new Vector2(1920,1080), new Vector2(1280,720), new Vector2(1024,768), new Vector2(2560,1080), new Vector2(900,1600) })
        {
            ((RectTransform)master.transform).sizeDelta = size;
            Canvas.ForceUpdateCanvases(); Invoke(master, "Fit"); Canvas.ForceUpdateCanvases();
            var bar = (RectTransform)master.transform.Find("Safe area/Volume bar"); var safe = (RectTransform)bar.parent;
            var corners = new Vector3[4]; bar.GetWorldCorners(corners);
            foreach (var corner in corners)
            { Vector2 p = safe.InverseTransformPoint(corner); Check(safe.rect.Contains(p), "Top-right control fits safe area at " + size); }
            Check(bar.anchoredPosition.x < 0 && bar.anchoredPosition.y < 0, "Inset from screen edges");
        }
        canvas.renderMode = RenderMode.ScreenSpaceOverlay; scaler.enabled = true;
        Canvas.ForceUpdateCanvases(); Invoke(master, "Fit"); Canvas.ForceUpdateCanvases();
        CheckRaycast(master);
        var paper = FindFirstObjectByType<P2PContractDialog>(); paper.OpenOffer();
        yield return new WaitForSecondsRealtime(.7f); CheckRaycast(master); paper.Close();
        yield return new WaitForSecondsRealtime(.7f);
        master.SetVolume(.55f); Capture(master, "main-menu-volume.png");

        var prefab = Resources.Load<GameObject>("MasterVolumeControl"); Instantiate(prefab); yield return null;
        Check(FindObjectsByType<MasterVolumeControl>().Length == 1, "Duplicate bootstrap is removed");
        var shader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/MainGameScripts/SceneTransitionBlur.shader");
        foreach (var scene in new[] { GameFlow.FirstStageScenePath, GameFlow.MainMenuScenePath })
        {
            Check(SceneTransition.LoadScene(scene, shader), "Start real blur transition");
            double deadline = Time.unscaledTimeAsDouble + 15;
            while (SceneTransition.IsTransitioning && Time.unscaledTimeAsDouble < deadline)
            {
                Check(original && original.GetComponent<Canvas>().enabled && original.gameObject.activeInHierarchy, "Control remains visible throughout transition");
                Near(AudioListener.volume, .55f, "Scene/audio fades preserve master volume");
                yield return null;
            }
            Check(!SceneTransition.IsTransitioning && SceneManager.GetActiveScene().path == scene, "Transition completes");
            yield return null; Check(FindObjectsByType<MasterVolumeControl>().Single() == original, "Same control across menu/stage");
            CheckRaycast(original);
            Check(FindObjectsByType<EventSystem>().Count(e => e.isActiveAndEnabled) == 1, "One active EventSystem after scene change");
            if (scene == GameFlow.FirstStageScenePath)
            { yield return new WaitForSecondsRealtime(.7f); Capture(original, "stage-volume.png"); }
        }
        original.SetVolume(.31f); original.FlushSettings(); Destroy(original.gameObject); yield return null;
        typeof(MasterVolumeControl).GetMethod("Bootstrap", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, null);
        yield return null;
        master = FindObjectsByType<MasterVolumeControl>().Single(); Near(master.Volume, .31f, "Fresh control restores saved preference");
        MasterVolumeValidation.Finish(true, "Menu/stage bootstrap, real pointer drag 0..1, yellow fill, grab state and release outside; master audio without overwriting sources; persistence, pause, five aspect layouts, modal input, duplicate protection and menu-stage-menu transitions.");
    }
    void Capture(MasterVolumeControl master, string filename)
    {
        Camera camera = Camera.main; var target = new RenderTexture(1920, 1080, 24); var oldTarget = camera.targetTexture;
        camera.targetTexture = target;
        var canvases = FindObjectsByType<Canvas>().Where(c => c.isRootCanvas && c.renderMode == RenderMode.ScreenSpaceOverlay).ToArray();
        foreach (var c in canvases) { c.renderMode = RenderMode.ScreenSpaceCamera; c.worldCamera = camera; c.planeDistance = 1; }
        Canvas.ForceUpdateCanvases(); Invoke(master, "Fit"); Canvas.ForceUpdateCanvases(); camera.Render();
        var previous = RenderTexture.active; RenderTexture.active = target; var image = new Texture2D(1920, 1080, TextureFormat.RGB24, false);
        image.ReadPixels(new Rect(0,0,1920,1080),0,0); image.Apply();
        System.IO.File.WriteAllBytes(Application.dataPath + "/../" + filename, image.EncodeToPNG());
        RenderTexture.active = previous; camera.targetTexture = oldTarget;
        foreach (var c in canvases) { c.renderMode = RenderMode.ScreenSpaceOverlay; c.worldCamera = null; }
        Destroy(image); target.Release(); Destroy(target);
    }
}
