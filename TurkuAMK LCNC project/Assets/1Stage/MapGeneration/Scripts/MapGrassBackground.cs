using UnityEngine;

/// <summary>Stationary, repeating grass beneath the arena, covering the current camera viewport.</summary>
[DisallowMultipleComponent, DefaultExecutionOrder(11001)]
public sealed class MapGrassBackground : MonoBehaviour
{
    [SerializeField] private Sprite grassSprite;
    [SerializeField] private Material grassMaterial;
    [SerializeField, Min(.01f)] private float tileSize = 3.75f;
    [SerializeField] private Color tint = Color.white;
    [SerializeField] private int sortingOrder = -32759;

    private SpriteRenderer surface;

    private void OnEnable()
    {
        // Reuse the surface after a script reload rather than leaving duplicate backgrounds.
        var existing = transform.Find("Grass surface");
        if (existing) surface = existing.GetComponent<SpriteRenderer>();
    }

    public void Configure(Sprite sprite, Material material, float worldTileSize, Color color, int order)
    {
        grassSprite = sprite;
        grassMaterial = material;
        tileSize = worldTileSize;
        tint = color;
        sortingOrder = order;
        Refresh();
    }

    private void LateUpdate() => Refresh();

    private void Refresh()
    {
        if (!grassSprite || !grassMaterial) return;
        var camera = Camera.main;
        if (!camera)
        {
            if (surface) surface.enabled = false;
            return;
        }

        var plane = new Plane(transform.forward, transform.position);
        var min = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
        var max = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
        for (int x = 0; x <= 1; x++)
        for (int y = 0; y <= 1; y++)
        {
            var ray = camera.ViewportPointToRay(new Vector3(x, y));
            if (!plane.Raycast(ray, out float distance))
            {
                if (surface) surface.enabled = false;
                return;
            }
            Vector2 point = transform.InverseTransformPoint(ray.GetPoint(distance));
            min = Vector2.Min(min, point);
            max = Vector2.Max(max, point);
        }

        if (!surface)
        {
            var child = new GameObject("Grass surface");
            child.transform.SetParent(transform, false);
            surface = child.AddComponent<SpriteRenderer>();
        }

        float width = Mathf.Max(.01f, tileSize);
        float scale = width / grassSprite.bounds.size.x;
        float height = grassSprite.bounds.size.y * scale;
        // Snap the lower edge to whole tiles. Expanding the viewport never makes the grass slide.
        min = new Vector2((Mathf.Floor(min.x / width) - 1) * width,
            (Mathf.Floor(min.y / height) - 1) * height);
        max = new Vector2((Mathf.Ceil(max.x / width) + 1) * width,
            (Mathf.Ceil(max.y / height) + 1) * height);

        surface.enabled = true;
        surface.sprite = grassSprite;
        surface.sharedMaterial = grassMaterial;
        surface.color = tint;
        surface.sortingOrder = sortingOrder;
        surface.drawMode = SpriteDrawMode.Tiled;
        surface.tileMode = SpriteTileMode.Continuous;
        surface.size = (max - min) / scale;
        surface.transform.localScale = new Vector3(scale, scale, 1);
        surface.transform.localPosition = (min + max) * .5f;
    }
}
