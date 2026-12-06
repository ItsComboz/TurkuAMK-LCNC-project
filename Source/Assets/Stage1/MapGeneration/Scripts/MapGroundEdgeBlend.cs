using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>Extends only the exposed ground perimeter over grass, using each tile's own texture.</summary>
[DisallowMultipleComponent]
public sealed class MapGroundEdgeBlend : MonoBehaviour
{
    [Header("Source and appearance")]
    [SerializeField] private Transform groundRoot;
    [SerializeField] private Material blendMaterial;
    [SerializeField, Min(.01f)] private float blendWidth = .65f;
    [SerializeField, Range(0, .4f)] private float irregularity = .12f;
    [SerializeField, Min(.01f)] private float noiseScale = .45f;
    [SerializeField, Range(.5f, 2)] private float softness = 1;
    [SerializeField] private bool blendSideEdges;
    [SerializeField] private bool blendAllSourceSprites;

    private const float Epsilon = .002f;
    private const string OwnedName = "Sand edge blend";
    private bool dirty;

    public int EdgeSegmentCount { get; private set; }
    public int CornerCount { get; private set; }

    private sealed class Tile
    {
        public SpriteRenderer renderer;
        public Rect rect;
        public int priority;
    }
    private sealed class Geometry
    {
        public readonly List<Vector3> vertices = new List<Vector3>();
        public readonly List<Vector2> uv = new List<Vector2>();
        public readonly List<Vector2> distances = new List<Vector2>();
        public readonly List<Color> colors = new List<Color>();
        public readonly List<int> indices = new List<int>();
    }

    public void Configure(Transform source, Material material, float width, float variation, float scale, float falloff,
        bool includeSideEdges = false, bool includeAllSprites = false)
    {
        groundRoot = source;
        blendMaterial = material;
        blendWidth = width;
        irregularity = variation;
        noiseScale = scale;
        softness = falloff;
        blendSideEdges = includeSideEdges;
        blendAllSourceSprites = includeAllSprites;
        Rebuild();
    }

    private void OnEnable() => dirty = true;
    private void OnValidate() => dirty = true;
    private void LateUpdate()
    {
        if (dirty && groundRoot && blendMaterial) Rebuild();
    }

    private void Rebuild()
    {
        dirty = false;
        Clear(true);
        EdgeSegmentCount = CornerCount = 0;
        if (!groundRoot || !blendMaterial) return;
        var unique = new Dictionary<(int, int, int, int), Tile>();
        int priority = 0;
        foreach (var renderer in groundRoot.GetComponentsInChildren<SpriteRenderer>(true))
        {
            var sprite = renderer.sprite;
            if (!renderer.enabled || !renderer.gameObject.activeInHierarchy || renderer.forceRenderingOff || !sprite
                || (!blendAllSourceSprites && !sprite.name.StartsWith("ground_tile_", StringComparison.OrdinalIgnoreCase))) continue;
            Vector2 min = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
            Vector2 max = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
            for (int x = 0; x <= 1; x++) for (int y = 0; y <= 1; y++)
            {
                Vector2 local = (Vector2.Scale(sprite.rect.size, new Vector2(x, y)) - sprite.pivot) / sprite.pixelsPerUnit;
                Vector2 point = transform.InverseTransformPoint(renderer.transform.TransformPoint(local));
                min = Vector2.Min(min, point); max = Vector2.Max(max, point);
            }
            var rect = Rect.MinMaxRect(min.x, min.y, max.x, max.y);
            var key = (Mathf.RoundToInt(min.x * 1000), Mathf.RoundToInt(min.y * 1000), Mathf.RoundToInt(max.x * 1000), Mathf.RoundToInt(max.y * 1000));
            var tile = new Tile { renderer = renderer, rect = rect, priority = renderer.sortingOrder * 100000 + priority++ };
            if (!unique.TryGetValue(key, out var previous) || previous.priority < tile.priority) unique[key] = tile;
        }
        var tiles = new List<Tile>(unique.Values);
        var groups = new Dictionary<Sprite, Geometry>();
        int groundOrder = 0;
        foreach (var tile in tiles) groundOrder = Mathf.Min(groundOrder, tile.renderer.sortingOrder);
        float extent = Mathf.Max(.01f, blendWidth) + Mathf.Max(0, irregularity) + .02f;
        foreach (var tile in tiles)
        {
            if (!groups.TryGetValue(tile.renderer.sprite, out var geometry))
                groups.Add(tile.renderer.sprite, geometry = new Geometry());
            var edges = new List<Vector2>[4];
            for (int side = 0; side < 4; side++)
            {
                edges[side] = ExposedIntervals(tile, tiles, side);
                if (side < 2 && !blendSideEdges) continue;
                foreach (var interval in edges[side])
                {
                    Vector2 normal = side == 0 ? Vector2.left : side == 1 ? Vector2.right : side == 2 ? Vector2.down : Vector2.up;
                    float coordinate = side == 0 ? tile.rect.xMin : side == 1 ? tile.rect.xMax : side == 2 ? tile.rect.yMin : tile.rect.yMax;
                    Vector2 a = side < 2 ? new Vector2(coordinate, interval.x) : new Vector2(interval.x, coordinate);
                    Vector2 b = side < 2 ? new Vector2(coordinate, interval.y) : new Vector2(interval.y, coordinate);
                    AddQuad(geometry, tile, a - normal * .02f, b - normal * .02f, b + normal * extent, a + normal * extent,
                        new Vector2(0, -.02f), new Vector2(0, -.02f), new Vector2(0, extent), new Vector2(0, extent));
                    EdgeSegmentCount++;
                }
            }
            if (blendSideEdges) for (int x = 0; x < 2; x++) for (int y = 0; y < 2; y++)
            {
                Vector2 corner = new Vector2(x == 0 ? tile.rect.xMin : tile.rect.xMax, y == 0 ? tile.rect.yMin : tile.rect.yMax);
                if (!Contains(edges[x], corner.y) || !Contains(edges[y + 2], corner.x)) continue;
                Vector2 dx = (x == 0 ? Vector2.left : Vector2.right) * extent;
                Vector2 dy = (y == 0 ? Vector2.down : Vector2.up) * extent;
                AddQuad(geometry, tile, corner, corner + dx, corner + dx + dy, corner + dy,
                    Vector2.zero, new Vector2(extent, 0), new Vector2(extent, extent), new Vector2(0, extent));
                CornerCount++;
            }
        }
        foreach (var pair in groups)
        {
            var geometry = pair.Value;
            if (geometry.vertices.Count == 0) continue;
            var mesh = new Mesh { name = OwnedName, hideFlags = HideFlags.DontSave };
            if (geometry.vertices.Count > 65535) mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(geometry.vertices); mesh.SetUVs(0, geometry.uv); mesh.SetUVs(1, geometry.distances);
            mesh.SetColors(geometry.colors); mesh.SetTriangles(geometry.indices, 0); mesh.RecalculateBounds();
            var material = new Material(blendMaterial) { name = OwnedName, hideFlags = HideFlags.DontSave };
            var sprite = pair.Key; var texture = sprite.texture; var rect = sprite.textureRect;
            material.SetTexture("_GroundTex", texture);
            material.SetVector("_UvBounds", new Vector4(rect.xMin / texture.width, rect.yMin / texture.height, rect.xMax / texture.width, rect.yMax / texture.height));
            material.SetVector("_GroundTexel", new Vector4(1f / texture.width, 1f / texture.height, 0, 0));
            material.SetFloat("_Width", blendWidth); material.SetFloat("_Irregularity", irregularity);
            material.SetFloat("_NoiseScale", noiseScale); material.SetFloat("_Softness", softness);
            var chunk = new GameObject(OwnedName); chunk.transform.SetParent(transform, false);
            chunk.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = chunk.AddComponent<MeshRenderer>(); renderer.sharedMaterial = material;
            renderer.sortingOrder = groundOrder - 1;
            renderer.shadowCastingMode = ShadowCastingMode.Off; renderer.receiveShadows = false;
        }
    }

    private static bool Contains(List<Vector2> intervals, float value)
    {
        foreach (var interval in intervals) if (value >= interval.x - Epsilon && value <= interval.y + Epsilon) return true;
        return false;
    }

    private static List<Vector2> ExposedIntervals(Tile tile, List<Tile> tiles, int side)
    {
        Rect r = tile.rect;
        bool vertical = side < 2;
        float start = vertical ? r.yMin : r.xMin, end = vertical ? r.yMax : r.xMax;
        float edge = side == 0 ? r.xMin : side == 1 ? r.xMax : side == 2 ? r.yMin : r.yMax;
        var covered = new List<Vector2>();
        foreach (var other in tiles)
        {
            if (other == tile) continue;
            Rect n = other.rect;
            float otherEdge = side == 0 ? n.xMin : side == 1 ? n.xMax : side == 2 ? n.yMin : n.yMax;
            // Only the outer silhouette gets a fringe. Internal gaps and tile joins don't.
            bool farther = (side == 0 || side == 2) ? otherEdge < edge - Epsilon : otherEdge > edge + Epsilon;
            if (!farther && !(Mathf.Abs(otherEdge - edge) <= Epsilon && other.priority > tile.priority)) continue;
            float a = Mathf.Max(start, vertical ? n.yMin : n.xMin), b = Mathf.Min(end, vertical ? n.yMax : n.xMax);
            if (b > a + Epsilon) covered.Add(new Vector2(a, b));
        }
        covered.Sort((a, b) => a.x.CompareTo(b.x));
        var exposed = new List<Vector2>(); float cursor = start;
        foreach (var interval in covered)
        {
            if (interval.x > cursor + Epsilon) exposed.Add(new Vector2(cursor, interval.x));
            cursor = Mathf.Max(cursor, interval.y);
        }
        if (end > cursor + Epsilon) exposed.Add(new Vector2(cursor, end));
        return exposed;
    }

    private void AddQuad(Geometry geometry, Tile tile, Vector2 a, Vector2 b, Vector2 c, Vector2 d,
        Vector2 da, Vector2 db, Vector2 dc, Vector2 dd)
    {
        int first = geometry.vertices.Count;
        Vector2[] points = { a, b, c, d }, distances = { da, db, dc, dd };
        Color tint = tile.renderer.color;
        if (tile.renderer.sharedMaterial && tile.renderer.sharedMaterial.HasProperty("_Color")) tint *= tile.renderer.sharedMaterial.GetColor("_Color");
        var sprite = tile.renderer.sprite;
        for (int i = 0; i < 4; i++)
        {
            Vector2 local = tile.renderer.transform.InverseTransformPoint(transform.TransformPoint(points[i]));
            if (tile.renderer.flipX) local.x = -local.x;
            if (tile.renderer.flipY) local.y = -local.y;
            geometry.vertices.Add(points[i]); geometry.distances.Add(distances[i]); geometry.colors.Add(tint);
            geometry.uv.Add((local * sprite.pixelsPerUnit + sprite.pivot) / sprite.rect.size);
        }
        geometry.indices.AddRange(new[] { first, first + 1, first + 2, first, first + 2, first + 3 });
    }

    private void Clear(bool destroyChildren)
    {
        foreach (Transform child in transform)
        {
            if (child.name != OwnedName) continue;
            var filter = child.GetComponent<MeshFilter>(); var renderer = child.GetComponent<MeshRenderer>();
            if (filter && filter.sharedMesh && filter.sharedMesh.name == OwnedName) Release(filter.sharedMesh);
            if (renderer && renderer.sharedMaterial && renderer.sharedMaterial.name == OwnedName) Release(renderer.sharedMaterial);
            if (destroyChildren) Release(child.gameObject);
        }
    }
    private static void Release(UnityEngine.Object value)
    {
        if (Application.isPlaying) Destroy(value); else DestroyImmediate(value);
    }
    private void OnDestroy() => Clear(false);
}
