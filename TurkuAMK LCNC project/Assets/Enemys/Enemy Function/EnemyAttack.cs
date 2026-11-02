using UnityEngine;

public class EnemyAttack : MonoBehaviour
{
    [Header("Attack")]
    public int attackDamage = 10;
    public float attackRange = 1f;
    public float attackCooldown = 1.5f;

    private Transform player;
    private PlayerHP playerHealth;

    private float nextAttackTime;

    void Start()
    {
        GameObject playerObject =
            GameObject.FindGameObjectWithTag("Player");

        if (playerObject != null)
        {
            player = playerObject.transform;
            playerHealth = playerObject.GetComponent<PlayerHP>();
            if (playerHealth == null)
            {
                Debug.LogError("The Player needs a PlayerHP component to receive enemy damage.", playerObject);
            }
        }
    }

    void Update()
    {
        if (player == null || !player.gameObject.activeInHierarchy)
            return;

        float distance = Vector2.Distance(
            transform.position,
            player.position
        );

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
        }
    }
}