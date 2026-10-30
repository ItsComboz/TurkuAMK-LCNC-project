using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Original-pixel artwork on one fitted surface; all motion uses source pixels.</summary>
[ExecuteAlways, DisallowMultipleComponent, RequireComponent(typeof(Canvas))]
public sealed class MainMenuBackground : MonoBehaviour
{
    [SerializeField] private Sprite background;
    [SerializeField] private Sprite restoration;
    [SerializeField] private TextAsset layout;
    [SerializeField] private Sprite[] layerSprites;
    [SerializeField] private Sprite smoke;
    [SerializeField] private Sprite dust;
    [SerializeField] private Sprite glow;
    [SerializeField, Range(0f, 1f)] private float motionStrength = 1f;
    [SerializeField] private bool previewInEditor;

    [Serializable] private sealed class Layout
    {
        public float width;
        public float height;
        public Layer[] layers;
    }

    [Serializable] private sealed class Layer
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
        public bool isSmoke;
    }

    private RectTransform generatedRoot, artwork;
    private Layout definition;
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

        generatedRoot = Rect("Background layers (generated)", transform);
        generatedRoot.gameObject.hideFlags = HideFlags.DontSave;
        generatedRoot.anchorMin = Vector2.zero;
        generatedRoot.anchorMax = Vector2.one;
        generatedRoot.sizeDelta = Vector2.zero;
        var matte = generatedRoot.gameObject.AddComponent<Image>();
        matte.color = new Color32(24, 33, 43, 255);
        matte.raycastTarget = false;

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

        AddSmoke(new Vector2(125, 516), 4, 9f, new Vector2(12, -54), 10, .11f);
        AddSmoke(new Vector2(665, 805), 3, 7f, new Vector2(9, -30), 6, .09f);
        for (int i = 0; i < 16; i++)
            AddParticle("Dust " + i, dust, new Vector2(44 + i * 97 % 1570, 530 + i * 67 % 330),
                new Vector2(35, -18), 22 + i % 7, i * 1.7f, 2, .14f, false);
        AddLight("Cabin door light", new Vector2(1048, 436), 70);
        AddLight("Cabin roof light", new Vector2(1142, 321), 76);
        Tick(0);
    }

    private void AddLayer(Layer layer, Sprite sprite, float copyOffset)
    {
        var image = AddImage(layer.name + (copyOffset == 0 ? "" : " wrap"), sprite,
            layer.x + copyOffset, layer.y, layer.width, layer.height, true) as MainMenuLayerImage;
        image.Configure(layer.kind, layer.x, layer.y);
        moving.Add(new MovingLayer { rect = image.rectTransform, image = image,
            origin = image.rectTransform.anchoredPosition, kind = layer.kind,
            period = layer.name == "cloud-left" ? 1800 : 2400 });
    }

    private void AddSmoke(Vector2 origin, int count, float life, Vector2 travel, float size, float opacity)
    {
        for (int i = 0; i < count; i++)
            AddParticle("Exhaust " + origin.x + " " + i, smoke, origin, travel,
                life, i * life / count, size, opacity, true);
    }

    private void AddParticle(string particleName, Sprite sprite, Vector2 origin, Vector2 travel,
        float life, float phase, float size, float opacity, bool isSmoke)
    {
        if (!sprite) return;
        var image = AddImage(particleName, sprite, origin.x - size / 2, origin.y - size / 2, size, size);
        particles.Add(new Particle { image = image, origin = image.rectTransform.anchoredPosition,
            travel = new Vector2(travel.x, -travel.y), life = life, phase = phase,
            opacity = opacity, isSmoke = isSmoke });
    }

    private void AddLight(string lightName, Vector2 center, float size)
    {
        if (glow) lights.Add(AddImage(lightName, glow, center.x - size / 2, center.y - size / 2, size, size));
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
        return image;
    }

    private static RectTransform Rect(string objectName, Transform parent)
    {
        var rect = new GameObject(objectName, typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(parent, false);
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
            else if (layer.kind == 2)
                offset = new Vector2(.18f * Wave(t, 5.6), .25f * Wave(t, 5.6)) * motionStrength;
            else if (layer.kind == 3)
                offset = new Vector2(.18f * Wave(t, .18), .22f * Wave(t, .09)) * motionStrength;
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
            float scale = particle.isSmoke ? 1 + Mathf.Floor(age * 4) * .25f : 1;
            particle.image.rectTransform.localScale = new Vector3(scale, scale, 1);
        }
        for (int i = 0; i < lights.Count; i++)
            lights[i].color = new Color(1, .75f, .35f, .022f * motionStrength *
                (.5f + .5f * Wave(t + i * 2.3, 9.4)));
    }

    private static float Wave(double time, double period) => (float)Math.Sin(time * Math.PI * 2 / period);

    private void Clear()
    {
        moving.Clear(); particles.Clear(); lights.Clear();
        if (generatedRoot)
        {
            generatedRoot.gameObject.SetActive(false);
            if (Application.isPlaying) Destroy(generatedRoot.gameObject);
            else DestroyImmediate(generatedRoot.gameObject);
        }
        generatedRoot = artwork = null;
    }
}
