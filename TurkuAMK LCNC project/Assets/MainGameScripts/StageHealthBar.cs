using UnityEngine;
using UnityEngine.UI;

/// <summary>Safe-area health HUD for the player followed by the stage camera.</summary>
[ExecuteAlways, DisallowMultipleComponent, RequireComponent(typeof(Canvas))]
public sealed class StageHealthBar : MonoBehaviour
{
    [Header("Artwork and player")]
    [SerializeField] private Sprite healthFrame;
    [SerializeField] private Material pixelArtMaterial;
    [SerializeField, Range(.5f, 3)] private float outlineWidth = 1;
    [SerializeField] private Color outlineColor = Color.black;
    [Tooltip("Optional override. Otherwise use the camera's player, then the first available player.")]
    [SerializeField] private PlayerHealthFunctionality playerHealth;
    [Header("Placement (1920 x 1080 reference canvas)")]
    [SerializeField, Min(1)] private float barWidth = 420;
    [SerializeField, Min(0)] private float edgePadding = 32;
    [SerializeField, Range(.1f, 1)] private float maximumWidthFraction = .45f;
    [Header("Slide from/to the top edge")]
    [SerializeField, Min(.01f)] private float entranceDuration = .5f;
    [SerializeField, Min(.01f)] private float exitDuration = .25f;
    [Header("Artwork regions (source pixels, bottom-left origin)")]
    [Tooltip("Visible frame region, excluding the source PNG's transparent padding.")]
    [SerializeField] private Rect artworkPixels = new Rect(28, 169, 2116, 373);
    [Tooltip("Fill extends under the opaque inner rim, so no gaps show around the corners.")]
    [SerializeField] private Rect fillPixels = new Rect(150, 266, 1872, 174);
    [Header("Health fill")]
    [SerializeField, Min(0)] private float fillSmoothTime = .12f;
    [SerializeField] private Color healthyColor = new Color(.27f, .64f, .2f, 1);
    [SerializeField] private Color warningColor = new Color(.94f, .62f, .12f, 1);
    [SerializeField] private Color criticalColor = new Color(.76f, .12f, .08f, 1);
    [SerializeField] private Color emptyColor = new Color(.12f, .075f, .055f, 1);
    [Header("Minimap")]
    [SerializeField] private bool showMinimap = true;
    [SerializeField] private Sprite minimapBackground;
    [SerializeField] private Color minimapBackgroundColor = new Color(.08f, .06f, .045f, .92f);
    [SerializeField] private Sprite specialRoomIcon;
    [SerializeField] private Color specialRoomIconColor = Color.white;
    [SerializeField] private Sprite southEastAreaIcon;
    [SerializeField] private Color southEastAreaIconColor = Color.white;
    [SerializeField] private Sprite playerIcon;
    [SerializeField] private Vector2 minimapSize = new Vector2(280, 280);
    [Tooltip("Reference-canvas position relative to the selected anchor. Top-right uses negative X/Y offsets.")]
    [SerializeField] private Vector2 minimapPosition = new Vector2(-32, -32);
    [SerializeField] private Vector2 minimapAnchor = new Vector2(1, 1);
    [SerializeField] private Vector2 minimapIconSize = new Vector2(28, 28);

    public bool IsHidden => !root || !isActiveAndEnabled || visibility <= 0;

    private RectTransform root, bar, fillRect;
    private Image fill;
    private Canvas canvas;
    private Material runtimeMaterial;
    private Sprite croppedFrame;
    private CameraFollow cameraFollow;
    private PlayerHealthFunctionality observedPlayer;
    private float displayedHealth = 1, fillVelocity, nextPlayerSearch;
    private CanvasGroup opacity;
    private float visibility;
    private bool exiting;
    private bool initializedForPlay;

    private void OnEnable()
    {
        if (!healthFrame) return;
        canvas = GetComponent<Canvas>();
        Rect source = healthFrame.rect;
        Rect crop = Rect.MinMaxRect(Mathf.Clamp(artworkPixels.xMin, 0, source.width-1),
            Mathf.Clamp(artworkPixels.yMin, 0, source.height-1),
            Mathf.Clamp(artworkPixels.xMax, 1, source.width), Mathf.Clamp(artworkPixels.yMax, 1, source.height));
        crop.width = Mathf.Max(1, crop.width); crop.height = Mathf.Max(1, crop.height);
        croppedFrame = Sprite.Create(healthFrame.texture,
            new Rect(source.position+crop.position, crop.size), new Vector2(.5f,.5f),
            healthFrame.pixelsPerUnit, 0, SpriteMeshType.FullRect);
        croppedFrame.name = "Health frame (trimmed transparent padding)";
        croppedFrame.hideFlags = HideFlags.HideAndDontSave;
        if (pixelArtMaterial)
            runtimeMaterial = new Material(pixelArtMaterial) { hideFlags = HideFlags.HideAndDontSave };

        root = new GameObject("Stage health HUD (generated)", typeof(RectTransform), typeof(Canvas)).GetComponent<RectTransform>();
        root.gameObject.hideFlags = HideFlags.DontSave;
        root.gameObject.layer = gameObject.layer;
        root.SetParent(transform, false);
        root.anchorMin = Vector2.zero; root.anchorMax = Vector2.one; root.sizeDelta = Vector2.zero;
        var overlay = root.GetComponent<Canvas>();
        overlay.overrideSorting = true;
        overlay.sortingOrder = short.MaxValue-2;

        if (showMinimap)
        {
            var minimap = new GameObject("Stage minimap", typeof(RectTransform), typeof(Image), typeof(MapMinimap));
            minimap.layer = gameObject.layer;
            minimap.transform.SetParent(root, false);
            minimap.GetComponent<MapMinimap>().Configure(minimapSize, minimapPosition, minimapAnchor,
                minimapBackground, minimapBackgroundColor, specialRoomIcon, specialRoomIconColor,
                southEastAreaIcon, southEastAreaIconColor, playerIcon, minimapIconSize);
        }

        bar = new GameObject("Player health", typeof(RectTransform), typeof(CanvasGroup)).GetComponent<RectTransform>();
        bar.gameObject.layer = gameObject.layer;
        bar.SetParent(root, false);
        bar.anchorMin = bar.anchorMax = bar.pivot = new Vector2(0,1);
        opacity = bar.GetComponent<CanvasGroup>();
        opacity.interactable = opacity.blocksRaycasts = false;
        visibility = Application.isPlaying ? 0 : 1;
        opacity.alpha = visibility;
        exiting = false;
        initializedForPlay = false;
        var track = CreateImage("Empty health track", bar, emptyColor).rectTransform;
        track.anchorMin = new Vector2((fillPixels.xMin-crop.xMin)/crop.width, (fillPixels.yMin-crop.yMin)/crop.height);
        track.anchorMax = new Vector2((fillPixels.xMax-crop.xMin)/crop.width, (fillPixels.yMax-crop.yMin)/crop.height);
        track.offsetMin = track.offsetMax = Vector2.zero;
        fill = CreateImage("Health fill", track, healthyColor);
        fillRect = fill.rectTransform;
        var highlight = CreateImage("Fill highlight", fillRect, new Color(1,1,1,.16f)).rectTransform;
        highlight.anchorMin = new Vector2(0,.7f); highlight.offsetMin = highlight.offsetMax = Vector2.zero;
        var shade = CreateImage("Fill shadow", fillRect, new Color(0,0,0,.18f)).rectTransform;
        shade.anchorMax = new Vector2(1,.16f); shade.offsetMin = shade.offsetMax = Vector2.zero;
        var artwork = CreateImage("Health frame", bar, Color.white);
        artwork.sprite = croppedFrame;
        artwork.preserveAspect = true;
        if (runtimeMaterial) artwork.material = runtimeMaterial;
        if (pixelArtMaterial)
            artwork.gameObject.AddComponent<PixelArtOutline>().Configure(pixelArtMaterial, outlineWidth, outlineColor);
        observedPlayer = null;
        displayedHealth = 1;
        fillVelocity = nextPlayerSearch = 0;
        Canvas.ForceUpdateCanvases();
        FitBar();
        DrawFill();
    }

    private Image CreateImage(string label, RectTransform parent, Color color)
    {
        var image = new GameObject(label, typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        image.gameObject.layer = gameObject.layer;
        image.rectTransform.SetParent(parent, false);
        image.rectTransform.anchorMin = Vector2.zero;
        image.rectTransform.anchorMax = Vector2.one;
        image.rectTransform.offsetMin = image.rectTransform.offsetMax = Vector2.zero;
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    private void LateUpdate()
    {
        if (!root) return;
        if (Application.isPlaying)
        {
            // ExecuteAlways may have already shown the editor preview before
            // Play Mode starts (including when domain reload is disabled).
            bool firstPlayFrame = !initializedForPlay;
            if (firstPlayFrame) visibility = 0;
            initializedForPlay = true;
            bool entering = !exiting && !SceneTransition.IsTransitioning;
            float duration = entering ? entranceDuration : exitDuration;
            float step = firstPlayFrame ? 0 : Time.unscaledDeltaTime/Mathf.Max(.01f,duration);
            visibility = Mathf.MoveTowards(visibility, entering ? 1 : 0, step);
            var player = ResolvePlayer();
            if (observedPlayer != player)
            {
                observedPlayer = player;
                displayedHealth = player ? player.NormalizedHealth : 1;
                fillVelocity = 0;
            }
            float target = observedPlayer ? observedPlayer.NormalizedHealth : 1;
            displayedHealth = fillSmoothTime > 0
                ? Mathf.SmoothDamp(displayedHealth, target, ref fillVelocity, fillSmoothTime, Mathf.Infinity, Time.unscaledDeltaTime)
                : target;
            if (Mathf.Abs(displayedHealth-target)<.001f) displayedHealth = target;
        }
        else
        {
            visibility = 1;
            initializedForPlay = false;
        }
        DrawFill();
        FitBar();
    }

    /// <summary>Keep the HUD alive while it slides away, before the outgoing scene is captured.</summary>
    public void Hide() => exiting = true;

    private PlayerHealthFunctionality ResolvePlayer()
    {
        if (playerHealth) return playerHealth;
        if (!cameraFollow)
        {
            var camera = Camera.main;
            if (camera) cameraFollow = camera.GetComponent<CameraFollow>();
        }
        if (cameraFollow && cameraFollow.Target)
        {
            var followed = cameraFollow.Target.GetComponentInParent<PlayerHealthFunctionality>();
            if (followed) return followed;
        }
        if (observedPlayer) return observedPlayer;
        if (Time.unscaledTime < nextPlayerSearch) return null;
        nextPlayerSearch = Time.unscaledTime+.25f;
        return FindFirstObjectByType<PlayerHealthFunctionality>();
    }

    private void DrawFill()
    {
        float ratio = Mathf.Clamp01(displayedHealth);
        fillRect.anchorMax = new Vector2(ratio,1);
        fill.color = ratio > .5f ? Color.Lerp(warningColor,healthyColor,(ratio-.5f)*2)
            : Color.Lerp(criticalColor,warningColor,ratio*2);
    }

    private void FitBar()
    {
        Vector2 available = ((RectTransform)transform).rect.size;
        float safeWidth = available.x;
        float safeHeight = available.y;
        float padding = Mathf.Min(edgePadding, Mathf.Min(safeWidth,safeHeight)*.04f);
        float aspect = croppedFrame.rect.height/croppedFrame.rect.width;
        float width = Mathf.Max(1, Mathf.Min(barWidth,safeWidth*maximumWidthFraction,
            safeWidth-2*padding, (safeHeight-2*padding)/aspect));
        bar.sizeDelta = new Vector2(width,width*aspect);
        // Same quintic ease as the Quit sign, mirrored across the top edge.
        float eased = visibility*visibility*visibility*(visibility*(visibility*6-15)+10);
        bar.anchoredPosition = new Vector2(padding,
            Mathf.Lerp(bar.sizeDelta.y+padding+16,-padding,eased));
        opacity.alpha = eased;
        if (runtimeMaterial) runtimeMaterial.SetFloat("_PixelSize", GamePixelGridSettings.ScreenPixelSize);
    }

    private void OnDisable()
    {
        if (root) root.gameObject.SetActive(false);
        Release(root ? root.gameObject : null);
        Release(runtimeMaterial);
        Release(croppedFrame);
        root = bar = fillRect = null;
        fill = null;
        runtimeMaterial = null;
        croppedFrame = null;
        observedPlayer = null;
        opacity = null;
    }

    private void Release(Object item)
    {
        if (!item) return;
        if (Application.isPlaying) Destroy(item);
        else DestroyImmediate(item);
    }
}
