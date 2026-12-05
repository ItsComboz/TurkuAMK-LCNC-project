using System.Collections.Generic;
using UnityEngine;

/// <summary>Shared, lazy static-obstacle grid. Moving actors are handled locally by each agent.</summary>
[DisallowMultipleComponent]
public sealed class Stage1NavigationWorld : MonoBehaviour
{
    [Header("Route quality and budget")]
    [SerializeField, Min(.25f)] private float cellSize = .65f;
    [SerializeField, Min(128)] private int maximumSearchNodes = 7000;
    [SerializeField, Min(.1f)] private float obstacleCacheLifetime = 2;
    [SerializeField, Min(0)] private float routePadding = .08f;
    [Tooltip("Shared pathfinding CPU budget per rendered frame. Searches resume next frame without reducing route quality.")]
    [SerializeField, Range(.25f, 4)] private float pathBudgetMilliseconds = 1.25f;
    [SerializeField, Min(32)] private int pathNodesPerFrame = 512;

    private struct CellKey : System.IEquatable<CellKey>
    {
        public Vector2Int cell, size;
        public int mask;
        public bool Equals(CellKey other) => cell == other.cell && size == other.size && mask == other.mask;
        public override bool Equals(object obj) => obj is CellKey other && Equals(other);
        public override int GetHashCode() => (cell.GetHashCode() * 397 ^ size.GetHashCode()) * 397 ^ mask;
    }
    private struct OpenNode
    {
        public Vector2Int cell;
        public float cost, score;
    }
    private readonly Dictionary<CellKey, bool> clearCells = new Dictionary<CellKey, bool>();
    private sealed class SearchWorkspace
    {
        public readonly Dictionary<Vector2Int, float> costs = new Dictionary<Vector2Int, float>();
        public readonly Dictionary<Vector2Int, Vector2Int> parents = new Dictionary<Vector2Int, Vector2Int>();
        public readonly List<OpenNode> open = new List<OpenNode>();
        public readonly List<Vector2> reverse = new List<Vector2>();
        public readonly List<Vector2> result = new List<Vector2>();
        public void Clear() { costs.Clear(); parents.Clear(); open.Clear(); reverse.Clear(); result.Clear(); }
    }
    private sealed class PathJob
    {
        public EnemyNavigationAgent owner;
        public Vector2 destination;
        public SearchWorkspace workspace;
        public System.Collections.IEnumerator steps;
        public bool cancelled;
    }
    private readonly Queue<PathJob> jobs = new Queue<PathJob>();
    private readonly Dictionary<EnemyNavigationAgent, PathJob> pending = new Dictionary<EnemyNavigationAgent, PathJob>();
    private readonly Stack<SearchWorkspace> workspaces = new Stack<SearchWorkspace>();
    private readonly Collider2D[] overlaps = new Collider2D[128];
    private readonly RaycastHit2D[] hits = new RaycastHit2D[128];
    private Bounds bounds;
    private bool bounded;
    private float cacheUntil;
    private static readonly Unity.Profiling.ProfilerMarker PathMarker = new Unity.Profiling.ProfilerMarker("Stage1.Navigation.Path");
    private static readonly Vector2Int[] Neighbours = {
        new Vector2Int(1,0), new Vector2Int(0,1), new Vector2Int(-1,0), new Vector2Int(0,-1),
        new Vector2Int(1,1), new Vector2Int(-1,1), new Vector2Int(-1,-1), new Vector2Int(1,-1) };

    public void SetBounds(Bounds area) { bounds = area; bounded = true; Invalidate(); }
    public void Invalidate() { clearCells.Clear(); cacheUntil = Time.time + obstacleCacheLifetime; }
    public Vector2 Constrain(Vector2 point, Vector2 halfSize)
    {
        if (!bounded) return point;
        return new Vector2(Mathf.Clamp(point.x, bounds.min.x + halfSize.x, bounds.max.x - halfSize.x),
            Mathf.Clamp(point.y, bounds.min.y + halfSize.y, bounds.max.y - halfSize.y));
    }
    public static bool IsStatic(Collider2D collider) => collider && !collider.isTrigger &&
        (!collider.attachedRigidbody || collider.attachedRigidbody.bodyType == RigidbodyType2D.Static);

    public bool SegmentClear(Vector2 from, Vector2 to, Vector2 halfSize, int mask)
    {
        Vector2 delta = to - from;
        if (delta.sqrMagnitude < .000001f) return true;
        var filter = new ContactFilter2D { useTriggers = false }; filter.SetLayerMask(mask);
        int count = Physics2D.BoxCast(from, halfSize * 2, 0, delta.normalized, filter, hits, delta.magnitude);
        if (count == hits.Length) return false;
        for (int i = 0; i < count; i++)
            if (IsStatic(hits[i].collider) && Vector2.Dot(delta, hits[i].normal) < -.00001f) return false;
        return true;
    }
    public bool PositionClear(Vector2 point, Vector2 halfSize, int mask)
    {
        if (bounded && !bounds.Contains(new Vector3(point.x - halfSize.x, point.y - halfSize.y, bounds.center.z))) return false;
        if (bounded && !bounds.Contains(new Vector3(point.x + halfSize.x, point.y + halfSize.y, bounds.center.z))) return false;
        var filter = new ContactFilter2D { useTriggers = false }; filter.SetLayerMask(mask);
        int count = Physics2D.OverlapBox(point, halfSize * 2, 0, filter, overlaps);
        if (count == overlaps.Length) return false;
        for (int i = 0; i < count; i++) if (IsStatic(overlaps[i])) return false;
        return true;
    }
    private Vector2Int Cell(Vector2 point) => new Vector2Int(Mathf.RoundToInt(point.x / cellSize), Mathf.RoundToInt(point.y / cellSize));
    private Vector2 Point(Vector2Int cell) => (Vector2)cell * cellSize;
    private bool Clear(Vector2Int cell, Vector2 halfSize, int mask)
    {
        // Round up the entire footprint, so a cached answer is conservative for every user of it.
        var size = new Vector2Int(Mathf.CeilToInt((halfSize.x + routePadding) * 20), Mathf.CeilToInt((halfSize.y + routePadding) * 20));
        var key = new CellKey { cell = cell, size = size, mask = mask };
        if (!clearCells.TryGetValue(key, out bool clear))
        { clear = PositionClear(Point(cell), (Vector2)size / 20, mask); clearCells[key] = clear; }
        return clear;
    }
    private bool FindCell(Vector2 point, Vector2 halfSize, int mask, bool start, out Vector2Int result)
    {
        result = Cell(point); float best = float.PositiveInfinity; bool found = false;
        for (int radius = 0; radius <= 4 && !found; radius++)
        for (int x = -radius; x <= radius; x++) for (int y = -radius; y <= radius; y++)
        {
            if (Mathf.Max(Mathf.Abs(x), Mathf.Abs(y)) != radius) continue;
            var candidate = Cell(point) + new Vector2Int(x,y);
            if (!Clear(candidate,halfSize,mask) || (start && !SegmentClear(point,Point(candidate),halfSize,mask))) continue;
            float distance = (Point(candidate)-point).sqrMagnitude;
            if (distance < best) { result = candidate; best = distance; found = true; }
        }
        return found;
    }
    private static float Heuristic(Vector2Int a, Vector2Int b)
    {
        int x = Mathf.Abs(a.x-b.x), y = Mathf.Abs(a.y-b.y);
        return Mathf.Max(x,y) + .41421356f * Mathf.Min(x,y);
    }
    private static void Push(List<OpenNode> open, OpenNode node)
    {
        int index = open.Count; open.Add(node);
        while (index > 0)
        {
            int parent = (index-1)/2;
            if (open[parent].score <= node.score) break;
            open[index] = open[parent]; index = parent;
        }
        open[index] = node;
    }
    private static OpenNode Pop(List<OpenNode> open)
    {
        var first = open[0]; var last = open[open.Count-1]; open.RemoveAt(open.Count-1);
        if (open.Count == 0) return first;
        int index = 0;
        while (index*2+1 < open.Count)
        {
            int child = index*2+1;
            if (child+1 < open.Count && open[child+1].score < open[child].score) child++;
            if (last.score <= open[child].score) break;
            open[index] = open[child]; index = child;
        }
        open[index] = last; return first;
    }
    public bool FindPath(Vector2 from, Vector2 destination, Vector2 halfSize, int mask, List<Vector2> route)
    {
        using var sample = PathMarker.Auto();
        var workspace = RentWorkspace();
        try
        {
            var search = Search(from, destination, halfSize, mask, route, workspace);
            while (search.MoveNext()) { }
            return route.Count > 0;
        }
        finally { workspace.Clear(); workspaces.Push(workspace); }
    }

    /// <summary>Runtime actors share a fair, bounded work queue instead of blocking FixedUpdate.</summary>
    internal void RequestPath(EnemyNavigationAgent owner, Vector2 from, Vector2 destination, Vector2 halfSize, int mask)
    {
        CancelPath(owner);
        var workspace = RentWorkspace();
        var job = new PathJob { owner = owner, destination = destination, workspace = workspace };
        job.steps = Search(from, destination, halfSize, mask, workspace.result, workspace);
        pending[owner] = job;
        jobs.Enqueue(job);
    }

    internal void CancelPath(EnemyNavigationAgent owner)
    {
        if (!pending.TryGetValue(owner, out var job)) return;
        job.cancelled = true;
        pending.Remove(owner);
    }

    private SearchWorkspace RentWorkspace() => workspaces.Count > 0 ? workspaces.Pop() : new SearchWorkspace();

    private void LateUpdate()
    {
        if (jobs.Count == 0) return;
        using var sample = PathMarker.Auto();
        long deadline = System.Diagnostics.Stopwatch.GetTimestamp() + (long)(System.Diagnostics.Stopwatch.Frequency
            * Mathf.Clamp(pathBudgetMilliseconds, .25f, 4) / 1000);
        int slices = Mathf.Max(1, pathNodesPerFrame / 16);
        while (jobs.Count > 0 && slices-- > 0 && System.Diagnostics.Stopwatch.GetTimestamp() < deadline)
        {
            var job = jobs.Dequeue();
            bool alive = !job.cancelled && job.owner && job.owner.isActiveAndEnabled;
            if (alive && job.steps.MoveNext()) { jobs.Enqueue(job); continue; }
            if (pending.TryGetValue(job.owner, out var current) && ReferenceEquals(current, job)) pending.Remove(job.owner);
            if (alive) job.owner.AcceptPath(this, job.destination, job.workspace.result);
            (job.steps as System.IDisposable)?.Dispose();
            job.workspace.Clear();
            workspaces.Push(job.workspace);
        }
    }

    private void OnDisable()
    {
        while (jobs.Count > 0)
        {
            var job = jobs.Dequeue();
            if (job.owner) job.owner.CancelPendingPath(this);
            (job.steps as System.IDisposable)?.Dispose();
            job.workspace.Clear(); workspaces.Push(job.workspace);
        }
        pending.Clear();
    }

    private System.Collections.IEnumerator Search(Vector2 from, Vector2 destination, Vector2 halfSize, int mask,
        List<Vector2> route, SearchWorkspace workspace)
    {
        var open = workspace.open; var costs = workspace.costs; var parents = workspace.parents; var reverse = workspace.reverse;
        route.Clear();
        if (Time.time >= cacheUntil) Invalidate();
        destination = Constrain(destination,halfSize);
        if (SegmentClear(from,destination,halfSize,mask)) { route.Add(destination); yield break; }
        if (!FindCell(from,halfSize,mask,true,out var start) || !FindCell(destination,halfSize,mask,false,out var goal)) yield break;
        open.Clear(); costs.Clear(); parents.Clear(); reverse.Clear();
        costs[start] = 0; Push(open, new OpenNode { cell=start, cost=0, score=Heuristic(start,goal) });
        Vector2Int nearest = start; float nearestDistance = Heuristic(start,goal);
        int searched = 0;
        while (open.Count > 0 && searched++ < maximumSearchNodes)
        {
            // A yield also covers discarded heap entries, so stale nodes cannot bypass the budget.
            if ((searched & 15) == 0) yield return null;
            var current = Pop(open);
            if (current.cost > costs[current.cell] + .0001f) continue;
            float remaining = Heuristic(current.cell,goal);
            if (remaining < nearestDistance) { nearestDistance=remaining; nearest=current.cell; }
            if (current.cell == goal) { nearest=goal; break; }
            foreach (var direction in Neighbours)
            {
                var next = current.cell+direction;
                if (!bounded && (Mathf.Abs(next.x-start.x)>160 || Mathf.Abs(next.y-start.y)>160)) continue;
                if (!Clear(next,halfSize,mask)) continue;
                bool diagonal = direction.x != 0 && direction.y != 0;
                if (diagonal && (!Clear(current.cell+new Vector2Int(direction.x,0),halfSize,mask) ||
                    !Clear(current.cell+new Vector2Int(0,direction.y),halfSize,mask))) continue;
                float cost = current.cost + (diagonal ? 1.41421356f : 1);
                if (costs.TryGetValue(next,out float previous) && previous <= cost) continue;
                costs[next]=cost; parents[next]=current.cell;
                Push(open, new OpenNode { cell=next, cost=cost, score=cost+Heuristic(next,goal) });
            }
        }
        if (nearest == start) yield break;
        var cursor = nearest;
        while (cursor != start) { reverse.Add(Point(cursor)); cursor=parents[cursor]; }
        reverse.Add(Point(start));
        for (int i=reverse.Count-1;i>=0;i--) route.Add(reverse[i]);
        if (nearest==goal && SegmentClear(Point(goal),destination,halfSize,mask)) route.Add(destination);
    }
}
