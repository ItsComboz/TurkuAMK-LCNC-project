using System.Collections.Generic;
using UnityEngine;

/// <summary>Basic Stage1 enemies hold a work station until approached or hurt.</summary>
[DefaultExecutionOrder(-200), DisallowMultipleComponent]
public sealed class Stage1EnemyWorkPost : MonoBehaviour
{
    [Header("Awareness (world units)")]
    [SerializeField, Min(.1f)] private float awarenessRadius = 10;
    [SerializeField, Min(.05f)] private float awarenessInterval = .2f;
    [SerializeField] private bool requireLineOfSight = true;
    [SerializeField] private LayerMask sightObstacles = ~0;

    public bool IsOnDuty { get; private set; }
    public int ItemRoomIndex { get; private set; } = -1;
    public Vector3 StationPosition { get; private set; }
    public Vector3 WorkFocus { get; private set; }

    private readonly List<Behaviour> heldBehaviours = new List<Behaviour>(2);
    private IHealthBarSource health;
    private IItemDamageable damageable;
    private Component healthComponent;
    private float lastHealth, nextCheck;
    private bool subscribed;

    internal void Configure(Vector3 focus, int roomIndex, float radius, bool lineOfSight)
    {
        StationPosition = transform.position; WorkFocus = focus; ItemRoomIndex = roomIndex;
        awarenessRadius = Mathf.Max(.1f, radius); requireLineOfSight = lineOfSight;
        foreach (var behaviour in GetComponents<MonoBehaviour>())
        {
            if (behaviour is IHealthBarSource source) { health = source; healthComponent = behaviour; }
            if (behaviour is IItemDamageable target) damageable = target;
            if (behaviour.enabled && (behaviour is TrowelManiacMovement || behaviour is TrowelManiacAttack ||
                behaviour is PourGuyMovement || behaviour is PourGuyAttack ||
                behaviour is NailGunnerMovement || behaviour is NailGunnerAttack)) heldBehaviours.Add(behaviour);
        }
        if (health == null || heldBehaviours.Count == 0) { enabled = false; return; }
        lastHealth = health.HealthRatio; IsOnDuty = true;
        foreach (var behaviour in heldBehaviours) behaviour.enabled = false;
        Subscribe();
        Vector2 direction = focus-transform.position;
        GetComponent<TrowelManiacMovement>()?.Face(direction);
        GetComponent<PourGuyAnimator>()?.Face(direction, true);
        GetComponent<NailGunnerAnimator>()?.Face(direction, true);
    }

    private void Subscribe()
    {
        if (!subscribed && health != null) { health.HealthRatioChanged += HealthChanged; subscribed = true; }
    }
    private void Unsubscribe()
    {
        if (subscribed && health != null) health.HealthRatioChanged -= HealthChanged;
        subscribed = false;
    }
    private void HealthChanged(float ratio)
    {
        if (IsOnDuty && ratio < lastHealth) Release(ratio > 0);
        lastHealth = ratio;
    }

    private void Update()
    {
        if (!IsOnDuty || !healthComponent || Time.timeScale <= 0 || Time.time < nextCheck) return;
        nextCheck = Time.time+awarenessInterval;
        foreach (var player in GameObject.FindGameObjectsWithTag("Player"))
        {
            var playerHealth = player.GetComponent<PlayerHealthFunctionality>();
            if (playerHealth && playerHealth.CurrentHealth <= 0) continue;
            var playerCollider = player.GetComponent<Collider2D>();
            Vector2 point = playerCollider ? (Vector2)playerCollider.bounds.center : (Vector2)player.transform.position;
            if ((point-(Vector2)transform.position).sqrMagnitude > awarenessRadius*awarenessRadius) continue;
            if (requireLineOfSight && !HasSight(point, player.transform)) continue;
            Release(true); return;
        }
    }

    private bool HasSight(Vector2 point, Transform player)
    {
        var collider = GetComponent<Collider2D>();
        Vector2 origin = collider ? (Vector2)collider.bounds.center : (Vector2)transform.position;
        foreach (var hit in Physics2D.LinecastAll(origin, point, sightObstacles))
        {
            if (!hit.collider || hit.collider.isTrigger || hit.transform.IsChildOf(transform) || hit.transform.IsChildOf(player)) continue;
            if (hit.rigidbody && hit.rigidbody.bodyType != RigidbodyType2D.Static) continue;
            return false;
        }
        return true;
    }

    private void Release(bool alive)
    {
        IsOnDuty = false; Unsubscribe();
        // Fatal-hit movement must still process its knockback/death state.
        // The health component switches that state synchronously after this event.
        if (!healthComponent) return;
        foreach (var behaviour in heldBehaviours)
            if (behaviour && ((alive && (damageable == null || damageable.IsAlive)) ||
                behaviour is TrowelManiacMovement || behaviour is PourGuyMovement || behaviour is NailGunnerMovement)) behaviour.enabled = true;
    }
    private void OnEnable() { if (IsOnDuty) Subscribe(); }
    private void OnDisable()
    {
        Unsubscribe();
        if (IsOnDuty && gameObject.activeInHierarchy) Release(damageable == null || damageable.IsAlive);
    }
    private void OnDestroy() => Unsubscribe();
}
