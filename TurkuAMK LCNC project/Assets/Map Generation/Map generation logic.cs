using System.Collections.Generic;
using UnityEngine;

public class Mapgenerationlogic : MonoBehaviour
{
    [Header("Map")]
    [Min(1)]
    [SerializeField] private int mapSize = 10;
    [Min(0.01f)]
    [SerializeField] private float tileSpacing = 1f;
    [SerializeField] private Transform playerToCenter;

    [Header("Interior tiles")]
    [SerializeField] private GameObject[] centerTiles;

    [Header("Border tiles")]
    [SerializeField] private GameObject[] northTiles;
    [SerializeField] private GameObject[] eastTiles;
    [SerializeField] private GameObject[] southTiles;
    [SerializeField] private GameObject[] westTiles;
    [SerializeField] private GameObject[] northEastCornerTiles;
    [SerializeField] private GameObject[] southWestCornerTiles;

    [Header("Reserved area prefabs")]
    [SerializeField] private GameObject northWestAreaPrefab;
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

    private readonly HashSet<string> missingCategoryWarnings = new HashSet<string>();
    private Transform generatedObjectsRoot;

    private void Start()
    {
        GenerateMap();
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
        PlaceSpecialTiles(specialTileCells);
        PlaceRegularTiles(specialTileCells);
        PlaceReservedAreaPrefabs();
        PlacePlayerInNorthWestArea();
        SpawnEnemies(specialTileCells);
    }

    private void ClearGeneratedObjects()
    {
        if (generatedObjectsRoot == null)
        {
            return;
        }

        Destroy(generatedObjectsRoot.gameObject);
        generatedObjectsRoot = null;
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
                if (IsInReservedSpawnArea(x, y)
                    || IsInReservedSpawnArea(x + 1, y)
                    || IsInReservedSpawnArea(x, y + 1)
                    || IsInReservedSpawnArea(x + 1, y + 1))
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

            Vector3 position = GetTilePosition(anchor.x, anchor.y)
                + new Vector3(tileSpacing * 0.5f, tileSpacing * 0.5f, 0f);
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

        for (int x = 0; x < mapSize; x++)
        {
            for (int y = 0; y < mapSize; y++)
            {
                if (occupiedCells[x, y] || IsInReservedSpawnArea(x, y))
                {
                    continue;
                }

                GameObject[] category = GetTileCategory(x, y);
                string categoryName = GetTileCategoryName(x, y);
                GameObject prefab;
                if (categoryName == "center tiles")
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
        bool north = y == mapSize - 1;
        bool east = x == mapSize - 1;
        bool south = y == 0;
        bool west = x == 0;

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
        bool north = y == mapSize - 1;
        bool east = x == mapSize - 1;
        bool south = y == 0;
        bool west = x == 0;

        if (north && east) return "north-east corner tiles";
        if (south && west) return "south-west corner tiles";
        if (north) return "north tiles";
        if (east) return "east tiles";
        if (south) return "south tiles";
        if (west) return "west tiles";
        return "center tiles";
    }

    private void PlacePlayerInNorthWestArea()
    {
        if (playerToCenter != null)
        {
            float cornerOffset = (Mathf.Min(mapSize, 3) - 1) * 0.5f;
            Vector3 localPosition = new Vector3(
                (cornerOffset - (mapSize - 1) * 0.5f) * tileSpacing,
                (mapSize - 1 - cornerOffset - (mapSize - 1) * 0.5f) * tileSpacing,
                0f);
            playerToCenter.position = transform.TransformPoint(localPosition);
        }
    }

    private void PlaceReservedAreaPrefabs()
    {
        int cornerOffset = (Mathf.Min(mapSize, 3) - 1) / 2;
        if (northWestAreaPrefab != null)
        {
            Vector3 position = GetTilePosition(cornerOffset, mapSize - 1 - cornerOffset);
            Instantiate(northWestAreaPrefab, position, GetPrefabRotation(northWestAreaPrefab), generatedObjectsRoot);
        }

        if (southEastAreaPrefab != null)
        {
            Vector3 position = GetTilePosition(mapSize - 1 - cornerOffset, cornerOffset);
            Instantiate(southEastAreaPrefab, position, GetPrefabRotation(southEastAreaPrefab), generatedObjectsRoot);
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
        for (int x = 0; x < mapSize; x++)
        {
            for (int y = 0; y < mapSize; y++)
            {
                if (!occupiedCells[x, y] && !IsInReservedSpawnArea(x, y))
                {
                    eligibleCells.Add(new Vector2Int(x, y));
                }
            }
        }

        if (eligibleCells.Count == 0)
        {
            Debug.LogWarning("No eligible map tiles are available for enemy spawns outside the reserved corner areas.", this);
            return;
        }

        for (int i = 0; i < enemyCount; i++)
        {
            Vector2Int cell = eligibleCells[Random.Range(0, eligibleCells.Count)];
            Vector3 jitter = new Vector3(
                Random.Range(-tileSpacing * 0.4f, tileSpacing * 0.4f),
                Random.Range(-tileSpacing * 0.4f, tileSpacing * 0.4f),
                0f);
            GameObject prefab = GetRandomPrefab(enemyPrefabs, "enemy prefabs");
            if (prefab == null)
            {
                return;
            }

            Instantiate(prefab, GetTilePosition(cell.x, cell.y) + jitter, GetPrefabRotation(prefab), generatedObjectsRoot);
        }
    }

    private bool IsInReservedSpawnArea(int x, int y)
    {
        bool inNorthWestArea = x < 3 && y >= mapSize - 3;
        bool inSouthEastArea = x >= mapSize - 3 && y < 3;
        return inNorthWestArea || inSouthEastArea;
    }

    private Vector3 GetTilePosition(int x, int y)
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
