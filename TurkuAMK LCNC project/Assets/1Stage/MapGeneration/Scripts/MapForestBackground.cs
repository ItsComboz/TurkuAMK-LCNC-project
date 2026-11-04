using System.Collections.Generic;
using UnityEngine;

/// <summary>Forest depth behind the north wall, restricted to the wall's outside half-plane.</summary>
[DisallowMultipleComponent, DefaultExecutionOrder(11000)]
public sealed class MapForestBackground : MonoBehaviour
{
    [SerializeField] private Sprite forestSprite;
    [SerializeField] private Material forestMaterial;
    [SerializeField, Min(.1f)] private float forestHeight = 14;
    [SerializeField, Range(.01f, .25f)] private float horizontalOverlap = .06f;
    [SerializeField, Range(.5f, .9f)] private float depthOverlap = .78f;
    [SerializeField, Min(1)] private float minimumHalfWidth = 60;
    [SerializeField] private int frontSortingOrder = -10;
    [SerializeField] private Color backdropColor = new Color(.25f, .21f, .13f, 1);

    private readonly List<SpriteRenderer> trees = new List<SpriteRenderer>();
    private SpriteRenderer backdrop;
    private Sprite backdropSprite;
    private Vector4 activeRange;
    private bool hasRange;

    private void OnEnable()
    {
        // Reuse generated children after script reloads instead of leaving old depth rows visible.
        trees.Clear();
        foreach (Transform child in transform)
        {
            if (!child.TryGetComponent<SpriteRenderer>(out var renderer)) continue;
            if (child.name == "Forest canopy") trees.Add(renderer);
            else if (child.name == "Forest backing")
            {
                backdrop = renderer;
                backdropSprite = renderer.sprite;
            }
        }
        hasRange = false;
    }

    public void Configure(Sprite sprite, Material material, float height, float overlap, float rowOverlap,
        float halfWidth, int order, Color backing)
    {
        forestSprite = sprite;
        forestMaterial = material;
        forestHeight = height;
        horizontalOverlap = overlap;
        depthOverlap = rowOverlap;
        minimumHalfWidth = halfWidth;
        frontSortingOrder = order;
        backdropColor = backing;
        hasRange = false;
        Refresh();
    }

    private void LateUpdate() => Refresh();

    private void Refresh()
    {
        if (!forestSprite || !forestMaterial) return;
        float height = Mathf.Max(.1f, forestHeight);
        float scale = height / forestSprite.bounds.size.y;
        float width = forestSprite.bounds.size.x * scale;
        float stepX = width * (1 - Mathf.Clamp(horizontalOverlap, .01f, .25f));
        float stepY = height * (1 - Mathf.Clamp(depthOverlap, .5f, .9f));
        Vector2 min = new Vector2(-minimumHalfWidth, 0);
        Vector2 max = new Vector2(minimumHalfWidth, height * 2);
        var camera = Camera.main;
        if (camera)
        {
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(backdropColor.r, backdropColor.g, backdropColor.b, 1);
            // Intersect viewport rays with the map's plane rather than assuming an aspect ratio.
            var plane = new Plane(transform.forward, transform.position);
            for (int x = 0; x <= 1; x++)
            for (int y = 0; y <= 1; y++)
            {
                Ray ray = camera.ViewportPointToRay(new Vector3(x, y));
                if (!plane.Raycast(ray, out float distance)) continue;
                Vector2 point = transform.InverseTransformPoint(ray.GetPoint(distance));
                min.x = Mathf.Min(min.x, point.x - height);
                max = Vector2.Max(max, point + Vector2.one * height);
            }
        }
        var range = new Vector4(Mathf.FloorToInt((min.x - width) / stepX), Mathf.CeilToInt((max.x + width) / stepX),
            0, Mathf.CeilToInt(max.y / stepY));
        if (!backdrop)
        {
            backdropSprite = Sprite.Create(Texture2D.whiteTexture, new Rect(0, 0, 1, 1), Vector2.one * .5f, 1);
            backdrop = CreateRenderer("Forest backing", backdropSprite);
            backdrop.sortingOrder = -32760;
            backdrop.color = new Color(backdropColor.r, backdropColor.g, backdropColor.b, 1);
        }
        backdrop.transform.localPosition = (min + max) * .5f;
        backdrop.transform.localScale = new Vector3(max.x - min.x, max.y - min.y, 1);
        if (hasRange && range == activeRange) return;
        activeRange = range;
        hasRange = true;
        int used = 0;
        for (int row = (int)range.z; row <= range.w; row++)
        for (int column = (int)range.x; column <= range.y; column++)
        {
            SpriteRenderer tree;
            if (used < trees.Count) tree = trees[used];
            else { tree = CreateRenderer("Forest canopy", forestSprite); trees.Add(tree); }
            used++;
            tree.gameObject.SetActive(true);
            // Stable grid coordinates keep the art stationary while the camera moves.
            tree.transform.localPosition = new Vector3(column * stepX + (row % 2 == 0 ? 0 : stepX * .5f), row * stepY, 0);
            tree.transform.localScale = new Vector3(scale, scale, 1);
            tree.sortingOrder = Mathf.Clamp(frontSortingOrder - row, -30000, -2);
        }
        for (int i = used; i < trees.Count; i++) trees[i].gameObject.SetActive(false);
    }

    private SpriteRenderer CreateRenderer(string objectName, Sprite sprite)
    {
        var child = new GameObject(objectName);
        child.transform.SetParent(transform, false);
        var renderer = child.AddComponent<SpriteRenderer>();
        renderer.sprite = sprite;
        renderer.sharedMaterial = forestMaterial;
        return renderer;
    }

    private void OnDestroy()
    {
        if (backdropSprite) Destroy(backdropSprite);
    }
}
