using UnityEngine;

public class ItemSystem : MonoBehaviour
{
    [SerializeField, Min(0f)] private float projectileSpawnOffset = 0.8f;

    private PlayerAttack attack;
    private PlayerMovement movement;
    private PlayerHealthFunctionality health;
    private Collider2D playerCollider;
    private GameObject projectilePrefab;
    private int projectileCount;
    private float projectileSpeed;
    private int projectileGeneration;
    private int fireDamagePerTick;
    private float fireTickInterval;
    private float fireEffectDuration;
    private ParticleSystem fireEffectParticles;
    private int poisonDamagePerTick;
    private float poisonTickInterval;
    private float poisonEffectDuration;
    private ParticleSystem poisonEffectParticles;
    private float lifeStealPercent;

    public bool HasProjectileWeapon => projectilePrefab != null && projectileCount > 0;
    public int ProjectileCount => projectileCount;

    private void Awake()
    {
        attack = GetComponent<PlayerAttack>();
        movement = GetComponent<PlayerMovement>();
        health = GetComponent<PlayerHealthFunctionality>();
        playerCollider = GetComponent<Collider2D>();
    }

    public bool ApplyStatBoosts(
        int damageBonus,
        float movementSpeedBonus,
        float maxHealthBonus,
        bool healAddedHealth,
        float healingBonus,
        float lifeStealPercentBonus)
    {
        if (damageBonus <= 0
            || float.IsNaN(movementSpeedBonus)
            || float.IsInfinity(movementSpeedBonus)
            || maxHealthBonus <= 0f
            || float.IsNaN(maxHealthBonus)
            || float.IsInfinity(maxHealthBonus)
            || healingBonus < 0f
            || float.IsNaN(healingBonus)
            || float.IsInfinity(healingBonus)
            || lifeStealPercentBonus < 0f
            || float.IsNaN(lifeStealPercentBonus)
            || float.IsInfinity(lifeStealPercentBonus))
        {
            Debug.LogError("Stat boosts require positive damage and max health bonuses; movement speed must be finite; healing and LifeSteal percent must be non-negative.", this);
            return false;
        }

        if (attack == null || movement == null || health == null)
        {
            Debug.LogError("Player needs PlayerAttack, PlayerMovement, and PlayerHealthFunctionality components to apply stat boosts.", this);
            return false;
        }

        float updatedMoveSpeed = movement.moveSpeed + movementSpeedBonus;
        float updatedMaxHealth = health.MaxHealth + maxHealthBonus;
        float updatedLifeStealPercent = lifeStealPercent + lifeStealPercentBonus;
        if (attack.AttackDamage > int.MaxValue - damageBonus
            || float.IsNaN(updatedMoveSpeed)
            || float.IsInfinity(updatedMoveSpeed)
            || float.IsInfinity(updatedMaxHealth)
            || float.IsNaN(updatedLifeStealPercent)
            || float.IsInfinity(updatedLifeStealPercent))
        {
            Debug.LogError("Stat boost values exceed the supported player stat limits.", this);
            return false;
        }

        attack.AddAttackDamage(damageBonus);
        movement.AddMoveSpeed(movementSpeedBonus);
        health.IncreaseMaxHealth(maxHealthBonus, healAddedHealth);
        if (healingBonus > 0)
        {
            health.Heal(healingBonus);
        }

        lifeStealPercent = updatedLifeStealPercent;

        return true;
    }

    public void RegisterDamageDealt(int damage)
    {
        if (damage <= 0 || lifeStealPercent <= 0f || health == null)
        {
            return;
        }

        health.Heal(damage * (lifeStealPercent / 100f));
    }

    public bool EquipProjectileWeapon(
        GameObject prefab,
        float speed,
        float duration)
    {
        if (prefab == null || prefab.GetComponent<ItemProjectile>() == null)
        {
            Debug.LogError("Projectile pickups need a prefab with an ItemProjectile component.", this);
            return false;
        }

        if (speed <= 0f || duration < 0f)
        {
            Debug.LogError("Projectile speed must be positive; duration cannot be negative.", this);
            return false;
        }

        if (projectileCount == int.MaxValue)
        {
            Debug.LogError("The number of projectile weapons cannot exceed the integer limit.", this);
            return false;
        }

        projectilePrefab = prefab;
        projectileCount++;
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

        if (fireDamagePerTick > int.MaxValue - damagePerTick)
        {
            Debug.LogError("Combined fire damage per tick cannot exceed the integer limit.", this);
            return false;
        }

        fireDamagePerTick += damagePerTick;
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
            fireEffectParticles,
            this);
    }

    public bool EquipPoisonDamage(
        int damagePerTick,
        float tickInterval,
        float effectDuration,
        ParticleSystem particles)
    {
        if (damagePerTick <= 0 || tickInterval <= 0f || effectDuration <= 0f)
        {
            Debug.LogError("Poison damage, tick interval, and effect duration must all be positive.", this);
            return false;
        }

        if (poisonDamagePerTick > int.MaxValue - damagePerTick)
        {
            Debug.LogError("Combined poison damage per tick cannot exceed the integer limit.", this);
            return false;
        }

        poisonDamagePerTick += damagePerTick;
        poisonTickInterval = tickInterval;
        poisonEffectDuration = effectDuration;
        poisonEffectParticles = particles;
        return true;
    }

    public void ApplyPoisonDamage(Component target)
    {
        if (poisonDamagePerTick <= 0)
        {
            return;
        }

        PoisonDamageEffect.TryApply(
            target,
            poisonDamagePerTick,
            poisonTickInterval,
            poisonEffectDuration,
            poisonEffectParticles,
            this);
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

        if (attack == null)
        {
            Debug.LogError("Projectile attacks require a PlayerAttack component.", this);
            return false;
        }

        direction.Normalize();

        Vector3 spawnOrigin = playerCollider != null
            ? playerCollider.bounds.center
            : transform.position;
        Vector3 spawnPosition = spawnOrigin + (Vector3)(direction * projectileSpawnOffset);
        GameObject instance = Instantiate(projectilePrefab, spawnPosition, Quaternion.identity);
        ItemProjectile projectile = instance.GetComponent<ItemProjectile>();
        if (projectile == null)
        {
            Debug.LogError("The equipped projectile prefab lost its ItemProjectile component.", instance);
            Destroy(instance);
            projectilePrefab = null;
            projectileCount = 0;
            return false;
        }

        projectile.Initialize(
            direction,
            attack.AttackDamage,
            projectileSpeed,
            fireDamagePerTick,
            fireTickInterval,
            fireEffectDuration,
            fireEffectParticles,
            poisonDamagePerTick,
            poisonTickInterval,
            poisonEffectDuration,
            poisonEffectParticles,
            this);
        return true;
    }

    private System.Collections.IEnumerator RemoveProjectileWeaponAfterDelay(int generation, float duration)
    {
        yield return new WaitForSeconds(duration);
        if (generation == projectileGeneration)
        {
            projectilePrefab = null;
            projectileCount = 0;
        }
    }
}
