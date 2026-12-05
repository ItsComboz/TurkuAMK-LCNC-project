using System.Collections;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>Captures UI and cameras together, then dissolves the blurred frame over the next scene.</summary>
public sealed class SceneTransition : MonoBehaviour
{
    private static SceneTransition active;
    private RenderTexture snapshot;
    private Material blurMaterial;
    public static bool IsTransitioning => active;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetState() => active = null;

    public static bool LoadScene(string scenePath, Shader blurShader, float blurDuration = .16f,
        float dissolveDuration = .22f, LoadSceneMode loadMode = LoadSceneMode.Single)
    {
        if (!Application.isPlaying || active) return false;
        if (!Application.CanStreamedLevelBeLoaded(scenePath))
        {
            Debug.LogError("Scene is missing from the enabled build scenes: " + scenePath);
            return false;
        }
        if (!blurShader || !blurShader.isSupported)
        {
            Debug.LogError("Scene transition blur shader is missing or unsupported.");
            return false;
        }

        active = new GameObject("Scene Transition", typeof(RectTransform)).AddComponent<SceneTransition>();
        DontDestroyOnLoad(active.gameObject);
        active.StartCoroutine(active.Transition(scenePath, blurShader,
            Mathf.Max(.01f, blurDuration), Mathf.Max(.01f, dissolveDuration), loadMode));
        return true;
    }

    private IEnumerator Transition(string scenePath, Shader shader, float blurDuration, float dissolveDuration, LoadSceneMode loadMode)
    {
        EventSystem previousEvents = EventSystem.current;
        bool eventsWereEnabled = previousEvents && previousEvents.enabled;
        var healthBars = FindObjectsByType<StageHealthBar>();
        foreach (var bar in healthBars) bar.Hide();
        foreach (var stage in FindObjectsByType<StagePresentation>()) stage.PrepareForSceneExit();
        // Let the quiet click finish independently of the outgoing scene's ambient fade.
        var sounds = System.Array.FindAll(FindObjectsByType<AudioSource>(), source => !source.GetComponent<MenuButtonClickSound>()
            && !GameAudio.CompletesAfterSceneExit(source));
        var volumes = new float[sounds.Length];
        for (int i = 0; i < sounds.Length; i++) volumes[i] = sounds[i].volume;
        AsyncOperation load = null;
        if (previousEvents) previousEvents.enabled = false;

        try
        {
            // Load while animating; keep the old scene alive until its final UI frame is captured.
            load = SceneManager.LoadSceneAsync(scenePath, loadMode);
            if (load == null) yield break;
            load.allowSceneActivation = false;
            // A snapshot would freeze a partially visible HUD. Finish its short
            // exit while the incoming scene preloads, then capture the stage.
            while (System.Array.Exists(healthBars, bar => bar && bar.isActiveAndEnabled && !bar.IsHidden))
                yield return null;
            yield return Application.isBatchMode ? null : new WaitForEndOfFrame();

            var group = CaptureOverlay(shader);
            float radius = 6 * Screen.height / 1080f;

            // Keep a few eased frames even when scene activation stalls an editor frame.
            for (float elapsed = 0; elapsed < blurDuration; elapsed += Mathf.Min(Time.unscaledDeltaTime, 1f / 30))
            {
                float eased = Smooth(elapsed / blurDuration);
                blurMaterial.SetFloat("_Blur", radius * eased);
                for (int i = 0; i < sounds.Length; i++)
                    if (sounds[i]) sounds[i].volume = volumes[i] * (1 - eased);
                yield return null;
            }
            blurMaterial.SetFloat("_Blur", radius);
            for (int i = 0; i < sounds.Length; i++)
                if (sounds[i]) sounds[i].volume = 0;

            while (load.progress < .9f) yield return null;
            load.allowSceneActivation = true;
            yield return load;
            // Cover the first rendered gameplay frame so scene activation cannot flash through.
            yield return Application.isBatchMode ? null : new WaitForEndOfFrame();
            for (float elapsed = 0; elapsed < dissolveDuration; elapsed += Mathf.Min(Time.unscaledDeltaTime, 1f / 30))
            {
                float eased = Smooth(elapsed / dissolveDuration);
                group.alpha = 1 - eased;
                blurMaterial.SetFloat("_Blur", radius * (1 + eased));
                yield return null;
            }
            group.alpha = 0;
        }
        finally
        {
            // Restore surviving objects too, for example audio owned by a persistent game manager.
            for (int i = 0; i < sounds.Length; i++)
                if (sounds[i]) sounds[i].volume = volumes[i];
            if (previousEvents && loadMode != LoadSceneMode.Additive) previousEvents.enabled = eventsWereEnabled;
            if (load != null && !load.isDone) load.allowSceneActivation = true;
            ReleaseResources();
            Destroy(gameObject);
        }
    }

    public static bool ChangeMenu(System.Action change, Shader shader, float blurDuration = .16f, float dissolveDuration = .22f)
    {
        if (!Application.isPlaying || active || change == null) return false;
        if (!shader || !shader.isSupported)
        {
            Debug.LogError("Menu transition blur shader is missing or unsupported.");
            return false;
        }
        active = new GameObject("Menu Transition", typeof(RectTransform)).AddComponent<SceneTransition>();
        DontDestroyOnLoad(active.gameObject);
        active.StartCoroutine(active.ChangeMenuRoutine(change, shader, Mathf.Max(.01f, blurDuration), Mathf.Max(.01f, dissolveDuration)));
        return true;
    }

    private IEnumerator ChangeMenuRoutine(System.Action change, Shader shader, float blurDuration, float dissolveDuration)
    {
        var events = EventSystem.current;
        bool enabledBefore = events && events.enabled;
        if (events) events.enabled = false;
        try
        {
            yield return Application.isBatchMode ? null : new WaitForEndOfFrame();
            var group = CaptureOverlay(shader);
            float radius = 6 * Screen.height / 1080f;
            for (float elapsed = 0; elapsed < blurDuration; elapsed += Mathf.Min(Time.unscaledDeltaTime, 1f / 30))
            {
                blurMaterial.SetFloat("_Blur", radius * Mathf.SmoothStep(0, 1, elapsed / blurDuration));
                yield return null;
            }
            change();
            yield return Application.isBatchMode ? null : new WaitForEndOfFrame();
            for (float elapsed = 0; elapsed < dissolveDuration; elapsed += Mathf.Min(Time.unscaledDeltaTime, 1f / 30))
            {
                float eased = Mathf.SmoothStep(0, 1, elapsed / dissolveDuration);
                group.alpha = 1 - eased;
                blurMaterial.SetFloat("_Blur", radius * (1 + eased));
                yield return null;
            }
            group.alpha = 0;
        }
        finally
        {
            if (events) events.enabled = enabledBefore;
            ReleaseResources();
            Destroy(gameObject);
        }
    }

    private CanvasGroup CaptureOverlay(Shader shader)
    {
        snapshot = new RenderTexture(Mathf.Max(1, Screen.width), Mathf.Max(1, Screen.height), 0,
            RenderTextureFormat.ARGB32)
        {
            name = "Scene transition snapshot",
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };
        snapshot.Create();
        ScreenCapture.CaptureScreenshotIntoRenderTexture(snapshot);
        blurMaterial = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        var canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = short.MaxValue;
        gameObject.AddComponent<GraphicRaycaster>();
        var group = gameObject.AddComponent<CanvasGroup>();
        group.interactable = false;
        var frame = new GameObject("Blurred outgoing frame", typeof(RectTransform), typeof(RawImage));
        frame.transform.SetParent(transform, false);
        var rect = (RectTransform)frame.transform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        var image = frame.GetComponent<RawImage>();
        image.texture = snapshot;
        if (SystemInfo.graphicsUVStartsAtTop) image.uvRect = new Rect(0, 1, 1, -1);
        image.material = blurMaterial;

        return group;
    }

    private static float Smooth(float value)
    {
        float t = Mathf.Clamp01(value);
        return t * t * t * (t * (t * 6 - 15) + 10);
    }

    private void ReleaseResources()
    {
        if (snapshot)
        {
            snapshot.Release();
            Destroy(snapshot);
            snapshot = null;
        }
        if (blurMaterial) Destroy(blurMaterial);
        blurMaterial = null;
        if (active == this) active = null;
    }

    private void OnDestroy() => ReleaseResources();
}
