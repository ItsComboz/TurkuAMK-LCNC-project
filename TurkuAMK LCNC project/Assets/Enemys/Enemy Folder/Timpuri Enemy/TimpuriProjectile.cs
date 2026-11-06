using UnityEngine;

public class TimpuriProjectile : MonoBehaviour
{
    private Vector2 direction;
    private Transform target;
    private float speed;
    private float hitRadius;
    private float remainingLifetime;
    private int damage;

    public void Initialize(
        Vector2 shotDirection,
        Transform player,
        float projectileSpeed,
        int projectileDamage,
        float lifetime,
        float playerHitRadius)
    {
        direction = shotDirection.normalized;
        target = player;
        speed = projectileSpeed;
        damage = projectileDamage;
        remainingLifetime = lifetime;
        hitRadius = playerHitRadius;
    }

    private void Update()
    {
        remainingLifetime -= Time.deltaTime;
        if (remainingLifetime <= 0f)
        {
            Destroy(gameObject);
            return;
        }

        transform.position += (Vector3)(direction * speed * Time.deltaTime);

        if (target != null
            && target.gameObject.activeInHierarchy
            && Vector2.Distance(transform.position, target.position) <= hitRadius)
        {
<<<<<<< HEAD
            PlayerHealthFunctionality playerHealth = target.GetComponent<PlayerHealthFunctionality>();
=======
            PlayerHealthFunctionality playerHealth =
                target.GetComponentInParent<PlayerHealthFunctionality>();
>>>>>>> Pour-Guy
            if (playerHealth != null)
            {
                playerHealth.TakeDamage(damage);
            }
            else
            {
<<<<<<< HEAD
                Debug.LogError("The Player needs a PlayerHealthFunctionality component to receive projectile damage.", target);
=======
                Debug.LogError(
                    "The Player needs a PlayerHealthFunctionality component to receive projectile damage.",
                    target);
>>>>>>> Pour-Guy
            }

            Destroy(gameObject);
        }
    }
}
