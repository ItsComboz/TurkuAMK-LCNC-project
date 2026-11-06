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
    [SerializeField] private Vector2 bodySize = new Vector2(.85f, 1.4f);
    [SerializeField] private Vector2 bodyOffset = new Vector2(0, -.025f);
    [SerializeField] private PhysicsMaterial2D bodyMaterial;
    [Header("Knockback")]
    [SerializeField, Min(0)] private float knockbackDuration = .2f;
    [SerializeField, Min(0)] private float knockbackSpeed = 6;

    public Transform Target { get; private set; }
    public bool IsDead { get; private set; }
    public bool IsKnockedBack => knockbackTimer > 0;
    public bool IsMoving { get; private set; }
    public Vector2 BodyCenter => bodyCollider ? (Vector2)bodyCollider.bounds.center : body.position;
    private Rigidbody2D body;
    private CapsuleCollider2D bodyCollider;
    private MovementSlowdown slowdown;
    private PourGuyAttack attack;
    private Vector2 knockbackDirection;
    private float knockbackTimer, nextTargetRefresh;

    private void Awake()
    {
        body = GetComponent<Rigidbody2D>();
        bodyCollider = GetComponent<CapsuleCollider2D>();
        slowdown = GetComponent<MovementSlowdown>();
        attack = GetComponent<PourGuyAttack>();
        ConfigureBody();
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
        IsMoving = false;
        if (IsDead) { body.linearVelocity = Vector2.zero; return; }
        if (IsKnockedBack)
        {
            body.linearVelocity = knockbackDirection * knockbackSpeed;
            knockbackTimer = Mathf.Max(0, knockbackTimer - Time.fixedDeltaTime);
            return;
        }
        if (!Target || !Target.gameObject.activeInHierarchy || (attack && attack.IsWindingUp))
        { body.linearVelocity = Vector2.zero; return; }
        Vector2 offset = (Vector2)Target.position - BodyCenter;
        float distance = offset.magnitude;
        float speed = distance < retreatDistance ? -retreatSpeed : distance > stoppingDistance ? moveSpeed : 0;
        body.linearVelocity = offset.normalized * speed * slowdown.SpeedMultiplier;
        IsMoving = body.linearVelocity.sqrMagnitude > .0025f;
    }

    public void Knockback(Vector2 direction)
    {
        if (IsDead) return;
        knockbackDirection = direction.sqrMagnitude > .0001f ? direction.normalized : Vector2.up;
        knockbackTimer = knockbackDuration;
    }

    public void BeginDeath()
    {
        IsDead = true;
        Target = null;
        body.linearVelocity = Vector2.zero;
    }

    private void OnDisable() { if (body) body.linearVelocity = Vector2.zero; }
}
