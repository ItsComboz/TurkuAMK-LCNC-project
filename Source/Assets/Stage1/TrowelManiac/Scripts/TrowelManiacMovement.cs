using UnityEngine;
using UnityEngine.Scripting.APIUpdating;

[MovedFrom(true, null, null, "EnemyMovement")]
[DisallowMultipleComponent, RequireComponent(typeof(Rigidbody2D), typeof(CapsuleCollider2D), typeof(MovementSlowdown))]
public sealed class TrowelManiacMovement : MonoBehaviour
{
    [Header("Chase")]
    [SerializeField, Min(0)] private float moveSpeed = 2f;
    [SerializeField, Min(0)] private float stoppingDistance = 1.4f;
    [SerializeField, Min(.05f)] private float targetRefreshInterval = .3f;
    [SerializeField] private bool eightDirectionMovement = true;
    [SerializeField] private bool faceTargetWhenStopped = true;
    [SerializeField] private bool autoFindPlayers = true;
    [SerializeField] private Transform target;
    [SerializeField] private Camera directionCamera;
    [Header("Physical body (world units, independent of tool/animation)")]
    [SerializeField] private Vector2 bodySize = new Vector2(.78625f, 1.48f);
    [SerializeField] private Vector2 bodyOffset = new Vector2(0, -.085f);
    [SerializeField] private PhysicsMaterial2D bodyMaterial;
    [SerializeField, Min(0)] private float movingThreshold = .03f;
    [SerializeField, Min(0)] private float movementStopDelay = .1f;
    [SerializeField, Range(0, 20)] private float directionHysteresis = 7f;
    [SerializeField, Min(0)] private float facingConfirmationTime = .14f;
    [Header("Knockback")]
    [SerializeField, Min(0)] private float knockbackDuration = .2f;
    [SerializeField, Min(0)] private float knockbackSpeed = 8f;

    public Transform Target => target;
    public TrowelManiacDirection Facing { get; private set; } = TrowelManiacDirection.South;
    public bool IsMoving { get; private set; }
    public bool IsKnockedBack => knockbackTimer > 0;
    public bool IsDead { get; private set; }
    public Camera DirectionCamera => directionCamera;
    public Vector2 BodyCenter => bodyCollider ? bodyCollider.bounds.center : body.position;
    public Vector2 TargetCenter => target ? GetTargetPoint(target, BodyCenter) : BodyCenter;
    public float DefaultKnockbackSpeed => knockbackSpeed;
    public float KnockbackDuration => knockbackDuration;

    private Rigidbody2D body;
    private CapsuleCollider2D bodyCollider;
    private TrowelManiacAttack attack;
    private MovementSlowdown slowdown;
    private EnemyNavigationAgent navigation;
    private Vector2 lastPosition, knockbackDirection;
    private float knockbackTimer, nextTargetRefresh;
    private float lastMovingTime = float.NegativeInfinity;
    private float activeKnockbackSpeed;
    private readonly EnemyFacingStability facingStability = new EnemyFacingStability();

    private void Awake()
    {
        body = GetComponent<Rigidbody2D>();
        bodyCollider = GetComponent<CapsuleCollider2D>();
        attack = GetComponent<TrowelManiacAttack>();
        slowdown = GetComponent<MovementSlowdown>();
        if (!slowdown) slowdown = gameObject.AddComponent<MovementSlowdown>();
        if (!directionCamera) directionCamera = Camera.main;
        ConfigureBody();
        navigation = GetComponent<EnemyNavigationAgent>() ?? gameObject.AddComponent<EnemyNavigationAgent>();
        navigation.Initialize(body,bodyCollider);
        lastPosition = body.position;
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
        rigidbody.gravityScale = 0;
        rigidbody.constraints = RigidbodyConstraints2D.FreezeRotation;
        rigidbody.collisionDetectionMode = CollisionDetectionMode2D.Continuous;
        rigidbody.interpolation = RigidbodyInterpolation2D.Interpolate;
    }

    private void Update()
    {
        if (IsDead) return;
        if (!directionCamera) directionCamera = Camera.main;
        if (!autoFindPlayers) return;
        if (Time.time < nextTargetRefresh) return;
        nextTargetRefresh = Time.time + targetRefreshInterval;
        Transform nearest = null;
        float nearestDistance = float.PositiveInfinity;
        foreach (var player in GameObject.FindGameObjectsWithTag("Player"))
        {
            var health = player.GetComponent<PlayerHealthFunctionality>();
            if (health && health.CurrentHealth <= 0) continue;
            float distance = (GetTargetPoint(player.transform, BodyCenter) - BodyCenter).sqrMagnitude;
            if (distance >= nearestDistance) continue;
            nearestDistance = distance;
            nearest = player.transform;
        }
        target = nearest;
    }

    private void FixedUpdate()
    {
        Vector2 delta = body.position - lastPosition;
        lastPosition = body.position;
        if (IsKnockedBack)
        {
            IsMoving = false;
            float strength = IsDead ? Mathf.SmoothStep(0, 1, knockbackTimer / Mathf.Max(.01f, knockbackDuration)) : 1;
            Vector2 knockbackStep = knockbackDirection * activeKnockbackSpeed * strength * Time.fixedDeltaTime;
            body.linearVelocity = navigation.ClipVelocity(knockbackStep / Time.fixedDeltaTime);
            knockbackTimer = Mathf.Max(0, knockbackTimer - Time.fixedDeltaTime);
            return;
        }
        if (IsDead)
        {
            body.linearVelocity = Vector2.zero;
            body.simulated = false;
            enabled = false;
            return;
        }
        if ((attack && attack.HoldsPosition) || !target || !target.gameObject.activeInHierarchy)
        {
            if (attack && !attack.IsAttacking && target && faceTargetWhenStopped)
                Face(TargetCenter - BodyCenter);
            body.linearVelocity = Vector2.zero;
            IsMoving = false;
            lastMovingTime = float.NegativeInfinity;
            return;
        }
        Vector2 offset = TargetCenter - BodyCenter;
        bool visible = attack ? attack.HasClearStrike(target) : navigation.CanSee(TargetCenter);
        float stop = attack ? Mathf.Min(stoppingDistance, attack.ApproachDistance) : stoppingDistance;
        bool shouldMove = offset.sqrMagnitude > stop * stop || !visible;
        float distanceToStop = visible ? Mathf.Max(0, offset.magnitude - stop) : offset.magnitude;
        Vector2 velocity = shouldMove
            ? navigation.VelocityTo(TargetCenter, Mathf.Min(moveSpeed * slowdown.SpeedMultiplier, distanceToStop / Time.fixedDeltaTime))
            : Vector2.zero;
        // Routes may curve continuously; artwork still selects the eight compass views.
        if (velocity.sqrMagnitude > .0001f) Face(eightDirectionMovement ? velocity : offset);
        else if (navigation.IsWaitingForDirection) facingStability.Reset();
        else if (faceTargetWhenStopped) Face(offset);
        Vector2 direction = velocity.normalized;
        body.linearVelocity = velocity;
        // Only intentional locomotion drives the walk cycle. Contact pushes
        // while standing/attacking do not, and a single stalled tick is ignored.
        if (shouldMove && Vector2.Dot(delta, direction) > movingThreshold * Time.fixedDeltaTime)
            lastMovingTime = Time.fixedTime;
        IsMoving = shouldMove && velocity.sqrMagnitude > .0001f && Time.fixedTime - lastMovingTime <= movementStopDelay;
    }

    public void Face(Vector2 worldDirection, bool force = false)
    {
        if (IsDead) return;
        if (worldDirection.sqrMagnitude > .0001f)
        {
            Vector2 current = TrowelManiacDirections.ToWorld(Facing, directionCamera);
            var requested = TrowelManiacDirections.FromWorld(worldDirection, directionCamera);
            if (!force && Vector2.Angle(current, worldDirection) <= 22.5f + directionHysteresis)
            { facingStability.Reset(); return; }
            if (facingStability.Confirm((int)Facing,(int)requested,facingConfirmationTime,force)) Facing = requested;
        }
    }

    public static Vector2 GetColliderCenter(Transform targetTransform)
    {
        Collider2D targetCollider = targetTransform.GetComponent<Collider2D>();
        if (targetCollider == null)
        {
            targetCollider = targetTransform.GetComponentInChildren<Collider2D>();
        }

        return targetCollider != null ? targetCollider.bounds.center : targetTransform.position;
    }

    public static Vector2 GetTargetPoint(Transform targetTransform, Vector2 origin)
    {
        // Stage1 has a small solid ground body and a tall trigger hurtbox.
        // Approach its reachable surface, not a center that may be inside the
        // wall behind the player or physically unreachable from below.
        var targetCollider = targetTransform.GetComponent<Collider2D>();
        if (!targetCollider || !targetCollider.enabled) targetCollider = targetTransform.GetComponentInChildren<Collider2D>();
        return targetCollider && targetCollider.enabled ? targetCollider.ClosestPoint(origin) : (Vector2)targetTransform.position;
    }

    public void Knockback(Vector2 direction)
    {
        Knockback(direction, knockbackSpeed);
    }

    public void Knockback(Vector2 direction, float speed)
    {
        if (IsDead || direction.sqrMagnitude < .0001f) return;
        if (attack) attack.CancelAttack();
        knockbackDirection = direction.normalized;
        activeKnockbackSpeed = Mathf.Max(0, speed);
        knockbackTimer = knockbackDuration;
    }

    public void BeginDeath(Vector2 direction, bool applyKnockback)
    {
        BeginDeath(direction, applyKnockback, knockbackSpeed);
    }

    public void BeginDeath(Vector2 direction, bool applyKnockback, float speed)
    {
        if (IsDead) return;
        IsDead = true;
        target = null;
        IsMoving = false;
        lastMovingTime = float.NegativeInfinity;
        body.linearVelocity = Vector2.zero;
        knockbackTimer = applyKnockback && direction.sqrMagnitude > .0001f ? knockbackDuration : 0;
        knockbackDirection = direction.normalized;
        activeKnockbackSpeed = Mathf.Max(0, speed);
        if (knockbackTimer > 0) body.linearVelocity = knockbackDirection * activeKnockbackSpeed;
    }

    private void OnDisable()
    {
        if (body) body.linearVelocity = Vector2.zero;
        IsMoving = false;
    }
}
