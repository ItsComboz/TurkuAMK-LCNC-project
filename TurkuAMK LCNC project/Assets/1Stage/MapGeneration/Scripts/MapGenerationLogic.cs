using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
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
    [Header("Player spawn (left edge)")]
    [FormerlySerializedAs("playerToCenter")]
    [SerializeField] private Transform playerSpawnPoint;
    [SerializeField, Min(1)] private int spawnInsetTiles = 2;
    [Tooltip("Height along the playable left edge: 0 = bottom, 1 = top.")]
    [SerializeField, Range(0, 1)] private float playerSpawnHeight = .85f;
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

    [Header("North / south barriers")]
    [SerializeField] private bool generateBarriers = true;
    [SerializeField] private Sprite barrierWallSprite;
    [SerializeField] private Material barrierMaterial;
    [Tooltip("Height of the original complete middle section. End pieces use the same uniform scale.")]
    [SerializeField, Min(.1f)] private float barrierHeightTiles = .8f;
    [SerializeField, Range(0, 8)] private float barrierSeamOverlapPixels = 3f;
    [SerializeField, Range(.01f, .5f)] private float barrierCollisionThicknessTiles = .12f;
    [SerializeField] private int northBarrierSortingOrder = 20;
    [SerializeField] private int southBarrierSortingOrder = 30000;

    [Header("East / west barriers")]
    [SerializeField] private Sprite sideBarrierSprite;
    [SerializeField] private Material sideBarrierMaterial;
    [Tooltip("Preferred uniform size; a small uniform adjustment fits complete overlapping sections between the corners.")]
    [SerializeField, Min(.1f)] private float sideBarrierScale = 1;
    [Tooltip("Height from the post's foot to the LOWER edge of its white collar, in source pixels.")]
    [SerializeField, Min(1)] private float sideBarrierCollarBottomPixels = 286;
    [Tooltip("Width of the column's ground footprint in the source side sprite, including its outline.")]
    [SerializeField, Min(1)] private float sideBarrierCollisionWidthPixels = 172;
    [Tooltip("Centre of the narrow wall face, measured from the left of the imported SideBarrier sprite rect.")]
    [SerializeField] private float sideBarrierWallFaceCenterPixels = 117;
    [Tooltip("Centre of the post's front face in the same source coordinates.")]
    [SerializeField] private float sideBarrierPostFaceCenterPixels = 90;
    [Tooltip("Keep the lower post and all of its rebar intact; only the bare wall above this height is aligned.")]
    [SerializeField, Min(0)] private float sideBarrierFixedLowerHeightPixels = 530;
    [Tooltip("Centre of the horizontal post's front face relative to its pivot, in Barrier source pixels.")]
    [SerializeField] private float northBarrierPostFaceOffsetPixels = -18;
    [SerializeField] private int sideBarrierSortingOrder = 30;

    [Header("Concrete finish and ground contact")]
    [SerializeField] private Material barrierSurfaceMaterial;
    [SerializeField] private Color sideBarrierStoneTint = new Color(.84f, .86f, .90f, 1);
    [SerializeField, Min(.005f)] private float barrierGroundBlendHeightTiles = .025f;
    [SerializeField, Range(0, 1)] private float barrierGroundBlendStrength = .95f;
    [SerializeField, Min(.01f)] private float barrierGroundGrainSize = .07f;
    [SerializeField] private Texture2D sideBarrierEdgeProfile;
    [Tooltip("Width of the soil-coloured rim in original source pixels. Does not cut the wall silhouette.")]
    [SerializeField, Range(1, 40)] private float sideBarrierSoilEdgeWidthPixels = 14;

    [Header("Forest behind the north wall")]
    [SerializeField] private bool generateForest = true;
    [SerializeField] private Sprite forestSprite;
    [SerializeField, Min(.1f)] private float forestHeightTiles = 1.25f;
    [SerializeField, Range(.01f, .25f)] private float forestOverlapFraction = .06f;
    [SerializeField, Range(.5f, .9f)] private float forestDepthOverlapFraction = .78f;
    [SerializeField, Min(0)] private float forestDistanceBehindWallTiles = .08f;
    [SerializeField, Min(0)] private float forestSidePaddingTiles = 2f;
    [SerializeField] private int forestSortingOrder = -10;
    [SerializeField] private Color forestBackdropColor = new Color(.25f, .21f, .13f, 1);

    [Header("Grass outside the arena")]
    [SerializeField] private bool generateGrassBackground = true;
    [SerializeField] private Sprite grassBackgroundSprite;
    [Tooltip("Width of one repeating texture, relative to a map tile. Does not affect the arena ground.")]
    [SerializeField, Min(.01f)] private float grassBackgroundTileSizeTiles = 1f / 3f;
    [SerializeField] private Color grassBackgroundTint = Color.white;
    [SerializeField] private int grassBackgroundSortingOrder = -32759;

    [Header("Reserved spawn area prefabs")]
    [Tooltip("Square areas around the player and boss spawns, in tiles. Reduced on small maps.")]
    [SerializeField, Min(1)] private int reservedAreaSize = 3;
    [Tooltip("Optional complete start area. Empty: generate normal ground tiles instead.")]
    [SerializeField] private GameObject northWestAreaPrefab;
    [Tooltip("Optional complete boss area. Random enemies and special tiles never spawn here.")]
    [SerializeField] private GameObject southEastAreaPrefab;

    [Header("Special tiles (2x2)")]
    [SerializeField] private GameObject[] specialTiles;
    [Min(0)]
    [SerializeField] private int maximumSpecialTiles = 0;

    [Header("Enemies")]
    [SerializeField] private GameObject[] enemyPrefabs;
    [Min(0)]
    [SerializeField] private int enemiesPerTileGroup = 2;
    [Min(1)]
    [SerializeField] private int tilesPerEnemyGroup = 2;
    [Tooltip("Keep enemy spawn cells this many tiles away from every map edge.")]
    [SerializeField, Min(0)] private int enemyBorderInsetTiles = 1;
    [SerializeField, Min(0)] private float enemySpawnClearance = .1f;
    [SerializeField, Range(1, 64)] private int enemySpawnAttempts = 16;

    [Header("Boss (right edge)")]
    [SerializeField] private GameObject bossPrefab;
    [SerializeField] private bool spawnBoss = true;
    [SerializeField, Min(0)] private int bossSpawnInsetTiles = 2;
    [Tooltip("Height along the playable right edge: 0 = bottom, 0.5 = centre, 1 = top.")]
    [SerializeField, Range(0, 1)] private float bossSpawnHeight = .5f;
    [SerializeField, Min(0)] private float bossSpawnJitterTiles = .2f;

    public Vector3 PlayerSpawnPosition { get; private set; }
    public int MapSize => mapSize;
    public float TileSpacing => tileSpacing;
    public int PlayableInsetTiles => Mathf.Clamp(boundaryInsetTiles, 0, (mapSize - 1) / 2);
    public float PlayableHalfExtent => (mapSize - 2 * PlayableInsetTiles) * tileSpacing * .5f;

    private int ReservedAreaSize => Mathf.Clamp(reservedAreaSize, 1, Mathf.Max(1, (mapSize - 2 * PlayableInsetTiles) / 2));
    private readonly HashSet<string> missingCategoryWarnings = new HashSet<string>();
    private Transform generatedObjectsRoot;
    private bool barrierLayoutDirty;
    private readonly List<Collider2D> spawnOverlaps = new List<Collider2D>();

    private void OnEnable() => barrierLayoutDirty = true;

    private void Start()
    {
        GenerateMap();
    }

    private void LateUpdate()
    {
        var generated = generatedObjectsRoot ? generatedObjectsRoot : transform.Find("Generated Map");
        if (!generated) return;
        if (barrierLayoutDirty)
        {
            var old = generated.Find("Generated Barriers");
            if (old) { old.gameObject.SetActive(false); Destroy(old.gameObject); }
            generatedObjectsRoot = generated;
            PlaceBarriers();
            barrierLayoutDirty = false;
        }
        int sideOrder = Mathf.Max(northBarrierSortingOrder + 1, sideBarrierSortingOrder);
        int southOrder = Mathf.Max(sideOrder + 1, southBarrierSortingOrder);
        var barriers = generated.Find("Generated Barriers");
        if (!barriers) return;
        foreach (Transform edge in barriers)
        {
            var group = edge.GetComponent<SortingGroup>();
            if (!group) continue;
            bool side = edge.name == "West Boundary" || edge.name == "East Boundary";
            group.sortingOrder = side ? sideOrder : edge.name == "North Barrier" ? northBarrierSortingOrder : southOrder;
            if (!side) continue;
            for (int i = 0; i < edge.childCount; i++)
                if (edge.GetChild(i).TryGetComponent<SpriteRenderer>(out var renderer)) renderer.sortingOrder = edge.childCount - i;
        }
    }

    public void GenerateMap()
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
        ClearGeneratedObjects();

        GameObject generatedRootObject = new GameObject("Generated Map");
        generatedObjectsRoot = generatedRootObject.transform;
        generatedObjectsRoot.SetParent(transform, false);

        bool[,] specialTileCells = new bool[mapSize, mapSize];
        PlaceReservedAreaPrefabs(specialTileCells);
        PlaceSpecialTiles(specialTileCells);
        PlaceRegularTiles(specialTileCells);
        PlaceBarriers();
        barrierLayoutDirty = false;
        PlacePlayersAtSpawn();
        PlaceBackgroundForest();
        PlaceBackgroundGrass();
        var itemGeneration = GetComponent<ItemGenerationLogic>();
        if (itemGeneration && itemGeneration.isActiveAndEnabled)
            itemGeneration.GenerateItems(this,specialTileCells,generatedObjectsRoot);
        SpawnBoss();
        SpawnEnemies(specialTileCells);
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

    private void PlaceBarriers()
    {
        if (!generateBarriers) return;
        if (!barrierWallSprite || !barrierMaterial)
        {
            Debug.LogWarning("Assign the complete barrier sprite and a material.", this);
            return;
        }

        var root = new GameObject("Generated Barriers").transform;
        root.SetParent(generatedObjectsRoot, false);
        float width = PlayableHalfExtent * 2;
        float scale = tileSpacing * Mathf.Max(.1f, barrierHeightTiles) / barrierWallSprite.bounds.size.y;
        // Landmarks use the original art's pixels, independently of texture import resolution.
        float pixelSize = scale * barrierWallSprite.bounds.size.y / MapBarrierEndMask.BarrierSpriteHeightPixels;
        // The complete original sprite stays intact at every post, including both ends.
        float firstPostX = -width * .5f + MapBarrierEndMask.LeftPostExtentPixels * pixelSize;
        float lastPostX = width * .5f - MapBarrierEndMask.RightPostExtentPixels * pixelSize;
        float nativeStep = barrierWallSprite.bounds.size.x * scale - Mathf.Max(0, barrierSeamOverlapPixels) * pixelSize;
        float sideScale = scale * Mathf.Max(.1f, sideBarrierScale);
        float sideSourcePixelSize = sideBarrierSprite
            ? sideBarrierSprite.bounds.size.y / MapBarrierEndMask.SideSpriteHeightPixels : 0;
        float firstSideFootY = -width * .5f - MapBarrierEndMask.PostFootDepthPixels * pixelSize;
        float topSideJoinY = width * .5f + MapBarrierEndMask.NorthPostCollarBottomPixels * pixelSize;
        int sideSections = 1;
        float sideStep = 0;
        if (sideBarrierSprite)
        {
            float tipHeight = sideBarrierSprite.bounds.max.y;
            float nativeStepY = Mathf.Max(.01f, tipHeight - sideBarrierCollarBottomPixels * sideSourcePixelSize);
            float span = topSideJoinY - firstSideFootY;
            int intervals = Mathf.Max(0, Mathf.RoundToInt((span / sideScale - tipHeight) / nativeStepY));
            sideSections = intervals + 1;
            sideScale = span / (tipHeight + intervals * nativeStepY);
            sideStep = nativeStepY * sideScale;
        }
        float sidePostOffset = sideBarrierSprite
            ? MapBarrierEndMask.SidePostBoundaryOffsetPixels * sideSourcePixelSize * sideScale : 0;
        float thickness = tileSpacing * Mathf.Clamp(barrierCollisionThicknessTiles, .01f, .5f);

        foreach (bool north in new[] { true, false })
        {
            var row = new GameObject(north ? "North Barrier" : "South Barrier").transform;
            row.SetParent(root, false);
            row.localPosition = new Vector3(0, (north ? 1 : -1) * width * .5f, 0);
            // One solid strip, independent of sprite seams, transparency and rebar silhouettes.
            var collision = row.gameObject.AddComponent<BoxCollider2D>();
            collision.size = new Vector2(width, tileSpacing * Mathf.Clamp(barrierCollisionThicknessTiles, .01f, .5f));
            row.gameObject.AddComponent<SortingGroup>().sortingOrder = north ? northBarrierSortingOrder : southBarrierSortingOrder;
            float rowFirst = north || !sideBarrierSprite ? firstPostX : -width * .5f + sidePostOffset;
            float rowLast = north || !sideBarrierSprite ? lastPostX : width * .5f - sidePostOffset;
            float usableWidth = Mathf.Max(.01f, rowLast - rowFirst);
            int bays = Mathf.Max(1, Mathf.CeilToInt(usableWidth / Mathf.Max(.01f, nativeStep)));
            float bayWidth = usableWidth / bays;
            float artLeft = rowFirst - MapBarrierEndMask.LeftPostExtentPixels * pixelSize;
            float artRight = rowLast + MapBarrierEndMask.RightPostExtentPixels * pixelSize;
            var endMask = row.gameObject.AddComponent<MapBarrierEndMask>();
            if (north || !sideBarrierSprite)
                endMask.Configure(artRight - artLeft, pixelSize, (artRight + artLeft) * .5f);
            else
            {
                // The side pieces already supply the complete two foreground corner posts.
                // Keep the horizontal wall between them; drawing its end posts as well doubles the rebar.
                float leftJoin = rowFirst + MapBarrierEndMask.SouthWallPanelJoinPixels * pixelSize;
                float rightJoin = rowLast - MapBarrierEndMask.SouthWallPanelJoinPixels * pixelSize;
                float maskHeight = barrierWallSprite.bounds.size.y * scale;
                endMask.ConfigureRectangle(new Vector2(Mathf.Max(.01f, rightJoin - leftJoin), maskHeight),
                    new Vector2((leftJoin + rightJoin) * .5f, barrierWallSprite.bounds.center.y * scale));
            }
            for (int i = 0; i <= bays; i++)
            {
                var renderer = CreateBoundarySprite(row, "Wall " + i, barrierWallSprite,
                    new Vector2(rowFirst + i * bayWidth, 0), Vector2.one * scale, i);
                renderer.maskInteraction = SpriteMaskInteraction.VisibleInsideMask;
                ConfigureBarrierSurface(renderer, 1, row.localPosition.y, Color.white);
            }
        }
        // Close the playable rectangle so characters cannot walk around a wall's end.
        foreach (int side in new[] { -1, 1 })
        {
            var edge = new GameObject(side < 0 ? "West Boundary" : "East Boundary");
            edge.transform.SetParent(root, false);
            edge.transform.localPosition = new Vector3(side * width * .5f, 0, 0);
            var collision = edge.AddComponent<BoxCollider2D>();
            collision.size = new Vector2(thickness, width + thickness);
            if (!sideBarrierSprite) continue;

            // The imported pivot lies on the thin wall's outer edge, on the map boundary.
            float localX = 0;
            edge.AddComponent<SortingGroup>().sortingOrder = sideBarrierSortingOrder;
            float bottom = firstSideFootY + sideBarrierSprite.bounds.min.y * sideScale;
            edge.AddComponent<MapBarrierEndMask>().ConfigureRectangle(
                new Vector2(sideBarrierSprite.bounds.size.x * sideScale + tileSpacing, topSideJoinY - bottom),
                new Vector2(localX, (topSideJoinY + bottom) * .5f));
            for (int i = 0; i < sideSections; i++)
            {
                var renderer = CreateBoundarySprite(edge.transform, "Side wall " + i, sideBarrierSprite,
                    new Vector2(localX, firstSideFootY + i * sideStep), Vector2.one * sideScale, sideSections - i);
                renderer.flipX = side > 0;
                renderer.maskInteraction = SpriteMaskInteraction.VisibleInsideMask;
                float tipShift = sideBarrierPostFaceCenterPixels - sideBarrierWallFaceCenterPixels;
                if (i == sideSections - 1)
                {
                    // North corner posts belong to the horizontal wall and have a different footprint.
                    float cornerX = (side < 0 ? firstPostX : lastPostX) + northBarrierPostFaceOffsetPixels * pixelSize;
                    float targetX = (cornerX - edge.transform.localPosition.x) * (side < 0 ? 1 : -1);
                    float sourcePixelScale = sideBarrierSprite.rect.height / MapBarrierEndMask.SideSpriteHeightPixels;
                    tipShift = targetX / (sideScale * sideSourcePixelSize)
                        - (sideBarrierWallFaceCenterPixels - sideBarrierSprite.pivot.x / sourcePixelScale);
                }
                var join = renderer.gameObject.AddComponent<MapSideBarrierJoin>();
                join.Configure(renderer, sideBarrierSprite,
                    tipShift, sideBarrierFixedLowerHeightPixels, MapBarrierEndMask.SideSpriteHeightPixels, sideBarrierMaterial);
                ConfigureBarrierSurface(join.SurfaceRenderer, 2, 0, sideBarrierStoneTint);
            }
            collision.offset = new Vector2(localX, 0);
            collision.size = new Vector2(Mathf.Max(thickness, sideBarrierCollisionWidthPixels * sideSourcePixelSize * sideScale),
                width + thickness);
        }
    }

    private SpriteRenderer CreateBoundarySprite(Transform parent, string objectName, Sprite sprite,
        Vector2 position, Vector2 scale, int order)
    {
        var piece = new GameObject(objectName);
        piece.transform.SetParent(parent, false);
        piece.transform.localPosition = position;
        piece.transform.localScale = new Vector3(scale.x, scale.y, 1);
        var renderer = piece.AddComponent<SpriteRenderer>();
        renderer.sprite = sprite;
        renderer.sharedMaterial = barrierSurfaceMaterial ? barrierSurfaceMaterial : barrierMaterial;
        renderer.sortingOrder = order;
        return renderer;
    }

    private void ConfigureBarrierSurface(Renderer renderer, int kind, float footHeight, Color tint)
    {
        Sprite soil = null;
        if (centerTiles != null)
            foreach (var prefab in centerTiles)
            {
                if (!prefab) continue;
                var ground = prefab.GetComponentInChildren<SpriteRenderer>();
                if (ground && ground.sprite) { soil = ground.sprite; break; }
            }
        MapBarrierSurface.Apply(renderer, transform, soil, tileSpacing / 3, PlayableHalfExtent, kind, footHeight,
            tileSpacing * barrierGroundBlendHeightTiles, barrierGroundBlendStrength, barrierGroundGrainSize, tint,
            sideBarrierEdgeProfile,
            new Vector4(sideBarrierSoilEdgeWidthPixels, 209, MapBarrierEndMask.SideSpriteHeightPixels,
                MapBarrierEndMask.SideSpriteHeightPixels - sideBarrierCollarBottomPixels));
    }

    private void PlaceBackgroundForest()
    {
        if (!generateForest || !forestSprite || !barrierMaterial) return;
        var root = new GameObject("Generated Forest").transform;
        root.SetParent(generatedObjectsRoot, false);
        root.localPosition = new Vector3(0, PlayableHalfExtent + Mathf.Max(0, forestDistanceBehindWallTiles) * tileSpacing, 0);
        root.gameObject.AddComponent<MapForestBackground>().Configure(forestSprite, barrierMaterial,
            tileSpacing * Mathf.Max(.1f, forestHeightTiles), forestOverlapFraction, forestDepthOverlapFraction,
            PlayableHalfExtent + Mathf.Max(0, forestSidePaddingTiles) * tileSpacing, forestSortingOrder, forestBackdropColor);
    }

    private void PlaceBackgroundGrass()
    {
        if (!generateGrassBackground || !grassBackgroundSprite || !barrierMaterial) return;
        var root = new GameObject("Generated Grass Background").transform;
        root.SetParent(generatedObjectsRoot, false);
        root.gameObject.AddComponent<MapGrassBackground>().Configure(grassBackgroundSprite, barrierMaterial,
            tileSpacing * Mathf.Max(.01f, grassBackgroundTileSizeTiles), grassBackgroundTint, grassBackgroundSortingOrder);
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

        // Keep special tiles inside the border so they do not replace edge tiles.
        for (int x = 1; x < mapSize - 2; x++)
        {
            for (int y = 1; y < mapSize - 2; y++)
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
            Instantiate(prefab, position, GetPrefabRotation(prefab), generatedObjectsRoot);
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
        int inset = Mathf.Clamp(spawnInsetTiles, PlayableInsetTiles, (mapSize-1)/2);
        return new Vector2(inset, Mathf.Lerp(PlayableInsetTiles, mapSize - 1 - PlayableInsetTiles,
            Mathf.Clamp01(playerSpawnHeight)));
    }

    public Vector2 GetBossSpawnCoordinates()
    {
        int edge = PlayableInsetTiles;
        int inset = Mathf.Clamp(bossSpawnInsetTiles, 0, Mathf.Max(0, (mapSize - 2 * edge - 1) / 2));
        return new Vector2(mapSize - 1 - edge - inset,
            Mathf.Lerp(edge, mapSize - 1 - edge, Mathf.Clamp01(bossSpawnHeight)));
    }

    private Vector2Int GetReservedAreaStart(bool playerArea)
    {
        Vector2 centre = playerArea ? GetPlayerSpawnCoordinates() : GetBossSpawnCoordinates();
        int minimum = PlayableInsetTiles;
        int maximum = mapSize - PlayableInsetTiles - ReservedAreaSize;
        float half = (ReservedAreaSize - 1) * .5f;
        return new Vector2Int(Mathf.Clamp(Mathf.RoundToInt(centre.x - half), minimum, maximum),
            Mathf.Clamp(Mathf.RoundToInt(centre.y - half), minimum, maximum));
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
        Instantiate(prefab, position, GetPrefabRotation(prefab), generatedObjectsRoot);
        for (int x = startX; x < startX + size; x++)
        for (int y = startY; y < startY + size; y++)
            occupiedCells[x, y] = true;
    }

    private void PlacePlayersAtSpawn()
    {
        Vector2 cell = GetPlayerSpawnCoordinates();
        Vector3 position = GetTilePosition(cell.x,cell.y);
        PlayerSpawnPosition = position;
        if (playerSpawnPoint) playerSpawnPoint.position = position;
        Physics2D.SyncTransforms();
        GameObject[] players = GameObject.FindGameObjectsWithTag("Player");
        System.Array.Sort(players, (a,b) => string.CompareOrdinal(a.name,b.name));
        for (int i=0;i<players.Length;i++)
        {
            Transform player = players[i].transform;
            Vector3 desired = position + transform.right * ((i-(players.Length-1)*.5f)*playerSpawnSpacing);
            Vector3 spawn = FindClearSpawn(player,desired);
            player.position = spawn;
            var body = player.GetComponent<Rigidbody2D>();
            if (body)
            {
                body.position = spawn;
                body.linearVelocity = Vector2.zero;
                body.angularVelocity = 0;
            }
            if (i==0)
            {
                PlayerSpawnPosition = spawn;
                if (playerSpawnPoint) playerSpawnPoint.position = spawn;
                var camera = Camera.main;
                var follow = camera ? camera.GetComponent<CameraFollow>() : null;
                if (follow) follow.SetTarget(player,true);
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
        for (int radius=0;radius<=3;radius++)
        for (int sample=0;sample<(radius==0?1:8);sample++)
        {
            float angle = sample*Mathf.PI/4;
            Vector3 localOffset = new Vector3(Mathf.Cos(angle),Mathf.Sin(angle),0)*radius*spawnSearchStepInTiles*tileSpacing;
            Vector3 candidate = desired + (radius==0?Vector3.zero:transform.TransformVector(localOffset));
            spawnOverlaps.Clear();
            Physics2D.OverlapBox((Vector2)candidate+centerOffset,collider.bounds.size,player.eulerAngles.z,filter,spawnOverlaps);
            bool blocked = false;
            foreach (var overlap in spawnOverlaps)
                if (overlap && !overlap.transform.IsChildOf(player)) { blocked=true; break; }
            if (!blocked) return candidate;
        }
        Debug.LogWarning("Player spawn area is obstructed; check the left-side spawn tile.",this);
        return desired;
    }

    private void SpawnBoss()
    {
        if (!spawnBoss || !bossPrefab) return;
        Vector2 cell = GetBossSpawnCoordinates();
        Vector3 origin = GetTilePosition(cell.x, cell.y);
        var boss = Instantiate(bossPrefab, origin, GetPrefabRotation(bossPrefab), generatedObjectsRoot);
        var filter = new ContactFilter2D { useTriggers = false };
        filter.SetLayerMask(Physics2D.AllLayers);
        bool placed = false;
        for (int attempt = 0; attempt < Mathf.Max(1, enemySpawnAttempts); attempt++)
        {
            Vector2 jitter = attempt == 0 ? Vector2.zero : Random.insideUnitCircle * bossSpawnJitterTiles * tileSpacing;
            Vector3 position = origin + transform.TransformVector(jitter);
            boss.transform.position = position;
            if (boss.TryGetComponent<Rigidbody2D>(out var body)) body.position = position;
            Physics2D.SyncTransforms();
            if (!IsEnemySpawnClear(boss.transform, filter)) continue;
            placed = true;
            break;
        }
        if (!placed)
        {
            Debug.LogWarning("The right-side boss spawn is obstructed; check the boss prefab footprint.", this);
            boss.SetActive(false);
            Destroy(boss);
            return;
        }
        if (boss.TryGetComponent<SlabMihailMovement>(out var movement))
        {
            float extent = PlayableHalfExtent;
            Vector3 minimum = transform.TransformPoint(new Vector3(-extent, -extent, 0));
            Vector3 maximum = transform.TransformPoint(new Vector3(extent, extent, 0));
            movement.SetArenaBounds(new Bounds((minimum + maximum) * .5f, maximum - minimum));
        }
    }

    private void SpawnEnemies(bool[,] occupiedCells)
    {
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

        int spawned = 0;
        var filter = new ContactFilter2D { useTriggers = false };
        filter.SetLayerMask(Physics2D.AllLayers);
        Physics2D.SyncTransforms();
        for (int i = 0; i < enemyCount; i++)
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

    private bool IsEnemySpawnClear(Transform enemy, ContactFilter2D filter)
    {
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
        Vector2Int bossArea = GetReservedAreaStart(false);
        bool inPlayerArea = x >= playerArea.x && x < playerArea.x + size && y >= playerArea.y && y < playerArea.y + size;
        bool inBossArea = (spawnBoss || southEastAreaPrefab != null) && x >= bossArea.x && x < bossArea.x + size
            && y >= bossArea.y && y < bossArea.y + size;
        return inPlayerArea || inBossArea || IsInPlayerSafeZone(x, y);
    }

    public bool IsPlayableCell(int x, int y)
    {
        int inset = PlayableInsetTiles;
        return x >= inset && x < mapSize - inset && y >= inset && y < mapSize - inset;
    }

    private bool IsInPlayerSafeZone(int x, int y)
    {
        Vector2 spawn = GetPlayerSpawnCoordinates();
        return Mathf.Abs(x-spawn.x) <= spawnSafeRadiusTiles && Mathf.Abs(y-spawn.y) <= spawnSafeRadiusTiles;
    }

    public Vector3 GetTilePosition(float x, float y)
    {
        Vector3 localPosition = new Vector3(
            (x - (mapSize - 1) * 0.5f) * tileSpacing,
            (y - (mapSize - 1) * 0.5f) * tileSpacing,
            0f);
        return transform.TransformPoint(localPosition);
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
