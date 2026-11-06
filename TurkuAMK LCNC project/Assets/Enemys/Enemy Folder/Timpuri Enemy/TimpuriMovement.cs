using UnityEngine;

[RequireComponent(typeof(Rigidbody2D), typeof(EnemyHealth), typeof(MovementSlowdown))]
public class TimpuriMovement : MonoBehaviour
{
    [Header("Movement")]
    public float moveSpeed = 2f;
    public float stoppingDistance = 2f;
    public float detectionRange = 2f;
    [Min(0f)] public float maxChaseDistance = 10f;
    public float retreatDistance = 0.5f;
    public float retreatSpeed = 4f;
    public float retreatCooldown = 0.5f;
    private Transform player;
    private Rigidbody2D rb;
<<<<<<< HEAD
    private Vector2 startingPosition;
=======
    private MovementSlowdown movementSlowdown;
>>>>>>> Pour-Guy
    [Header("Knockback")]
    public float knockbackDuration = 0.2f;
    public float knockbackSpeed = 8f;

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
        rb.gravityScale = 0f;
        startingPosition = rb.position;
        gameObject.tag = "Enemy";
    }

    void Start()
    {
        GameObject playerObject =
            GameObject.FindGameObjectWithTag("Player");

        if (playerObject != null)
        {
            player = playerObject.transform;
        }
    }

    void FixedUpdate()
    {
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
}
