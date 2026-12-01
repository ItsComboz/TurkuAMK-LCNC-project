using TMPro;
using UnityEngine;
using UnityEngine.Rendering;

[DisallowMultipleComponent]
public sealed class ItemPreviewSign : MonoBehaviour
{
    [SerializeField] private SpriteRenderer background;
    [SerializeField] private TextMeshPro titleText;
    [SerializeField] private TextMeshPro effectText;
    [SerializeField] private Color backgroundColor = new Color(0.08f, 0.08f, 0.1f, 0.99f);
    [SerializeField] private Color titleColor = Color.white;
    [SerializeField] private Color effectColor = new Color(0.9f, 0.9f, 0.9f, 1f);
    [Header("Whole tooltip above world artwork, below screen-space HUD")]
    [SerializeField, Range(32002, 32760)] private int sortingOrder = 32500;

    private static Sprite defaultSprite;
    private bool visualsCreated;
    private Vector2 currentFootprint;

    private void Awake()
    {
        EnsureVisuals();
    }

    private void OnEnable() => EnsureVisuals();

    public void SetContent(
        string itemName,
        string effects,
        Vector2 footprint,
        float titleFontSize,
        float titleMinFontSize,
        float effectFontSize,
        float effectMinFontSize)
    {
        EnsureVisuals();
        currentFootprint = new Vector2(Mathf.Max(0.1f, footprint.x), Mathf.Max(0.1f, footprint.y));
        background.size = currentFootprint;
        titleText.text = itemName;
        effectText.text = effects;
        titleText.fontSizeMax = Mathf.Max(0.1f, titleFontSize);
        titleText.fontSizeMin = Mathf.Clamp(titleMinFontSize, 0.1f, titleText.fontSizeMax);
        titleText.fontSize = titleText.fontSizeMax;
        effectText.fontSizeMax = Mathf.Max(0.1f, effectFontSize);
        effectText.fontSizeMin = Mathf.Clamp(effectMinFontSize, 0.1f, effectText.fontSizeMax);
        effectText.fontSize = effectText.fontSizeMax;
        titleText.color = titleColor;
        effectText.color = effectColor;
        titleText.rectTransform.sizeDelta = new Vector2(
            Mathf.Max(0.1f, currentFootprint.x - 0.2f),
            currentFootprint.y * 0.35f);
        titleText.rectTransform.localPosition = new Vector3(0f, currentFootprint.y * 0.28f, -0.02f);
        effectText.rectTransform.sizeDelta = new Vector2(
            Mathf.Max(0.1f, currentFootprint.x - 0.2f),
            currentFootprint.y * 0.62f);
        effectText.rectTransform.localPosition = new Vector3(0f, -currentFootprint.y * 0.14f, -0.02f);
    }

    private void EnsureVisuals()
    {
        if (visualsCreated)
        {
            return;
        }

        if (background == null || background.transform == transform)
        {
            var oldRootPanel = background ? background : GetComponent<SpriteRenderer>();
            if (oldRootPanel) oldRootPanel.enabled = false;
            var panel = new GameObject("Panel", typeof(SpriteRenderer));
            panel.transform.SetParent(transform, false);
            background = panel.GetComponent<SpriteRenderer>();
        }

        if (defaultSprite == null)
        {
            defaultSprite = Sprite.Create(
                Texture2D.whiteTexture,
                new Rect(0f, 0f, 1f, 1f),
                new Vector2(0.5f, 0.5f),
                1f, 0, SpriteMeshType.FullRect);
        }

        // Keep the panel, text and TMP submeshes in one high-priority group.
        // ActorDepthSorting owns world actors only; it must never reorder UI.
        var group = GetComponent<SortingGroup>();
        if (!group) group = gameObject.AddComponent<SortingGroup>();
        group.sortingOrder = sortingOrder;
        background.sprite = defaultSprite;
        background.drawMode = SpriteDrawMode.Sliced;
        background.color = backgroundColor;
        background.sortingOrder = 0;

        titleText = CreateText("Item Name", titleText, 1);
        effectText = CreateText("Item Effects", effectText, 1);
        titleText.fontStyle = FontStyles.Bold;
        titleText.alignment = TextAlignmentOptions.Center;
        titleText.enableAutoSizing = true;
        effectText.alignment = TextAlignmentOptions.Center;
        effectText.enableAutoSizing = true;
        effectText.textWrappingMode = TextWrappingModes.Normal;
        visualsCreated = true;
    }

    private TextMeshPro CreateText(string objectName, TextMeshPro existing, int sortingOrder)
    {
        if (existing == null)
        {
            var textObject = new GameObject(
                objectName,
                typeof(RectTransform),
                typeof(MeshRenderer),
                typeof(TextMeshPro));
            textObject.transform.SetParent(transform, false);
            existing = textObject.GetComponent<TextMeshPro>();
        }

        existing.font = TMP_Settings.defaultFontAsset;
        if (existing.font == null)
        {
            Debug.LogError("TextMeshPro has no default font asset. Import TMP Essential Resources.", this);
        }

        existing.GetComponent<MeshRenderer>().sortingOrder = sortingOrder;
        return existing;
    }
}
