
using UnityEngine;

public class EnemyHealth : MonoBehaviour
{
    public int maxHealth = 100;

    private int currentHealth;

    void Start()
    {
        currentHealth = maxHealth;
    }

    public void TakeDamage(int damage)
    {
        currentHealth -= damage;

        Debug.Log("Enemy health: " + currentHealth);

        if (currentHealth <= 0)
        {
            Die();
        }
        EnemyMovement movement = GetComponent<EnemyMovement>();
        TimpuriMovement timpuriMovement = GetComponent<TimpuriMovement>();

        if (movement != null || timpuriMovement != null)
        {
            GameObject player = GameObject.FindGameObjectWithTag("Player");

            if (player != null)
            {
                Vector2 direction =
                    (transform.position - player.transform.position).normalized;

                if (movement != null)
                {
                    movement.Knockback(direction);
                }
                else
                {
                    timpuriMovement.Knockback(direction);
                }
            }
        }
    }

    void Die()
    {
        Destroy(gameObject);
    }
}
