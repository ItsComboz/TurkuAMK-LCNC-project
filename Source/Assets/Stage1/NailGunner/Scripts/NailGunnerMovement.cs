using UnityEngine;
using UnityEngine.Scripting.APIUpdating;

[MovedFrom(true, null, null, "TimpuriMovement")]
[DisallowMultipleComponent, RequireComponent(typeof(Rigidbody2D), typeof(CapsuleCollider2D), typeof(MovementSlowdown))]
public class NailGunnerMovement : MonoBehaviour
{
    [Header("Ranged positioning")]
    [Min(0)] public float moveSpeed = 2.2f;
    [Min(0)] public float stoppingDistance = 6;
    [Tooltip("Begin backing away inside this distance.")]
    [Min(0)] public float detectionRange = 3;
    [Min(0)] public float retreatDistance = 1.4f;
    [Min(0)] public float retreatSpeed = 2.6f;
    [Min(0)] public float retreatCooldown = .6f;
    [Min(0)] public float maxChaseDistance = 18;
    [SerializeField, Min(0)] private float distanceHysteresis = .5f;
    [SerializeField, Min(.1f)] private float maximumRetreatDuration = 1.1f;
    [Header("Physical body")]
    [SerializeField] private Vector2 bodySize = new Vector2(.78f, 1.45f);
    [SerializeField] private Vector2 bodyOffset;
    [SerializeField] private PhysicsMaterial2D bodyMaterial;
    [SerializeField, Min(.05f)] private float targetRefreshInterval = .25f;
    [SerializeField, Min(0)] private float targetSwitchMargin = .5f;
    [Header("Knockback")]
    [Min(0)] public float knockbackDuration = .2f;
    [Min(0)] public float knockbackSpeed = 6;
    [Header("Locomotion animation")]
    [SerializeField, Min(0)] private float movingThreshold = .03f;
    [SerializeField, Min(0)] private float movementStopDelay = .1f;

    public Transform Target { get; private set; }
    public bool IsDead { get; private set; }
    public bool IsKnockedBack => knockbackTimer > 0;
    public bool IsMoving { get; private set; }
    public Vector2 Velocity => body ? body.linearVelocity : Vector2.zero;
    public bool IsRetreating => mode == Positioning.Retreat;
    public Vector2 BodyCenter => bodyCollider ? (Vector2)bodyCollider.bounds.center : body.position;
    public Vector2 TargetCenter => Target ? GetTargetCenter(Target) : BodyCenter;
    private enum Positioning { Hold, Approach, Retreat }
    private Positioning mode;
    private Rigidbody2D body;
    private CapsuleCollider2D bodyCollider;
    private MovementSlowdown slowdown;
    private NailGunnerAttack attack;
    private EnemyNavigationAgent navigation;
    private Vector2 startingPosition, lastPosition, knockbackDirection;
    private float knockbackTimer, nextTargetRefresh, nextRetreatTime, retreatDeadline, retreatGoal;
    private float lastMovingTime = float.NegativeInfinity;
    private bool attacking;

    private void Awake()
    {
        body = GetComponent<Rigidbody2D>();
        bodyCollider = GetComponent<CapsuleCollider2D>();
        slowdown = GetComponent<MovementSlowdown>();
        attack = GetComponent<NailGunnerAttack>();
        ConfigureBody();
        navigation = GetComponent<EnemyNavigationAgent>() ?? gameObject.AddComponent<EnemyNavigationAgent>();
        navigation.Initialize(body,bodyCollider);
        lastPosition = body.position;
    }
    private void Start() => startingPosition = body.position;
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
        var rb = GetComponent<Rigidbody2D>();
        if (!rb) return;
        rb.gravityScale = 0;
        rb.constraints = RigidbodyConstraints2D.FreezeRotation;
        rb.collisionDetectionMode = CollisionDetectionMode2D.Continuous;
        rb.interpolation = RigidbodyInterpolation2D.Interpolate;
    }
    public static Vector2 GetTargetCenter(Transform target)
    {
        var collider = target.GetComponent<Collider2D>();
        return collider ? (Vector2)collider.bounds.center : (Vector2)target.position;
    }
    public static bool IsLivingTarget(Transform target)
    {
        if (!target || !target.gameObject.activeInHierarchy) return false;
        var health = target.GetComponent<PlayerHealthFunctionality>();
        return !health || health.CurrentHealth > 0;
    }
    private void Update()
    {
        if (IsDead || Time.time < nextTargetRefresh) return;
        nextTargetRefresh = Time.time + targetRefreshInterval;
        Transform previous = Target;
        Transform nearest = null;
        float distance = float.PositiveInfinity;
        foreach (var candidate in GameObject.FindGameObjectsWithTag("Player"))
        {
            if (!IsLivingTarget(candidate.transform)) continue;
            float value = Vector2.Distance(GetTargetCenter(candidate.transform), BodyCenter);
            if (value >= distance) continue;
            distance = value;
            nearest = candidate.transform;
        }
        Target = IsLivingTarget(previous) && Vector2.Distance(GetTargetCenter(previous), BodyCenter) <= distance + targetSwitchMargin
            ? previous : nearest;
    }
    private void FixedUpdate()
    {
        Vector2 delta = body.position - lastPosition;
        lastPosition = body.position;
        IsMoving = false;
        if (IsKnockedBack)
        {
            float strength = IsDead ? Mathf.SmoothStep(0, 1, knockbackTimer / Mathf.Max(.01f, knockbackDuration)) : 1;
            body.linearVelocity = navigation.ClipVelocity(knockbackDirection * knockbackSpeed * strength);
            knockbackTimer = Mathf.Max(0, knockbackTimer - Time.fixedDeltaTime);
            return;
        }
        if (IsDead) { body.linearVelocity = Vector2.zero; body.simulated = false; return; }
        if (!IsLivingTarget(Target) || attacking) { body.linearVelocity = Vector2.zero; return; }
        Vector2 offset = TargetCenter - BodyCenter;
        float distance = offset.magnitude;
        if (mode == Positioning.Retreat)
        {
            // Do not get locked into retreat against a wall or another enemy.
            if (distance >= retreatGoal || Time.time >= retreatDeadline)
            {
                mode = Positioning.Hold;
                nextRetreatTime = Time.time + retreatCooldown;
            }
        }
        else if (distance < detectionRange && Time.time >= nextRetreatTime)
        {
            mode = Positioning.Retreat;
            retreatGoal = Mathf.Min(stoppingDistance, distance + retreatDistance);
            retreatDeadline = Time.time + maximumRetreatDuration;
        }
        else if (mode == Positioning.Approach && distance <= stoppingDistance && navigation.CanSee(TargetCenter)) mode = Positioning.Hold;
        else if (mode == Positioning.Hold && (distance > stoppingDistance + distanceHysteresis || !navigation.CanSee(TargetCenter))) mode = Positioning.Approach;
        Vector2 velocity = offset.normalized * (mode == Positioning.Retreat ? -retreatSpeed : mode == Positioning.Approach ? moveSpeed : 0);
        velocity *= slowdown.SpeedMultiplier;
        Vector2 destination = mode == Positioning.Retreat ? BodyCenter-offset.normalized*Mathf.Max(.5f,retreatGoal-distance) : TargetCenter;
        velocity = navigation.VelocityTo(destination,velocity.magnitude);
        if (maxChaseDistance > 0 && velocity.sqrMagnitude > .0001f)
        {
            Vector2 next = body.position + velocity * Time.fixedDeltaTime;
            Vector2 fromStart = body.position - startingPosition;
            if ((next - startingPosition).sqrMagnitude > maxChaseDistance * maxChaseDistance && Vector2.Dot(velocity, fromStart) > 0)
                velocity = Vector2.zero;
        }
        body.linearVelocity = velocity;
        bool intentional = velocity.sqrMagnitude > .0001f;
        if (intentional && Vector2.Dot(delta, velocity.normalized) > movingThreshold * Time.fixedDeltaTime)
            lastMovingTime = Time.fixedTime;
        IsMoving = intentional && Time.fixedTime - lastMovingTime <= movementStopDelay;
    }
    public void Knockback(Vector2 direction)
    {
        if (IsDead) return;
        if (attack) attack.CancelWindup();
        knockbackDirection = direction.sqrMagnitude > .0001f ? direction.normalized : Vector2.up;
        knockbackTimer = knockbackDuration;
        mode = Positioning.Hold;
        IsMoving = false;
    }
    public void SetAttacking(bool value)
    {
        attacking = value;
        if (value)
        {
            mode = Positioning.Hold;
            IsMoving = false;
            body.linearVelocity = Vector2.zero;
        }
    }
    public void BeginDeath(Vector2 direction = default, bool applyKnockback = false)
    {
        IsDead = true;
        Target = null;
        attacking = IsMoving = false;
        body.linearVelocity = Vector2.zero;
        knockbackDirection = direction.sqrMagnitude > .0001f ? direction.normalized : Vector2.zero;
        knockbackTimer = applyKnockback && knockbackDirection != Vector2.zero ? knockbackDuration : 0;
    }
    private void OnDisable() { if (body) body.linearVelocity = Vector2.zero; }
}
