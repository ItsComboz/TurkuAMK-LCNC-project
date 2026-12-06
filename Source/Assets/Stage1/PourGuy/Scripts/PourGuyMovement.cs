using UnityEngine;

/// <summary>Ranged enemy: approach, hold the throw, and retreat from nearby players.</summary>
[DisallowMultipleComponent, RequireComponent(typeof(Rigidbody2D), typeof(CapsuleCollider2D), typeof(MovementSlowdown))]
public sealed class PourGuyMovement : MonoBehaviour
{
    [Header("Ranged positioning")]
    [SerializeField, Min(0)] private float moveSpeed = 2;
    [SerializeField, Min(0)] private float stoppingDistance = 5;
    [SerializeField, Min(0)] private float retreatDistance = 2.5f;
    [SerializeField, Min(0)] private float retreatSpeed = 3;
    [SerializeField, Min(.05f)] private float targetRefreshInterval = .3f;
    [Header("Physical body")]
    [SerializeField] private Vector2 bodySize = new Vector2(.99875f, 1.645f);
    [SerializeField] private Vector2 bodyOffset = new Vector2(0, .0975f);
    [SerializeField] private PhysicsMaterial2D bodyMaterial;
    [Header("Knockback")]
    [SerializeField, Min(0)] private float knockbackDuration = .2f;
    [SerializeField, Min(0)] private float knockbackSpeed = 6;
    [Header("Locomotion animation")]
    [SerializeField, Min(0)] private float movingThreshold = .03f;
    [SerializeField, Min(0)] private float movementStopDelay = .08f;

    public Transform Target { get; private set; }
    public bool IsDead { get; private set; }
    public bool IsKnockedBack => knockbackTimer > 0;
    public float DefaultKnockbackSpeed => knockbackSpeed;
    public float KnockbackDuration => knockbackDuration;
    public bool IsMoving { get; private set; }
    public bool IsRetreating { get; private set; }
    public Vector2 Velocity => body ? body.linearVelocity : Vector2.zero;
    public Vector2 BodyCenter => bodyCollider ? (Vector2)bodyCollider.bounds.center : body.position;
    private Rigidbody2D body;
    private CapsuleCollider2D bodyCollider;
    private MovementSlowdown slowdown;
    private PourGuyAttack attack;
    private EnemyNavigationAgent navigation;
    private Vector2 knockbackDirection;
    private float knockbackTimer, nextTargetRefresh;
    private Vector2 lastPosition;
    private float lastMovingTime = float.NegativeInfinity;

    private void Awake()
    {
        body = GetComponent<Rigidbody2D>();
        bodyCollider = GetComponent<CapsuleCollider2D>();
        slowdown = GetComponent<MovementSlowdown>();
        attack = GetComponent<PourGuyAttack>();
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
            capsule.size = new Vector2(Mathf.Max(.05f, bodySize.x), Mathf.Max(.05f, bodySize.y));
            capsule.offset = bodyOffset;
            capsule.isTrigger = false;
            capsule.sharedMaterial = bodyMaterial;
        }
        var rb = GetComponent<Rigidbody2D>();
        if (!rb) return;
        rb.gravityScale = 0;
        rb.constraints = RigidbodyConstraints2D.FreezeRotation;
        rb.interpolation = RigidbodyInterpolation2D.Interpolate;
        rb.collisionDetectionMode = CollisionDetectionMode2D.Continuous;
    }

    private void Update()
    {
        if (IsDead || Time.time < nextTargetRefresh) return;
        nextTargetRefresh = Time.time + targetRefreshInterval;
        Target = null;
        float nearest = float.PositiveInfinity;
        foreach (var player in GameObject.FindGameObjectsWithTag("Player"))
        {
            var health = player.GetComponent<PlayerHealthFunctionality>();
            if (health && health.CurrentHealth <= 0) continue;
            float distance = ((Vector2)player.transform.position - BodyCenter).sqrMagnitude;
            if (distance >= nearest) continue;
            nearest = distance;
            Target = player.transform;
        }
    }

    private void FixedUpdate()
    {
        Vector2 delta = body.position - lastPosition;
        lastPosition = body.position;
        IsMoving = false;
        IsRetreating = false;
        if (IsKnockedBack)
        {
            float strength = IsDead ? Mathf.SmoothStep(0, 1, knockbackTimer / Mathf.Max(.01f, knockbackDuration)) : 1;
            body.linearVelocity = navigation.ClipVelocity(knockbackDirection * knockbackSpeed * strength);
            knockbackTimer = Mathf.Max(0, knockbackTimer - Time.fixedDeltaTime);
            return;
        }
        if (IsDead) { body.linearVelocity = Vector2.zero; body.simulated = false; return; }
        if (!Target || !Target.gameObject.activeInHierarchy || (attack && attack.HoldsPosition))
        { body.linearVelocity = Vector2.zero; return; }
        Vector2 offset = (Vector2)Target.position - BodyCenter;
        float distance = offset.magnitude;
        float speed = distance < retreatDistance ? -retreatSpeed : distance > stoppingDistance || !navigation.CanSee(Target.position) ? moveSpeed : 0;
        IsRetreating = speed < 0;
        Vector2 destination = speed < 0 ? BodyCenter-offset.normalized*retreatDistance : (Vector2)Target.position;
        body.linearVelocity = navigation.VelocityTo(destination,Mathf.Abs(speed)*slowdown.SpeedMultiplier);
        bool intentional = body.linearVelocity.sqrMagnitude > .0001f;
        if (intentional && Vector2.Dot(delta, body.linearVelocity.normalized) > movingThreshold * Time.fixedDeltaTime)
            lastMovingTime = Time.fixedTime;
        IsMoving = intentional && Time.fixedTime - lastMovingTime <= movementStopDelay;
    }

    public void Knockback(Vector2 direction)
    {
        if (IsDead) return;
        if (attack) attack.CancelAttack();
        knockbackDirection = direction.sqrMagnitude > .0001f ? direction.normalized : Vector2.up;
        knockbackTimer = knockbackDuration;
    }

    public void BeginDeath(Vector2 direction = default, bool applyKnockback = false)
    {
        IsDead = true;
        Target = null;
        body.linearVelocity = Vector2.zero;
        IsMoving = false;
        knockbackDirection = direction.sqrMagnitude > .0001f ? direction.normalized : Vector2.zero;
        knockbackTimer = applyKnockback && knockbackDirection != Vector2.zero ? knockbackDuration : 0;
    }

    private void OnDisable() { if (body) body.linearVelocity = Vector2.zero; }
}
