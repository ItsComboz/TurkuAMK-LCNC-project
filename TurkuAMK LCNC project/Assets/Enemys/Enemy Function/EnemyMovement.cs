using UnityEngine;

public class EnemyMovement : MonoBehaviour
{
    [Header("Movement")]
    public float moveSpeed = 2f;
    public float stoppingDistance = 0.8f;

    private Transform player;
    private Rigidbody2D rb;
    [Header("Knockback")]
    public float knockbackDuration = 0.2f;
    public float knockbackSpeed = 8f;

    private Vector2 knockbackDirection;
    private float knockbackTimer;

    void Start()
    {
        rb = GetComponent<Rigidbody2D>();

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
                knockbackDirection * knockbackSpeed * Time.fixedDeltaTime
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

        Vector2 direction =
            ((Vector2)player.position - rb.position).normalized;

        if (distance > stoppingDistance)
        {
            Vector2 newPosition =
                rb.position +
                direction * moveSpeed * Time.fixedDeltaTime;

            rb.MovePosition(newPosition);
        }
    }
    public void Knockback(Vector2 direction)
    {
        knockbackDirection = direction.normalized;
        knockbackTimer = knockbackDuration;
    }
}