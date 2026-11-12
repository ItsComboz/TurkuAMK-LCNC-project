using System;
using UnityEngine;

/// <summary>Heavy, deliberate movement for Slab Mihail.</summary>
[DisallowMultipleComponent, RequireComponent(typeof(Rigidbody2D), typeof(CapsuleCollider2D), typeof(MovementSlowdown))]
public sealed class SlabMihailMovement : MonoBehaviour
{
    public enum MovementState { Chasing, Lunge, SlamWindup, Airborne, SlamRecovery, Stunned, Dead }

    [Header("Heavy chase")]
    [SerializeField, Min(0)] private float moveSpeed = 1.25f;
    [SerializeField, Min(0)] private float acceleration = 3f;
    [SerializeField, Min(0)] private float deceleration = 4.5f;
    [SerializeField, Min(0)] private float stoppingDistance = 1.7f;
    [SerializeField, Min(.05f)] private float targetRefreshInterval = .3f;
    [SerializeField] private bool autoFindPlayers = true;
    [SerializeField] private Transform target;
    [SerializeField, Min(0)] private float detectionRange = 14;

    [Header("Attack movement defaults")]
    [SerializeField, Min(.05f)] private float defaultLungeDistance = 2.25f;
    [SerializeField, Min(.05f)] private float defaultLungeDuration = .45f;
    [SerializeField, Min(.05f)] private float defaultSlamJumpDuration = .7f;
    [SerializeField, Min(0)] private float defaultSlamRecoveryDuration = .65f;

    [Header("Physical body")]
    [SerializeField] private Vector2 bodySize = new Vector2(1.2f, 1.6f);
    [SerializeField] private Vector2 bodyOffset = new Vector2(0, -.025f);
    [SerializeField] private PhysicsMaterial2D bodyMaterial;
    [Header("Hit reaction")]
    [SerializeField, Min(0)] private float knockbackDuration = .12f;
    [SerializeField, Min(0)] private float knockbackSpeed = 2;

    public Transform Target => target;
    public MovementState State { get; private set; } = MovementState.Chasing;
    public bool IsMoving { get; private set; }
    public bool IsBusy => State != MovementState.Chasing || knockbackTimer > 0;
    public bool IsAirborne => State == MovementState.Airborne;
    public bool IsSlamRecovering => State == MovementState.SlamRecovery;
    public bool IsDead => State == MovementState.Dead;
    public float AirborneProgress => IsAirborne ? Mathf.Clamp01(actionTimer / Mathf.Max(.01f, actionDuration)) : 0;
    public Vector2 BodyCenter => bodyCollider ? bodyCollider.bounds.center : body.position;
    public Vector2 TargetCenter => target ? GetColliderCenter(target) : BodyCenter;
    public event Action SlamLanded;

    private Rigidbody2D body;
    private CapsuleCollider2D bodyCollider;
    private float nextTargetRefresh;
    private float actionTimer;
    private float actionDuration;
    private float actionRecoveryDuration;
    private float actionDistance;
    private Vector2 actionDirection;
    private Vector2 slamStartPosition;
    private Vector2 slamLandingPosition;
    private MovementSlowdown slowdown;
    private Bounds arenaBounds;
    private bool hasArenaBounds;
    private float knockbackTimer;
    private Vector2 knockbackDirection;

    private void Awake()
    {
        body = GetComponent<Rigidbody2D>();
        bodyCollider = GetComponent<CapsuleCollider2D>();
        slowdown = GetComponent<MovementSlowdown>();
        ConfigureBody();
    }

    private void OnValidate() => ConfigureBody();

    private void ConfigureBody()
    {
        var capsule = GetComponent<CapsuleCollider2D>();
        if (capsule)
        {
            capsule.direction = CapsuleDirection2D.Vertical;
            capsule.size = new Vector2(Mathf.Max(.05f, bodySize.x), Mathf.Max(.05f, bodySize.y));
            capsule.offset = bodyOffset;
            capsule.isTrigger = false;
            capsule.sharedMaterial = bodyMaterial;
        }

        var rigidbody = GetComponent<Rigidbody2D>();
        if (!rigidbody) return;
        // Mihail is moved by this script and must not be displaced by player physics.
        rigidbody.bodyType = RigidbodyType2D.Kinematic;
        rigidbody.gravityScale = 0;
        rigidbody.constraints = RigidbodyConstraints2D.FreezeRotation;
        rigidbody.collisionDetectionMode = CollisionDetectionMode2D.Continuous;
        rigidbody.interpolation = RigidbodyInterpolation2D.Interpolate;
    }

    private void Update()
    {
        if (IsDead || !autoFindPlayers || Time.time < nextTargetRefresh) return;
        nextTargetRefresh = Time.time + targetRefreshInterval;
        Transform nearest = null;
        float nearestDistance = float.PositiveInfinity;
        foreach (var player in GameObject.FindGameObjectsWithTag("Player"))
        {
            var health = player.GetComponent<PlayerHealthFunctionality>();
            if (health && health.CurrentHealth <= 0) continue;
            float distance = (GetColliderCenter(player.transform) - BodyCenter).sqrMagnitude;
            if (distance >= nearestDistance) continue;
            nearestDistance = distance;
            if (target || distance <= detectionRange * detectionRange) nearest = player.transform;
        }
        target = nearest;
    }

    private void FixedUpdate()
    {
        if (IsDead) { StopBody(); return; }
        if (knockbackTimer > 0 && State == MovementState.Chasing)
        {
            body.linearVelocity = knockbackDirection * knockbackSpeed;
            knockbackTimer = Mathf.Max(0, knockbackTimer - Time.fixedDeltaTime);
            IsMoving = false;
            return;
        }
        switch (State)
        {
            case MovementState.Lunge: UpdateLunge(); break;
            case MovementState.Airborne: UpdateSlamJump(); break;
            case MovementState.SlamWindup:
            case MovementState.Stunned: StopBody(); break;
            case MovementState.SlamRecovery: UpdateSlamRecovery(); break;
            default: UpdateChase(); break;
        }
    }

    private void UpdateChase()
    {
        if (!target || !target.gameObject.activeInHierarchy) { StopBody(); return; }
        Vector2 offset = TargetCenter - BodyCenter;
        if (offset.sqrMagnitude <= stoppingDistance * stoppingDistance)
        {
            body.linearVelocity = Vector2.MoveTowards(body.linearVelocity, Vector2.zero,
                deceleration * Time.fixedDeltaTime);
            IsMoving = body.linearVelocity.sqrMagnitude > .0025f;
            return;
        }
        body.linearVelocity = Vector2.MoveTowards(body.linearVelocity, offset.normalized * moveSpeed * slowdown.SpeedMultiplier,
            acceleration * Time.fixedDeltaTime);
        IsMoving = body.linearVelocity.sqrMagnitude > .0025f;
    }

    private void UpdateLunge()
    {
        actionTimer += Time.fixedDeltaTime;
        body.linearVelocity = actionDirection * (actionDistance / Mathf.Max(.01f, actionDuration));
        IsMoving = true;
        if (actionTimer < actionDuration) return;
        State = MovementState.SlamWindup;
        actionTimer = 0;
        StopBody();
    }

    private void UpdateSlamJump()
    {
        actionTimer += Time.fixedDeltaTime;
        float progress = Mathf.Clamp01(actionTimer / Mathf.Max(.01f, actionDuration));
        Vector2 nextPosition = Vector2.Lerp(slamStartPosition, slamLandingPosition, progress);
        body.MovePosition(nextPosition);
        IsMoving = (nextPosition - body.position).sqrMagnitude > .000001f;
        if (progress < 1) return;
        body.position = slamLandingPosition;
        State = MovementState.SlamRecovery;
        actionTimer = actionRecoveryDuration;
        IsMoving = false;
        SlamLanded?.Invoke();
    }

    private void UpdateSlamRecovery()
    {
        StopBody();
        actionTimer -= Time.fixedDeltaTime;
        if (actionTimer <= 0) State = MovementState.Chasing;
    }

    /// <summary>Starts a committed, straight-line lunge.</summary>
    public bool BeginLunge(Vector2 direction, float distance = -1, float duration = -1)
    {
        if (IsDead || (IsBusy && State != MovementState.SlamWindup)
            || direction.sqrMagnitude < .0001f) return false;
        actionDirection = direction.normalized;
        actionDistance = distance > 0 ? distance : defaultLungeDistance;
        actionDuration = duration > 0 ? duration : defaultLungeDuration;
        actionTimer = 0;
        State = MovementState.Lunge;
        return true;
    }

    /// <summary>Starts a jump and brings Mihail down at the supplied position.</summary>
    public bool BeginSlam(Vector2 landingPosition, float jumpDuration = -1, float recoveryDuration = -1)
    {
        if (IsDead || (IsBusy && State != MovementState.SlamWindup)) return false;
        slamStartPosition = body.position;
        slamLandingPosition = ClampToArena(landingPosition);
        actionDuration = jumpDuration > 0 ? jumpDuration : defaultSlamJumpDuration;
        actionRecoveryDuration = recoveryDuration >= 0 ? recoveryDuration : defaultSlamRecoveryDuration;
        actionTimer = 0;
        State = MovementState.Airborne;
        StopBody();
        return true;
    }

    public void BeginSlamWindup()
    {
        if (!IsDead && !IsBusy) { State = MovementState.SlamWindup; StopBody(); }
    }

    public void SetStunned(bool stunned)
    {
        if (IsDead) return;
        State = stunned ? MovementState.Stunned : MovementState.Chasing;
        if (stunned) StopBody();
    }

    public void CancelAttackMovement()
    {
        if (IsDead) return;
        State = MovementState.Chasing;
        actionTimer = 0;
        StopBody();
    }

    public void BeginDeath()
    {
        State = MovementState.Dead;
        target = null;
        StopBody();
    }

    public void SetArenaBounds(Bounds bounds) { arenaBounds = bounds; hasArenaBounds = true; }

    public Vector2 ClampToArena(Vector2 position)
    {
        if (!hasArenaBounds) return position;
        Vector2 extent = bodyCollider.bounds.extents;
        Vector2 offset = bodyCollider.bounds.center - transform.position;
        return new Vector2(Mathf.Clamp(position.x, arenaBounds.min.x + extent.x - offset.x,
            arenaBounds.max.x - extent.x - offset.x), Mathf.Clamp(position.y, arenaBounds.min.y + extent.y - offset.y,
            arenaBounds.max.y - extent.y - offset.y));
    }

    public void Knockback(Vector2 direction)
    {
        if (IsBusy || IsDead) return;
        knockbackDirection = direction.sqrMagnitude > .0001f ? direction.normalized : Vector2.up;
        knockbackTimer = knockbackDuration;
    }

    private void StopBody()
    {
        body.linearVelocity = Vector2.zero;
        IsMoving = false;
    }

    public static Vector2 GetColliderCenter(Transform targetTransform)
    {
        var targetCollider = targetTransform.GetComponent<Collider2D>()
            ?? targetTransform.GetComponentInChildren<Collider2D>();
        return targetCollider ? targetCollider.bounds.center : (Vector2)targetTransform.position;
    }

    private void OnDisable() { if (body) StopBody(); }
}
