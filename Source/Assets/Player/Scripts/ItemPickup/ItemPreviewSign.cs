using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Readable overlay text following its world-space item, after world pixelation.</summary>
[DisallowMultipleComponent, DefaultExecutionOrder(10000)]
public sealed class ItemPreviewSign : MonoBehaviour
{
    [Header("Appearance")]
    [SerializeField] private Color backgroundColor = new Color(.055f, .05f, .045f, .84f);
    [SerializeField] private Color borderColor = new Color(.4f, .31f, .18f, .8f);
    [SerializeField] private Color titleColor = new Color(1, .93f, .78f, 1);
    [SerializeField] private Color effectColor = new Color(.94f, .93f, .89f, 1);
    [SerializeField] private Shader pixelTextShader;
    [SerializeField, Range(.25f, 1)] private float textPixelFraction = .5f;
    [Header("Readable size at 1920 x 1080")]
    [SerializeField, Min(120)] private float panelWidth = 310;
    [SerializeField, Min(14)] private float titleSize = 26;
    [SerializeField, Min(14)] private float effectSize = 20;
    [SerializeField, Min(0)] private float contentPadding = 14;
    [SerializeField, Min(0)] private float titleSpacing = 7;
    [SerializeField, Min(0)] private float screenPadding = 12;
    [SerializeField, Min(1)] private float hudGap = 12;
    [Tooltip("Never shrink text below this many physical pixels, even in a small window.")]
    [SerializeField, Min(12)] private float minimumTextPixels = 14;
    [Header("Above world artwork, below health/volume and transitions")]
    [SerializeField, Range(32002, 32760)] private int sortingOrder = 32500;
    [Header("Local visibility")]
    [SerializeField, Min(.01f)] private float fadeInDuration = .16f;
    [SerializeField, Min(.01f)] private float fadeOutDuration = .2f;

    private Canvas overlay;
    private RectTransform panel;
    private TextMeshProUGUI titleText, effectText;
    private Vector2 panelPixels;
    private Vector2 contentFootprint = new Vector2(2.6f, 1.3f);
    private float configuredTitleSize, configuredEffectSize;
    private int layoutWidth, layoutHeight;
    private bool layoutDirty = true;
    private Material titleMaterial, effectMaterial;
    private CanvasGroup opacity;
    private float visibility, fadeFrom, fadeTarget, fadeElapsed, fadeDuration;
    private bool requestedVisible, destroyWhenHidden;
    private double hideAt = -1;
    private StageHealthBar healthHud;
    private StageQuitButton quitHud;
    private MasterVolumeControl volumeHud;
    private PaperHelpMenu helpHud;
    private SlabMihailHealthBar bossHud;
    private double nextHudSearch;
    private readonly List<Rect> hudBounds = new List<Rect>(6);
    private readonly List<float> candidateX = new List<float>(16), candidateY = new List<float>(16);
    private readonly Vector3[] hudCorners = new Vector3[4];

    public Vector2 PanelScreenSize => panelPixels;
    public bool IsVisible => visibility > 0;
    public float Visibility => visibility;

    private void Awake() => EnsureVisuals();
    private void OnEnable() { EnsureVisuals(); SetVisible(true); }
    private void OnDisable()
    {
        visibility = fadeTarget = 0; requestedVisible = false;
        if (opacity) opacity.alpha = 0;
        if (overlay) overlay.enabled = false;
    }

    public void SetVisible(bool visible, bool immediate = false)
    {
        // Hiding during scene teardown must not recreate an already-destroyed overlay.
        if (!visible && !overlay) { requestedVisible = false; visibility = fadeTarget = 0; return; }
        EnsureVisuals();
        if (destroyWhenHidden) visible = false;
        if (immediate)
        {
            visibility = fadeFrom = fadeTarget = visible ? 1 : 0;
            fadeElapsed = fadeDuration = 0;
        }
        else if (requestedVisible != visible)
        {
            fadeFrom = visibility; fadeTarget = visible ? 1 : 0; fadeElapsed = 0;
            fadeDuration = Mathf.Max(.01f, visible ? fadeInDuration : fadeOutDuration) * Mathf.Abs(fadeTarget - fadeFrom);
        }
        requestedVisible = visible;
        opacity.alpha = visibility;
        overlay.enabled = visibility > 0 && isActiveAndEnabled;
    }

    public void HideAndDestroy()
    {
        hideAt = -1;
        destroyWhenHidden = true;
        if (!overlay || !isActiveAndEnabled) { Destroy(gameObject); return; }
        SetVisible(false);
    }

    /// <summary>The collector can finish reading the existing card before it fades.</summary>
    public void HoldThenDestroy(float seconds)
    {
        if (!isActiveAndEnabled) { Destroy(gameObject); return; }
        SetVisible(true);
        destroyWhenHidden = true;
        hideAt = Time.unscaledTimeAsDouble + Mathf.Max(0, seconds);
    }
    private void OnDestroy()
    {
        if (overlay) Destroy(overlay.gameObject);
        if (titleMaterial) Destroy(titleMaterial);
        if (effectMaterial) Destroy(effectMaterial);
    }

    public void SetContent(string itemName, string effects, Vector2 footprint,
        float titleFontSize, float titleMinFontSize, float effectFontSize, float effectMinFontSize)
    {
        EnsureVisuals();
        titleText.SetText(itemName);
        effectText.SetText(effects);
        contentFootprint = footprint;
        // Keep existing pickup size controls, with a readable floor instead of
        // shrinking descriptions into the world's coarse pixel grid.
        configuredTitleSize = Mathf.Max(titleSize, titleFontSize * 8);
        configuredEffectSize = Mathf.Max(effectSize, effectFontSize * 8);
        layoutDirty = true;
        RefreshLayout(Camera.main);
    }

    public Vector2 GetWorldFootprint(Camera camera)
    {
        if (!camera) return contentFootprint;
        RefreshLayout(camera);
        Vector3 viewport = camera.WorldToViewportPoint(transform.position);
        Vector3 start = camera.ViewportToWorldPoint(viewport);
        Vector3 x = camera.ViewportToWorldPoint(viewport + new Vector3(panelPixels.x / Mathf.Max(1, camera.pixelWidth), 0, 0));
        Vector3 y = camera.ViewportToWorldPoint(viewport + new Vector3(0, panelPixels.y / Mathf.Max(1, camera.pixelHeight), 0));
        return new Vector2(Vector3.Distance(start, x), Vector3.Distance(start, y));
    }

    private void LateUpdate()
    {
        if (hideAt >= 0 && Time.unscaledTimeAsDouble >= hideAt)
        { hideAt = -1; SetVisible(false); }
        if (visibility != fadeTarget)
        {
            fadeElapsed += Time.unscaledDeltaTime;
            visibility = Mathf.Lerp(fadeFrom, fadeTarget, Mathf.SmoothStep(0, 1, fadeElapsed / Mathf.Max(.0001f, fadeDuration)));
            opacity.alpha = visibility;
        }
        if (visibility <= 0)
        {
            if (overlay) overlay.enabled = false;
            if (destroyWhenHidden) Destroy(gameObject);
            return;
        }
        var camera = Camera.main;
        if (!overlay || !panel) return;
        if (!camera) { overlay.enabled = false; return; }
        RefreshLayout(camera);
        Vector3 screen = camera.WorldToScreenPoint(transform.position);
        overlay.enabled = screen.z > 0;
        if (!overlay.enabled) return;
        float margin = screenPadding;
        float halfWidth = panelPixels.x * .5f, halfHeight = panelPixels.y * .5f;
        screen.x = Mathf.Clamp(screen.x, halfWidth + margin, Mathf.Max(halfWidth + margin, camera.pixelWidth - halfWidth - margin));
        screen.y = Mathf.Clamp(screen.y, halfHeight + margin, Mathf.Max(halfHeight + margin, camera.pixelHeight - halfHeight - margin));
        Vector2 position = AvoidHud(new Vector2(screen.x, screen.y), camera.pixelWidth, camera.pixelHeight);
        // Round once after camera follow, rather than snapping text and frame separately.
        panel.anchoredPosition = new Vector2(Mathf.Round(position.x), Mathf.Round(position.y));
    }

    private Vector2 AvoidHud(Vector2 preferred, int width, int height)
    {
        // Discover infrequently; all placement buffers are reused while following the item.
        if (Time.unscaledTimeAsDouble >= nextHudSearch)
        {
            nextHudSearch = Time.unscaledTimeAsDouble + .5;
            if (!healthHud) healthHud = FindFirstObjectByType<StageHealthBar>();
            if (!quitHud) quitHud = FindFirstObjectByType<StageQuitButton>();
            if (!volumeHud) volumeHud = FindFirstObjectByType<MasterVolumeControl>();
            if (!helpHud) helpHud = FindFirstObjectByType<PaperHelpMenu>();
            if (!bossHud) bossHud = FindFirstObjectByType<SlabMihailHealthBar>();
        }
        hudBounds.Clear();
        if (healthHud && !healthHud.IsHidden)
        { AddHud(healthHud.FrameRect); AddHud(healthHud.MinimapFrameRect); }
        if (quitHud && quitHud.isActiveAndEnabled) AddHud(quitHud.FrameRect);
        if (volumeHud && volumeHud.isActiveAndEnabled && volumeHud.Slider) AddHud(volumeHud.Slider.transform.parent as RectTransform);
        if (helpHud && helpHud.isActiveAndEnabled && helpHud.HelpButton) AddHud(helpHud.HelpButton.transform as RectTransform);
        if (bossHud && bossHud.isActiveAndEnabled && bossHud.Visibility > 0) AddHud(bossHud.FrameRect);
        if (ClearOfHud(preferred)) return preferred;

        Vector2 half = panelPixels * .5f;
        float minX = half.x + screenPadding, minY = half.y + screenPadding;
        float maxX = Mathf.Max(minX, width - minX), maxY = Mathf.Max(minY, height - minY);
        candidateX.Clear(); candidateY.Clear();
        candidateX.Add(preferred.x); candidateY.Add(preferred.y);
        candidateX.Add(minX); candidateX.Add(maxX); candidateY.Add(minY); candidateY.Add(maxY);
        foreach (Rect occupied in hudBounds)
        {
            candidateX.Add(Mathf.Clamp(occupied.xMin - half.x - hudGap, minX, maxX));
            candidateX.Add(Mathf.Clamp(occupied.xMax + half.x + hudGap, minX, maxX));
            candidateY.Add(Mathf.Clamp(occupied.yMin - half.y - hudGap, minY, maxY));
            candidateY.Add(Mathf.Clamp(occupied.yMax + half.y + hudGap, minY, maxY));
        }
        Vector2 best = preferred;
        float distance = float.PositiveInfinity;
        foreach (float x in candidateX)
        foreach (float y in candidateY)
        {
            var candidate = new Vector2(x, y);
            float squared = (candidate - preferred).sqrMagnitude;
            if (squared >= distance || !ClearOfHud(candidate)) continue;
            best = candidate; distance = squared;
        }
        return best;
    }

    private bool ClearOfHud(Vector2 center)
    {
        var bounds = new Rect(center - panelPixels * .5f, panelPixels);
        foreach (Rect occupied in hudBounds) if (bounds.Overlaps(occupied)) return false;
        return true;
    }

    private void AddHud(RectTransform rect)
    {
        if (!rect || !rect.gameObject.activeInHierarchy) return;
        var canvas = rect.GetComponentInParent<Canvas>();
        if (!canvas || !canvas.isActiveAndEnabled) return;
        Camera camera = canvas.rootCanvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        rect.GetWorldCorners(hudCorners);
        Vector2 min = new Vector2(float.PositiveInfinity, float.PositiveInfinity), max = -min;
        foreach (Vector3 corner in hudCorners)
        {
            Vector2 point = RectTransformUtility.WorldToScreenPoint(camera, corner);
            min = Vector2.Min(min, point); max = Vector2.Max(max, point);
        }
        if (max.x <= 0 || max.y <= 0 || min.x >= Screen.width || min.y >= Screen.height) return;
        hudBounds.Add(Rect.MinMaxRect(min.x, min.y, max.x, max.y));
    }

    private void RefreshLayout(Camera camera)
    {
        int width = camera ? camera.pixelWidth : Screen.width;
        int height = camera ? camera.pixelHeight : Screen.height;
        float pixelSize = Mathf.Max(1, GamePixelGridSettings.GetHudScreenPixelSize(width, height) * textPixelFraction);
        if (titleMaterial) titleMaterial.SetFloat("_PixelSize", pixelSize);
        if (effectMaterial) effectMaterial.SetFloat("_PixelSize", pixelSize);
        if (!layoutDirty && width == layoutWidth && height == layoutHeight) return;
        layoutDirty = false; layoutWidth = width; layoutHeight = height;
        float scale = Mathf.Max(minimumTextPixels / Mathf.Max(1, effectSize), Mathf.Min(width / 1920f, height / 1080f));
        float padding = Mathf.Round(contentPadding * scale);
        float widthScale = Mathf.Clamp(contentFootprint.x / 2.6f, .8f, 1.5f);
        float availableWidth = Mathf.Max(40, width - screenPadding * 2);
        float panelWidthPixels = Mathf.Min(Mathf.Round(panelWidth * widthScale * scale), availableWidth);
        float textWidth = Mathf.Max(20, panelWidthPixels - padding * 2);
        titleText.fontSize = Mathf.Max(minimumTextPixels, (configuredTitleSize > 0 ? configuredTitleSize : titleSize) * scale);
        effectText.fontSize = Mathf.Max(minimumTextPixels, (configuredEffectSize > 0 ? configuredEffectSize : effectSize) * scale);
        float titleHeight = Mathf.Ceil(titleText.GetPreferredValues(titleText.text, textWidth, 0).y);
        float effectHeight = Mathf.Ceil(effectText.GetPreferredValues(effectText.text, textWidth, 0).y);
        float gap = Mathf.Round(titleSpacing * scale);
        panelPixels = new Vector2(panelWidthPixels, padding * 2 + titleHeight + gap + effectHeight);
        panel.sizeDelta = panelPixels;
        PlaceText(titleText.rectTransform, padding, padding, textWidth, titleHeight);
        PlaceText(effectText.rectTransform, padding, padding + titleHeight + gap, textWidth, effectHeight);
    }

    private static void PlaceText(RectTransform rect, float left, float top, float width, float height)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
        rect.anchoredPosition = new Vector2(left, -top);
        rect.sizeDelta = new Vector2(width, height);
    }

    private void EnsureVisuals()
    {
        if (overlay) return;
        var root = new GameObject("Item info (overlay)", typeof(RectTransform), typeof(Canvas), typeof(CanvasGroup));
        overlay = root.GetComponent<Canvas>();
        opacity = root.GetComponent<CanvasGroup>();
        opacity.alpha = visibility;
        opacity.interactable = opacity.blocksRaycasts = false;
        overlay.renderMode = RenderMode.ScreenSpaceOverlay;
        overlay.sortingOrder = sortingOrder;
        overlay.pixelPerfect = true;
        // No GraphicRaycaster: item information must never intercept player/menu input.
        var frame = MakeImage("Item info border", root.transform, borderColor);
        panel = frame.rectTransform;
        panel.anchorMin = panel.anchorMax = Vector2.zero;
        panel.pivot = new Vector2(.5f, .5f);
        var background = MakeImage("Item info background", panel, backgroundColor);
        background.rectTransform.anchorMin = Vector2.zero;
        background.rectTransform.anchorMax = Vector2.one;
        background.rectTransform.offsetMin = Vector2.one;
        background.rectTransform.offsetMax = -Vector2.one;
        titleText = MakeText("Item name", panel, titleColor);
        titleText.fontStyle = FontStyles.Bold;
        effectText = MakeText("Item effects", panel, effectColor);
        if (pixelTextShader)
        {
            titleMaterial = new Material(titleText.fontSharedMaterial) { shader = pixelTextShader };
            effectMaterial = new Material(effectText.fontSharedMaterial) { shader = pixelTextShader };
            titleText.fontSharedMaterial = titleMaterial;
            effectText.fontSharedMaterial = effectMaterial;
        }
    }

    private static Image MakeImage(string name, Transform parent, Color color)
    {
        var image = new GameObject(name, typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        image.transform.SetParent(parent, false);
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    private static TextMeshProUGUI MakeText(string name, Transform parent, Color color)
    {
        var text = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI)).GetComponent<TextMeshProUGUI>();
        text.transform.SetParent(parent, false);
        text.font = TMP_Settings.defaultFontAsset;
        text.color = color;
        text.fontSize = 20;
        text.alignment = TextAlignmentOptions.TopLeft;
        text.enableAutoSizing = false;
        text.textWrappingMode = TextWrappingModes.Normal;
        text.overflowMode = TextOverflowModes.Overflow;
        text.raycastTarget = false;
        return text;
    }
}
