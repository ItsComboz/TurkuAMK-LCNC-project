using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>Stage1 artwork, ground footprints and independently depth-sorted overhead parts.</summary>
[CreateAssetMenu(menuName = "Horsing Around/Map Art Style")]
public sealed class MapArtStyleProfile : ScriptableObject
{
    [Header("Baked artwork density, matched to the Stage1 display grid")]
    [Tooltip("Recorded by Tools/MapAssetUnifier.py. Change its configuration and regenerate to change artwork density.")]
    [SerializeField, Min(1)] private float pixelsPerWorldUnit = 18f;
    [SerializeField] private List<Variant> variants = new List<Variant>();
    [SerializeField] private int groundEffectSortingOrder = 2;
    [Header("Upper fence joints")]
    [SerializeField] private Sprite horizontalFenceSource;
    [SerializeField] private int northFenceSortingOrder = 500;
    [SerializeField] private Vector2 upperCornerSideAnchor = new Vector2(.935f,.11f);
    [SerializeField] private Vector2 upperSideAnchor = new Vector2(.67f,.045f);
    [SerializeField] private Vector2 upperCornerBottomAnchor = new Vector2(.935f,.94f);
    [SerializeField, Range(.02f,.2f)] private float sideTopCapFraction = .08f;
    [SerializeField, Range(.02f,.2f)] private float sideBottomCapFraction = .07f;
    [SerializeField] private Vector2 sideShaftSample = new Vector2(400f/828,473f/828);
    [SerializeField, Min(.1f)] private float minimumFencePostSpacing = 3;
    [SerializeField] private Rect fenceGlobeCrop = new Rect(.875f,0,.125f,.087f);
    [SerializeField, Range(0,.1f)] private float northRailTrim = .035f;
    [SerializeField, Range(.2f,.5f)] private float northEndFenceBottom = .34f;
    [SerializeField, Range(.15f,.3f)] private float northLowerClampTrimStart = .25f;
    [Header("Outside rail tips at the arena corners")]
    [SerializeField, Range(0,.05f)] private float cornerRailTrimWidth = .019f;
    [SerializeField, Tooltip("Top and bottom of the rail/clamp band, in normalized top-left sprite coordinates.")]
    private Vector2 cornerRailTrimBand = new Vector2(.125f,.22f);
    [Header("Ground footprints (normalized source coordinates, top-left origin)")]
    [SerializeField] private List<SpatialRule> spatialRules = new List<SpatialRule>();
    [SerializeField, Min(0), Tooltip("Conservative clearance around each solid base, in world units.")]
    private float footprintSafetyMargin = .12f;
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
    [SerializeField] private Vector2 buildingFenceAnchor = new Vector2(.945f,.94f);
    [SerializeField] private Vector2 buildingFenceRearAnchor = new Vector2(.945f,.26f);
    [SerializeField] private Vector2 buildingUpperFenceAnchor = new Vector2(.945f,.20f);
    [SerializeField] private Vector2 buildingLowerFenceAnchor = new Vector2(.945f,.78f);
    [Header("Decorative access road beyond the east boundary")]
    [SerializeField] private Material accessRoadBlendMaterial;
    [SerializeField, Min(.1f)] private float accessRoadWidth = 6.5f;
    [SerializeField, Min(1)] private float accessRoadLength = 60;
    [SerializeField, Min(.01f)] private float accessRoadBlendWidth = .8f;
    [SerializeField] private float accessRoadCenterOffsetY;
    [Header("Mihail home relative to the construction site")]
    [SerializeField] private Vector2 bossHomePoint = new Vector2(.71f,1.22f);
    [SerializeField] private Vector2 entryClearanceMin = new Vector2(.76f,.96f);
    [SerializeField] private Vector2 entryClearanceMax = new Vector2(.92f,1.12f);
    [SerializeField] private Vector2 entryObstacleParkingPoint = new Vector2(.57f,1.08f);
    [SerializeField, Min(0)] private float entryObstacleSpacing = .14f;
    [Header("Victory exit (normalized source coordinates, top-left origin)")]
    [SerializeField] private Vector2 exitApproachPoint = new Vector2(.765f, 1.06f);
    [SerializeField] private Vector2 exitInsidePoint = new Vector2(.765f, .66f);
    [Header("Stage1 player ground contact (the original body remains a hurt trigger)")]
    [SerializeField] private bool usePlayerGroundCollider = true;
    [SerializeField] private Vector2 playerFootprintSize = new Vector2(1.08f,.54f);
    [SerializeField] private Vector2 playerFootprintOffset = new Vector2(0,.144f);

    [Serializable]
    public sealed class Variant
    {
        public Sprite source;
        public Sprite unified;
        public Vector2 worldScale = Vector2.one;
        [Min(0)] public int padding;
        public Vector2 groundPoint = new Vector2(.5f, .9f);
        public bool groundOnly;
        public List<VisualLayer> layers = new List<VisualLayer>();
    }

    [Serializable] public sealed class VisualLayer
    {
        public string name;
        public Sprite sprite;
        public Vector2 groundPoint;
        public bool groundOnly;
        public Vector2 offset;
        public int sortingOrderOffset;
    }
    [Serializable] public sealed class Footprint { public Vector2[] points; }
    [Serializable] public sealed class SpatialRule
    {
        public Sprite source;
        public float rotationDegrees;
        public Vector2 scaleMultiplier = Vector2.one;
        public bool alignEastFence;
        public bool movableEntryObstacle;
        public bool depthSortUnchanged;
        public Vector2 groundPoint;
        public List<Footprint> footprints = new List<Footprint>();
    }

    public float PixelsPerWorldUnit => pixelsPerWorldUnit;
    private Dictionary<Sprite, List<Variant>> lookup;
    private readonly List<FenceGap> fenceGaps = new List<FenceGap>();
    private struct FenceGap { public float x, upper, lower, ground; }
    private struct FenceNode { public Vector3 point; public int kind; }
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
        fenceGaps.Clear();
        foreach (var rule in spatialRules) if (rule.source) rules[rule.source] = rule;
        if(gateSprite && gateSource && rules.TryGetValue(gateSource,out var gateRule))rules[gateSprite]=gateRule;
        var renderers = generatedMap.GetComponentsInChildren<SpriteRenderer>(true);
        float northFenceHeight=float.NegativeInfinity;
        foreach (var fence in renderers)
            if (fence.sprite==horizontalFenceSource && rules.TryGetValue(fence.sprite,out var fenceRule))
                northFenceHeight=Mathf.Max(northFenceHeight,fence.transform.TransformPoint(SourcePoint(fence,fenceRule.groundPoint)).y);
        foreach (var renderer in renderers)
        {
            if (!renderer.sprite || !rules.TryGetValue(renderer.sprite, out var rule)) continue;
            if (rule.scaleMultiplier.x>0 && rule.scaleMultiplier.y>0 && rule.scaleMultiplier!=Vector2.one)
            {
                Vector3 contact=renderer.transform.TransformPoint(SourcePoint(renderer,buildingFenceAnchor));
                renderer.transform.localScale=Vector3.Scale(renderer.transform.localScale,new Vector3(rule.scaleMultiplier.x,rule.scaleMultiplier.y,1));
                renderer.transform.position+=contact-renderer.transform.TransformPoint(SourcePoint(renderer,buildingFenceAnchor));
            }
            if (Mathf.Abs(rule.rotationDegrees) > .001f)
                renderer.transform.localRotation *= Quaternion.Euler(0,0,rule.rotationDegrees);
            if (rule.alignEastFence)
            {
                AlignToEastFence(renderer, renderers,generatedMap);
                var exit = renderer.GetComponent<StageExit>();
                if (!exit) exit = renderer.gameObject.AddComponent<StageExit>();
                exit.Configure(SourcePoint(renderer, exitApproachPoint), SourcePoint(renderer, exitInsidePoint));
                SpriteRenderer roadGround=null;
                var groundSizes=new Dictionary<int,int>();int mostCommon=0;
                foreach(var ground in renderers)
                    if(ground.sprite && ground.sprite.name.StartsWith("ground_tile_",StringComparison.OrdinalIgnoreCase))
                    {
                        int size=Mathf.RoundToInt(ground.bounds.size.x*100);
                        groundSizes.TryGetValue(size,out int count);groundSizes[size]=++count;
                        if(count>mostCommon){mostCommon=count;roadGround=ground;}
                    }
                if(roadGround)
                {
                    Vector3 centre=renderer.bounds.center+Vector3.up*accessRoadCenterOffsetY;
                    Vector3 edge=renderer.transform.TransformPoint(SourcePoint(renderer,buildingFenceAnchor));
                    var road=new GameObject("Outside construction access road").AddComponent<MapConstructionAccessRoad>();
                    road.transform.SetParent(generatedMap,false);
                    road.Configure(roadGround,accessRoadBlendMaterial,new Vector2(edge.x-.2f,centre.y),accessRoadLength,accessRoadWidth,accessRoadBlendWidth);
                }
            }
        }
        CreateBlockedGate(generatedMap, playerArea);
        AssembleSideFences(generatedMap);
        TrimOutsideCornerRails(generatedMap);
        foreach (var renderer in generatedMap.GetComponentsInChildren<SpriteRenderer>(true))
        {
            if (!renderer.sprite || !rules.TryGetValue(renderer.sprite, out var rule)) continue;
            if (renderer.sprite==gateSource || renderer.sprite==gateSprite)
            {
                var previous=renderer.GetComponent<ActorDepthSorting>();if(previous)previous.enabled=false;
                var group=renderer.GetComponent<SortingGroup>();if(!group)group=renderer.gameObject.AddComponent<SortingGroup>();
                group.sortingOrder=northFenceSortingOrder-1;
                continue;
            }
            if (rule.depthSortUnchanged)
            {
                var depth=renderer.GetComponent<ActorDepthSorting>();
                if (!depth) depth=renderer.gameObject.AddComponent<ActorDepthSorting>();
                depth.SetGroundOffset(SourcePoint(renderer,rule.groundPoint));
                if (renderer.sprite==horizontalFenceSource && renderer.transform.TransformPoint(SourcePoint(renderer,rule.groundPoint)).y>=northFenceHeight-.75f)
                {
                    // This fence is outside the continuous north backstop.
                    // Nobody inside the arena should be behind its wire mesh.
                    depth.enabled=false;
                    renderer.GetComponent<SortingGroup>().sortingOrder=northFenceSortingOrder;
                }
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
                collider.SetPath(i,GroundFootprintUtility.Expand(footprint.transform,points,footprintSafetyMargin));
            }
        }
        Physics2D.SyncTransforms();
        ClearBuildingEntries(generatedMap,rules);
        foreach(var building in generatedMap.GetComponentsInChildren<SpriteRenderer>(true))
            if(building.sprite && rules.TryGetValue(building.sprite,out var rule) && rule.alignEastFence)
                foreach(var boss in generatedMap.GetComponentsInChildren<SlabMihailMovement>())
                    boss.SetHomePosition(building.transform.TransformPoint(SourcePoint(building,bossHomePoint)),true);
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

    private void AlignToEastFence(SpriteRenderer building, SpriteRenderer[] renderers,Transform generatedMap)
    {
        Vector3 edge = building.transform.TransformPoint(SourcePoint(building,buildingFenceAnchor));
        SpriteRenderer nearest = null; float score = float.PositiveInfinity;
        foreach (var fence in renderers)
        {
            if (fence.sprite != eastFenceSprite || fence.bounds.center.x < building.bounds.center.x) continue;
            float distance = Mathf.Abs(fence.bounds.center.x-edge.x) + Mathf.Abs(fence.bounds.center.y-edge.y)*.15f;
            if (distance < score) { score=distance; nearest=fence; }
        }
        if (!nearest) return;
        Vector3 rear=building.transform.TransformPoint(SourcePoint(building,buildingFenceRearAnchor));
        float angle=Vector2.SignedAngle(edge-rear,Vector2.down);
        building.transform.rotation=Quaternion.AngleAxis(angle,Vector3.forward)*building.transform.rotation;
        building.transform.position+=edge-building.transform.TransformPoint(SourcePoint(building,buildingFenceAnchor));
        edge=building.transform.TransformPoint(SourcePoint(building,buildingFenceAnchor));
        // The column centre and the existing fence shaft share one line.
        building.transform.position+=Vector3.right*(nearest.transform.TransformPoint(SourcePoint(nearest,new Vector2(.67f,.97f))).x-edge.x);
        rear=building.transform.TransformPoint(SourcePoint(building,buildingFenceRearAnchor));
        edge=building.transform.TransformPoint(SourcePoint(building,buildingFenceAnchor));
        Vector3 upper=building.transform.TransformPoint(SourcePoint(building,buildingUpperFenceAnchor));
        Vector3 lower=building.transform.TransformPoint(SourcePoint(building,buildingLowerFenceAnchor));
        fenceGaps.Add(new FenceGap{ x=edge.x,upper=upper.y,lower=lower.y,ground=edge.y });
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
            if ((hasParts || best.groundOnly) && !renderer.GetComponentInParent<ItemPedestal>())
            {
                // A corner's horizontal panel and vertical return need their
                // own ground depths. A parent group would trap those child
                // groups under the old whole-corner sorting point.
                var previousDepth = renderer.GetComponent<ActorDepthSorting>();
                if (previousDepth) previousDepth.enabled = false;
                var previousGroup = renderer.GetComponent<SortingGroup>();
                if (previousGroup) previousGroup.enabled = false;
            }
            if (!hasParts) CreateVisual(renderer,best.unified,"Unified map artwork",visualScale,best.groundPoint,best.groundOnly,Vector2.zero,0);
            if (best.layers != null) foreach (var layer in best.layers)
                if (layer.sprite) CreateVisual(renderer,layer.sprite,layer.name,visualScale,layer.groundPoint,layer.groundOnly,layer.offset,layer.sortingOrderOffset);
            renderer.forceRenderingOff = true;
            changed++;
        }
        return changed;
    }

    private void CreateVisual(SpriteRenderer renderer, Sprite sprite, string name,
        Vector2 visualScale, Vector2 groundPoint, bool groundOnly, Vector2 offset, int sortingOrderOffset)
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
        image.sortingOrder = groundOnly ? groundEffectSortingOrder + sortingOrderOffset : renderer.sortingOrder + sortingOrderOffset;
        image.spriteSortPoint = renderer.spriteSortPoint;
        image.maskInteraction = renderer.maskInteraction;
        image.renderingLayerMask = renderer.renderingLayerMask;
        image.shadowCastingMode = renderer.shadowCastingMode;
        image.receiveShadows = renderer.receiveShadows;
        image.enabled = renderer.enabled;
        if (groundOnly) return;
        Vector3 point=renderer.transform.TransformPoint(SourcePoint(renderer,groundPoint));
        var pedestal=renderer.GetComponentInParent<ItemPedestal>();
        // The pedestal sorts its box, icon and front lip as one grounded group.
        // Its physical base owns that depth; a decorative sprite cannot reset it.
        if (pedestal) return;
        var sorted=visual.transform;
        var depth=sorted.GetComponent<ActorDepthSorting>();
        if (!depth) depth=sorted.gameObject.AddComponent<ActorDepthSorting>();
        depth.SetGroundOffset(sorted.InverseTransformPoint(point));
    }

    private void AssembleSideFences(Transform generatedMap)
    {
        var renderers=generatedMap.GetComponentsInChildren<SpriteRenderer>(true);
        foreach(var north in renderers)
        {
            if(north.sprite!=gateSource && north.sprite!=gateSprite)continue;
            string rootName="Side fence assembly "+(north.flipX?"west":"east");
            if(generatedMap.Find(rootName))continue;
            Vector3 head=north.transform.TransformPoint(SourcePoint(north,upperCornerSideAnchor));
            SpriteRenderer reference=null,south=null;float nearest=float.PositiveInfinity,southDistance=float.PositiveInfinity;
            float southY=float.PositiveInfinity;Vector3 tail=Vector3.zero;
            foreach(var r in renderers)if(r.sprite==horizontalFenceSource)southY=Mathf.Min(southY,r.bounds.center.y);
            var column=new List<SpriteRenderer>();
            foreach(var r in renderers)
            {
                if(r.sprite==eastFenceSprite && Mathf.Abs(r.transform.TransformPoint(SourcePoint(r,upperSideAnchor)).x-head.x)<2)
                {
                    column.Add(r);float distance=Mathf.Abs(r.bounds.center.y-head.y);
                    if(distance<nearest){nearest=distance;reference=r;}
                }
                if(r.sprite==horizontalFenceSource && r.bounds.center.y<southY+1)
                    foreach(float postX in new[]{.062f,.94f})
                    {
                        Vector3 join=r.transform.TransformPoint(SourcePoint(r,new Vector2(postX,.07f)));
                        float distance=Mathf.Abs(join.x-head.x);
                        if(distance<southDistance){southDistance=distance;south=r;tail=join;}
                    }
            }
            if(!reference || !south)continue;
            float lineX=reference.transform.TransformPoint(SourcePoint(reference,upperSideAnchor)).x;
            foreach(var gap in fenceGaps)if(Mathf.Abs(gap.x-lineX)<2){lineX=gap.x;break;}
            float correction=lineX-head.x;
            north.transform.position+=Vector3.right*correction;head.x=lineX;
            if(north.sprite==gateSprite)
            {
                var blocker=generatedMap.Find("Blocked cut-open gate");if(blocker)blocker.position+=Vector3.right*correction;
            }
            var root=new GameObject(rootName).transform;root.SetParent(generatedMap,false);
            tail.x=head.x;
            var nodes=new List<FenceNode>{new FenceNode{point=head,kind=1},new FenceNode{point=tail,kind=4}};
            foreach(var r in column)
            {
                Vector3 point=r.transform.TransformPoint(SourcePoint(r,upperSideAnchor));point.x=head.x;
                if(point.y>=head.y-minimumFencePostSpacing || point.y<=tail.y+minimumFencePostSpacing)continue;
                bool replaced=false;
                foreach(var gap in fenceGaps)
                    if(Mathf.Abs(gap.x-head.x)<2 && point.y<gap.upper+minimumFencePostSpacing && point.y>Mathf.Min(gap.lower,gap.ground)-minimumFencePostSpacing)replaced=true;
                if(!replaced)nodes.Add(new FenceNode{point=point,kind=0});
            }
            foreach(var gap in fenceGaps)if(Mathf.Abs(gap.x-head.x)<2)
            {
                nodes.Add(new FenceNode{point=new Vector3(head.x,gap.upper,head.z),kind=2});
                nodes.Add(new FenceNode{point=new Vector3(head.x,gap.lower,head.z),kind=3});
            }
            nodes.Sort((a,b)=>b.point.y.CompareTo(a.point.y));
            for(int i=nodes.Count-2;i>0;i--)
                if(nodes[i].kind==0 && (nodes[i-1].point.y-nodes[i].point.y<minimumFencePostSpacing || nodes[i].point.y-nodes[i+1].point.y<minimumFencePostSpacing))nodes.RemoveAt(i);
            float globeOffset=north.transform.TransformPoint(SourcePoint(north,new Vector2(.935f,.045f))).y-head.y;
            for(int i=0;i<nodes.Count-1;i++)
            {
                var start=nodes[i];var end=nodes[i+1];if(start.kind==2 && end.kind==3)continue;
                Vector3 stop=end.point;if(end.kind==0)stop.y+=globeOffset+north.sprite.rect.height/north.sprite.pixelsPerUnit*Mathf.Abs(north.transform.lossyScale.y)*fenceGlobeCrop.height*.46f;
                string spanName=start.kind==3?"Building lower side fence":end.kind==2?"Building upper side fence":"Side span "+i;
                var strip=CreateFittedSideStrip(reference,root,spanName,start.point,stop,north.flipX,end.kind==2);
                if(start.kind==0)CreateFenceGlobe(north,strip,start.point+Vector3.up*globeOffset);
            }
            foreach(var r in column)r.forceRenderingOff=true;
            float clampStart=Mathf.Min(northLowerClampTrimStart,northEndFenceBottom);
            CreateNativeSlice(north,0,clampStart,"North end fence",northRailTrim);
            if (clampStart<northEndFenceBottom)
                CreateNativeSlice(north,clampStart,northEndFenceBottom,"North lower rail",northRailTrim,northRailTrim);
            FitNorthRailEnd(north,renderers);
        }
    }

    private void TrimOutsideCornerRails(Transform generatedMap)
    {
        if (!horizontalFenceSource || cornerRailTrimWidth<=0) return;
        var fences=new List<SpriteRenderer>();
        float south=float.PositiveInfinity;
        foreach (var image in generatedMap.GetComponentsInChildren<SpriteRenderer>(true))
            if (image.sprite==horizontalFenceSource) { fences.Add(image);south=Mathf.Min(south,image.bounds.center.y); }
        float west=float.PositiveInfinity,east=float.NegativeInfinity;
        foreach (var image in fences) if (image.bounds.center.y<south+.75f)
        { west=Mathf.Min(west,image.bounds.min.x);east=Mathf.Max(east,image.bounds.max.x); }
        foreach (var image in fences)
        {
            if (image.bounds.center.y>=south+.75f || image.transform.Find("Corner rail trim")) continue;
            bool trimWest=Mathf.Abs(image.bounds.min.x-west)<.02f;
            bool trimEast=Mathf.Abs(image.bounds.max.x-east)<.02f;
            if (!trimWest && !trimEast) continue;
            // Only the rail protruding outwards from the corner post is removed.
            // The globe, clamp outline, complete shaft and concrete foot stay intact.
            var source=image.sprite;int width=Mathf.RoundToInt(source.rect.width),height=Mathf.RoundToInt(source.rect.height);
            int inset=Mathf.Clamp(Mathf.RoundToInt(width*cornerRailTrimWidth),0,width/4);
            int top=Mathf.Clamp(Mathf.RoundToInt(height*cornerRailTrimBand.x),1,height-2);
            int bottom=Mathf.Clamp(Mathf.RoundToInt(height*cornerRailTrimBand.y),top+1,height-1);
            int left=(image.flipX?trimEast:trimWest)?inset:0;
            int right=(image.flipX?trimWest:trimEast)?inset:0;
            var root=new GameObject("Corner rail trim");root.layer=image.gameObject.layer;root.transform.SetParent(image.transform,false);
            var owner=root.AddComponent<GeneratedMapSpriteOwner>();
            CreateCornerRailSlice(image,root.transform,owner,"Globe",new Rect(0,height-top,width,top));
            CreateCornerRailSlice(image,root.transform,owner,"Trimmed rail",new Rect(left,height-bottom,width-left-right,bottom-top));
            CreateCornerRailSlice(image,root.transform,owner,"Post and foot",new Rect(0,0,width,height-bottom));
            image.forceRenderingOff=true;
        }
    }

    private static void CreateCornerRailSlice(SpriteRenderer source,Transform parent,GeneratedMapSpriteOwner owner,string name,Rect crop)
    {
        var original=source.sprite;
        var rect=new Rect(original.rect.x+crop.x,original.rect.y+crop.y,crop.width,crop.height);
        var sprite=Sprite.Create(original.texture,rect,new Vector2(.5f,.5f),original.pixelsPerUnit,0,SpriteMeshType.FullRect);
        sprite.name=name;owner.Own(sprite);
        var go=new GameObject(name);go.layer=source.gameObject.layer;go.transform.SetParent(parent,false);
        Vector2 centre=(crop.center-original.pivot)/original.pixelsPerUnit;
        if(source.flipX)centre.x=-centre.x;if(source.flipY)centre.y=-centre.y;
        go.transform.localPosition=centre;
        var image=go.AddComponent<SpriteRenderer>();image.sprite=sprite;image.sharedMaterials=source.sharedMaterials;image.color=source.color;
        image.flipX=source.flipX;image.flipY=source.flipY;image.sortingLayerID=source.sortingLayerID;image.sortingOrder=source.sortingOrder;
        image.spriteSortPoint=source.spriteSortPoint;image.maskInteraction=source.maskInteraction;image.renderingLayerMask=source.renderingLayerMask;
    }

    private void CreateFenceGlobe(SpriteRenderer source,Transform parent,Vector3 position)
    {
        var rect=source.sprite.rect;
        var crop=new Rect(rect.x+rect.width*fenceGlobeCrop.x,rect.y+rect.height*(1-fenceGlobeCrop.yMax),rect.width*fenceGlobeCrop.width,rect.height*fenceGlobeCrop.height);
        var sprite=Sprite.Create(source.sprite.texture,crop,new Vector2(.5f,.5f),source.sprite.pixelsPerUnit,0,SpriteMeshType.FullRect);
        var owner=parent.GetComponent<GeneratedMapSpriteOwner>();owner.Own(sprite);
        var go=new GameObject("Original fence globe");go.transform.SetParent(parent,false);go.transform.position=position;
        var scale=source.transform.lossyScale;var inherited=parent.lossyScale;go.transform.localScale=new Vector3(scale.x/inherited.x,scale.y/inherited.y,1);
        var image=go.AddComponent<SpriteRenderer>();image.sprite=sprite;image.sharedMaterials=source.sharedMaterials;image.color=source.color;image.flipX=source.flipX;
        image.sortingLayerID=source.sortingLayerID;image.sortingOrder=3;
    }

    private Transform CreateFittedSideStrip(SpriteRenderer reference,Transform parent,string name,Vector3 topCentre,Vector3 bottomCentre,bool flipX,bool bottomClamp=true)
    {
        var go=new GameObject(name);go.layer=reference.gameObject.layer;go.transform.SetParent(parent,false);
        go.transform.rotation=reference.transform.rotation;go.transform.localScale=reference.transform.lossyScale;go.transform.position=topCentre;
        float sourceHeight=reference.sprite.rect.height/reference.sprite.pixelsPerUnit;
        float sourceWidth=reference.sprite.rect.width/reference.sprite.pixelsPerUnit;
        float capTop=sourceHeight*sideTopCapFraction,capBottom=bottomClamp?sourceHeight*sideBottomCapFraction:0;
        float top=capTop*.5f,bottom=go.transform.InverseTransformPoint(bottomCentre).y-capBottom*.5f;
        float x=-(upperSideAnchor.x-.5f)*sourceWidth*(flipX?-1:1);
        var owner=go.AddComponent<GeneratedMapSpriteOwner>();
        AddFittedSidePart(reference,go.transform,owner,"Upper clamp",0,sideTopCapFraction,x,0,capTop,false,flipX);
        AddFittedSidePart(reference,go.transform,owner,"Original-size side shaft",sideShaftSample.x,sideShaftSample.y,
            x,(top-capTop+bottom+capBottom)*.5f,Mathf.Max(.01f,top-bottom-capTop-capBottom),true,flipX);
        if(bottomClamp)AddFittedSidePart(reference,go.transform,owner,"Lower clamp",1-sideBottomCapFraction,1,x,bottom+capBottom*.5f,capBottom,false,flipX);
        go.AddComponent<ActorDepthSorting>().SetGroundOffset(new Vector2(0,bottom));
        return go.transform;
    }

    private void FitNorthRailEnd(SpriteRenderer source,SpriteRenderer[] renderers)
    {
        Vector3 edge=source.transform.TransformPoint(SourcePoint(source,new Vector2(northRailTrim,.315f)));
        Vector3 target=edge;float nearest=3;
        foreach(var fence in renderers)if(fence.sprite==horizontalFenceSource)
            foreach(float x in new[]{.062f,.94f})
            {
                Vector3 point=fence.transform.TransformPoint(SourcePoint(fence,new Vector2(x,.605f)));
                float distance=Vector2.Distance(edge,point);
                if(distance<nearest){nearest=distance;target=point;}
            }
        if(nearest>=3 || Mathf.Abs(target.x-edge.x)<.02f)return;
        var original=source.sprite;var rect=original.rect;
        var crop=new Rect(rect.x+rect.width*northRailTrim,rect.y+rect.height*(1-northEndFenceBottom),rect.width*.10f,rect.height*northEndFenceBottom);
        var sprite=Sprite.Create(original.texture,crop,new Vector2(.5f,.5f),original.pixelsPerUnit,0,SpriteMeshType.FullRect);
        source.GetComponent<GeneratedMapSpriteOwner>().Own(sprite);
        var go=new GameObject("Rail fitted under neighbouring post");go.transform.SetParent(source.transform,false);
        Vector3 centre=source.transform.TransformPoint(SourcePoint(source,new Vector2(northRailTrim,northEndFenceBottom*.5f)));
        centre.x=(edge.x+target.x)*.5f;go.transform.position=centre;
        var image=go.AddComponent<SpriteRenderer>();image.sprite=sprite;image.sharedMaterials=source.sharedMaterials;image.color=source.color;
        image.flipX=!source.flipX;image.sortingLayerID=source.sortingLayerID;image.sortingOrder=source.sortingOrder;
        image.drawMode=SpriteDrawMode.Tiled;image.tileMode=SpriteTileMode.Continuous;
        image.size=new Vector2(Mathf.Abs(target.x-edge.x)/Mathf.Abs(source.transform.lossyScale.x),crop.height/original.pixelsPerUnit);
    }

    private static void CreateNativeSlice(SpriteRenderer source,float start,float end,string name,float trimLeft=0,float trimRight=0)
    {
        if(source.transform.Find(name))return;
        var original=source.sprite;
        int low=Mathf.Clamp(Mathf.RoundToInt((1-end)*original.rect.height),0,(int)original.rect.height);
        int high=Mathf.Clamp(Mathf.RoundToInt((1-start)*original.rect.height),low+1,(int)original.rect.height);
        float left=Mathf.Round(original.rect.width*trimLeft);
        float right=Mathf.Round(original.rect.width*trimRight);
        var rect=new Rect(original.rect.x+left,original.rect.y+low,Mathf.Max(1,original.rect.width-left-right),high-low);
        var sprite=Sprite.Create(original.texture,rect,new Vector2(.5f,.5f),original.pixelsPerUnit,0,SpriteMeshType.FullRect);
        sprite.name=name;
        var owner=source.GetComponent<GeneratedMapSpriteOwner>();if(!owner)owner=source.gameObject.AddComponent<GeneratedMapSpriteOwner>();owner.Own(sprite);
        var go=new GameObject(name);go.layer=source.gameObject.layer;go.transform.SetParent(source.transform,false);
        Vector2 centre=new Vector2((left+rect.width*.5f-original.pivot.x)/original.pixelsPerUnit,(low+rect.height*.5f-original.pivot.y)/original.pixelsPerUnit);
        if(source.flipX)centre.x=-centre.x;if(source.flipY)centre.y=-centre.y;go.transform.localPosition=centre;
        var image=go.AddComponent<SpriteRenderer>();image.sprite=sprite;image.sharedMaterials=source.sharedMaterials;image.color=source.color;
        image.flipX=source.flipX;image.flipY=source.flipY;image.sortingLayerID=source.sortingLayerID;image.sortingOrder=source.sortingOrder;
        source.forceRenderingOff=true;
    }

    private static void AddFittedSidePart(SpriteRenderer reference,Transform parent,GeneratedMapSpriteOwner owner,
        string name,float start,float end,float x,float y,float height,bool tiled,bool flipX)
    {
        var source=reference.sprite;var sourceRect=source.rect;
        int low=Mathf.RoundToInt((1-end)*sourceRect.height),high=Mathf.RoundToInt((1-start)*sourceRect.height);
        float trim=tiled?0:Mathf.Round(sourceRect.width*.27f);
        var rect=new Rect(sourceRect.x+trim,sourceRect.y+low,sourceRect.width-trim,Mathf.Max(1,high-low));
        x+=trim*.5f/source.pixelsPerUnit*(flipX?-1:1);
        var sprite=Sprite.Create(source.texture,rect,new Vector2(.5f,.5f),source.pixelsPerUnit,0,SpriteMeshType.FullRect);
        sprite.name=name;owner.Own(sprite);
        var part=new GameObject(name);part.layer=reference.gameObject.layer;part.transform.SetParent(parent,false);part.transform.localPosition=new Vector3(x,y,0);
        var image=part.AddComponent<SpriteRenderer>();image.sprite=sprite;image.sharedMaterials=reference.sharedMaterials;image.color=reference.color;
        image.flipX=flipX;image.sortingLayerID=reference.sortingLayerID;image.sortingOrder=1;
        if(tiled){image.drawMode=SpriteDrawMode.Tiled;image.tileMode=SpriteTileMode.Continuous;image.size=new Vector2(sourceRect.width/source.pixelsPerUnit,height);}
    }
}
