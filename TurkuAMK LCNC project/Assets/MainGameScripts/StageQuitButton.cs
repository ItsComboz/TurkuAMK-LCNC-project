using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

/// <summary>A safe-area-aware exit control above stage graphics and the stage entrance title.</summary>
[ExecuteAlways, DisallowMultipleComponent, RequireComponent(typeof(Canvas))]
public sealed class StageQuitButton : MonoBehaviour
{
    [SerializeField] private Sprite quitSprite;
    [SerializeField] private Shader transitionBlurShader;
    [SerializeField] private Material pixelArtMaterial;
    [SerializeField] private AudioClip clickSound;
    [SerializeField, Range(0, 1)] private float clickVolume = .55f;
    [SerializeField, Min(1)] private float buttonWidth = 240;
    [SerializeField, Min(0)] private float edgePadding = 32;
    [SerializeField, Min(.01f)] private float entranceDuration = .5f;
    [SerializeField, Range(1, 12)] private float pixelSize = 2;

    private RectTransform root, buttonRect;
    private Button button;
    private CanvasGroup opacity;
    private Material runtimeMaterial;
    private double enteredAt;

    private void OnEnable()
    {
        if (!quitSprite) return;
        enteredAt = -1;
        root = new GameObject("Stage controls (generated)", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster))
            .GetComponent<RectTransform>();
        root.gameObject.hideFlags = HideFlags.DontSave;
        root.SetParent(transform, false);
        root.gameObject.layer = gameObject.layer;
        root.anchorMin = Vector2.zero;
        root.anchorMax = Vector2.one;
        root.sizeDelta = Vector2.zero;
        var canvas = root.GetComponent<Canvas>();
        canvas.overrideSorting = true;
        canvas.sortingOrder = short.MaxValue - 1;

        buttonRect = new GameObject("Quit Button", typeof(RectTransform), typeof(Button), typeof(CanvasGroup)).GetComponent<RectTransform>();
        buttonRect.SetParent(root, false);
        buttonRect.gameObject.layer = gameObject.layer;
        buttonRect.anchorMin = buttonRect.anchorMax = buttonRect.pivot = new Vector2(1, 0);
        opacity = buttonRect.GetComponent<CanvasGroup>();
        var artwork = new GameObject("Artwork", typeof(RectTransform), typeof(Image)).GetComponent<RectTransform>();
        artwork.SetParent(buttonRect, false);
        artwork.gameObject.layer = gameObject.layer;
        artwork.anchorMin = Vector2.zero;
        artwork.anchorMax = Vector2.one;
        artwork.sizeDelta = Vector2.zero;
        var image = artwork.GetComponent<Image>();
        image.sprite = quitSprite;
        image.preserveAspect = true;
        if (pixelArtMaterial)
        {
            runtimeMaterial = new Material(pixelArtMaterial) { hideFlags = HideFlags.HideAndDontSave };
            image.material = runtimeMaterial;
        }
        button = buttonRect.GetComponent<Button>();
        button.targetGraphic = image;
        button.transition = Selectable.Transition.None;
        button.onClick.AddListener(ReturnToMainMenu);
        buttonRect.gameObject.AddComponent<MainMenuButtonHover>().Configure(artwork);
        if (Application.isPlaying) EnsureEventSystem();
        LateUpdate();
    }

    private void EnsureEventSystem()
    {
        foreach (var events in FindObjectsByType<EventSystem>())
            if (events.isActiveAndEnabled) return;
        var eventObject = new GameObject("Stage EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
        eventObject.transform.SetParent(root, false);
    }

    private void LateUpdate()
    {
        if (!root || !buttonRect) return;
        root.SetAsLastSibling();
        bool transitioning = Application.isPlaying && SceneTransition.IsTransitioning;
        if (Application.isPlaying && enteredAt < 0 && !transitioning) enteredAt = Time.unscaledTimeAsDouble;
        float progress = Application.isPlaying ? enteredAt < 0 ? 0 :
            Mathf.Clamp01((float)(Time.unscaledTimeAsDouble - enteredAt) / entranceDuration) : 1;
        float eased = progress * progress * progress * (progress * (progress * 6 - 15) + 10);

        Vector2 available = ((RectTransform)transform).rect.size;
        Rect safe = Screen.safeArea;
        float safeWidth = Screen.width > 0 ? safe.width / Screen.width : 1;
        float safeHeight = Screen.height > 0 ? safe.height / Screen.height : 1;
        float rightInset = Screen.width > 0 ? available.x * (Screen.width - safe.xMax) / Screen.width : 0;
        float bottomInset = Screen.height > 0 ? available.y * safe.yMin / Screen.height : 0;
        float width = Mathf.Max(1, Mathf.Min(buttonWidth, available.x * safeWidth * .3f,
            available.y * safeHeight * .17f * quitSprite.rect.width / quitSprite.rect.height));
        float height = width * quitSprite.rect.height / quitSprite.rect.width;
        float padding = Mathf.Min(edgePadding, Mathf.Min(available.x * safeWidth, available.y * safeHeight) * .04f);
        buttonRect.sizeDelta = new Vector2(width, height);
        buttonRect.anchoredPosition = new Vector2(-rightInset - padding,
            Mathf.Lerp(-height - padding - 16, bottomInset + padding, eased));
        opacity.alpha = eased;
        opacity.interactable = opacity.blocksRaycasts = button.interactable = progress >= 1 && !transitioning;
        if (runtimeMaterial)
            runtimeMaterial.SetFloat("_PixelSize", Mathf.Max(1, Mathf.Round(pixelSize * GetComponent<Canvas>().scaleFactor)));
    }

    public void ReturnToMainMenu()
    {
        if (!Application.isPlaying || !button || !button.IsInteractable() || SceneTransition.IsTransitioning) return;
        MenuButtonClickSound.Play(clickSound, clickVolume);
        Time.timeScale = 1;
        SceneTransition.LoadScene(GameFlow.MainMenuScenePath, transitionBlurShader);
    }

    private void OnDisable()
    {
        if (root)
        {
            root.gameObject.SetActive(false);
            if (Application.isPlaying) Destroy(root.gameObject);
            else DestroyImmediate(root.gameObject);
        }
        if (runtimeMaterial)
        {
            if (Application.isPlaying) Destroy(runtimeMaterial);
            else DestroyImmediate(runtimeMaterial);
        }
        root = buttonRect = null;
        button = null;
        runtimeMaterial = null;
    }
}
