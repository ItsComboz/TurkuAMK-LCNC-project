using System.Collections.Generic;
using UnityEngine;

/// <summary>Run the surviving local player through the doorway and behind its overhead structure.</summary>
[DefaultExecutionOrder(-50), DisallowMultipleComponent, RequireComponent(typeof(PlayerMovement))]
public sealed class PlayerVictoryEscape : MonoBehaviour
{
    [Header("Victory run")]
    [SerializeField, Min(.1f)] private float runSpeedMultiplier = .85f;
    [SerializeField, Min(.01f)] private float waypointDistance = .12f;
    [SerializeField, Min(0)] private float routeClearance = .05f;
    [SerializeField, Min(.1f)] private float repathDelay = 1;
    [SerializeField, Min(1)] private float maximumDuration = 45;
    public bool IsRunning { get; private set; }
    public bool Escaped { get; private set; }

    private PlayerMovement movement;
    private Rigidbody2D body;
    private StageExit exit;
    private Stage1NavigationWorld world;
    private Collider2D feet;
    private readonly List<Vector2> route = new();
    private readonly List<(Collider2D player, Collider2D obstacle)> ignored = new();
    private int waypoint;
    private bool entering;
    private float started, nextRepath, lastProgressTime, bestDistance;
    private Vector2 FootCenter => feet ? (Vector2)feet.bounds.center : body.position;

    public bool BeginEscape()
    {
        if (IsRunning || Escaped) return IsRunning;
        var entity = GetComponent<HorsingAround.Networking.NetworkEntity>();
        if (entity && !entity.IsOwner) return false;
        var health = GetComponent<PlayerHealthFunctionality>();
        if (health && health.CurrentHealth <= 0) return false;
        movement = GetComponent<PlayerMovement>(); body = GetComponent<Rigidbody2D>();
        if (!body || !movement.isActiveAndEnabled) return false;
        float nearest = float.PositiveInfinity;
        foreach (var candidate in FindObjectsByType<StageExit>(FindObjectsSortMode.None))
            if (candidate.gameObject.scene == gameObject.scene && (candidate.Approach - body.position).sqrMagnitude < nearest)
            { exit = candidate; nearest = (candidate.Approach - body.position).sqrMagnitude; }
        if (!exit) return false;
        foreach (var candidate in GetComponentsInChildren<Collider2D>())
            if (candidate.enabled && !candidate.isTrigger && candidate.attachedRigidbody == body) { feet = candidate; break; }
        foreach (var candidate in FindObjectsByType<Stage1NavigationWorld>(FindObjectsSortMode.None))
            if (candidate.gameObject.scene == gameObject.scene) { world = candidate; break; }
        if (!world)
        {
            var root = new GameObject("Victory navigation");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, gameObject.scene);
            world = root.AddComponent<Stage1NavigationWorld>();
        }
        Physics2D.SyncTransforms();
        if (!BuildRoute()) return false;
        GetComponent<PlayerAttack>()?.CancelAttack();
        GameplayInputGate.Acquire(this);
        movement.SetScriptedVelocity(Vector2.zero);
        started = lastProgressTime = Time.unscaledTime; bestDistance = float.PositiveInfinity;
        IsRunning = true;
        return true;
    }

    private bool BuildRoute()
    {
        Vector2 halfSize = feet ? (Vector2)feet.bounds.extents : new Vector2(.54f, .27f);
        world.Invalidate();
        waypoint = 0;
        halfSize += Vector2.one * routeClearance;
        // The shared search deliberately returns a useful partial route when
        // its node budget is exhausted. Continue from there on a large map.
        bool found = world.FindPath(FootCenter, exit.Approach, halfSize, ~0, route)
            && route.Count > 0 && (Vector2.Distance(route[route.Count - 1], exit.Approach) < waypointDistance * 2
                || Vector2.Distance(route[route.Count - 1], exit.Approach) < Vector2.Distance(FootCenter, exit.Approach) - waypointDistance);
        if (!found) return false;
        // Remove grid zigzags only when the complete ground footprint can
        // travel along the straight segment without touching scenery.
        Vector2 anchor = FootCenter;
        int write = 0;
        for (int first = 0; first < route.Count;)
        {
            int last = first;
            while (last + 1 < route.Count && world.SegmentClear(anchor, route[last + 1], halfSize, ~0)) last++;
            anchor = route[last]; route[write++] = anchor; first = last + 1;
        }
        if (write < route.Count) route.RemoveRange(write, route.Count - write);
        return true;
    }

    private void FixedUpdate()
    {
        if (!IsRunning) return;
        if (!exit || Time.unscaledTime - started >= maximumDuration) { Finish(false); return; }
        Vector2 center = FootCenter;
        if (!entering)
        {
            while (waypoint < route.Count && Vector2.Distance(center, route[waypoint]) <= waypointDistance)
            { waypoint++; bestDistance = float.PositiveInfinity; lastProgressTime = Time.unscaledTime; }
            if (waypoint >= route.Count)
            {
                if (Vector2.Distance(center, exit.Approach) <= waypointDistance * 2) EnterDoorway();
                else
                {
                    if (!BuildRoute()) { Finish(false); return; }
                    bestDistance = float.PositiveInfinity; lastProgressTime = Time.unscaledTime;
                    movement.SetScriptedVelocity(Vector2.zero); return;
                }
            }
        }
        Vector2 destination = entering ? exit.Inside : route[waypoint];
        float distance = Vector2.Distance(center, destination);
        if (distance + .02f < bestDistance) { bestDistance = distance; lastProgressTime = Time.unscaledTime; }
        if (entering && distance <= .025f) { Finish(true); return; }
        if (!entering && Time.unscaledTime - lastProgressTime > repathDelay && Time.unscaledTime >= nextRepath)
        {
            nextRepath = Time.unscaledTime + repathDelay;
            if (!BuildRoute()) { Finish(false); return; }
            bestDistance = float.PositiveInfinity; lastProgressTime = Time.unscaledTime;
            movement.SetScriptedVelocity(Vector2.zero); return;
        }
        float speed = Mathf.Min(Mathf.Max(.1f, movement.moveSpeed) * runSpeedMultiplier, distance / Time.fixedDeltaTime);
        movement.SetScriptedVelocity((destination - center).normalized * speed, entering ? exit.transform : null);
    }

    private void EnterDoorway()
    {
        entering = true; bestDistance = float.PositiveInfinity;
        foreach (var own in GetComponentsInChildren<Collider2D>())
        foreach (var obstacle in exit.GetComponentsInChildren<Collider2D>())
            if (own.enabled && obstacle.enabled && !Physics2D.GetIgnoreCollision(own, obstacle))
            { Physics2D.IgnoreCollision(own, obstacle); ignored.Add((own, obstacle)); }
    }

    private void Finish(bool escaped)
    {
        IsRunning = false; Escaped = escaped;
        movement.SetScriptedVelocity(Vector2.zero, entering && exit ? exit.transform : null);
        GameplayInputGate.Release(this);
    }

    public void CancelEscape()
    {
        foreach (var pair in ignored) if (pair.player && pair.obstacle) Physics2D.IgnoreCollision(pair.player, pair.obstacle, false);
        ignored.Clear();
        if (movement) movement.EndScriptedMovement();
        IsRunning = false;
        Escaped = entering = false;
        nextRepath = 0;
        GameplayInputGate.Release(this);
    }
    private void OnDisable() => CancelEscape();
}
