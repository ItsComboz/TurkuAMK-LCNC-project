using UnityEngine;
using UnityEngine.Scripting.APIUpdating;

[MovedFrom(true, null, null, "TimpuriMovement")]
[DisallowMultipleComponent, RequireComponent(typeof(Rigidbody2D), typeof(NailGunnerHealth), typeof(MovementSlowdown))]
public class NailGunnerMovement : MonoBehaviour
{
    [Header("Movement")]
    public float moveSpeed = 2f;
    public float stoppingDistance = 2f;
    public float detectionRange = 2f;
    [Min(0f)] public float maxChaseDistance = 10f;
    public float retreatDistance = 0.5f;
    public float retreatSpeed = 4f;
    public float retreatCooldown = 0.5f;
    [Header("Knockback")]
    public float knockbackDuration = 0.2f;
    public float knockbackSpeed = 8f;
    [Header("Physical body")]
    [SerializeField, Min(.05f)] private float bodyRadius = .5f;
    [SerializeField] private PhysicsMaterial2D bodyMaterial;
    [SerializeField, Min(.05f)] private float targetRefreshInterval = .3f;

    public Transform Target => player;
    public bool IsDead { get; private set; }
    public bool IsKnockedBack => knockbackTimer > 0;
    private Transform player;
    private Rigidbody2D rb;
    private Vector2 startingPosition;
    private MovementSlowdown movementSlowdown;
    private float nextTargetRefresh;

    private Vector2 knockbackDirection;
    private float knockbackTimer;
    private bool retreating;
    private Vector2 retreatTarget;
    private bool isAttacking;
    private float nextRetreatTime;

    void Awake()
    {
        rb = GetComponent<Rigidbody2D>();
        movementSlowdown = GetComponent<MovementSlowdown>();
        if (movementSlowdown == null)
        {
            movementSlowdown = gameObject.AddComponent<MovementSlowdown>();
        }
        ConfigureBody();
        gameObject.tag = "Enemy";
    }

    void Start()
    {
        // Map generation may retry the initial placement after Awake.
        startingPosition = rb.position;
    }

    private void OnValidate() => ConfigureBody();
    private void ConfigureBody()
    {
        var circle = GetComponent<CircleCollider2D>();
        if (circle) { circle.isTrigger = false; circle.radius = Mathf.Max(.05f, bodyRadius); circle.sharedMaterial = bodyMaterial; }
        var body = GetComponent<Rigidbody2D>();
        if (!body) return;
        body.gravityScale = 0;
        body.constraints = RigidbodyConstraints2D.FreezeRotation;
        body.collisionDetectionMode = CollisionDetectionMode2D.Continuous;
        body.interpolation = RigidbodyInterpolation2D.Interpolate;
    }

    private void Update()
    {
        if (IsDead || Time.time < nextTargetRefresh) return;
        nextTargetRefresh = Time.time + targetRefreshInterval;
        player = null;
        float nearest = float.PositiveInfinity;
        foreach (var candidate in GameObject.FindGameObjectsWithTag("Player"))
        {
            var health = candidate.GetComponent<PlayerHealthFunctionality>();
            if (health && health.CurrentHealth <= 0) continue;
            float distance = ((Vector2)candidate.transform.position - rb.position).sqrMagnitude;
            if (distance >= nearest) continue;
            nearest = distance;
            player = candidate.transform;
        }
    }

    void FixedUpdate()
    {
        rb.linearVelocity = Vector2.zero;
        if (IsDead) { rb.linearVelocity = Vector2.zero; return; }
        if (knockbackTimer > 0f)
        {
            rb.MovePosition(
                rb.position +
                knockbackDirection * knockbackSpeed * movementSlowdown.SpeedMultiplier * Time.fixedDeltaTime
            );

            knockbackTimer -= Time.fixedDeltaTime;
            return;
        }
        if (player == null || !player.gameObject.activeInHierarchy)
            return;

        float distance = Vector2.Distance(
            rb.position,
            player.position
        );

        if (distance <= detectionRange)
        {
            if (isAttacking)
                return;

            if (!retreating && Time.time >= nextRetreatTime)
            {
                Vector2 directionAway = rb.position - (Vector2)player.position;
                if (directionAway.sqrMagnitude == 0f)
                {
                    directionAway = Vector2.up;
                }

                retreatTarget =
                    rb.position + directionAway.normalized * retreatDistance;
                retreating = true;
            }

            if (!retreating)
                return;

            Vector2 newPosition = Vector2.MoveTowards(
                rb.position,
                retreatTarget,
                retreatSpeed * movementSlowdown.SpeedMultiplier * Time.fixedDeltaTime
            );
            rb.MovePosition(newPosition);

            if (newPosition == retreatTarget)
            {
                retreating = false;
                nextRetreatTime = Time.time + retreatCooldown;
            }

            return;
        }

        retreating = false;

        if (isAttacking)
            return;

        Vector2 direction =
            ((Vector2)player.position - rb.position).normalized;

        if (distance > stoppingDistance)
        {
            Vector2 newPosition =
                rb.position +
                direction * moveSpeed * movementSlowdown.SpeedMultiplier * Time.fixedDeltaTime;

            Vector2 offsetFromStart = newPosition - startingPosition;
            newPosition = startingPosition
                + Vector2.ClampMagnitude(offsetFromStart, maxChaseDistance);
            rb.MovePosition(newPosition);
        }
    }
    public void Knockback(Vector2 direction)
    {
        if (IsDead) return;
        var attack = GetComponent<NailGunnerAttack>();
        if (attack) attack.CancelWindup();
        if (direction.sqrMagnitude < 0.0001f)
        {
            direction = player != null
                ? (Vector2)transform.position - (Vector2)player.position
                : Vector2.up;
        }

        if (direction.sqrMagnitude < 0.0001f)
        {
            direction = Vector2.up;
        }

        knockbackDirection = direction.normalized;
        knockbackTimer = knockbackDuration;
    }

    public void SetAttacking(bool attacking)
    {
        isAttacking = attacking;
    }

    public void BeginDeath()
    {
        IsDead = true;
        player = null;
        rb.linearVelocity = Vector2.zero;
    }
    private void OnDisable() { if (rb) rb.linearVelocity = Vector2.zero; }
}
