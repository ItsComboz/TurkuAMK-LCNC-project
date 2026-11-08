using UnityEngine;

/// <summary>Hide the wall beyond the end posts without splitting or stretching the artwork.</summary>
[DisallowMultipleComponent]
public sealed class MapBarrierEndMask : MonoBehaviour
{
    // Pixel landmarks in the complete Barrier sprite, relative to its wall-bottom pivot.
    public const float LeftPostExtentPixels = 151;
    public const float RightPostExtentPixels = 165;
    public const float PostFootDepthPixels = 27;
    public const float NorthPostCollarBottomPixels = 586;
    public const float SidePostBoundaryOffsetPixels = 13;
    public const float SouthWallPanelJoinPixels = 130;
    public const float BarrierSpriteHeightPixels = 1024;
    public const float SideSpriteHeightPixels = 1144;
    private const float BottomPixels = -31;
    private const float TopPixels = 993;
    private const float CollarBottomPixels = 570;
    private const float CollarTopPixels = 650;
    private const float LeftBodyInsetPixels = 8;
    private const float RightBodyInsetPixels = 20;

    private Sprite maskSprite;

    public void Configure(float width, float pixelSize, float centerX = 0)
    {
        if (maskSprite) Destroy(maskSprite);
        float height = (TopPixels - BottomPixels) * pixelSize;
        float[] levels = { 0, (CollarBottomPixels - BottomPixels) / (TopPixels - BottomPixels),
            (CollarTopPixels - BottomPixels) / (TopPixels - BottomPixels), 1 };
        var vertices = new Vector2[8];
        for (int row = 0; row < 4; row++)
        {
            float leftInset = row < 2 ? LeftBodyInsetPixels * pixelSize / width : 0;
            float rightInset = row < 2 ? RightBodyInsetPixels * pixelSize / width : 0;
            vertices[row * 2] = new Vector2(leftInset, levels[row]);
            vertices[row * 2 + 1] = new Vector2(1 - rightInset, levels[row]);
        }
        var triangles = new ushort[18];
        for (int row = 0; row < 3; row++)
        {
            int a = row * 2, t = row * 6;
            triangles[t] = (ushort)a; triangles[t + 1] = (ushort)(a + 1); triangles[t + 2] = (ushort)(a + 2);
            triangles[t + 3] = (ushort)(a + 1); triangles[t + 4] = (ushort)(a + 3); triangles[t + 5] = (ushort)(a + 2);
        }
        maskSprite = Sprite.Create(Texture2D.whiteTexture, new Rect(0, 0, 1, 1), Vector2.one * .5f, 1, 0, SpriteMeshType.FullRect);
        maskSprite.OverrideGeometry(vertices, triangles);
        CreateMaskObject(new Vector2(width, height), new Vector2(centerX, (TopPixels + BottomPixels) * pixelSize * .5f));
    }

    public void ConfigureRectangle(Vector2 size, Vector2 center)
    {
        if (maskSprite) Destroy(maskSprite);
        maskSprite = Sprite.Create(Texture2D.whiteTexture, new Rect(0, 0, 1, 1), Vector2.one * .5f, 1, 0, SpriteMeshType.FullRect);
        CreateMaskObject(size, center);
    }

    private void CreateMaskObject(Vector2 size, Vector2 center)
    {
        var child = new GameObject("End silhouette");
        child.transform.SetParent(transform, false);
        child.transform.localPosition = center;
        child.transform.localScale = new Vector3(size.x, size.y, 1);
        var mask = child.AddComponent<SpriteMask>();
        mask.sprite = maskSprite;
    }

    private void OnDestroy()
    {
        if (maskSprite) Destroy(maskSprite);
    }
}
