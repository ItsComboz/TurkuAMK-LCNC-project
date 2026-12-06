using System.Collections.Generic;
using UnityEngine;

[DisallowMultipleComponent]
public sealed class ItemPedestal : MonoBehaviour
{
    [Header("Item pool")]
    [SerializeField] private ItemPoolDefinition itemPool;
    [Header("Toolbox geometry (normalized sprite coordinates, top-left origin)")]
    [SerializeField] private SpriteRenderer boxRenderer;
    [SerializeField] private Vector2[] baseFootprint = {
        new Vector2(.20f,.60f), new Vector2(.80f,.60f), new Vector2(.84f,.87f),
        new Vector2(.79f,.91f), new Vector2(.21f,.91f), new Vector2(.16f,.87f)
    };
    [SerializeField] private Vector2 groundContact = new Vector2(.5f,.76f);
    [SerializeField, Min(0)] private float footprintSafetyMargin = .12f;
    [Header("Item inside the open toolbox")]
    [Tooltip("Top-left normalized rectangle in the toolbox sprite. The visible item fits proportionally and rests on its lower edge.")]
    [SerializeField] private Rect itemDisplayArea = new Rect(.245f,.29f,.51f,.405f);
    [SerializeField, Range(.1f,1f)] private float itemSizeMultiplier = .94f;
    [SerializeField] private Vector3 itemLocalOffset;
    [SerializeField, Min(0f)] private float itemBobHeight = .025f;
    [SerializeField, Min(0f)] private float itemBobFrequency = .65f;
    [Header("Collect beside the toolbox (world units)")]
    [Tooltip("Maximum gap between the player's ground collider and the toolbox base, independent of icon size or bobbing.")]
    [SerializeField, Min(0f)] private float pickupDistance = .45f;
    [SerializeField] private LayerMask pickupObstructionLayers = ~0;

    public bool HasCollectedItem { get; private set; }
    public Collider2D GroundCollider => groundCollider;
    private Transform spawnedItem;
    private ItemPickup observedPickup;
    private PolygonCollider2D groundCollider;
    private Vector3 spawnedItemBaseLocalPosition;
    private readonly List<RaycastHit2D> sightHits = new List<RaycastHit2D>();

    /// <summary>Call while the pedestal is inactive, before Awake rolls its item.</summary>
    public void ConfigurePoolBeforeSpawn(ItemPoolDefinition pool)
    {
        if (!spawnedItem) itemPool = pool;
    }

    private void Awake()
    {
        if (!boxRenderer) boxRenderer = GetComponentInChildren<SpriteRenderer>();
        if (!boxRenderer || !boxRenderer.sprite)
        {
            Debug.LogError("Assign the toolbox renderer to the item pedestal.", this);
            return;
        }
        ConfigureGround();
        if (!itemPool)
        {
            Debug.LogError("Assign an item pool to this pedestal.", this);
            return;
        }
        if (!ItemPoolRunState.TryRoll(itemPool, out GameObject itemPrefab)) return;
        spawnedItem = Instantiate(itemPrefab, transform).transform;
        observedPickup = spawnedItem.GetComponent<ItemPickup>();
        FitItem();
        if (observedPickup)
        {
            observedPickup.ConfigureForPedestal(groundCollider, boxRenderer);
            observedPickup.Collected += OnItemCollected;
        }
    }

    private Vector3 BoxPoint(Vector2 normalized)
    {
        var sprite = boxRenderer.sprite;
        Vector2 point = (Vector2.Scale(new Vector2(normalized.x, 1-normalized.y), sprite.rect.size) - sprite.pivot) / sprite.pixelsPerUnit;
        if (boxRenderer.flipX) point.x = -point.x;
        if (boxRenderer.flipY) point.y = -point.y;
        return boxRenderer.transform.TransformPoint(point);
    }

    private void ConfigureGround()
    {
        var ground = new GameObject("Toolbox ground footprint");
        ground.layer = gameObject.layer;
        ground.transform.SetParent(transform, false);
        groundCollider = ground.AddComponent<PolygonCollider2D>();
        var points = new Vector2[baseFootprint.Length];
        for (int i=0;i<points.Length;i++) points[i] = ground.transform.InverseTransformPoint(BoxPoint(baseFootprint[i]));
        groundCollider.SetPath(0, GroundFootprintUtility.Expand(ground.transform,points,footprintSafetyMargin));
        var depth = GetComponent<ActorDepthSorting>();
        if (!depth) depth = gameObject.AddComponent<ActorDepthSorting>();
        depth.SetGroundOffset(transform.InverseTransformPoint(BoxPoint(groundContact)));
        Physics2D.SyncTransforms();
        // This stationary sensor is independent of the icon's size and bob.
        var sensor = new GameObject("Toolbox collection proximity");
        sensor.layer = gameObject.layer;
        sensor.transform.SetParent(transform, false);
        Vector3 scale = sensor.transform.lossyScale;
        sensor.transform.localScale = new Vector3(1/Mathf.Max(.0001f,Mathf.Abs(scale.x)), 1/Mathf.Max(.0001f,Mathf.Abs(scale.y)), 1);
        sensor.transform.position = groundCollider.bounds.center;
        var trigger = sensor.AddComponent<CircleCollider2D>();
        trigger.isTrigger = true;
        trigger.radius = groundCollider.bounds.extents.magnitude + pickupDistance;
        sensor.AddComponent<ItemPedestalProximity>().Initialize(this);
    }

    private void FitItem()
    {
        var image = spawnedItem.GetComponent<SpriteRenderer>();
        if (!image || !image.sprite) return;
        // Tight-mesh vertices exclude transparent canvas padding; all icons
        // share the opening without stretching their artwork or changing hue.
        Vector2[] vertices = image.sprite.vertices;
        var visible = new Bounds(vertices[0], Vector3.zero);
        foreach (var vertex in vertices) visible.Encapsulate(vertex);
        var spriteSize = boxRenderer.sprite.rect.size / boxRenderer.sprite.pixelsPerUnit;
        Vector3 width = transform.InverseTransformVector(boxRenderer.transform.TransformVector(Vector3.right * (spriteSize.x * itemDisplayArea.width)));
        Vector3 height = transform.InverseTransformVector(boxRenderer.transform.TransformVector(Vector3.up * (spriteSize.y * itemDisplayArea.height)));
        float factor = Mathf.Min(width.magnitude/Mathf.Max(.001f,visible.size.x), height.magnitude/Mathf.Max(.001f,visible.size.y)) * itemSizeMultiplier;
        spawnedItem.localRotation = Quaternion.Inverse(transform.rotation) * boxRenderer.transform.rotation;
        spawnedItem.localScale = new Vector3(factor, factor, 1);
        Vector3 anchor = transform.InverseTransformPoint(BoxPoint(new Vector2(itemDisplayArea.center.x, itemDisplayArea.yMax)));
        Vector3 bottom = spawnedItem.localRotation * new Vector3(visible.center.x * factor, visible.min.y * factor);
        spawnedItemBaseLocalPosition = anchor - bottom + itemLocalOffset;
        spawnedItem.localPosition = spawnedItemBaseLocalPosition;
        image.sortingLayerID = boxRenderer.sortingLayerID;
        image.sortingOrder = boxRenderer.sortingOrder + 1;
    }

    public void TryCollectNearby(Collider2D other)
    {
        if (!observedPickup || HasCollectedItem || !groundCollider || !other) return;
        var player = other.GetComponentInParent<ItemSystem>();
        if (!player) return;
        var health = player.GetComponent<PlayerHealthFunctionality>();
        if (health && health.CurrentHealth <= 0) return;
        if (player.TryGetComponent<PlayerPickupPresentation>(out var pickup) && pickup.IsHolding) return;
        Collider2D feet = null;
        var body = player.GetComponent<Rigidbody2D>();
        foreach (var candidate in player.GetComponentsInChildren<Collider2D>())
            if (candidate.enabled && !candidate.isTrigger && candidate.attachedRigidbody == body)
            { feet = candidate; break; }
        if (!feet) return;
        var gap = groundCollider.Distance(feet);
        if (!gap.isValid || gap.distance > pickupDistance) return;
        if (!AttackAimAssist.HasLineOfSight(feet.bounds.center, gap.pointA,
            player.transform, transform, pickupObstructionLayers, sightHits)) return;
        observedPickup.TryCollect(player);
    }

    private void OnItemCollected(ItemPickup item) => HasCollectedItem = true;
    private void OnDestroy()
    {
        if (observedPickup) observedPickup.Collected -= OnItemCollected;
    }
    private void Update()
    {
        if (!spawnedItem || HasCollectedItem) return;
        Vector3 position = spawnedItemBaseLocalPosition;
        if (itemBobHeight > 0 && itemBobFrequency > 0)
            position.y += Mathf.Sin(Time.time * itemBobFrequency * Mathf.PI * 2f) * itemBobHeight;
        spawnedItem.localPosition = position;
    }
}
