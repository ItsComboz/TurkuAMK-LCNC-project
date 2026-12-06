using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

/// <summary>A responsive exit control above stage graphics and the stage entrance title.</summary>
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

    private RectTransform root, buttonRect;
    private Button button;
    private CanvasGroup opacity;
    private Material runtimeMaterial;
    private double enteredAt;

    public RectTransform FrameRect => buttonRect;

    /// <summary>Resting control footprint, including its edge margin, in screen pixels.</summary>
    public Vector2 OccupiedScreenSize => buttonRect
        ? (buttonRect.rect.size+Vector2.one*Mathf.Abs(buttonRect.anchoredPosition.x))*GetComponent<Canvas>().rootCanvas.scaleFactor
        : Vector2.zero;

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
        GameUIInput.Ensure(eventObject.GetComponent<EventSystem>());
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
        float width = Mathf.Max(1, Mathf.Min(buttonWidth, available.x * .3f,
            available.y * .17f * quitSprite.rect.width / quitSprite.rect.height));
        float height = width * quitSprite.rect.height / quitSprite.rect.width;
        float padding = Mathf.Min(edgePadding, Mathf.Min(available.x, available.y) * .04f);
        buttonRect.sizeDelta = new Vector2(width, height);
        buttonRect.anchoredPosition = new Vector2(-padding,
            Mathf.Lerp(-height - padding - 16, padding, eased));
        opacity.alpha = eased;
        opacity.interactable = opacity.blocksRaycasts = button.interactable = progress >= 1 && !transitioning;
        if (runtimeMaterial)
            runtimeMaterial.SetFloat("_PixelSize", GamePixelGridSettings.ScreenPixelSize);
    }

    public void ReturnToMainMenu()
    {
        if (!Application.isPlaying || !button || !button.IsInteractable() || SceneTransition.IsTransitioning) return;
        MenuButtonClickSound.Play(clickSound, clickVolume);
        var network = HorsingAround.Networking.NetworkManager.Instance;
        if (network) { network.Lobby.ReturnToLobby(transitionBlurShader); return; }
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
