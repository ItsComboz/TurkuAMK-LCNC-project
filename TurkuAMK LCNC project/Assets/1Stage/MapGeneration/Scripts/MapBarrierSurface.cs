using UnityEngine;
using UnityEngine.Sprites;

/// <summary>Matches concrete colours and blends each boundary into the arena's own ground artwork.</summary>
public static class MapBarrierSurface
{
    public static void Apply(Renderer renderer, Transform map, Sprite soil, float soilTileSize, float halfExtent,
        int kind, float footHeight, float blendHeight, float strength, float grainSize, Color stoneTint,
        Texture2D sideProfile, Vector4 sideContact)
    {
        if (!renderer || !map || !soil) return;
        var properties = new MaterialPropertyBlock();
        renderer.GetPropertyBlock(properties);
        properties.SetTexture("_SoilTex", soil.texture);
        if (sideProfile) properties.SetTexture("_SideEdgeProfile", sideProfile);
        properties.SetMatrix("_MapWorldToLocal", map.worldToLocalMatrix);
        properties.SetVector("_SoilUVRect", DataUtility.GetOuterUV(soil));
        properties.SetVector("_SoilParams", new Vector4(soilTileSize, halfExtent, grainSize, 0));
        properties.SetVector("_SurfaceParams", new Vector4(kind, footHeight, blendHeight, strength));
        properties.SetColor("_StoneTint", stoneTint);
        properties.SetVector("_SideContactParams", sideContact);
        renderer.SetPropertyBlock(properties);
    }
}
