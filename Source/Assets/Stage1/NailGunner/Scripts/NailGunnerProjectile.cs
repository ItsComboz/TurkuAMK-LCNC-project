using UnityEngine;
using UnityEngine.Scripting.APIUpdating;

[MovedFrom(true, null, null, "TimpuriProjectile")]
public sealed class NailGunnerProjectile : MonoBehaviour, HorsingAround.Networking.INetworkMotionSource
{
    private Vector2 direction;
    private float speed, hitRadius, remainingLifetime;
    private int damage;
    private Transform owner;
    private bool initialized;
    public Vector2 NetworkVelocity => initialized ? direction * speed : Vector2.zero;

    public void Initialize(Vector2 shotDirection, Transform player, float projectileSpeed,
        int projectileDamage, float lifetime, float playerHitRadius, Transform projectileOwner = null,
        float sortingGroundHeight = 0)
    {
        if (shotDirection.sqrMagnitude < .0001f || projectileSpeed <= 0 || projectileDamage <= 0)
        { Destroy(gameObject); return; }
        direction = shotDirection.normalized;
        speed = projectileSpeed;
        damage = projectileDamage;
        remainingLifetime = Mathf.Max(.01f, lifetime);
        hitRadius = Mathf.Max(.01f, playerHitRadius);
        owner = projectileOwner;
        initialized = true;
        // The root stays upright; only the visual child rotates. Sort at the
        // ground projection instead of at the elevated barrel position.
        gameObject.AddComponent<ActorDepthSorting>().SetGroundOffset(new Vector2(0, -sortingGroundHeight));
        HorsingAround.Networking.NetworkManager.Instance?.RegisterTransient(gameObject);
    }

    private void Update()
    {
        if (!initialized) return;
        remainingLifetime -= Time.deltaTime;
        if (remainingLifetime <= 0) { Destroy(gameObject); return; }
        float distance = speed * Time.deltaTime;
        // Sweep the full step so a quick projectile cannot skip a player or wall.
        foreach (var hit in Physics2D.CircleCastAll(transform.position, hitRadius, direction, distance))
        {
            var other = hit.collider;
            if (!other || (owner && other.transform.IsChildOf(owner))) continue;
            var health = other.GetComponentInParent<PlayerHealthFunctionality>();
            if (health)
            {
                if (health.CurrentHealth <= 0) continue;
                health.TakeDamage(damage);
                Destroy(gameObject);
                return;
            }
            if (other.isTrigger || ItemDamageableUtility.TryGet(other, out _, out _)) continue;
            Destroy(gameObject);
            return;
        }
        transform.position += (Vector3)(direction * distance);
    }
}
