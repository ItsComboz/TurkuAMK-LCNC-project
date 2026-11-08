using UnityEngine;
using UnityEngine.Rendering;

/// <summary>Draws an explicit wall mesh: the bare wall joins the next post while its own post stays intact.</summary>
[DisallowMultipleComponent, DefaultExecutionOrder(100)]
public sealed class MapSideBarrierJoin : MonoBehaviour
{
    private SpriteRenderer sourceRenderer;
    private MeshRenderer wallRenderer;
    private Mesh mesh;
    private bool sourceWasEnabled;
    public MeshRenderer SurfaceRenderer => wallRenderer;

    public void Configure(SpriteRenderer renderer, Sprite source, float tipShiftPixels, float fixedHeightPixels,
        float sourceHeightPixels, Material material)
    {
        if (!renderer || !source || !material)
        {
            Debug.LogError("A side-wall join needs its source sprite and mesh material.", this);
            return;
        }
        sourceRenderer = renderer;
        sourceWasEnabled = renderer.enabled;
        float sourcePixelUnit = source.bounds.size.y / Mathf.Max(1, sourceHeightPixels);
        float bottom = -source.pivot.y / source.pixelsPerUnit;
        float fixedY = bottom + fixedHeightPixels * sourcePixelUnit;
        float top = source.bounds.max.y;
        fixedY = Mathf.Clamp(fixedY, bottom, top - .001f);
        float[] levels = { bottom, fixedY, top };
        var vertices = new Vector3[6];
        var uv = new Vector2[6];
        var sourceUV = new Vector2[6];

        // Use the imported sprite's actual UV orientation and reduced dimensions.
        Vector2[] spriteVertices = source.vertices;
        Vector2[] spriteUV = source.uv;
        Vector2 basisX = spriteVertices[1] - spriteVertices[0];
        Vector2 basisY = spriteVertices[2] - spriteVertices[0];
        float determinant = basisX.x * basisY.y - basisX.y * basisY.x;
        if (Mathf.Abs(determinant) < .000001f)
        {
            Debug.LogError("The side-wall sprite must have a rectangular, non-degenerate mesh.", this);
            return;
        }
        for (int row = 0; row < levels.Length; row++)
        for (int column = 0; column < 2; column++)
        {
            int index = row * 2 + column;
            Vector2 point = new Vector2(column == 0 ? source.bounds.min.x : source.bounds.max.x, levels[row]);
            Vector2 relative = point - spriteVertices[0];
            float u = (relative.x * basisY.y - relative.y * basisY.x) / determinant;
            float v = (basisX.x * relative.y - basisX.y * relative.x) / determinant;
            uv[index] = spriteUV[0] + u * (spriteUV[1] - spriteUV[0]) + v * (spriteUV[2] - spriteUV[0]);
            sourceUV[index] = new Vector2(column, (levels[row] - bottom) / (top - bottom));
            if (row == 2) point.x += tipShiftPixels * sourcePixelUnit;
            if (renderer.flipX) point.x = -point.x;
            if (renderer.flipY) point.y = -point.y;
            vertices[index] = point;
        }

        mesh = new Mesh { name = "Post-centred side wall", hideFlags = HideFlags.HideAndDontSave };
        mesh.vertices = vertices;
        mesh.uv = uv;
        mesh.uv2 = sourceUV;
        mesh.triangles = new[] { 0, 2, 1, 1, 2, 3, 2, 4, 3, 3, 4, 5 };
        mesh.RecalculateBounds();
        var child = new GameObject("Post-centred wall mesh", typeof(MeshFilter), typeof(MeshRenderer));
        child.transform.SetParent(transform, false);
        child.layer = gameObject.layer;
        child.GetComponent<MeshFilter>().sharedMesh = mesh;
        wallRenderer = child.GetComponent<MeshRenderer>();
        wallRenderer.sharedMaterial = material;
        wallRenderer.sortingLayerID = renderer.sortingLayerID;
        wallRenderer.sortingOrder = renderer.sortingOrder;
        wallRenderer.shadowCastingMode = ShadowCastingMode.Off;
        wallRenderer.receiveShadows = false;
        var properties = new MaterialPropertyBlock();
        properties.SetTexture("_MainTex", source.texture);
        properties.SetColor("_Color", renderer.color);
        wallRenderer.SetPropertyBlock(properties);
        renderer.enabled = false;
    }

    private void LateUpdate()
    {
        if (sourceRenderer && wallRenderer) wallRenderer.sortingOrder = sourceRenderer.sortingOrder;
    }

    private void OnDestroy()
    {
        if (sourceRenderer) sourceRenderer.enabled = sourceWasEnabled;
        if (mesh) Destroy(mesh);
    }
}
