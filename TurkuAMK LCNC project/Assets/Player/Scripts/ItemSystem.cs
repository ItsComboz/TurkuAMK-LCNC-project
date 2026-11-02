using UnityEngine;

public class ItemSystem : MonoBehaviour
{
    [SerializeField, Min(0f)] private float projectileSpawnOffset = 0.8f;

    private PlayerAttack attack;
    private GameObject projectilePrefab;
    private int projectileDamage;
    private float projectileSpeed;
    private int projectileGeneration;
    private int fireDamagePerTick;
    private float fireTickInterval;
    private float fireEffectDuration;
    private ParticleSystem fireEffectParticles;

    public bool HasProjectileWeapon => projectilePrefab != null;

    private void Awake()
    {
        attack = GetComponent<PlayerAttack>();
    }

    public bool ApplyDamageBoost(int damage)
    {
        if (damage <= 0)
        {
            Debug.LogError("Damage boosts require positive damage.", this);
            return false;
        }

        if (attack == null)
        {
            Debug.LogError("Player is missing a PlayerAttack component; cannot apply damage boost.", this);
            return false;
        }

        return attack.AddAttackDamage(damage);
    }

    public bool EquipProjectileWeapon(
        GameObject prefab,
        int damage,
        float speed,
        float duration)
    {
        if (prefab == null || prefab.GetComponent<ItemProjectile>() == null)
        {
            Debug.LogError("Projectile pickups need a prefab with an ItemProjectile component.", this);
            return false;
        }

        if (damage <= 0 || speed <= 0f || duration < 0f)
        {
            Debug.LogError("Projectile damage and speed must be positive; duration cannot be negative.", this);
            return false;
        }

        projectilePrefab = prefab;
        projectileDamage = damage;
        projectileSpeed = speed;
        int generation = ++projectileGeneration;

        if (duration > 0f)
        {
            StartCoroutine(RemoveProjectileWeaponAfterDelay(generation, duration));
        }

        return true;
    }

    public bool EquipFireDamage(
        int damagePerTick,
        float tickInterval,
        float effectDuration,
        ParticleSystem particles)
    {
        if (damagePerTick <= 0 || tickInterval <= 0f || effectDuration <= 0f)
        {
            Debug.LogError("Fire damage, tick interval, and effect duration must all be positive.", this);
            return false;
        }

        fireDamagePerTick = damagePerTick;
        fireTickInterval = tickInterval;
        fireEffectDuration = effectDuration;
        fireEffectParticles = particles;
        return true;
    }

    public void ApplyFireDamage(Component target)
    {
        if (fireDamagePerTick <= 0)
        {
            return;
        }

        FireDamageEffect.TryApply(
            target,
            fireDamagePerTick,
            fireTickInterval,
            fireEffectDuration,
            fireEffectParticles);
    }

    public bool TryFireProjectile(Vector2 direction)
    {
        if (!HasProjectileWeapon)
        {
            return false;
        }

        if (direction.sqrMagnitude < 0.0001f)
        {
            Debug.LogError("Projectile attacks require a valid direction.", this);
            return false;
        }

        direction.Normalize();

        Vector3 spawnPosition = transform.position + (Vector3)(direction * projectileSpawnOffset);
        GameObject instance = Instantiate(projectilePrefab, spawnPosition, Quaternion.identity);
        ItemProjectile projectile = instance.GetComponent<ItemProjectile>();
        if (projectile == null)
        {
            Debug.LogError("The equipped projectile prefab lost its ItemProjectile component.", instance);
            Destroy(instance);
            projectilePrefab = null;
            return false;
        }

        projectile.Initialize(
            direction,
            projectileDamage,
            projectileSpeed,
            fireDamagePerTick,
            fireTickInterval,
            fireEffectDuration,
            fireEffectParticles);
        return true;
    }

    private System.Collections.IEnumerator RemoveProjectileWeaponAfterDelay(int generation, float duration)
    {
        yield return new WaitForSeconds(duration);
        if (generation == projectileGeneration)
        {
            projectilePrefab = null;
        }
    }
}
