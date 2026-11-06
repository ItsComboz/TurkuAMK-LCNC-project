using UnityEngine;

/// <summary>Per-renderer blur dissolve using the existing corpse material; never edits a shared material.</summary>
[DisallowMultipleComponent]
public sealed class SpriteBlurFade : MonoBehaviour
{
    [SerializeField] private SpriteRenderer spriteRenderer;
    [SerializeField] private Material fadeMaterial;
    [SerializeField, Range(0, 3)] private float blurPixels = 2.5f;

    public float Progress { get; private set; }
    private Material originalMaterial;
    private Color originalColor;
    private Sprite originalSprite, fullRect;
    private MaterialPropertyBlock properties;
    private bool begun;
    private static readonly int MainTex = Shader.PropertyToID("_MainTex");
    private static readonly int TexelSize = Shader.PropertyToID("_MainTex_TexelSize");
    private static readonly int Blur = Shader.PropertyToID("_DeathBlur");
    private static readonly int Fade = Shader.PropertyToID("_DeathFade");

    public void Begin(SpriteRenderer renderer, Material material, float radius)
    {
        if (begun || !renderer || !renderer.sprite) return;
        begun = true;
        spriteRenderer = renderer;
        fadeMaterial = material;
        blurPixels = Mathf.Clamp(radius, 0, 3);
        originalMaterial = renderer.sharedMaterial;
        originalColor = renderer.color;
        originalSprite = renderer.sprite;
        properties = new MaterialPropertyBlock();
        if (fadeMaterial)
        {
            // Transparent pixels around the silhouette must remain in the mesh,
            // otherwise an expanding blur is cut off at the original contour.
            fullRect = Sprite.Create(originalSprite.texture, originalSprite.rect,
                originalSprite.pivot / originalSprite.rect.size, originalSprite.pixelsPerUnit, 0, SpriteMeshType.FullRect);
            fullRect.hideFlags = HideFlags.HideAndDontSave;
            renderer.sprite = fullRect;
            renderer.sharedMaterial = fadeMaterial;
        }
        SetProgress(0);
    }

    public void SetProgress(float value)
    {
        if (!begun || !spriteRenderer) return;
        Progress = Mathf.Clamp01(value);
        float eased = Mathf.SmoothStep(0, 1, Progress);
        if (!fadeMaterial)
        {
            Color color = originalColor; color.a *= 1 - eased;
            spriteRenderer.color = color;
            return;
        }
        spriteRenderer.GetPropertyBlock(properties);
        var texture = spriteRenderer.sprite.texture;
        properties.SetTexture(MainTex, texture);
        properties.SetVector(TexelSize, new Vector4(1f / texture.width, 1f / texture.height, texture.width, texture.height));
        properties.SetFloat(Blur, blurPixels * eased);
        properties.SetFloat(Fade, 1 - eased);
        spriteRenderer.SetPropertyBlock(properties);
    }

    private void OnDestroy()
    {
        if (spriteRenderer && begun)
        {
            spriteRenderer.sharedMaterial = originalMaterial;
            spriteRenderer.sprite = originalSprite;
            spriteRenderer.color = originalColor;
            spriteRenderer.SetPropertyBlock(null);
        }
        if (fullRect) Destroy(fullRect);
    }
}
