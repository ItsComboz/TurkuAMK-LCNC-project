using UnityEngine;

public class EnemyAI : MonoBehaviour
{
    [Header("Movement")]
    public float moveSpeed = 2f;
    public float stoppingDistance = 0.8f;

    [Header("Attack")]
    public int attackDamage = 10;
    public float attackRange = 1f;
    public float attackCooldown = 1.5f;

    private Transform player;
    private PlayerHealth playerHealth;
    private Rigidbody2D rb;

    private float nextAttackTime;

    void Start()
    {
        rb = GetComponent<Rigidbody2D>();

        GameObject playerObject =
            GameObject.FindGameObjectWithTag("Player");

        if (playerObject != null)
        {
            player = playerObject.transform;

            playerHealth =
                playerObject.GetComponent<PlayerHealth>();
        }
    }

    void FixedUpdate()
    {
        if (player == null || !player.gameObject.activeInHierarchy)
            return;

        float distance = Vector2.Distance(
            rb.position,
            player.position
        );

        Vector2 direction =
            ((Vector2)player.position - rb.position).normalized;

        // Chase the player
        if (distance > stoppingDistance)
        {
            Vector2 newPosition =
                rb.position +
                direction * moveSpeed * Time.fixedDeltaTime;

            rb.MovePosition(newPosition);
        }

        // Attack the player
        if (distance <= attackRange)
        {
            Attack();
        }
    }

    void Attack()
    {
        if (Time.time < nextAttackTime)
            return;

        nextAttackTime = Time.time + attackCooldown;

        if (playerHealth != null)
        {
            playerHealth.TakeDamage(attackDamage);

            Debug.Log("Enemy attacked player!");
        }
    }
}