using UnityEngine;
using UnityEngine.Rendering;

/// <summary>A renderer-only reward; collecting/network despawning the real item cannot cancel it.</summary>
public sealed class ItemPickupFlight : MonoBehaviour
{
    private const float ResizeFraction = .35f;
    private Transform player;
    private ActorDepthSorting depth;
    private SpriteRenderer image;
    private Vector3 startCenter, startScale, groundPoint;
    private Color color;
    private double started;
    private float duration, lift, enlargement, fadeStart;

    public static ItemPickupFlight Create(SpriteRenderer source, Transform receiver,
        float seconds, float height, float scale, float maxWorldSize, float fade, double startedAt = double.NaN)
    {
        var root = new GameObject("Pickup reward (generated)");
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, receiver.gameObject.scene);
        root.transform.SetPositionAndRotation(source.transform.position, source.transform.rotation);
        root.transform.localScale = source.transform.lossyScale;
        // Remain in the toolbox's group after the real pickup is despawned.
        // A foreground character must occlude the reward just like the box.
        var sourceGroup = source.GetComponentInParent<SortingGroup>();
        if (sourceGroup && sourceGroup.gameObject != source.gameObject)
            root.transform.SetParent(sourceGroup.transform, true);
        var flight = root.AddComponent<ItemPickupFlight>();
        flight.image = root.AddComponent<SpriteRenderer>();
        flight.image.sprite = source.sprite; flight.image.sharedMaterials = source.sharedMaterials;
        flight.image.color = source.color; flight.image.flipX = source.flipX; flight.image.flipY = source.flipY;
        flight.image.sortingLayerID = source.sortingLayerID;
        flight.image.sortingOrder = source.sortingOrder;
        var properties = new MaterialPropertyBlock(); source.GetPropertyBlock(properties); flight.image.SetPropertyBlock(properties);
        flight.player = receiver;
        if (!root.transform.parent)
        {
            // Loose pickups use their original ground position, never the
            // receiver's feet or the rising artwork, as their depth anchor.
            var sourceDepth = source.GetComponentInParent<ActorDepthSorting>();
            flight.groundPoint = sourceDepth ? sourceDepth.GroundPoint : source.bounds.center - Vector3.up * source.bounds.extents.y;
            flight.depth = root.AddComponent<ActorDepthSorting>();
        }
        flight.duration = Mathf.Max(.05f, seconds); flight.lift = height;
        float visibleSize = VisibleWorldSize(source);
        flight.enlargement = Mathf.Min(scale, Mathf.Max(.01f, maxWorldSize) / Mathf.Max(.001f, visibleSize));
        flight.fadeStart = fade;
        flight.startCenter = flight.image.bounds.center; flight.startScale = root.transform.localScale;
        flight.color = source.color;
        flight.started = double.IsNaN(startedAt) ? Time.realtimeSinceStartupAsDouble : startedAt;
        flight.UpdateGroundPoint();
        return flight;
    }

    private void UpdateGroundPoint()
    {
        if (depth) depth.SetGroundOffset(transform.InverseTransformPoint(groundPoint));
    }

    private static float VisibleWorldSize(SpriteRenderer source)
    {
        Vector2[] vertices = source.sprite.vertices;
        var bounds = new Bounds(source.transform.TransformPoint(vertices[0]), Vector3.zero);
        foreach (var vertex in vertices) bounds.Encapsulate(source.transform.TransformPoint(vertex));
        return Mathf.Max(bounds.size.x, bounds.size.y);
    }

    private void Update()
    {
        if (!player || !player.gameObject.activeInHierarchy) { Destroy(gameObject); return; }
        float t = Mathf.Clamp01((float)(Time.realtimeSinceStartupAsDouble - started) / duration);
        // A short in-place lift, not a flight through the collector's body.
        Vector3 center = startCenter + Vector3.up * (Mathf.SmoothStep(0, 1, t) * lift);
        // The large, readable inventory icon settles to the object's physical
        // size before fading, without a sudden scale change on collection.
        float resize = Mathf.SmoothStep(0, 1, Mathf.Clamp01(t / ResizeFraction));
        transform.localScale = startScale * Mathf.Lerp(1, enlargement, resize);
        transform.position += center - image.bounds.center;
        // Avoid an almost-invisible tail that looks finished before input unlocks.
        float fade = Mathf.InverseLerp(fadeStart, 1, t);
        var tint = color; tint.a *= 1 - fade * fade;
        image.color = tint;
        UpdateGroundPoint();
        if (t >= 1) Complete();
    }

    public void Complete()
    {
        var tint = color; tint.a = 0;
        if (image) image.color = tint;
        Destroy(gameObject);
    }
}
