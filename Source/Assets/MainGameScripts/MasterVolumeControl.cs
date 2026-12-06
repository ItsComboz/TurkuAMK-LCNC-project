using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>One persistent, responsive master volume slider for every scene.</summary>
[DisallowMultipleComponent, DefaultExecutionOrder(20000)]
public sealed class MasterVolumeControl : MonoBehaviour
{
    public const string PreferenceKey = "Audio.MasterVolume";
    private const string ResourceName = "MasterVolumeControl";
    private const float EndpointTolerance = .00001f;

    [Header("Artwork")]
    [SerializeField] private Sprite frameSprite;
    [SerializeField] private Sprite handleSprite;
    [SerializeField] private Material pixelArtMaterial;
    [Tooltip("Inner opening in VolumeBar.png, in source pixels with a bottom-left origin.")]
    [SerializeField] private Rect fillPixels = new Rect(422, 339, 1157, 104);
    [Tooltip("Visible body excluding the VOLUME heading, in bottom-left source pixels.")]
    [SerializeField] private Rect bodyPixels = new Rect(56, 209, 1663, 383);
    [Tooltip("Handle height relative to the track opening, independent of the handle texture resolution.")]
    [SerializeField, Range(1, 4)] private float handleHeightMultiplier = 2;
    [Header("Placement (1920 x 1080 reference canvas)")]
    [SerializeField, Min(80)] private float barWidth = 308;
    [SerializeField, Min(0)] private float edgePadding = 32;
    [SerializeField, Range(.1f, .45f)] private float maximumWidthFraction = .36f;
    [Header("Track")]
    [SerializeField] private Color fillColor = new Color(1, .77f, .08f, 1);
    [SerializeField] private Color emptyColor = new Color(.09f, .065f, .04f, 1);

    public float Volume => AudioListener.volume;
    public Slider Slider => slider;

    private static MasterVolumeControl instance;
    private Canvas canvas;
    private RectTransform safeArea, bar, handle;
    private Slider slider;
    private EventSystem fallbackEvents;
    private bool settingsDirty;
    private Material runtimePixelMaterial;
    private StageHealthBar stageHealthBar;
    private float saveAfter;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetState() => instance = null;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void RestoreVolumeBeforeAudioStarts() => AudioListener.volume = ReadSavedVolume();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (instance) return;
        var existing = FindFirstObjectByType<MasterVolumeControl>();
        if (existing) { instance = existing; return; }
        var prefab = Resources.Load<GameObject>(ResourceName);
        if (prefab) Instantiate(prefab);
        else Debug.LogError("MasterVolumeControl prefab is missing from Resources.");
    }

    private static float ReadSavedVolume()
    {
        float value = PlayerPrefs.GetFloat(PreferenceKey, 1);
        return float.IsNaN(value) || float.IsInfinity(value) ? 1 : Mathf.Clamp01(value);
    }

    private void Awake()
    {
        if (instance && instance != this) { Destroy(gameObject); return; }
        instance = this;
        DontDestroyOnLoad(gameObject);
        gameObject.name = "Master Volume";
        if (!frameSprite || !handleSprite)
        {
            Debug.LogError("Assign the volume frame and handle sprites.", this);
            return;
        }
        if (pixelArtMaterial)
            runtimePixelMaterial = new Material(pixelArtMaterial) { hideFlags = HideFlags.HideAndDontSave };
        canvas = GetComponent<Canvas>() ? GetComponent<Canvas>() : gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = short.MaxValue;
        var scaler = GetComponent<CanvasScaler>() ? GetComponent<CanvasScaler>() : gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = .5f;
        if (!GetComponent<GraphicRaycaster>()) gameObject.AddComponent<GraphicRaycaster>();

        safeArea = Rect("Viewport", transform);
        bar = Rect("Volume bar", safeArea);
        bar.anchorMin = bar.anchorMax = bar.pivot = new Vector2(1, 1);

        Rect source = frameSprite.rect;
        Vector2 openingMin = (fillPixels.min - source.min) / source.size;
        Vector2 openingMax = (fillPixels.max - source.min) / source.size;
        // Cover the complete transparent opening, including screen-grid rounding
        // at its edges. The opaque artwork hides this generous underlap.
        var backing = Image("Opaque track backing", bar, emptyColor);
        backing.material = null;
        backing.rectTransform.anchorMin = (fillPixels.min - Vector2.one * 48 - source.min) / source.size;
        backing.rectTransform.anchorMax = (fillPixels.max + Vector2.one * 48 - source.min) / source.size;
        backing.rectTransform.offsetMin = backing.rectTransform.offsetMax = Vector2.zero;
        var track = Rect("Volume track", bar);
        track.anchorMin = openingMin; track.anchorMax = openingMax;
        track.offsetMin = track.offsetMax = Vector2.zero;
        var empty = Image("Empty volume", track, emptyColor);
        Stretch(empty.rectTransform);
        var fill = Image("Yellow volume fill", track, fillColor);
        Stretch(fill.rectTransform);
        var highlight = Image("Fill highlight", fill.rectTransform, new Color(1, 1, .7f, .24f));
        Stretch(highlight.rectTransform); highlight.rectTransform.anchorMin = new Vector2(0, .7f);
        var shadow = Image("Fill shadow", fill.rectTransform, new Color(.5f, .25f, 0, .25f));
        Stretch(shadow.rectTransform); shadow.rectTransform.anchorMax = new Vector2(1, .2f);

        var frame = Image("Volume frame", bar, Color.white);
        Stretch(frame.rectTransform); frame.sprite = frameSprite;
        var input = Image("Volume slider", bar, Color.clear);
        input.raycastTarget = true;
        input.rectTransform.anchorMin = openingMin; input.rectTransform.anchorMax = openingMax;
        input.rectTransform.offsetMin = input.rectTransform.offsetMax = Vector2.zero;
        slider = input.gameObject.AddComponent<Slider>();
        slider.minValue = 0; slider.maxValue = 1; slider.wholeNumbers = false;
        slider.direction = UnityEngine.UI.Slider.Direction.LeftToRight;
        slider.transition = Selectable.Transition.None;
        slider.navigation = new Navigation { mode = Navigation.Mode.None };
        slider.fillRect = fill.rectTransform;
        var travel = Rect("Handle travel", input.transform);
        // The grip centre reaches the same endpoints as the yellow fill.
        // The frame has room for the grip to overlap its rounded track caps.
        Stretch(travel);
        var grip = Image("Volume handle", travel, Color.white);
        handle = grip.rectTransform;
        handle.anchorMin = handle.anchorMax = new Vector2(1, .5f);
        grip.sprite = handleSprite;
        grip.raycastTarget = true;
        slider.handleRect = handle;
        slider.targetGraphic = grip;
        grip.gameObject.AddComponent<VolumeHandleCursor>().Configure(slider, this);
        slider.SetValueWithoutNotify(ReadSavedVolume());
        AudioListener.volume = slider.value;
        slider.onValueChanged.AddListener(SetVolume);
        SceneManager.sceneLoaded += OnSceneLoaded;
        stageHealthBar = FindAnyObjectByType<StageHealthBar>();
        EnsureEventSystem();
        Canvas.ForceUpdateCanvases();
        Fit();
    }

    public void SetVolume(float value)
    {
        if (float.IsNaN(value) || float.IsInfinity(value)) return;
        value = Mathf.Clamp01(value);
        // Screen-to-local roundoff must not save 99.9999% at the end stop.
        if (value <= EndpointTolerance) value = 0;
        else if (value >= 1 - EndpointTolerance) value = 1;
        AudioListener.volume = value;
        if (slider) slider.SetValueWithoutNotify(value);
        PlayerPrefs.SetFloat(PreferenceKey, value);
        settingsDirty = true;
        saveAfter = Time.unscaledTime + .25f;
    }

    public void FlushSettings()
    {
        if (!settingsDirty) return;
        PlayerPrefs.Save();
        settingsDirty = false;
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        stageHealthBar = FindAnyObjectByType<StageHealthBar>();
        EnsureEventSystem();
        FlushSettings();
    }

    private void EnsureEventSystem()
    {
        foreach (var events in FindObjectsByType<EventSystem>())
            if (events != fallbackEvents && events.gameObject.activeInHierarchy)
            {
                if (fallbackEvents) fallbackEvents.gameObject.SetActive(false);
                return;
            }
        if (!fallbackEvents)
        {
            var root = new GameObject("Volume fallback EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
            root.transform.SetParent(transform, false);
            fallbackEvents = root.GetComponent<EventSystem>();
            GameUIInput.Ensure(fallbackEvents);
        }
        fallbackEvents.gameObject.SetActive(true);
    }

    private void LateUpdate()
    {
        if (!canvas || !slider) return;
        // Same top sorting order as the transition canvas, with the persistent control last.
        transform.SetAsLastSibling();
        Fit();
        if (!EventSystem.current && !SceneTransition.IsTransitioning) EnsureEventSystem();
        if (settingsDirty && Time.unscaledTime >= saveAfter) FlushSettings();
    }

    private void Fit()
    {
        if (runtimePixelMaterial)
            runtimePixelMaterial.SetFloat("_PixelSize", GamePixelGridSettings.GetHudScreenPixelSize(Screen.width, Screen.height));
        safeArea.anchorMin = Vector2.zero;
        safeArea.anchorMax = Vector2.one;
        safeArea.offsetMin = safeArea.offsetMax = Vector2.zero;
        float padding = Mathf.Min(edgePadding, Mathf.Min(safeArea.rect.width, safeArea.rect.height) * .04f);
        float desiredWidth = barWidth;
        if (stageHealthBar && stageHealthBar.isActiveAndEnabled && stageHealthBar.FrameScreenHeight > 0)
        {
            float canvasScale = Mathf.Max(.001f, canvas.scaleFactor);
            desiredWidth = stageHealthBar.FrameScreenHeight / canvasScale * frameSprite.rect.width / Mathf.Max(1, bodyPixels.height);
            padding = stageHealthBar.RestingScreenPadding / canvasScale;
        }
        float width = Mathf.Max(1, Mathf.Min(desiredWidth, safeArea.rect.width * maximumWidthFraction,
            safeArea.rect.height * .18f * frameSprite.rect.width / frameSprite.rect.height));
        bar.sizeDelta = new Vector2(width, width * frameSprite.rect.height / frameSprite.rect.width);
        float headingHeight = (frameSprite.rect.yMax - bodyPixels.yMax) * width / frameSprite.rect.width;
        bar.anchoredPosition = new Vector2(-padding, -padding + headingHeight);
        float handleHeight = fillPixels.height * handleHeightMultiplier * width / frameSprite.rect.width;
        handle.sizeDelta = new Vector2(handleHeight * handleSprite.rect.width / handleSprite.rect.height, handleHeight);
    }

    private static RectTransform Rect(string objectName, Transform parent)
    {
        var rect = new GameObject(objectName, typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.gameObject.layer = parent.gameObject.layer;
        return rect;
    }

    private Image Image(string objectName, Transform parent, Color color)
    {
        var image = Rect(objectName, parent).gameObject.AddComponent<Image>();
        image.color = color;
        if (runtimePixelMaterial) image.material = runtimePixelMaterial;
        image.raycastTarget = false;
        return image;
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }

    private void OnApplicationFocus(bool focused) { if (!focused) FlushSettings(); }
    private void OnApplicationPause(bool paused) { if (paused) FlushSettings(); }
    private void OnApplicationQuit() => FlushSettings();
    private void OnDisable() => FlushSettings();

    private void OnDestroy()
    {
        if (runtimePixelMaterial) Destroy(runtimePixelMaterial);
        if (instance != this) return;
        SceneManager.sceneLoaded -= OnSceneLoaded;
        instance = null;
    }
}
