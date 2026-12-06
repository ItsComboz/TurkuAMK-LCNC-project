using System.Collections.Generic;
using UnityEngine;

/// <summary>Fills item rooms first, then work stations, leaving a share of the old roaming population.</summary>
[DisallowMultipleComponent, RequireComponent(typeof(MapGenerationLogic))]
public sealed class Stage1EnemyPlacement : MonoBehaviour
{
    [Header("Item rooms")]
    [SerializeField, Min(0)] private int enemiesPerItemRoom = 2;
    [SerializeField, Range(.5f, .95f)] private float roomInteriorFraction = .86f;
    [SerializeField, Min(.2f)] private float roomSearchStep = .75f;
    [SerializeField, Min(0)] private float pedestalClearance = 2;
    [Header("Work stations and existing roaming spawns")]
    [SerializeField, Range(0, 1)] private float workStationShare = .6f;
    [SerializeField, Range(0, 1)] private float minimumRoamingShare = .2f;
    [Tooltip("Distance from a prop's solid footprint, in world units.")]
    [SerializeField] private Vector2 workSurfaceGap = new Vector2(.8f, 1.6f);
    [SerializeField, Range(8, 48)] private int workStationSamples = 24;
    [SerializeField, Min(.1f)] private float minimumEnemySeparation = 2.2f;
    [Header("Workers notice nearby players or react immediately to damage")]
    [SerializeField, Min(.1f)] private float awarenessRadius = 10;
    [SerializeField] private bool requireLineOfSight = true;
    [Header("Quiet workstation idle")]
    [SerializeField] private Stage1EnemyWorkPost.IdleSettings workerIdle = new Stage1EnemyWorkPost.IdleSettings();

    public int TargetPopulation { get; private set; }
    public int ItemRoomEnemyCount { get; private set; }
    public int WorkStationEnemyCount { get; private set; }
    public int RoamingEnemyCount { get; private set; }
    public int SpawnedEnemyCount => ItemRoomEnemyCount + WorkStationEnemyCount + RoamingEnemyCount;

    private sealed class Station
    {
        public Bounds bounds;
        public readonly List<Collider2D> colliders = new List<Collider2D>();
        public Vector3 Surface(Vector3 outside)
        {
            Vector3 best = bounds.center; float distance = float.PositiveInfinity;
            foreach (var collider in colliders)
            {
                Vector3 point = collider.ClosestPoint(outside);
                float next = (point-outside).sqrMagnitude;
                if (next < distance) { distance = next; best = point; }
            }
            best.z = bounds.center.z; return best;
        }
    }
    private readonly List<Vector3> placedPositions = new List<Vector3>();
    private readonly List<Station> stations = new List<Station>();
    private readonly List<Vector3> pedestalPositions = new List<Vector3>();
    private MapGenerationLogic map;
    private Transform generatedRoot;
    private GameObject[] prefabs;
    private ContactFilter2D filter;

    internal int SpawnAnchored(MapGenerationLogic owner, Transform generated, GameObject[] enemies, int requested, ContactFilter2D collisionFilter)
    {
        map = owner; generatedRoot = generated; prefabs = enemies; filter = collisionFilter;
        foreach (var pedestal in generatedRoot.GetComponentsInChildren<ItemPedestal>(true)) pedestalPositions.Add(pedestal.transform.position);
        int roomMinimum = map.SpecialRoomRoots.Count * Mathf.Max(0, enemiesPerItemRoom);
        int roamingReserve = Mathf.CeilToInt(requested * minimumRoamingShare);
        TargetPopulation = owner.ScaleEnemyPopulation(Mathf.Max(requested, roomMinimum + roamingReserve));
        roamingReserve = Mathf.CeilToInt(TargetPopulation * minimumRoamingShare);
        CollectStations();

        for (int room = 0; room < map.SpecialRoomRoots.Count; room++)
        {
            int count = 0;
            for (int i = 0; i < enemiesPerItemRoom; i++)
                if (SpawnRoomWorker(room)) { count++; ItemRoomEnemyCount++; }
            if (count < enemiesPerItemRoom)
                Debug.LogWarning($"Item room {room+1}: placed {count}/{enemiesPerItemRoom} enemies; its remaining floor is obstructed.", map.SpecialRoomRoots[room]);
        }

        Shuffle(stations);
        int workBudget = Mathf.Min(Mathf.Max(0, TargetPopulation-SpawnedEnemyCount-roamingReserve),
            Mathf.RoundToInt(Mathf.Max(0,TargetPopulation-SpawnedEnemyCount)*workStationShare));
        foreach (var station in stations)
        {
            if (WorkStationEnemyCount >= workBudget) break;
            if (InsideAnyRoom(station.bounds.center)) continue;
            var enemy = CreateCandidate(station.bounds.center);
            if (!enemy) break;
            if (TryStation(enemy, station, -1)) WorkStationEnemyCount++;
            else Discard(enemy);
        }
        return SpawnedEnemyCount;
    }

    internal void ResetPopulation()
    {
        placedPositions.Clear();
        stations.Clear();
        pedestalPositions.Clear();
        TargetPopulation = ItemRoomEnemyCount = WorkStationEnemyCount = RoamingEnemyCount = 0;
    }

    internal bool IsSeparated(Vector3 point)
    {
        float squared = minimumEnemySeparation*minimumEnemySeparation;
        foreach (var other in placedPositions) if (((Vector2)(point-other)).sqrMagnitude < squared) return false;
        return true;
    }
    internal void RecordRoamer(Transform enemy) { placedPositions.Add(enemy.position); RoamingEnemyCount++; }

    private void CollectStations()
    {
        var grouped = new Dictionary<Transform, Station>();
        foreach (var collider in generatedRoot.GetComponentsInChildren<Collider2D>())
        {
            if (!collider.enabled || collider.isTrigger || (collider.attachedRigidbody && collider.attachedRigidbody.bodyType != RigidbodyType2D.Static)
                || collider.GetComponentInParent<ItemPedestal>()) continue;
            var image = collider.GetComponentInParent<SpriteRenderer>();
            if (!image || !image.sprite || !Allowed(image.transform.position)) continue;
            if (!grouped.TryGetValue(image.transform, out var station))
            {
                station = new Station { bounds=collider.bounds };
                grouped.Add(image.transform,station);
            }
            else station.bounds.Encapsulate(collider.bounds);
            station.colliders.Add(collider);
        }
        stations.AddRange(grouped.Values);
    }

    private bool SpawnRoomWorker(int index)
    {
        Transform room = map.SpecialRoomRoots[index];
        var enemy = CreateCandidate(room.position);
        if (!enemy) return false;
        var nearby = new List<Station>();
        foreach (var station in stations) if (InsideRoom(station.bounds.center,index)) nearby.Add(station);
        Shuffle(nearby);
        foreach (var station in nearby) if (TryStation(enemy,station,index)) return true;

        // A complete, shuffled floor search avoids relying on a handful of lucky
        // samples in crowded rooms. The same collision checks apply to every point.
        var candidates = new List<Vector3>();
        Vector3 centre = map.transform.InverseTransformPoint(room.position);
        float half = map.TileSpacing * roomInteriorFraction;
        float step = Mathf.Max(.2f,roomSearchStep);
        for (float x=-half;x<=half;x+=step)
        for (float y=-half;y<=half;y+=step)
            candidates.Add(map.transform.TransformPoint(centre+new Vector3(x,y,0)));
        Shuffle(candidates);
        var pedestals = room.GetComponentsInChildren<ItemPedestal>(true);
        foreach (var point in candidates)
        {
            bool nearChest = false;
            foreach (var pedestal in pedestals)
                if (((Vector2)(pedestal.transform.position-point)).sqrMagnitude < pedestalClearance*pedestalClearance) { nearChest=true; break; }
            if (nearChest || !TryPosition(enemy,point)) continue;
            Vector3 focus = room.position; float nearest = float.PositiveInfinity;
            foreach (var station in nearby)
            {
                float distance = ((Vector2)(station.bounds.center-point)).sqrMagnitude;
                if (distance < nearest) { nearest=distance; focus=station.bounds.center; }
            }
            Accept(enemy,focus,index); return true;
        }
        Discard(enemy); return false;
    }

    private bool TryStation(GameObject enemy, Station station, int roomIndex)
    {
        int samples = Mathf.Clamp(workStationSamples,8,48);
        float phase = Random.Range(0,Mathf.PI*2);
        for (int ring=0;ring<2;ring++)
        for (int i=0;i<samples;i++)
        {
            float angle = phase+i*Mathf.PI*2/samples;
            Vector3 direction = new Vector3(Mathf.Cos(angle),Mathf.Sin(angle),0);
            Vector3 surface = station.Surface(station.bounds.center+direction*(station.bounds.extents.magnitude+4));
            Vector3 point = surface+direction*Mathf.Max(.1f,ring==0?workSurfaceGap.x:workSurfaceGap.y);
            point.z = generatedRoot.position.z;
            if (roomIndex>=0 && !InsideRoom(point,roomIndex)) continue;
            if (roomIndex<0 && InsideAnyRoom(point)) continue;
            if (!TryPosition(enemy,point)) continue;
            Accept(enemy,surface,roomIndex); return true;
        }
        return false;
    }

    private GameObject CreateCandidate(Vector3 point)
    {
        var valid = new List<GameObject>();
        foreach (var prefab in prefabs) if (prefab) valid.Add(prefab);
        if (valid.Count==0) return null;
        var chosen = valid[Random.Range(0,valid.Count)];
        return Instantiate(chosen,point,map.transform.rotation*chosen.transform.rotation,generatedRoot);
    }
    private bool TryPosition(GameObject enemy, Vector3 point)
    {
        if (!Allowed(point)) return false;
        foreach (var pedestal in pedestalPositions)
            if (((Vector2)(point-pedestal)).sqrMagnitude < pedestalClearance*pedestalClearance) return false;
        enemy.transform.position=point;
        if (enemy.TryGetComponent<Rigidbody2D>(out var body)) body.position=point;
        Physics2D.SyncTransforms();
        return map.IsEnemySpawnClear(enemy.transform,filter);
    }
    private void Accept(GameObject enemy, Vector3 focus, int roomIndex)
    {
        placedPositions.Add(enemy.transform.position);
        var post=enemy.AddComponent<Stage1EnemyWorkPost>();
        post.ConfigureIdle(workerIdle);
        post.Configure(focus,roomIndex,awarenessRadius,requireLineOfSight);
    }
    private bool Allowed(Vector3 point)
    {
        Vector3 local=map.transform.InverseTransformPoint(point);
        int x=Mathf.FloorToInt(local.x/map.TileSpacing+(map.MapSize-1)*.5f+.5f);
        int y=Mathf.FloorToInt(local.y/map.TileSpacing+(map.MapSize-1)*.5f+.5f);
        return !map.IsProtectedCell(x,y);
    }
    private bool InsideRoom(Vector3 point, int index)
    {
        Vector3 delta=map.transform.InverseTransformPoint(point)-map.transform.InverseTransformPoint(map.SpecialRoomRoots[index].position);
        float half=map.TileSpacing*roomInteriorFraction;
        return Mathf.Abs(delta.x)<=half && Mathf.Abs(delta.y)<=half;
    }
    private bool InsideAnyRoom(Vector3 point)
    {
        for (int i=0;i<map.SpecialRoomRoots.Count;i++) if (InsideRoom(point,i)) return true;
        return false;
    }
    private static void Discard(GameObject enemy) { enemy.SetActive(false); Destroy(enemy); }
    private static void Shuffle<T>(List<T> list)
    {
        for (int i=list.Count-1;i>0;i--) { int j=Random.Range(0,i+1); (list[i],list[j])=(list[j],list[i]); }
    }
}
