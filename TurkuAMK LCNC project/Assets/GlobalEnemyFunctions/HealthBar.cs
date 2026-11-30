using UnityEngine;

[DisallowMultipleComponent]
public sealed class HealthBar : MonoBehaviour
{
    [Header("Appearance")]
    [SerializeField] private Vector2 size = new Vector2(.9f, .1f);
    [SerializeField] private Vector2 offset = new Vector2(0, 1.9f);
    [SerializeField] private Color backgroundColor = new Color(.12f, .04f, .04f, 1f);
    [SerializeField] private Color fillColor = Color.red;
    [SerializeField] private int backgroundSortingOrder = 1001;
    [SerializeField] private int fillSortingOrder = 1002;
    [Header("Animation")]
    [SerializeField, Min(.01f)] private float drainDuration = .2f;

    private IHealthBarSource healthSource;
    private Transform barTransform;
    private Transform fillTransform;
    private float displayedHealthRatio = 1f;
    private float targetHealthRatio = 1f;
    private float drainSpeed;
    private static Sprite solidSprite;

    private void Awake()
    {
        size.x = Mathf.Max(.01f, size.x);
        size.y = Mathf.Max(.01f, size.y);
        drainDuration = Mathf.Max(.01f, drainDuration);
        CreateVisuals();
    }

    private void OnEnable()
    {
        healthSource = FindHealthSource();
        if (healthSource == null)
        {
            Debug.LogError(
                $"{nameof(HealthBar)} on '{name}' requires a component implementing {nameof(IHealthBarSource)}.",
                this);
            return;
        }

        healthSource.HealthRatioChanged += OnHealthRatioChanged;
        displayedHealthRatio = Mathf.Clamp01(healthSource.HealthRatio);
        targetHealthRatio = displayedHealthRatio;
        UpdateFill();
    }

    private void Start()
    {
        // Health components initialize their current health in Awake. Refresh
        // once more after all Awake methods have run so the bar does not start
        // empty when its source initialized after this component.
        if (healthSource == null) return;

        displayedHealthRatio = Mathf.Clamp01(healthSource.HealthRatio);
        targetHealthRatio = displayedHealthRatio;
        UpdateFill();
    }

    private void OnDisable()
    {
        if (healthSource != null)
        {
            healthSource.HealthRatioChanged -= OnHealthRatioChanged;
            healthSource = null;
        }
    }

    private void Update()
    {
        if (healthSource == null) return;

        displayedHealthRatio = Mathf.SmoothDamp(
            displayedHealthRatio,
            targetHealthRatio,
            ref drainSpeed,
            drainDuration);
        UpdateFill();
    }

    private IHealthBarSource FindHealthSource()
    {
        MonoBehaviour[] components = GetComponents<MonoBehaviour>();
        foreach (MonoBehaviour component in components)
        {
            if (component is IHealthBarSource source) return source;
        }

        return null;
    }

    private void OnHealthRatioChanged(float healthRatio)
    {
        targetHealthRatio = Mathf.Clamp01(healthRatio);
    }

    private void CreateVisuals()
    {
        GameObject barObject = new GameObject("HealthBarVisual");
        barTransform = barObject.transform;
        barTransform.SetParent(transform, false);
        barTransform.localPosition = offset;
        barTransform.localRotation = Quaternion.identity;
        barTransform.localScale = Vector3.one;

        GameObject backgroundObject = new GameObject("Background");
        backgroundObject.transform.SetParent(barTransform, false);
        SpriteRenderer background = backgroundObject.AddComponent<SpriteRenderer>();
        background.sprite = GetSolidSprite();
        background.color = backgroundColor;
        background.sortingOrder = backgroundSortingOrder;
        backgroundObject.transform.localScale = new Vector3(size.x, size.y, 1f);

        GameObject fillObject = new GameObject("Fill");
        fillTransform = fillObject.transform;
        fillTransform.SetParent(barTransform, false);
        SpriteRenderer fill = fillObject.AddComponent<SpriteRenderer>();
        fill.sprite = GetSolidSprite();
        fill.color = fillColor;
        fill.sortingOrder = fillSortingOrder;
        UpdateFill();
    }

    private void UpdateFill()
    {
        float width = size.x * displayedHealthRatio;
        fillTransform.localScale = new Vector3(width, size.y, 1f);
        fillTransform.localPosition = new Vector3((width - size.x) * .5f, 0, 0);
    }

    private static Sprite GetSolidSprite()
    {
        if (solidSprite) return solidSprite;

        Texture2D texture = new Texture2D(1, 1, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Bilinear,
            hideFlags = HideFlags.HideAndDontSave
        };
        texture.SetPixel(0, 0, Color.white);
        texture.Apply();
        solidSprite = Sprite.Create(texture, new Rect(0, 0, 1, 1), new Vector2(.5f, .5f), 1f);
        solidSprite.hideFlags = HideFlags.HideAndDontSave;
        return solidSprite;
    }
}
