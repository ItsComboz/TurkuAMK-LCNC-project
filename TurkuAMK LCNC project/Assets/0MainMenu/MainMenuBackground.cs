using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Events;
using UnityEngine.EventSystems;

/// <summary>Original-pixel artwork on one fitted surface; all motion uses source pixels.</summary>
[ExecuteAlways, DisallowMultipleComponent, RequireComponent(typeof(Canvas), typeof(GraphicRaycaster))]
public sealed class MainMenuBackground : MonoBehaviour
{
    [SerializeField] private Sprite background;
    [SerializeField] private Sprite restoration;
    [SerializeField] private Sprite cloudForeground;
    [SerializeField] private TextAsset layout;
    [SerializeField] private Sprite[] layerSprites;
    [SerializeField] private Sprite smoke;
    [SerializeField] private Sprite glow;
    [SerializeField] private Sprite logo;
    [SerializeField, Min(1)] private float logoWidth = 920;
    [SerializeField, Min(0)] private float logoTopMargin;
    [Header("Menu buttons")]
    [SerializeField] private Sprite singlePlayerButtonSprite;
    [SerializeField] private Sprite coOpButtonSprite;
    [Header("P2P setup artwork")]
    [SerializeField] private Sprite p2pTitle;
    [SerializeField] private Sprite createOfferSprite;
    [SerializeField] private Sprite acceptOfferSprite;
    [SerializeField] private Sprite returnButtonSprite;
    [SerializeField] private EventSystem eventSystem;
    [SerializeField, Min(1)] private float buttonWidth = 560;
    [SerializeField, Min(0)] private float buttonGap = 28;
    [SerializeField] private AudioClip buttonClickSound;
    [SerializeField] private AudioClip woodButtonClickSound;
    [SerializeField, Range(0, 1)] private float buttonClickVolume = .4f;
    [SerializeField, Range(0, 1)] private float woodButtonClickVolume = .55f;
    [Header("Click events")]
    [SerializeField] private UnityEvent onSinglePlayerClicked = new UnityEvent();
    [SerializeField] private UnityEvent onCoOpClicked = new UnityEvent();

    public UnityEvent SinglePlayerClicked => onSinglePlayerClicked;
    public UnityEvent CoOpClicked => onCoOpClicked;
    public bool IsP2PVisible { get; private set; }

    public void SetMenuInputEnabled(bool enabled)
    {
        if (!contentRoot) return;
        var group = contentRoot.GetComponent<CanvasGroup>();
        if (!group) group = contentRoot.gameObject.AddComponent<CanvasGroup>();
        group.interactable = group.blocksRaycasts = enabled;
    }

    [Header("Pixel-art rendering")]
    [SerializeField] private Material pixelArtMaterial;
    [SerializeField, Range(1, 12)] private float pixelSize = 4;

    [Header("Ambient animation")]
    [SerializeField, Range(0f, 1f)] private float motionStrength = 1f;
    [SerializeField] private bool previewInEditor;

    [Header("Generator audio (saved outside generated layers)")]
    [SerializeField] private AudioSource generatorAudio;

    [Serializable]
    private sealed class Layout
    {
        public float width;
        public float height;
        public Layer[] layers;
    }

    [Serializable]
    private sealed class Layer
    {
        public string name;
        public float x, y, width, height;
        public int kind;
    }

    private sealed class MovingLayer
    {
        public RectTransform rect;
        public MainMenuLayerImage image;
        public Vector2 origin;
        public int kind;
        public double period;
    }

    private sealed class Particle
    {
        public Image image;
        public Vector2 origin, travel;
        public float life, phase, opacity;
    }

    private RectTransform generatedRoot, artwork, contentRoot;
    private RectTransform generatorVisual;
    private Image logoImage;
    private MainMenuLogoIntro logoIntro;
    private Button singlePlayerButton, coOpButton;
    private MainMenuLogoIntro singlePlayerIntro, coOpIntro;
    private Button returnButton;
    private MainMenuLogoIntro returnIntro;
    private Layout definition;
    private Material runtimePixelMaterial;
    private static readonly int PixelSizeId = Shader.PropertyToID("_PixelSize");
    private readonly List<MovingLayer> moving = new List<MovingLayer>();
    private readonly List<Particle> particles = new List<Particle>();
    private readonly List<Image> lights = new List<Image>();

    private void OnEnable()
    {
        Rebuild();
#if UNITY_EDITOR
        UnityEditor.EditorApplication.update += EditorTick;
#endif
    }

    private void OnDisable()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.update -= EditorTick;
#endif
        Clear();
    }

#if UNITY_EDITOR
    private void EditorTick()
    {
        if (!Application.isPlaying && previewInEditor && this != null)
        {
            Tick(UnityEditor.EditorApplication.timeSinceStartup);
            UnityEditor.EditorApplication.QueuePlayerLoopUpdate();
        }
    }
#endif

    [ContextMenu("Rebuild background preview")]
    public void Rebuild()
    {
        Clear();
        if (!background || !restoration || !layout) return;
        definition = JsonUtility.FromJson<Layout>(layout.text);
        if (definition == null || definition.width <= 0 || definition.height <= 0 ||
            definition.layers == null || layerSprites == null ||
            definition.layers.Length != layerSprites.Length)
        {
            Debug.LogError("Main menu artwork and layer layout do not match.", this);
            return;
        }

        if (pixelArtMaterial)
            runtimePixelMaterial = new Material(pixelArtMaterial) { hideFlags = HideFlags.HideAndDontSave };
        generatedRoot = Rect("Background layers (generated)", transform);
        generatedRoot.SetAsFirstSibling();
        generatedRoot.gameObject.hideFlags = HideFlags.DontSave;
        generatedRoot.anchorMin = Vector2.zero;
        generatedRoot.anchorMax = Vector2.one;
        generatedRoot.sizeDelta = Vector2.zero;
        var matte = generatedRoot.gameObject.AddComponent<Image>();
        matte.color = new Color32(24, 33, 43, 255);
        matte.raycastTarget = false;
        matte.material = runtimePixelMaterial;

        artwork = Rect("Artwork - preserve complete composition", generatedRoot);
        artwork.sizeDelta = new Vector2(definition.width, definition.height);
        artwork.gameObject.AddComponent<RectMask2D>();
        AddImage("Original background", background, 0, 0, definition.width, definition.height);
        AddImage("Restoration behind moving silhouettes", restoration, 0, 0, definition.width, definition.height);

        for (int i = 0; i < definition.layers.Length; i++)
        {
            Layer layer = definition.layers[i];
            AddLayer(layer, layerSprites[i], 0);
            if (layer.kind == 1) AddLayer(layer, layerSprites[i], -definition.width);
        }

        // The original treetops, rebar and crane always stay in front of clouds.
        if (cloudForeground)
            AddImage("Foreground above clouds", cloudForeground, 0, 0,
                definition.width, cloudForeground.rect.height);

        AddSmoke(new Vector2(125, 516), 4, 9f, new Vector2(12, -54), 10, .11f);
        AddSmoke(new Vector2(656, 783), 3, 5.5f, new Vector2(12, -38), 8, .22f);
        AddLight("Cabin door light", new Vector2(1048, 436), 70);
        AddLight("Cabin roof light", new Vector2(1142, 321), 76);
        BuildMenuContent(false);
        Tick(0);
    }

    public void SetP2PVisible(bool visible)
    {
        IsP2PVisible = visible;
        if (!generatedRoot) return;
        ClearMenuContent();
        BuildMenuContent(true);
        Fit();
    }

    private void BuildMenuContent(bool settled)
    {
        contentRoot = Rect(IsP2PVisible ? "P2PSetupMenu" : "Main menu content", generatedRoot);
        contentRoot.anchorMin = Vector2.zero;
        contentRoot.anchorMax = Vector2.one;
        contentRoot.sizeDelta = Vector2.zero;
        AddLogo();
        AddButtons();
        if (settled)
            foreach (var intro in contentRoot.GetComponentsInChildren<MainMenuLogoIntro>()) intro.SetElapsedTime(2);
    }

    private void AddLayer(Layer layer, Sprite sprite, float copyOffset)
    {
        var image = AddImage(layer.name + (copyOffset == 0 ? "" : " wrap"), sprite,
            layer.x + copyOffset, layer.y, layer.width, layer.height, true) as MainMenuLayerImage;
        image.Configure(layer.kind, layer.x, layer.y);
        if (layer.kind == 3) generatorVisual = image.rectTransform;
        moving.Add(new MovingLayer
        {
            rect = image.rectTransform,
            image = image,
            origin = image.rectTransform.anchoredPosition,
            kind = layer.kind,
            period = layer.name == "cloud-left" ? 1800 : 2400
        });
    }

    private void AddSmoke(Vector2 origin, int count, float life, Vector2 travel, float size, float opacity)
    {
        for (int i = 0; i < count; i++)
            AddParticle("Exhaust " + origin.x + " " + i, smoke, origin, travel,
                life, i * life / count, size, opacity);
    }

    private void AddParticle(string particleName, Sprite sprite, Vector2 origin, Vector2 travel,
        float life, float phase, float size, float opacity)
    {
        if (!sprite) return;
        var image = AddImage(particleName, sprite, origin.x - size / 2, origin.y - size / 2, size, size);
        particles.Add(new Particle
        {
            image = image,
            origin = image.rectTransform.anchoredPosition,
            travel = new Vector2(travel.x, -travel.y),
            life = life,
            phase = phase,
            opacity = opacity
        });
    }

    private void AddLight(string lightName, Vector2 center, float size)
    {
        if (glow) lights.Add(AddImage(lightName, glow, center.x - size / 2, center.y - size / 2, size, size));
    }

    private void AddLogo()
    {
        Sprite titleSprite = IsP2PVisible ? p2pTitle : logo;
        if (!titleSprite) return;
        // The title follows the viewport, including portrait letterboxing.
        RectTransform rect = Rect(IsP2PVisible ? "P2P Setup Title" : "Horsing Around Logo", contentRoot);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, 1);
        logoImage = rect.gameObject.AddComponent<Image>();
        logoImage.sprite = titleSprite;
        logoImage.preserveAspect = true;
        logoImage.raycastTarget = false;
        logoImage.material = runtimePixelMaterial;
        logoIntro = rect.gameObject.AddComponent<MainMenuLogoIntro>();
    }

    private void AddButtons()
    {
        if (IsP2PVisible)
        {
            var setup = GetComponent<P2PSetupMenu>();
            singlePlayerButton = AddButton("Create Offer Button", createOfferSprite, setup.CreateOffer, out singlePlayerIntro);
            coOpButton = AddButton("Accept Offer Button", acceptOfferSprite, setup.AcceptOffer, out coOpIntro);
            returnButton = AddButton("Return Button", returnButtonSprite, setup.Back, out returnIntro,
                woodButtonClickSound, woodButtonClickVolume);
        }
        else
        {
            singlePlayerButton = AddButton("Single Player Button", singlePlayerButtonSprite,
                onSinglePlayerClicked.Invoke, out singlePlayerIntro);
            coOpButton = AddButton("Co-op Button", coOpButtonSprite,
                onCoOpClicked.Invoke, out coOpIntro);
        }
        if (singlePlayerButton && coOpButton)
        {
            singlePlayerButton.navigation = new Navigation
            {
                mode = Navigation.Mode.Explicit,
                selectOnDown = coOpButton,
                selectOnUp = returnButton ? returnButton : coOpButton
            };
            coOpButton.navigation = new Navigation
            {
                mode = Navigation.Mode.Explicit,
                selectOnDown = returnButton ? returnButton : singlePlayerButton,
                selectOnUp = singlePlayerButton
            };
            if (returnButton)
                returnButton.navigation = new Navigation
                {
                    mode = Navigation.Mode.Explicit,
                    selectOnDown = singlePlayerButton,
                    selectOnUp = coOpButton
                };
        }
        if (Application.isPlaying && eventSystem && singlePlayerButton)
        {
            eventSystem.firstSelectedGameObject = singlePlayerButton.gameObject;
            if (EventSystem.current == eventSystem && !eventSystem.currentSelectedGameObject)
                eventSystem.SetSelectedGameObject(singlePlayerButton.gameObject);
        }
    }

    private Button AddButton(string buttonName, Sprite sprite, UnityAction clicked, out MainMenuLogoIntro intro,
        AudioClip clickSound = null, float clickVolume = -1)
    {
        intro = null;
        if (!sprite) return null;
        RectTransform root = Rect(buttonName, contentRoot);
        var button = root.gameObject.AddComponent<Button>();
        button.transition = Selectable.Transition.None;
        RectTransform visual = Rect("Artwork", root);
        visual.anchorMin = Vector2.zero;
        visual.anchorMax = Vector2.one;
        visual.sizeDelta = Vector2.zero;
        var image = visual.gameObject.AddComponent<Image>();
        image.sprite = sprite;
        image.preserveAspect = true;
        image.raycastTarget = true;
        image.material = runtimePixelMaterial;
        button.targetGraphic = image;
        button.onClick.AddListener(() =>
        {
            if (Application.isPlaying && SceneTransition.IsTransitioning) return;
            MenuButtonClickSound.Play(clickSound ? clickSound : buttonClickSound,
                clickVolume >= 0 ? clickVolume : buttonClickVolume);
            clicked.Invoke();
        });
        root.gameObject.AddComponent<MainMenuButtonHover>().Configure(visual);
        intro = root.gameObject.AddComponent<MainMenuLogoIntro>();
        intro.SetInteractiveOnComplete(true);
        return button;
    }

    private Image AddImage(string imageName, Sprite sprite, float x, float y, float width, float height,
        bool deformable = false)
    {
        RectTransform rect = Rect(imageName, artwork);
        rect.sizeDelta = new Vector2(width, height);
        rect.anchoredPosition = new Vector2(x + width / 2 - definition.width / 2,
            definition.height / 2 - y - height / 2);
        Image image = deformable ? rect.gameObject.AddComponent<MainMenuLayerImage>() : rect.gameObject.AddComponent<Image>();
        image.sprite = sprite;
        image.raycastTarget = false;
        image.material = runtimePixelMaterial;
        return image;
    }

    private static RectTransform Rect(string objectName, Transform parent)
    {
        var rect = new GameObject(objectName, typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.gameObject.layer = parent.gameObject.layer;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f);
        return rect;
    }

    private void LateUpdate()
    {
        if (Application.isPlaying) Tick(Time.unscaledTimeAsDouble);
        else Fit();
    }

    private void Fit()
    {
        if (!artwork || definition == null) return;
        Vector2 available = ((RectTransform)transform).rect.size;
        float scale = Mathf.Min(available.x / definition.width, available.y / definition.height);
        artwork.localScale = Vector3.one * Mathf.Max(0, scale);
        // Audio lives on a saved scene object, so rebuilding visuals never deletes
        // its component/settings or restarts the running loop.
        if (generatorAudio && generatorVisual)
            generatorAudio.transform.position = generatorVisual.position;
        if (runtimePixelMaterial)
            runtimePixelMaterial.SetFloat(PixelSizeId, Mathf.Max(1, Mathf.Round(pixelSize * GetComponent<Canvas>().scaleFactor)));
        if (logoImage && logoIntro)
        {
            Rect safe = Screen.safeArea;
            float safeWidth = Screen.width > 0 ? safe.width / Screen.width : 1;
            float safeCenter = Screen.width > 0 ? safe.center.x / Screen.width - .5f : 0;
            float safeTop = Screen.height > 0 ? (Screen.height - safe.yMax) / Screen.height : 0;
            float width = Mathf.Max(1, Mathf.Min(logoWidth, Mathf.Min(available.x * safeWidth * .8f, available.y * .9f)));
            logoImage.rectTransform.sizeDelta = new Vector2(width, width * logoImage.sprite.rect.height / logoImage.sprite.rect.width);
            logoIntro.SetTargetPosition(new Vector2(available.x * safeCenter, -logoTopMargin - available.y * safeTop));
        }
        FitButtons(available);
    }

    private void FitButtons(Vector2 available)
    {
        if (!singlePlayerButton || !coOpButton) return;
        Rect safe = Screen.safeArea;
        float safeWidth = Screen.width > 0 ? safe.width / Screen.width : 1;
        float safeHeight = Screen.height > 0 ? safe.height / Screen.height : 1;
        Vector2 center = new Vector2(
            Screen.width > 0 ? available.x * (safe.center.x / Screen.width - .5f) : 0,
            Screen.height > 0 ? available.y * (safe.center.y / Screen.height - .5f) : 0);
        float width = Mathf.Min(buttonWidth, available.x * safeWidth * .72f);
        Sprite firstSprite = IsP2PVisible ? createOfferSprite : singlePlayerButtonSprite;
        Sprite secondSprite = IsP2PVisible ? acceptOfferSprite : coOpButtonSprite;
        float firstRatio = firstSprite.rect.height / firstSprite.rect.width;
        float secondRatio = secondSprite.rect.height / secondSprite.rect.width;
        float returnRatio = returnButton ? returnButtonSprite.rect.height / returnButtonSprite.rect.width : 0;
        float gap = Mathf.Min(buttonGap, available.y * safeHeight * .035f);
        float gaps = returnButton ? gap * 2 : gap;
        width = Mathf.Max(1, Mathf.Min(width, (available.y * safeHeight * (returnButton ? .55f : .4f) - gaps) /
            (firstRatio + secondRatio + returnRatio)));
        float firstHeight = width * firstRatio;
        float secondHeight = width * secondRatio;
        ((RectTransform)singlePlayerButton.transform).sizeDelta = new Vector2(width, firstHeight);
        ((RectTransform)coOpButton.transform).sizeDelta = new Vector2(width, secondHeight);
        float returnHeight = width * returnRatio;
        float top = (firstHeight + secondHeight + returnHeight + gaps) / 2;
        singlePlayerIntro.SetTargetPosition(center + Vector2.up * (top - firstHeight / 2));
        coOpIntro.SetTargetPosition(center + Vector2.up * (top - firstHeight - gap - secondHeight / 2));
        if (returnButton)
        {
            ((RectTransform)returnButton.transform).sizeDelta = new Vector2(width, returnHeight);
            returnIntro.SetTargetPosition(center - Vector2.up * (top - returnHeight / 2));
        }
    }

    /// <summary>Absolute time makes wrapping and particle lifetimes independent of frame rate.</summary>
    public void Tick(double seconds)
    {
        if (!artwork) return;
        Fit();
        double t = seconds;
        foreach (MovingLayer layer in moving)
        {
            Vector2 offset = Vector2.zero;
            if (layer.kind == 1)
                offset.x = (float)(((t * motionStrength) % layer.period) / layer.period) * definition.width;
            // Local mesh motion keeps character/machine silhouettes on their original pixels.
            layer.rect.anchoredPosition = layer.origin + offset;
            layer.image.SetMotion(t, motionStrength);
        }
        foreach (Particle particle in particles)
        {
            float age = (float)((t + particle.phase) % particle.life) / particle.life;
            float fade = Mathf.SmoothStep(0, 1, Mathf.Min(age / .2f, (1 - age) / .2f));
            Color color = particle.image.color;
            color.a = fade * particle.opacity * motionStrength;
            particle.image.color = color;
            particle.image.rectTransform.anchoredPosition = particle.origin + particle.travel * age;
            float scale = 1 + age;
            particle.image.rectTransform.localScale = new Vector3(scale, scale, 1);
        }
        for (int i = 0; i < lights.Count; i++)
            lights[i].color = new Color(1, .75f, .35f, .022f * motionStrength *
                (.5f + .5f * Wave(t + i * 2.3, 9.4)));
    }

    private static float Wave(double time, double period) => (float)Math.Sin(time * Math.PI * 2 / period);

    private void Clear()
    {
        ClearMenuContent();
        moving.Clear(); particles.Clear(); lights.Clear();
        if (generatedRoot)
        {
            if (Application.isPlaying && eventSystem)
            {
                if (eventSystem.currentSelectedGameObject && eventSystem.currentSelectedGameObject.transform.IsChildOf(generatedRoot))
                    eventSystem.SetSelectedGameObject(null);
                if (eventSystem.firstSelectedGameObject && eventSystem.firstSelectedGameObject.transform.IsChildOf(generatedRoot))
                    eventSystem.firstSelectedGameObject = null;
            }
            generatedRoot.gameObject.SetActive(false);
            if (Application.isPlaying) Destroy(generatedRoot.gameObject);
            else DestroyImmediate(generatedRoot.gameObject);
        }
        generatedRoot = artwork = null;
        generatorVisual = null;
        if (runtimePixelMaterial)
        {
            if (Application.isPlaying) Destroy(runtimePixelMaterial);
            else DestroyImmediate(runtimePixelMaterial);
        }
        runtimePixelMaterial = null;
        logoImage = null;
        logoIntro = null;
        singlePlayerButton = coOpButton = null;
        singlePlayerIntro = coOpIntro = null;
    }

    private void ClearMenuContent()
    {
        if (contentRoot)
        {
            if (eventSystem)
            {
                if (eventSystem.currentSelectedGameObject && eventSystem.currentSelectedGameObject.transform.IsChildOf(contentRoot))
                    eventSystem.SetSelectedGameObject(null);
                if (eventSystem.firstSelectedGameObject && eventSystem.firstSelectedGameObject.transform.IsChildOf(contentRoot))
                    eventSystem.firstSelectedGameObject = null;
            }
            contentRoot.gameObject.SetActive(false);
            if (Application.isPlaying) Destroy(contentRoot.gameObject);
            else DestroyImmediate(contentRoot.gameObject);
        }
        contentRoot = null;
        logoImage = null;
        logoIntro = null;
        singlePlayerButton = coOpButton = returnButton = null;
        singlePlayerIntro = coOpIntro = returnIntro = null;
    }
}
