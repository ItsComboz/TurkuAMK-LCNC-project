using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Stage1 artwork, ground footprints and independently depth-sorted overhead parts.</summary>
[CreateAssetMenu(menuName = "Horsing Around/Map Art Style")]
public sealed class MapArtStyleProfile : ScriptableObject
{
    [Header("Baked artwork density, matched to the Stage1 display grid")]
    [Tooltip("Recorded by Tools/map_asset_unifier.py. Change its configuration and regenerate to change artwork density.")]
    [SerializeField, Min(1)] private float pixelsPerWorldUnit = 18f;
    [SerializeField] private List<Variant> variants = new List<Variant>();
    [SerializeField] private int groundEffectSortingOrder = 2;
    [Header("Ground footprints (normalized source coordinates, top-left origin)")]
    [SerializeField] private List<SpatialRule> spatialRules = new List<SpatialRule>();
    [Header("Blocked opening in the north-west fence")]
    [SerializeField] private Sprite gateSource;
    [SerializeField] private Sprite gateSprite;
    [SerializeField] private GameObject gateBlockerPrefab;
    [SerializeField, Min(.1f)] private float gateBlockerWidth = 5.8f;
    [SerializeField, Min(0)] private float gateBlockerFrontOffset = .65f;
    [SerializeField] private Vector2 gateGroundPoint = new Vector2(.44f,.335f);
    [SerializeField] private Vector2 blockerGroundPoint = new Vector2(.5f,.94f);
    [Header("Building alignment")]
    [SerializeField] private Sprite eastFenceSprite;
    [SerializeField, Min(0)] private float buildingFenceClearance = .12f;
    [SerializeField] private Vector2 buildingFenceAnchor = new Vector2(.987f,.94f);
    [SerializeField] private Vector2 entryClearanceMin = new Vector2(.76f,.96f);
    [SerializeField] private Vector2 entryClearanceMax = new Vector2(.92f,1.12f);
    [SerializeField] private Vector2 entryObstacleParkingPoint = new Vector2(.57f,1.08f);
    [SerializeField, Min(0)] private float entryObstacleSpacing = .14f;
    [Header("Stage1 player ground contact (the original body remains a hurt trigger)")]
    [SerializeField] private bool usePlayerGroundCollider = true;
    [SerializeField] private Vector2 playerFootprintSize = new Vector2(.9f,.45f);
    [SerializeField] private Vector2 playerFootprintOffset = new Vector2(0,.12f);

    [Serializable]
    public sealed class Variant
    {
        public Sprite source;
        public Sprite unified;
        public Vector2 worldScale = Vector2.one;
        [Min(0)] public int padding;
        public Vector2 groundPoint = new Vector2(.5f, .9f);
        public List<VisualLayer> layers = new List<VisualLayer>();
    }

    [Serializable] public sealed class VisualLayer
    {
        public string name;
        public Sprite sprite;
        public Vector2 groundPoint;
        public bool groundOnly;
        public Vector2 offset;
    }
    [Serializable] public sealed class Footprint { public Vector2[] points; }
    [Serializable] public sealed class SpatialRule
    {
        public Sprite source;
        public float rotationDegrees;
        public bool alignEastFence;
        public bool movableEntryObstacle;
        public bool depthSortUnchanged;
        public Vector2 groundPoint;
        public List<Footprint> footprints = new List<Footprint>();
    }

    public float PixelsPerWorldUnit => pixelsPerWorldUnit;
    private Dictionary<Sprite, List<Variant>> lookup;
    private void OnEnable() => lookup = null;
    private void OnValidate() => lookup = null;

    public static Vector2 SourcePoint(SpriteRenderer renderer, Vector2 normalized)
    {
        var source = renderer.sprite;
        Vector2 point = (Vector2.Scale(new Vector2(normalized.x, 1-normalized.y), source.rect.size) - source.pivot) / source.pixelsPerUnit;
        if (renderer.flipX) point.x = -point.x;
        if (renderer.flipY) point.y = -point.y;
        return point;
    }

    /// <summary>Runs before player/item/enemy placement, so spawn checks see the final geometry.</summary>
    public void PrepareGeometry(Transform generatedMap, Transform playerArea)
    {
        var rules = new Dictionary<Sprite, SpatialRule>();
        foreach (var rule in spatialRules) if (rule.source) rules[rule.source] = rule;
        var renderers = generatedMap.GetComponentsInChildren<SpriteRenderer>(true);
        foreach (var renderer in renderers)
        {
            if (!renderer.sprite || !rules.TryGetValue(renderer.sprite, out var rule)) continue;
            if (Mathf.Abs(rule.rotationDegrees) > .001f)
                renderer.transform.localRotation *= Quaternion.Euler(0,0,rule.rotationDegrees);
            if (rule.alignEastFence) AlignToEastFence(renderer, renderers);
        }
        CreateBlockedGate(generatedMap, playerArea);
        foreach (var renderer in generatedMap.GetComponentsInChildren<SpriteRenderer>(true))
        {
            if (!renderer.sprite || !rules.TryGetValue(renderer.sprite, out var rule)) continue;
            if (rule.depthSortUnchanged)
            {
                var depth=renderer.GetComponent<ActorDepthSorting>();
                if (!depth) depth=renderer.gameObject.AddComponent<ActorDepthSorting>();
                depth.SetGroundOffset(SourcePoint(renderer,rule.groundPoint));
            }
            if (rule.footprints.Count == 0) continue;
            if (renderer.transform.Find("Ground footprint")) continue;
            foreach (var old in renderer.GetComponents<Collider2D>()) old.enabled = false;
            var footprint = new GameObject("Ground footprint");
            footprint.layer = renderer.gameObject.layer;
            footprint.transform.SetParent(renderer.transform, false);
            var collider = footprint.AddComponent<PolygonCollider2D>();
            collider.pathCount = rule.footprints.Count;
            for (int i=0;i<rule.footprints.Count;i++)
            {
                var polygon = rule.footprints[i].points;
                var points = new Vector2[polygon.Length];
                for (int j=0;j<points.Length;j++) points[j] = SourcePoint(renderer, polygon[j]);
                collider.SetPath(i,points);
            }
        }
        Physics2D.SyncTransforms();
        ClearBuildingEntries(generatedMap,rules);
        if (usePlayerGroundCollider) ConfigurePlayerFeet();
        Physics2D.SyncTransforms();
    }

    private void ClearBuildingEntries(Transform generatedMap, Dictionary<Sprite,SpatialRule> rules)
    {
        var renderers=generatedMap.GetComponentsInChildren<SpriteRenderer>(true);
        foreach (var building in renderers)
        {
            if (!building.sprite || !rules.TryGetValue(building.sprite,out var buildingRule) || !buildingRule.alignEastFence) continue;
            Vector3 a=building.transform.TransformPoint(SourcePoint(building,entryClearanceMin));
            Vector3 b=building.transform.TransformPoint(SourcePoint(building,entryClearanceMax));
            var corridor=new Bounds((a+b)*.5f,new Vector3(Mathf.Abs(a.x-b.x),Mathf.Abs(a.y-b.y),1));
            int moved=0;
            foreach (var obstacle in renderers)
            {
                if (!obstacle.sprite || !rules.TryGetValue(obstacle.sprite,out var rule) || !rule.movableEntryObstacle) continue;
                var footprint=obstacle.transform.Find("Ground footprint");
                var collider=footprint ? footprint.GetComponent<Collider2D>() : null;
                if (!collider || !corridor.Intersects(collider.bounds)) continue;
                Vector3 contact=obstacle.transform.TransformPoint(SourcePoint(obstacle,blockerGroundPoint));
                Vector3 destination=building.transform.TransformPoint(SourcePoint(building,entryObstacleParkingPoint-Vector2.right*moved*entryObstacleSpacing));
                obstacle.transform.position+=destination-contact;
                moved++;
            }
        }
        Physics2D.SyncTransforms();
    }

    private void ConfigurePlayerFeet()
    {
        foreach (var player in GameObject.FindGameObjectsWithTag("Player"))
        {
            var body=player.GetComponent<CapsuleCollider2D>();
            if (!body || player.transform.Find("Ground body")) continue;
            var ground=new GameObject("Ground body");
            ground.layer=player.layer;
            ground.transform.SetParent(player.transform,false);
            var feet=ground.AddComponent<CapsuleCollider2D>();
            feet.direction=CapsuleDirection2D.Horizontal;
            feet.size=playerFootprintSize;
            feet.offset=playerFootprintOffset;
            body.isTrigger=true;
            var movement=player.GetComponent<PlayerMovement>();
            if (movement) movement.SetMovementCollider(feet);
        }
    }

    private void AlignToEastFence(SpriteRenderer building, SpriteRenderer[] renderers)
    {
        Vector3 edge = building.transform.TransformPoint(SourcePoint(building,buildingFenceAnchor));
        SpriteRenderer nearest = null; float score = float.PositiveInfinity;
        foreach (var fence in renderers)
        {
            if (fence.sprite != eastFenceSprite || fence.bounds.center.x < building.bounds.center.x) continue;
            float distance = Mathf.Abs(fence.bounds.center.x-edge.x) + Mathf.Abs(fence.bounds.center.y-edge.y)*.15f;
            if (distance < score) { score=distance; nearest=fence; }
        }
        if (nearest) building.transform.position += Vector3.right*(nearest.bounds.center.x-buildingFenceClearance-edge.x);
    }

    private void CreateBlockedGate(Transform generatedMap, Transform playerArea)
    {
        if (!playerArea || !gateSource || !gateSprite || !gateBlockerPrefab) return;
        SpriteRenderer target=null;
        foreach (var renderer in playerArea.GetComponentsInChildren<SpriteRenderer>(true))
            if (renderer.sprite == gateSource && (!target || renderer.bounds.center.x<target.bounds.center.x)) target=renderer;
        if (!target) return;
        Vector3 contact=target.transform.TransformPoint(SourcePoint(target,gateGroundPoint));
        target.sprite=gateSprite;
        target.gameObject.name="Cut-open north-west fence";
        var gateDepth=target.GetComponent<ActorDepthSorting>();
        if (!gateDepth) gateDepth=target.gameObject.AddComponent<ActorDepthSorting>();
        gateDepth.SetGroundOffset(SourcePoint(target,gateGroundPoint));
        // The narrow boundary backstop remains behind the visible obstruction.
        foreach (var old in target.GetComponents<Collider2D>())
            if (old.bounds.size.x>old.bounds.size.y) old.enabled=false;
        var boundary=target.gameObject.AddComponent<BoxCollider2D>();
        boundary.size=new Vector2(gateSource.rect.width/gateSource.pixelsPerUnit,.18f);
        boundary.offset=SourcePoint(target,gateGroundPoint-Vector2.up*.03f);
        var blocker=Instantiate(gateBlockerPrefab,generatedMap);
        blocker.name="Blocked cut-open gate";
        var image=blocker.GetComponentInChildren<SpriteRenderer>();
        float width=image.sprite.rect.width/image.sprite.pixelsPerUnit*Mathf.Abs(image.transform.lossyScale.x);
        blocker.transform.localScale*=gateBlockerWidth/Mathf.Max(.01f,width);
        Vector3 basePoint=image.transform.TransformPoint(SourcePoint(image,blockerGroundPoint));
        blocker.transform.position+=contact+Vector3.down*gateBlockerFrontOffset-basePoint;
    }

    private void BuildLookup()
    {
        if (lookup != null) return;
        lookup = new Dictionary<Sprite, List<Variant>>();
        foreach (var variant in variants)
        {
            if (variant == null || !variant.source || !variant.unified) continue;
            if (!lookup.TryGetValue(variant.source, out var choices)) lookup.Add(variant.source, choices = new List<Variant>());
            choices.Add(variant);
        }
    }

    public int Apply(Transform generatedMap)
    {
        BuildLookup();
        int changed = 0;
        foreach (var renderer in generatedMap.GetComponentsInChildren<SpriteRenderer>(true))
        {
            var source = renderer.sprite;
            if (!source || renderer.forceRenderingOff || !lookup.TryGetValue(source, out var choices)) continue;
            Vector3 scale = renderer.transform.lossyScale;
            Variant best = null; float score = float.PositiveInfinity;
            foreach (var choice in choices)
            {
                float difference = Mathf.Abs(Mathf.Log(Mathf.Max(.0001f, Mathf.Abs(scale.x)) / choice.worldScale.x))
                    + Mathf.Abs(Mathf.Log(Mathf.Max(.0001f, Mathf.Abs(scale.y)) / choice.worldScale.y));
                if (difference < score) { best = choice; score = difference; }
            }
            if (best == null) continue;
            // Scale a visual child independently: the original transforms and
            // collider-bearing renderer retain their original sizes and pivots.
            Vector2 originalSize = source.rect.size / source.pixelsPerUnit;
            Vector2 pixels = best.unified.rect.size;
            Vector2 paddedSize = new Vector2(originalSize.x * pixels.x / (pixels.x - best.padding * 2),
                originalSize.y * pixels.y / (pixels.y - best.padding * 2));
            Vector2 visualScale = paddedSize / (pixels / best.unified.pixelsPerUnit);
            bool hasParts = best.layers != null && best.layers.Exists(layer=>!layer.groundOnly && layer.sprite);
            if (!hasParts) CreateVisual(renderer,best.unified,"Unified map artwork",visualScale,best.groundPoint,false,Vector2.zero);
            if (best.layers != null) foreach (var layer in best.layers)
                if (layer.sprite) CreateVisual(renderer,layer.sprite,layer.name,visualScale,layer.groundPoint,layer.groundOnly,layer.offset);
            renderer.forceRenderingOff = true;
            changed++;
        }
        return changed;
    }

    private void CreateVisual(SpriteRenderer renderer, Sprite sprite, string name,
        Vector2 visualScale, Vector2 groundPoint, bool groundOnly, Vector2 offset)
    {
        var visual = new GameObject(name);
        visual.layer = renderer.gameObject.layer;
        visual.transform.SetParent(renderer.transform, false);
        visual.transform.localScale = new Vector3(visualScale.x, visualScale.y, 1);
        visual.transform.localPosition=Vector2.Scale(renderer.sprite.rect.size/renderer.sprite.pixelsPerUnit,new Vector2(offset.x,-offset.y));
        var image = visual.AddComponent<SpriteRenderer>();
        image.sprite = sprite;
        image.sharedMaterials = renderer.sharedMaterials;
        image.color = renderer.color;
        image.flipX = renderer.flipX;
        image.flipY = renderer.flipY;
        image.sortingLayerID = renderer.sortingLayerID;
        image.sortingOrder = groundOnly ? groundEffectSortingOrder : renderer.sortingOrder;
        image.spriteSortPoint = renderer.spriteSortPoint;
        image.maskInteraction = renderer.maskInteraction;
        image.renderingLayerMask = renderer.renderingLayerMask;
        image.shadowCastingMode = renderer.shadowCastingMode;
        image.receiveShadows = renderer.receiveShadows;
        image.enabled = renderer.enabled;
        if (groundOnly) return;
        Vector3 point=renderer.transform.TransformPoint(SourcePoint(renderer,groundPoint));
        var pedestal=renderer.GetComponentInParent<ItemPedestal>();
        var sorted=pedestal ? pedestal.transform : visual.transform;
        var depth=sorted.GetComponent<ActorDepthSorting>();
        if (!depth) depth=sorted.gameObject.AddComponent<ActorDepthSorting>();
        depth.SetGroundOffset(sorted.InverseTransformPoint(point));
    }
}
