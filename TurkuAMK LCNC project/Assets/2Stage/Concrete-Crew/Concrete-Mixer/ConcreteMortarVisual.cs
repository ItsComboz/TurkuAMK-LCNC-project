using UnityEngine;

[RequireComponent(typeof(SpriteRenderer))]
public sealed class ConcreteMortarVisual : MonoBehaviour
{
    [SerializeField] private Color color = Color.white;
    [SerializeField, Min(.01f)] private float size = .5f;
    [SerializeField] private int sortingOrder = 5;

    private static Sprite circleSprite;

    private void Awake()
    {
        SpriteRenderer spriteRenderer = GetComponent<SpriteRenderer>();
        if (!spriteRenderer.sprite)
        {
            spriteRenderer.sprite = GetCircleSprite();
        }

        spriteRenderer.color = color;
        spriteRenderer.sortingOrder = sortingOrder;
        transform.localScale = Vector3.one * Mathf.Max(.01f, size);
    }

    private static Sprite GetCircleSprite()
    {
        if (circleSprite)
        {
            return circleSprite;
        }

        const int textureSize = 32;
        Texture2D texture = new Texture2D(textureSize, textureSize, TextureFormat.RGBA32, false)
        {
            name = "Concrete mortar circle",
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };
        Color[] pixels = new Color[textureSize * textureSize];
        Vector2 center = new Vector2((textureSize - 1) * .5f, (textureSize - 1) * .5f);
        float radius = textureSize * .48f;
        for (int y = 0; y < textureSize; y++)
        {
            for (int x = 0; x < textureSize; x++)
            {
                float distance = Vector2.Distance(new Vector2(x, y), center);
                pixels[y * textureSize + x] = Color.white;
                pixels[y * textureSize + x].a = distance <= radius ? 1f : 0f;
            }
        }

        texture.SetPixels(pixels);
        texture.Apply();
        circleSprite = Sprite.Create(
            texture,
            new Rect(0, 0, textureSize, textureSize),
            new Vector2(.5f, .5f),
            textureSize);
        circleSprite.name = "Concrete mortar circle";
        return circleSprite;
    }
}
