using UnityEngine;
using UnityEngine.Sprites;
using UnityEngine.UI;

/// <summary>A thin screen-space outline around pixelated UI artwork, with room outside the image quad.</summary>
[ExecuteAlways, DisallowMultipleComponent, RequireComponent(typeof(Image))]
public sealed class PixelArtOutline : BaseMeshEffect
{
    [SerializeField] private Material pixelArtMaterial;
    [SerializeField, Range(.5f, 3)] private float referenceWidth = 1;
    [SerializeField] private Color outlineColor = Color.black;

    private Material originalMaterial, runtimeMaterial;
    private Image image;
    private float previousPixelSize = -1, previousScale = -1;

    public void Configure(Material material, float width, Color color)
    {
        pixelArtMaterial = material;
        referenceWidth = width;
        outlineColor = color;
        RefreshMaterial();
    }

    protected override void OnEnable()
    {
        base.OnEnable();
        RefreshMaterial();
    }

    private void RefreshMaterial()
    {
        image = GetComponent<Image>();
        if (!image || !pixelArtMaterial) return;
        if (!runtimeMaterial)
        {
            originalMaterial = image.material;
            runtimeMaterial = new Material(pixelArtMaterial) { hideFlags = HideFlags.HideAndDontSave };
            image.material = runtimeMaterial;
        }
        UpdateMaterial();
        image.SetVerticesDirty();
    }

    private void LateUpdate()
    {
        if (!runtimeMaterial || !image) return;
        float size = GamePixelGridSettings.ScreenPixelSize;
        float scale = image.canvas ? image.canvas.scaleFactor : 1;
        UpdateMaterial();
        if (size != previousPixelSize || scale != previousScale)
        {
            previousPixelSize = size;
            previousScale = scale;
            image.SetVerticesDirty();
        }
    }

    private void UpdateMaterial()
    {
        if (!runtimeMaterial || !image) return;
        float size = GamePixelGridSettings.ScreenPixelSize;
        runtimeMaterial.SetFloat("_PixelSize", size);
        float scale = image.canvas ? image.canvas.scaleFactor : 1;
        runtimeMaterial.SetFloat("_OutlineWidth", Mathf.Max(1, Mathf.Round(referenceWidth * scale)));
        runtimeMaterial.SetColor("_OutlineColor", outlineColor);
        Vector4 uv = image.sprite ? DataUtility.GetOuterUV(image.sprite) : new Vector4(0, 0, 1, 1);
        runtimeMaterial.SetVector("_SpriteUVRect", new Vector4(Mathf.Min(uv.x, uv.z), Mathf.Min(uv.y, uv.w),
            Mathf.Max(uv.x, uv.z), Mathf.Max(uv.y, uv.w)));
    }

    public override void ModifyMesh(VertexHelper vertices)
    {
        if (!IsActive() || !runtimeMaterial || vertices.currentVertCount != 4) return;
        float scale = image.canvas ? image.canvas.scaleFactor : 1;
        float padding = (GamePixelGridSettings.ScreenPixelSize
            + Mathf.Max(1, Mathf.Round(referenceWidth * scale)) + 1) / Mathf.Max(.001f, scale);
        var minimum = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
        var maximum = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
        var uvMin = minimum;
        var uvMax = maximum;
        UIVertex vertex = default;
        for (int i = 0; i < 4; i++)
        {
            vertices.PopulateUIVertex(ref vertex, i);
            minimum = Vector2.Min(minimum, vertex.position);
            maximum = Vector2.Max(maximum, vertex.position);
            uvMin = Vector2.Min(uvMin, vertex.uv0);
            uvMax = Vector2.Max(uvMax, vertex.uv0);
        }
        Vector2 extent = maximum - minimum;
        if (extent.x <= .0001f || extent.y <= .0001f) return;
        Vector2 center = (minimum + maximum) * .5f;
        Vector2 uvCenter = (uvMin + uvMax) * .5f;
        Vector2 expansion = Vector2.one + new Vector2(2 * padding / extent.x, 2 * padding / extent.y);
        for (int i = 0; i < 4; i++)
        {
            vertices.PopulateUIVertex(ref vertex, i);
            vertex.position.x = center.x + (vertex.position.x - center.x) * expansion.x;
            vertex.position.y = center.y + (vertex.position.y - center.y) * expansion.y;
            vertex.uv0.x = uvCenter.x + (vertex.uv0.x - uvCenter.x) * expansion.x;
            vertex.uv0.y = uvCenter.y + (vertex.uv0.y - uvCenter.y) * expansion.y;
            vertices.SetUIVertex(vertex, i);
        }
    }

    protected override void OnDisable()
    {
        if (image && image.material == runtimeMaterial) image.material = originalMaterial;
        if (runtimeMaterial)
        {
            if (Application.isPlaying) Destroy(runtimeMaterial);
            else DestroyImmediate(runtimeMaterial);
        }
        runtimeMaterial = null;
        base.OnDisable();
    }
}
