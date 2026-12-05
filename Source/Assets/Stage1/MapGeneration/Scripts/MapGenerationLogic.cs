using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.Scripting.APIUpdating;

[MovedFrom(true, null, null, "Mapgenerationlogic")]
public sealed class MapGenerationLogic : MonoBehaviour
{
    [Header("Map")]
    [Min(1)]
    [SerializeField] private int mapSize = 10;
    [Min(0.01f)]
    [SerializeField] private float tileSpacing = 1f;
    [Tooltip("Outer grid rows reserved for the boundary, excluded from the playable ground.")]
    [SerializeField, Min(0)] private int boundaryInsetTiles = 1;
    [Header("Continuous arena collision")]
    [SerializeField] private bool closeArenaBoundary = true;
    [SerializeField, Min(.1f)] private float boundaryWallThickness = 2f;
    [Tooltip("Solid inner edge sits slightly inside the arena fence; prevents slipping behind posts and between prefab seams.")]
    [SerializeField, Min(0)] private float boundarySafetyInset = .25f;
    [Header("Unified Stage1 artwork")]
    [SerializeField] private MapArtStyleProfile artStyle;
    [Header("Player spawn relative to NorthWest area")]
    [FormerlySerializedAs("playerToCenter")]
    [SerializeField] private Transform playerSpawnPoint;
    [Tooltip("Player spawn offset from the centre of the NorthWest area prefab, measured in map tiles.")]
    [SerializeField] private Vector2 playerSpawnOffsetFromNorthWestAreaTiles;
    [SerializeField, Min(0)] private int spawnSafeRadiusTiles = 1;
    [SerializeField, Min(0)] private float playerSpawnSpacing = 2;
    [SerializeField, Range(.05f, .3f)] private float spawnSearchStepInTiles = .2f;

    [Header("Interior tiles")]
    [SerializeField] private GameObject[] centerTiles;

    [Header("Optional ground edge overrides (empty uses interior tiles)")]
    [SerializeField] private GameObject[] northTiles;
    [SerializeField] private GameObject[] eastTiles;
    [SerializeField] private GameObject[] southTiles;
    [SerializeField] private GameObject[] westTiles;
    [SerializeField] private GameObject[] northEastCornerTiles;
    [SerializeField] private GameObject[] southWestCornerTiles;

    [Header("Background forest")]
    [SerializeField] private bool generateForest = true;
    [SerializeField] private Sprite forestSprite;
    [SerializeField, Min(.1f)] private float forestHeightTiles = 1.25f;
    [SerializeField, Range(.01f, .25f)] private float forestOverlapFraction = .06f;
    [SerializeField, Range(.5f, .9f)] private float forestDepthOverlapFraction = .78f;
    [SerializeField, Min(0)] private float forestDistanceOutsideMapTiles = .08f;
    [SerializeField, Min(0)] private float forestSidePaddingTiles = 2f;
    [SerializeField] private int forestSortingOrder = -10;
    [SerializeField] private Color forestBackdropColor = new Color(.25f, .21f, .13f, 1);
    [SerializeField] private Material backgroundMaterial;

    [Header("Grass outside the arena")]
    [SerializeField] private bool generateGrassBackground = true;
    [SerializeField] private Sprite grassBackgroundSprite;
    [Tooltip("Width of one repeating texture, relative to a map tile. Does not affect the arena ground.")]
    [SerializeField, Min(.01f)] private float grassBackgroundTileSizeTiles = 1f / 3f;
    [SerializeField] private Color grassBackgroundTint = Color.white;
    [SerializeField] private int grassBackgroundSortingOrder = -32759;

    [Header("Sand / grass border")]
    [SerializeField] private bool blendGroundEdges = true;
    [SerializeField] private Material groundEdgeMaterial;
    [SerializeField, Min(.01f), Tooltip("Width of sand fading outwards from the actual ground boundary, in map units.")]
    private float groundEdgeBlendWidth = .65f;
    [SerializeField, Range(0, .4f)] private float groundEdgeIrregularity = .12f;
    [SerializeField, Min(.01f)] private float groundEdgeNoiseScale = .45f;
    [SerializeField, Range(.5f, 2)] private float groundEdgeSoftness = 1;

    [Header("Reserved spawn area prefabs")]
    [Tooltip("Square reserved areas at the player and SouthEast corners, in tiles. Reduced on small maps.")]
    [SerializeField, Min(1)] private int reservedAreaSize = 3;
    [Tooltip("Optional complete start area. Empty: generate normal ground tiles instead.")]
    [SerializeField] private GameObject northWestAreaPrefab;
    [Tooltip("Optional complete SouthEast corner area. Random enemies and special tiles never spawn here.")]
    [SerializeField] private GameObject southEastAreaPrefab;

    [Header("Special tiles (2x2)")]
    [SerializeField] private GameObject[] specialTiles;
    [Min(0)]
    [SerializeField] private int maximumSpecialTiles = 0;

    [Header("Enemies")]
    [SerializeField, Min(1), Tooltip("Regular enemy population in co-op; applied after the item-room minimum, once per generation.")]
    private float coopEnemyCountMultiplier = 1.5f;
    [SerializeField] private GameObject[] enemyPrefabs;
    [Min(0)]
    [SerializeField] private int enemiesPerTileGroup = 2;
    [Min(1)]
    [SerializeField] private int tilesPerEnemyGroup = 2;
    [Tooltip("Keep enemy spawn cells this many tiles away from every map edge.")]
    [SerializeField, Min(0)] private int enemyBorderInsetTiles = 1;
    [SerializeField, Min(0)] private float enemySpawnClearance = .1f;
    [SerializeField, Range(1, 64)] private int enemySpawnAttempts = 16;

    public Vector3 PlayerSpawnPosition { get; private set; }
    public int MapSize => mapSize;
    public float TileSpacing => tileSpacing;
    internal int ScaleEnemyPopulation(int soloCount)
    {
        var network = HorsingAround.Networking.NetworkManager.Instance;
        // Keep authored guards in their work spots; add their co-op share to
        // the generated population instead of duplicating them in place.
        return network && network.Stage > 0
            ? Mathf.CeilToInt((soloCount + FixedEnemyCount) * coopEnemyCountMultiplier) - FixedEnemyCount : soloCount;
    }
    internal int FixedEnemyCount { get; private set; }
    public int PlayableInsetTiles => Mathf.Clamp(boundaryInsetTiles, 0, (mapSize - 1) / 2);
    public float PlayableHalfExtent => (mapSize - 2 * PlayableInsetTiles) * tileSpacing * .5f;
    public IReadOnlyList<Vector3> SpecialRoomPositions => specialRoomPositions;
    public IReadOnlyList<Transform> SpecialRoomRoots => specialRoomRoots;

    private readonly List<Vector3> specialRoomPositions = new List<Vector3>();
    private readonly List<Transform> specialRoomRoots = new List<Transform>();
    private readonly List<ItemPedestal[]> specialRoomPedestals = new List<ItemPedestal[]>();

    public bool IsSpecialRoomCollected(int index)
    {
        if (index < 0 || index >= specialRoomPedestals.Count) return false;
        ItemPedestal[] pedestals = specialRoomPedestals[index];
        if (pedestals.Length == 0) return false;
        foreach (var pedestal in pedestals)
            if (!pedestal || !pedestal.HasCollectedItem) return false;
        return true;
    }

    public Vector3 SouthEastAreaPosition
    {
        get
        {
            Vector2Int start = GetReservedAreaStart(false);
            float offset = (ReservedAreaSize - 1) * .5f;
            return GetTilePosition(start.x + offset, start.y + offset);
        }
    }

    private int ReservedAreaSize => Mathf.Clamp(reservedAreaSize, 1, Mathf.Max(1, (mapSize - 2 * PlayableInsetTiles) / 2));
    private readonly HashSet<string> missingCategoryWarnings = new HashSet<string>();
    private Transform generatedObjectsRoot;
    private Transform playerAreaRoot;
    private readonly List<Collider2D> spawnOverlaps = new List<Collider2D>();
    private Stage1EnemyPlacement enemyPlacement;

    private void Start()
    {
        GenerateMap();
    }

    public void GenerateMap()
    {
        var network = HorsingAround.Networking.NetworkManager.Instance;
        if (network && network.Stage > 0)
        {
            using (network.World.GenerationScope()) GenerateMapContents();
            if (generatedObjectsRoot) network.World.Bind(this, generatedObjectsRoot);
        }
        else GenerateMapContents();
    }

    private void GenerateMapContents()
    {
        if (mapSize < 1)
        {
            Debug.LogError("Map size must be at least 1.", this);
            return;
        }

        if (tileSpacing <= 0f)
        {
            Debug.LogError("Tile spacing must be greater than 0.", this);
            return;
        }

        if (tilesPerEnemyGroup < 1 || enemiesPerTileGroup < 0)
        {
            Debug.LogError("Enemy group settings must use a positive tile count and a non-negative enemy count.", this);
            return;
        }

        missingCategoryWarnings.Clear();
        specialRoomPositions.Clear();
        specialRoomRoots.Clear();
        specialRoomPedestals.Clear();
        ClearGeneratedObjects();
        enemyPlacement = GetComponent<Stage1EnemyPlacement>();
        if (enemyPlacement) enemyPlacement.ResetPopulation();
        if (enemyPlacement && !enemyPlacement.isActiveAndEnabled) enemyPlacement = null;

        GameObject generatedRootObject = new GameObject("Generated Map");
        generatedObjectsRoot = generatedRootObject.transform;
        generatedObjectsRoot.SetParent(transform, false);

        bool[,] specialTileCells = new bool[mapSize, mapSize];
        PlaceReservedAreaPrefabs(specialTileCells);
        PlaceSpecialTiles(specialTileCells);
        PlaceRegularTiles(specialTileCells);
        PlaceArenaCollision();
        foreach(var boss in generatedObjectsRoot.GetComponentsInChildren<SlabMihailMovement>())
        {
            Vector3 scale=transform.lossyScale;
            boss.SetArenaBounds(new Bounds(transform.position,new Vector3(PlayableHalfExtent*2*Mathf.Abs(scale.x),PlayableHalfExtent*2*Mathf.Abs(scale.y),1)));
        }
        if (artStyle) artStyle.PrepareGeometry(generatedObjectsRoot,playerAreaRoot);
        if (enemyPlacement)
        {
            var navigation = GetComponent<Stage1NavigationWorld>();
            if (!navigation) navigation = gameObject.AddComponent<Stage1NavigationWorld>();
            Vector3 scale = transform.lossyScale;
            navigation.SetBounds(new Bounds(transform.position,new Vector3(PlayableHalfExtent*2*Mathf.Abs(scale.x),PlayableHalfExtent*2*Mathf.Abs(scale.y),10)));
        }
        PlacePlayersAtSpawn();
        PlaceBackgroundForest();
        PlaceBackgroundGrass();
        PlaceGroundEdgeBlend();
        var itemGeneration = GetComponent<ItemGenerationLogic>();
        if (itemGeneration && itemGeneration.isActiveAndEnabled)
            itemGeneration.GenerateItems(this, specialTileCells, generatedObjectsRoot);
        SpawnEnemies(specialTileCells);
        if (artStyle) artStyle.Apply(generatedObjectsRoot);
    }

    private void ClearGeneratedObjects()
    {
        if (generatedObjectsRoot == null)
        {
            return;
        }

        generatedObjectsRoot.gameObject.SetActive(false);
        Destroy(generatedObjectsRoot.gameObject);
        generatedObjectsRoot = null;
    }

    private void PlaceArenaCollision()
    {
        if (!closeArenaBoundary) return;
        float inner = Mathf.Max(.1f, PlayableHalfExtent - Mathf.Min(boundarySafetyInset, PlayableHalfExtent * .1f));
        float thickness = Mathf.Max(.1f, boundaryWallThickness);
        var root = new GameObject("Arena collision").transform;
        root.SetParent(generatedObjectsRoot, false);
        for (int side=0;side<4;side++)
        {
            bool horizontal = side < 2;
            float sign = side % 2 == 0 ? 1 : -1;
            var wall = new GameObject(side == 0 ? "North boundary" : side == 1 ? "South boundary" : side == 2 ? "East boundary" : "West boundary");
            wall.layer = gameObject.layer;
            wall.transform.SetParent(root, false);
            wall.transform.localPosition = horizontal ? new Vector3(0,sign*(inner+thickness*.5f),0) : new Vector3(sign*(inner+thickness*.5f),0,0);
            var collider = wall.AddComponent<BoxCollider2D>();
            collider.size = horizontal ? new Vector2(inner*2+thickness*2,thickness) : new Vector2(thickness,inner*2+thickness*2);
        }
        Physics2D.SyncTransforms();
    }

    private void PlaceBackgroundForest()
    {
        if (!generateForest || !forestSprite || !backgroundMaterial) return;
        var root = new GameObject("Generated Forest").transform;
        root.SetParent(generatedObjectsRoot, false);
        root.localPosition = new Vector3(0, PlayableHalfExtent + Mathf.Max(0, forestDistanceOutsideMapTiles) * tileSpacing, 0);
        root.gameObject.AddComponent<MapForestBackground>().Configure(forestSprite, backgroundMaterial,
            tileSpacing * Mathf.Max(.1f, forestHeightTiles), forestOverlapFraction, forestDepthOverlapFraction,
            PlayableHalfExtent + Mathf.Max(0, forestSidePaddingTiles) * tileSpacing, forestSortingOrder, forestBackdropColor);
    }

    private void PlaceBackgroundGrass()
    {
        if (!generateGrassBackground || !grassBackgroundSprite || !backgroundMaterial) return;
        var root = new GameObject("Generated Grass Background").transform;
        root.SetParent(generatedObjectsRoot, false);
        root.gameObject.AddComponent<MapGrassBackground>().Configure(grassBackgroundSprite, backgroundMaterial,
            tileSpacing * Mathf.Max(.01f, grassBackgroundTileSizeTiles), grassBackgroundTint, grassBackgroundSortingOrder);
    }

    private void PlaceGroundEdgeBlend()
    {
        if (!blendGroundEdges || !groundEdgeMaterial || !generateGrassBackground) return;
        var root = new GameObject("Generated Sand Edge").transform;
        root.SetParent(generatedObjectsRoot, false);
        root.gameObject.AddComponent<MapGroundEdgeBlend>().Configure(generatedObjectsRoot, groundEdgeMaterial,
            groundEdgeBlendWidth, groundEdgeIrregularity, groundEdgeNoiseScale, groundEdgeSoftness);
    }

    private void PlaceSpecialTiles(bool[,] occupiedCells)
    {
        if (maximumSpecialTiles == 0)
        {
            return;
        }

        if (specialTiles == null || specialTiles.Length == 0)
        {
            WarnMissingCategory("special tiles");
            return;
        }

        List<Vector2Int> possibleAnchors = new List<Vector2Int>();

        // Keep the complete 2x2 room inside the playable area and away from
        // the playable edge, so special rooms never replace border tiles.
        int inset = PlayableInsetTiles;
        for (int x = inset + 1; x < mapSize - inset - 2; x++)
        {
            for (int y = inset + 1; y < mapSize - inset - 2; y++)
            {
                if (IsProtectedCell(x, y)
                    || IsProtectedCell(x + 1, y)
                    || IsProtectedCell(x, y + 1)
                    || IsProtectedCell(x + 1, y + 1))
                {
                    continue;
                }

                possibleAnchors.Add(new Vector2Int(x, y));
            }
        }

        Shuffle(possibleAnchors);

        int placedCount = 0;
        foreach (Vector2Int anchor in possibleAnchors)
        {
            if (placedCount >= maximumSpecialTiles)
            {
                break;
            }

            if (occupiedCells[anchor.x, anchor.y]
                || occupiedCells[anchor.x + 1, anchor.y]
                || occupiedCells[anchor.x, anchor.y + 1]
                || occupiedCells[anchor.x + 1, anchor.y + 1])
            {
                continue;
            }
            GameObject prefab = GetRandomPrefab(specialTiles, "special tiles");
            if (prefab == null)
            {
                return;
            }

            occupiedCells[anchor.x, anchor.y] = true;
            occupiedCells[anchor.x + 1, anchor.y] = true;
            occupiedCells[anchor.x, anchor.y + 1] = true;
            occupiedCells[anchor.x + 1, anchor.y + 1] = true;

            Vector3 position = GetTilePosition(anchor.x + .5f, anchor.y + .5f);
            var room = Instantiate(prefab, position, GetPrefabRotation(prefab), generatedObjectsRoot);
            specialRoomRoots.Add(room.transform);
            specialRoomPedestals.Add(room.GetComponentsInChildren<ItemPedestal>(true));
            specialRoomPositions.Add(position);
            placedCount++;
        }
    }

    private void PlaceRegularTiles(bool[,] occupiedCells)
    {
        List<GameObject> centerTileBag = new List<GameObject>();
        if (centerTiles != null)
        {
            foreach (GameObject prefab in centerTiles)
            {
                if (prefab != null)
                {
                    centerTileBag.Add(prefab);
                }
                else
                {
                    Debug.LogWarning("A center tile prefab is missing.", this);
                }
            }
        }

        Shuffle(centerTileBag);
        int nextCenterTileIndex = 0;

        int inset = PlayableInsetTiles;
        for (int x = inset; x < mapSize - inset; x++)
        {
            for (int y = inset; y < mapSize - inset; y++)
            {
                if (occupiedCells[x, y])
                {
                    continue;
                }

                GameObject[] category = GetTileCategory(x, y);
                string categoryName = GetTileCategoryName(x, y);
                if (category == null || category.Length == 0) category = centerTiles;
                GameObject prefab;
                if (category == centerTiles)
                {
                    if (centerTileBag.Count == 0)
                    {
                        WarnMissingCategory(categoryName);
                        continue;
                    }

                    if (nextCenterTileIndex == centerTileBag.Count)
                    {
                        Shuffle(centerTileBag);
                        nextCenterTileIndex = 0;
                    }

                    prefab = centerTileBag[nextCenterTileIndex++];
                }
                else
                {
                    prefab = GetRandomPrefab(category, categoryName);
                }

                if (prefab != null)
                {
                    Instantiate(prefab, GetTilePosition(x, y), GetPrefabRotation(prefab), generatedObjectsRoot);
                }
            }
        }
    }

    private GameObject[] GetTileCategory(int x, int y)
    {
        bool north = y == mapSize - 1 - PlayableInsetTiles;
        bool east = x == mapSize - 1 - PlayableInsetTiles;
        bool south = y == PlayableInsetTiles;
        bool west = x == PlayableInsetTiles;

        if (north && east) return northEastCornerTiles;
        if (south && west) return southWestCornerTiles;
        if (north) return northTiles;
        if (east) return eastTiles;
        if (south) return southTiles;
        if (west) return westTiles;
        return centerTiles;
    }

    private string GetTileCategoryName(int x, int y)
    {
        bool north = y == mapSize - 1 - PlayableInsetTiles;
        bool east = x == mapSize - 1 - PlayableInsetTiles;
        bool south = y == PlayableInsetTiles;
        bool west = x == PlayableInsetTiles;

        if (north && east) return "north-east corner tiles";
        if (south && west) return "south-west corner tiles";
        if (north) return "north tiles";
        if (east) return "east tiles";
        if (south) return "south tiles";
        if (west) return "west tiles";
        return "center tiles";
    }

    public Vector2Int GetPlayerSpawnCell()
    {
        Vector2 position = GetPlayerSpawnCoordinates();
        return new Vector2Int(Mathf.RoundToInt(position.x), Mathf.RoundToInt(position.y));
    }

    private Vector2 GetPlayerSpawnCoordinates()
    {
        Vector2Int start = GetReservedAreaStart(true);
        float centreOffset = (ReservedAreaSize - 1) * .5f;
        return new Vector2(start.x + centreOffset, start.y + centreOffset) + playerSpawnOffsetFromNorthWestAreaTiles;
    }

    private Vector2Int GetReservedAreaStart(bool playerArea)
    {
        int minimum = PlayableInsetTiles;
        int maximum = mapSize - PlayableInsetTiles - ReservedAreaSize;
        if (!playerArea)
        {
            // The SouthEast area must occupy the playable bottom-right corner.
            return new Vector2Int(maximum, minimum);
        }

        // The NorthWest area occupies the playable top-left corner.
        return new Vector2Int(minimum, maximum);
    }

    private void PlaceReservedAreaPrefabs(bool[,] occupiedCells)
    {
        PlaceReservedAreaPrefab(northWestAreaPrefab, true, occupiedCells);
        PlaceReservedAreaPrefab(southEastAreaPrefab, false, occupiedCells);
    }

    private void PlaceReservedAreaPrefab(GameObject prefab, bool northWest, bool[,] occupiedCells)
    {
        // Without an area prefab, ordinary tiles must still cover the whole map.
        if (!prefab) return;

        int size = ReservedAreaSize;
        Vector2Int start = GetReservedAreaStart(northWest);
        int startX = start.x;
        int startY = start.y;
        for (int x = startX; x < startX + size; x++)
            for (int y = startY; y < startY + size; y++)
            {
                // A tiny map may share both spawn areas; never overlap their prefabs.
                if (occupiedCells[x, y]) return;
            }

        float offset = (size - 1) * .5f;
        Vector3 position = GetTilePosition(startX + offset, startY + offset);
        var instance=Instantiate(prefab, position, GetPrefabRotation(prefab), generatedObjectsRoot);
        if (northWest) playerAreaRoot=instance.transform;
        for (int x = startX; x < startX + size; x++)
            for (int y = startY; y < startY + size; y++)
                occupiedCells[x, y] = true;
    }

    private void PlacePlayersAtSpawn()
    {
        Vector2 cell = GetPlayerSpawnCoordinates();
        Vector3 position = GetTilePosition(cell.x, cell.y);
        PlayerSpawnPosition = position;
        if (playerSpawnPoint) playerSpawnPoint.position = position;
        Physics2D.SyncTransforms();
        GameObject[] players = GameObject.FindGameObjectsWithTag("Player");
        System.Array.Sort(players, (a, b) => string.CompareOrdinal(a.name, b.name));
        for (int i = 0; i < players.Length; i++)
        {
            Transform player = players[i].transform;
            Vector3 desired = position + transform.right * ((i - (players.Length - 1) * .5f) * playerSpawnSpacing);
            Vector3 spawn = FindClearSpawn(player, desired);
            player.position = spawn;
            var body = player.GetComponent<Rigidbody2D>();
            if (body)
            {
                body.position = spawn;
                body.linearVelocity = Vector2.zero;
                body.angularVelocity = 0;
            }
            if (i == 0)
            {
                PlayerSpawnPosition = spawn;
                if (playerSpawnPoint) playerSpawnPoint.position = spawn;
                var camera = Camera.main;
                var follow = camera ? camera.GetComponent<CameraFollow>() : null;
                if (follow) follow.SetTarget(player, true);
            }
            Physics2D.SyncTransforms();
        }
    }

    private Vector3 FindClearSpawn(Transform player, Vector3 desired)
    {
        var collider = player.GetComponent<Collider2D>();
        if (!collider) return desired;
        Vector2 centerOffset = (Vector2)collider.bounds.center - (Vector2)player.position;
        var filter = new ContactFilter2D { useTriggers = false };
        filter.SetLayerMask(Physics2D.AllLayers);
        for (int radius = 0; radius <= 3; radius++)
            for (int sample = 0; sample < (radius == 0 ? 1 : 8); sample++)
            {
                float angle = sample * Mathf.PI / 4;
                Vector3 localOffset = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0) * radius * spawnSearchStepInTiles * tileSpacing;
                Vector3 candidate = desired + (radius == 0 ? Vector3.zero : transform.TransformVector(localOffset));
                spawnOverlaps.Clear();
                Physics2D.OverlapBox((Vector2)candidate + centerOffset, collider.bounds.size, player.eulerAngles.z, filter, spawnOverlaps);
                bool blocked = false;
                foreach (var overlap in spawnOverlaps)
                    if (overlap && !overlap.transform.IsChildOf(player)) { blocked = true; break; }
                if (!blocked) return candidate;
            }
        Debug.LogWarning("Player spawn area is obstructed; check the left-side spawn tile.", this);
        return desired;
    }

    private void SpawnEnemies(bool[,] occupiedCells)
    {
        FixedEnemyCount = 0;
        foreach (var actor in generatedObjectsRoot.GetComponentsInChildren<MonoBehaviour>())
            if (actor is TrowelManiacHealth || actor is PourGuyHealth || actor is NailGunnerHealth) ++FixedEnemyCount;
        if (enemyPrefabs == null || enemyPrefabs.Length == 0)
        {
            if (enemiesPerTileGroup > 0)
            {
                WarnMissingCategory("enemy prefabs");
            }

            return;
        }

        int totalTiles = mapSize * mapSize;
        int enemyCount = totalTiles / tilesPerEnemyGroup * enemiesPerTileGroup;
        if (enemyCount == 0)
        {
            return;
        }

        var filter = new ContactFilter2D { useTriggers = false };
        filter.SetLayerMask(Physics2D.AllLayers);
        Physics2D.SyncTransforms();
        int spawned = enemyPlacement ? enemyPlacement.SpawnAnchored(this, generatedObjectsRoot, enemyPrefabs, enemyCount, filter) : 0;
        if (enemyPlacement) enemyCount = enemyPlacement.TargetPopulation;
        else enemyCount = ScaleEnemyPopulation(enemyCount);

        List<Vector2Int> eligibleCells = new List<Vector2Int>();
        int inset = Mathf.Max(PlayableInsetTiles, enemyBorderInsetTiles);
        for (int x = inset; x < mapSize - inset; x++)
        {
            for (int y = inset; y < mapSize - inset; y++)
            {
                if (!occupiedCells[x, y] && !IsProtectedCell(x, y))
                {
                    eligibleCells.Add(new Vector2Int(x, y));
                }
            }
        }

        if (eligibleCells.Count == 0)
        {
            Debug.LogWarning("No eligible map tiles are available outside the reserved spawn areas.", this);
            return;
        }

        int remaining = Mathf.Max(0, enemyCount - spawned);
        for (int i = 0; i < remaining; i++)
        {
            GameObject prefab = GetRandomPrefab(enemyPrefabs, "enemy prefabs");
            if (prefab == null)
            {
                return;
            }

            GameObject enemy = null;
            bool placed = false;
            for (int attempt = 0; attempt < Mathf.Max(1, enemySpawnAttempts); attempt++)
            {
                Vector2Int cell = eligibleCells[Random.Range(0, eligibleCells.Count)];
                Vector3 jitter = new Vector3(Random.Range(-.4f, .4f), Random.Range(-.4f, .4f), 0) * tileSpacing;
                Vector3 position = GetTilePosition(cell.x, cell.y) + transform.TransformVector(jitter);
                if (!enemy) enemy = Instantiate(prefab, position, GetPrefabRotation(prefab), generatedObjectsRoot);
                else enemy.transform.position = position;
                if (enemy.TryGetComponent<Rigidbody2D>(out var body)) body.position = position;
                Physics2D.SyncTransforms();
                if (!IsEnemySpawnClear(enemy.transform, filter)) continue;
                placed = true;
                spawned++;
                if (enemyPlacement) enemyPlacement.RecordRoamer(enemy.transform);
                break;
            }
            if (!placed && enemy)
            {
                enemy.SetActive(false);
                Destroy(enemy);
            }
        }
        if (spawned < enemyCount)
            Debug.LogWarning($"Placed {spawned}/{enemyCount} enemies; no more clear positions inside the map were found.", this);
    }

    internal bool IsEnemySpawnClear(Transform enemy, ContactFilter2D filter)
    {
        if (enemyPlacement && !enemyPlacement.IsSeparated(enemy.position)) return false;
        float halfWidth = PlayableHalfExtent;
        foreach (var collider in enemy.GetComponentsInChildren<Collider2D>())
        {
            if (!collider.enabled || collider.isTrigger) continue;
            Bounds bounds = collider.bounds;
            for (int x = -1; x <= 1; x += 2)
                for (int y = -1; y <= 1; y += 2)
                {
                    Vector3 point = transform.InverseTransformPoint(bounds.center
                        + new Vector3(bounds.extents.x * x, bounds.extents.y * y, 0));
                    if (Mathf.Abs(point.x) > halfWidth || Mathf.Abs(point.y) > halfWidth) return false;
                }
            spawnOverlaps.Clear();
            Physics2D.OverlapBox(bounds.center, (Vector2)bounds.size + Vector2.one * Mathf.Max(0, enemySpawnClearance) * 2,
                0, filter, spawnOverlaps);
            foreach (var overlap in spawnOverlaps)
                if (overlap && !overlap.transform.IsChildOf(enemy)) return false;
        }
        // Prefabs without physical colliders must still have their root inside the map.
        Vector3 local = transform.InverseTransformPoint(enemy.position);
        return Mathf.Abs(local.x) <= halfWidth && Mathf.Abs(local.y) <= halfWidth;
    }

    public bool IsProtectedCell(int x, int y)
    {
        if (!IsPlayableCell(x, y)) return true;
        int size = ReservedAreaSize;
        Vector2Int playerArea = GetReservedAreaStart(true);
        Vector2Int southEastArea = GetReservedAreaStart(false);
        bool inPlayerArea = x >= playerArea.x && x < playerArea.x + size && y >= playerArea.y && y < playerArea.y + size;
        bool inSouthEastArea = southEastAreaPrefab != null && x >= southEastArea.x && x < southEastArea.x + size
            && y >= southEastArea.y && y < southEastArea.y + size;
        return inPlayerArea || inSouthEastArea || IsInPlayerSafeZone(x, y);
    }

    public bool IsPlayableCell(int x, int y)
    {
        int inset = PlayableInsetTiles;
        return x >= inset && x < mapSize - inset && y >= inset && y < mapSize - inset;
    }

    private bool IsInPlayerSafeZone(int x, int y)
    {
        Vector2 spawn = GetPlayerSpawnCoordinates();
        return Mathf.Abs(x - spawn.x) <= spawnSafeRadiusTiles && Mathf.Abs(y - spawn.y) <= spawnSafeRadiusTiles;
    }

    public Vector3 GetTilePosition(float x, float y)
    {
        Vector3 localPosition = new Vector3(
            (x - (mapSize - 1) * 0.5f) * tileSpacing,
            (y - (mapSize - 1) * 0.5f) * tileSpacing,
            0f);
        return transform.TransformPoint(localPosition);
    }

    public Vector2 GetMapNormalizedPosition(Vector3 worldPosition)
    {
        Vector3 local = transform.InverseTransformPoint(worldPosition);
        float extent = Mathf.Max(.01f, (mapSize - 1) * tileSpacing);
        return new Vector2(Mathf.Clamp01(local.x / extent + .5f), Mathf.Clamp01(local.y / extent + .5f));
    }

    private Quaternion GetPrefabRotation(GameObject prefab)
    {
        return transform.rotation * prefab.transform.rotation;
    }

    private GameObject GetRandomPrefab(GameObject[] prefabs, string categoryName)
    {
        if (prefabs == null || prefabs.Length == 0)
        {
            WarnMissingCategory(categoryName);
            return null;
        }

        GameObject prefab = prefabs[Random.Range(0, prefabs.Length)];
        if (prefab == null)
        {
            Debug.LogWarning("An assigned prefab in " + categoryName + " is missing.", this);
        }

        return prefab;
    }

    private void WarnMissingCategory(string categoryName)
    {
        if (missingCategoryWarnings.Add(categoryName))
        {
            Debug.LogWarning("No prefabs are assigned for " + categoryName + ".", this);
        }
    }

    private static void Shuffle<T>(IList<T> items)
    {
        for (int i = items.Count - 1; i > 0; i--)
        {
            int swapIndex = Random.Range(0, i + 1);
            T item = items[i];
            items[i] = items[swapIndex];
            items[swapIndex] = item;
        }
    }
}
