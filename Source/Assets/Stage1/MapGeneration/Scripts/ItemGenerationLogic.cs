using System.Collections.Generic;
using UnityEngine;

/// <summary>Places pooled item pedestals after ground/player placement and before enemy spawning.</summary>
[DisallowMultipleComponent, RequireComponent(typeof(MapGenerationLogic))]
public sealed class ItemGenerationLogic : MonoBehaviour
{
    [Header("Items")]
    [SerializeField] private ItemPedestal pedestalPrefab;
    [Tooltip("Optional. Empty: use the item pool saved on the pedestal prefab.")]
    [SerializeField] private ItemPoolDefinition itemPoolOverride;
    [SerializeField, Min(0)] private int minimumItems = 2;
    [SerializeField, Min(0)] private int maximumItems = 4;
    [Header("Placement (map tiles)")]
    [SerializeField, Min(1)] private int borderInsetTiles = 1;
    [SerializeField, Min(0)] private float minimumPlayerDistanceTiles = 2;
    [SerializeField, Min(0)] private float minimumItemDistanceTiles = 2.5f;
    [SerializeField, Range(0, .4f)] private float positionJitterInTiles = .2f;
    [Tooltip("Keep random enemy spawns out of this many neighboring cells around each item.")]
    [SerializeField, Min(0)] private int enemyExclusionRadiusTiles = 1;
    [SerializeField, Range(1, 16)] private int placementAttemptsPerCell = 4;
    [Header("Obstacle clearance (local map units, including the floating item)")]
    [SerializeField] private Vector2 placementFootprint = new Vector2(3, 3);
    [SerializeField] private Vector2 placementCenterOffset = new Vector2(0, .65f);
    [SerializeField] private LayerMask obstacleLayers = ~0;

    public int SpawnedItemCount { get; private set; }

    private Transform generatedItemsRoot;
    private readonly List<Vector2> placedPositions = new List<Vector2>();
    private readonly List<Collider2D> overlaps = new List<Collider2D>();

    private void OnValidate()
    {
        minimumItems = Mathf.Max(0, minimumItems);
        maximumItems = Mathf.Max(minimumItems, maximumItems);
        placementFootprint = new Vector2(Mathf.Max(.01f,placementFootprint.x),Mathf.Max(.01f,placementFootprint.y));
    }

    // The map owns generation order/lifetime; no independent Start() creates duplicate items.
    internal void GenerateItems(MapGenerationLogic map, bool[,] unavailableCells, Transform generatedMap)
    {
        ClearGeneratedItems();
        if (maximumItems <= 0) return;
        if (!pedestalPrefab)
        {
            Debug.LogWarning("Assign an item pedestal prefab to enable map item generation.",this);
            return;
        }

        var candidates = new List<Vector2Int>();
        int inset = Mathf.Max(map.PlayableInsetTiles, Mathf.Max(1,borderInsetTiles));
        for (int x=inset;x<map.MapSize-inset;x++)
        for (int y=inset;y<map.MapSize-inset;y++)
            if (!unavailableCells[x,y] && !map.IsProtectedCell(x,y)) candidates.Add(new Vector2Int(x,y));
        for (int i=candidates.Count-1;i>0;i--)
        {
            int other = Random.Range(0,i+1);
            (candidates[i],candidates[other]) = (candidates[other],candidates[i]);
        }
        int minimum = Mathf.Max(0,minimumItems);
        int maximum = Mathf.Max(minimum,maximumItems);
        int requested = Random.Range(Mathf.Min(minimum,candidates.Count),Mathf.Min(maximum,candidates.Count)+1);
        if (requested == 0) return;

        var players = GameObject.FindGameObjectsWithTag("Player");
        var playerPositions = new List<Vector2>();
        foreach (var player in players) playerPositions.Add(map.transform.InverseTransformPoint(player.transform.position));
        if (playerPositions.Count == 0) playerPositions.Add(map.transform.InverseTransformPoint(map.PlayerSpawnPosition));
        var filter = new ContactFilter2D { useTriggers = false };
        filter.SetLayerMask(obstacleLayers);
        Physics2D.SyncTransforms();

        // Inactive parent defers Awake/pool rolls until accepted positions and overrides are ready.
        var container = new GameObject("Generated Items");
        generatedItemsRoot = container.transform;
        generatedItemsRoot.SetParent(generatedMap,false);
        container.SetActive(false);
        foreach (var cell in candidates)
        {
            if (SpawnedItemCount >= requested) break;
            if (unavailableCells[cell.x,cell.y]) continue;
            for (int attempt=0;attempt<Mathf.Max(1,placementAttemptsPerCell);attempt++)
            {
                float jitter = Mathf.Clamp(positionJitterInTiles,0,.4f);
                Vector3 position = map.GetTilePosition(cell.x+Random.Range(-jitter,jitter),cell.y+Random.Range(-jitter,jitter));
                Vector2 local = map.transform.InverseTransformPoint(position);
                if (!HasClearDistance(local,playerPositions,minimumPlayerDistanceTiles*map.TileSpacing)
                    || !HasClearDistance(local,placedPositions,minimumItemDistanceTiles*map.TileSpacing)
                    || IsObstructed(map,position,filter)) continue;

                var pedestal = Instantiate(pedestalPrefab,position,
                    map.transform.rotation*pedestalPrefab.transform.rotation,generatedItemsRoot);
                if (itemPoolOverride) pedestal.ConfigurePoolBeforeSpawn(itemPoolOverride);
                placedPositions.Add(local);
                SpawnedItemCount++;
                int radius = Mathf.Max(0,enemyExclusionRadiusTiles);
                for (int x=Mathf.Max(0,cell.x-radius);x<=Mathf.Min(map.MapSize-1,cell.x+radius);x++)
                for (int y=Mathf.Max(0,cell.y-radius);y<=Mathf.Min(map.MapSize-1,cell.y+radius);y++)
                    unavailableCells[x,y] = true;
                break;
            }
        }
        container.SetActive(true);
        if (SpawnedItemCount < requested)
            Debug.LogWarning($"Placed {SpawnedItemCount}/{requested} item pedestals; reduce clearances or increase map size for more valid positions.",this);
    }

    private void OnDisable() => ClearGeneratedItems();

    private void ClearGeneratedItems()
    {
        if (generatedItemsRoot)
        {
            generatedItemsRoot.gameObject.SetActive(false);
            Destroy(generatedItemsRoot.gameObject);
        }
        generatedItemsRoot = null;
        placedPositions.Clear();
        SpawnedItemCount = 0;
    }

    private bool IsObstructed(MapGenerationLogic map, Vector3 position, ContactFilter2D filter)
    {
        Vector3 scale = map.transform.lossyScale;
        Vector2 size = new Vector2(Mathf.Max(.01f,placementFootprint.x)*Mathf.Abs(scale.x),
            Mathf.Max(.01f,placementFootprint.y)*Mathf.Abs(scale.y));
        Vector3 center = position+map.transform.TransformVector(placementCenterOffset);
        overlaps.Clear();
        Physics2D.OverlapBox(center,size,map.transform.eulerAngles.z,filter,overlaps);
        return overlaps.Count > 0;
    }

    private static bool HasClearDistance(Vector2 position, List<Vector2> others, float minimumDistance)
    {
        float squared = Mathf.Max(0,minimumDistance)*Mathf.Max(0,minimumDistance);
        foreach (var other in others) if ((position-other).sqrMagnitude < squared) return false;
        return true;
    }
}
