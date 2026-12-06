using System.Collections.Generic;
using UnityEngine;

public class ItemSystem : MonoBehaviour
{
    [SerializeField, Min(0f)] private float projectileSpawnOffset = 0.8f;
    [Header("Size pickup animation")]
    [SerializeField, Min(.1f)] private float growthDuration = .6f;
    [SerializeField, Range(0, .05f), Tooltip("Small extra expansion before settling at the permanent size.")]
    private float growthOvershoot = .015f;

    private PlayerAttack attack;
    private PlayerMovement movement;
    private PlayerHealthFunctionality health;
    private Collider2D playerCollider;
    private readonly List<ProjectileWeapon> projectileWeapons = new List<ProjectileWeapon>();
    private int fireDamagePerTick;
    private float fireTickInterval;
    private float fireEffectDuration;
    private ParticleSystem fireEffectParticles;
    private int poisonDamagePerTick;
    private float poisonTickInterval;
    private float poisonEffectDuration;
    private ParticleSystem poisonEffectParticles;
    private float lifeStealPercent;
    private Coroutine growthAnimation;
    private Vector3 growthTarget;

    public void Grow(float multiplier)
    {
        if (float.IsNaN(multiplier) || float.IsInfinity(multiplier) || multiplier <= 1f) return;
        // The owner animates the root; existing pose replication carries the
        // exact same scale to its peer instead of running two competing tweens.
        var entity = GetComponent<HorsingAround.Networking.NetworkEntity>();
        if (entity && !entity.IsOwner) return;
        if (growthAnimation == null) growthTarget = transform.localScale;
        growthTarget = new Vector3(growthTarget.x * multiplier, growthTarget.y * multiplier, growthTarget.z);
        if (growthAnimation != null) StopCoroutine(growthAnimation);
        growthAnimation = StartCoroutine(AnimateGrowth(transform.localScale, growthTarget));
    }

    private System.Collections.IEnumerator AnimateGrowth(Vector3 from, Vector3 to)
    {
        float elapsed = 0, seconds = Mathf.Max(.1f, growthDuration);
        while (elapsed < seconds)
        {
            float t = Mathf.Clamp01(elapsed / seconds);
            float blend = t * t * (3 - 2 * t);
            // Zero slope at both ends, with a restrained lift in the middle.
            float pulse = 16 * t * t * (1 - t) * (1 - t) * growthOvershoot;
            var scale = Vector3.LerpUnclamped(from, to, blend);
            scale.x += to.x * pulse; scale.y += to.y * pulse;
            transform.localScale = scale;
            elapsed += Time.deltaTime;
            yield return null;
        }
        transform.localScale = to;
        growthAnimation = null;
    }

    private void OnDisable()
    {
        if (growthAnimation == null) return;
        StopCoroutine(growthAnimation);
        transform.localScale = growthTarget;
        growthAnimation = null;
    }

    public bool HasProjectileWeapon => ProjectileCount > 0;
    public int ProjectileCount
    {
        get
        {
            int count = 0;
            foreach (ProjectileWeapon weapon in projectileWeapons)
            {
                if (weapon.Count > int.MaxValue - count)
                {
                    return int.MaxValue;
                }

                count += weapon.Count;
            }

            return count;
        }
    }

    private sealed class ProjectileWeapon
    {
        public readonly GameObject Prefab;
        public readonly float Speed;
        public int Count;

        public ProjectileWeapon(GameObject prefab, float speed)
        {
            Prefab = prefab;
            Speed = speed;
            Count = 1;
        }
    }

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
        if (damageBonus < 0
            || float.IsNaN(movementSpeedBonus)
            || float.IsInfinity(movementSpeedBonus)
            || float.IsNaN(maxHealthBonus)
            || float.IsInfinity(maxHealthBonus)
            || healingBonus < 0f
            || float.IsNaN(healingBonus)
            || float.IsInfinity(healingBonus)
            || lifeStealPercentBonus < 0f
            || float.IsNaN(lifeStealPercentBonus)
            || float.IsInfinity(lifeStealPercentBonus))
        {
            Debug.LogError("Attack damage must be non-negative; movement speed and max health bonuses must be finite; healing and LifeSteal percent must be non-negative.", this);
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
        if ((damageBonus > 0 && attack.AttackDamage > int.MaxValue - damageBonus)
            || float.IsNaN(updatedMoveSpeed)
            || float.IsInfinity(updatedMoveSpeed)
            || float.IsInfinity(updatedMaxHealth)
            || float.IsNaN(updatedLifeStealPercent)
            || float.IsInfinity(updatedLifeStealPercent))
        {
            Debug.LogError("Stat boost values exceed the supported player stat limits.", this);
            return false;
        }

        if (damageBonus > 0)
        {
            attack.AddAttackDamage(damageBonus);
        }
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
        var network = HorsingAround.Networking.NetworkManager.Instance;
        if (network && network.ForwardCredit(this, damage)) return;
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

        projectileWeapons.Add(new ProjectileWeapon(prefab, speed));
        ProjectileWeapon weapon = projectileWeapons[projectileWeapons.Count - 1];

        if (duration > 0f)
        {
            StartCoroutine(RemoveProjectileWeaponAfterDelay(weapon, duration));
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

    public bool TryFireProjectile(Vector2 direction, int projectileIndex)
    {
        Vector3 origin = playerCollider ? playerCollider.bounds.center : transform.position;
        return TryFireProjectile(direction, projectileIndex, origin + (Vector3)(direction.normalized * projectileSpawnOffset));
    }

    public bool TryFireProjectile(Vector2 direction, int projectileIndex, Vector3 spawnPosition)
    {
        if (projectileIndex < 0 || projectileIndex >= ProjectileCount)
        {
            return false;
        }

        ProjectileWeapon weapon = GetProjectileWeapon(projectileIndex);
        if (weapon == null || weapon.Prefab == null || weapon.Count <= 0)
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

        float launchRotation = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;
        GameObject instance = Instantiate(weapon.Prefab, spawnPosition, Quaternion.Euler(0, 0, launchRotation));
        ItemProjectile projectile = instance.GetComponent<ItemProjectile>();
        if (projectile == null)
        {
            Debug.LogError("The equipped projectile prefab lost its ItemProjectile component.", weapon.Prefab);
            Destroy(instance);
            return false;
        }

        // Sort at the elevated hammer's ground projection before registering
        // the initial network state. The local offset also covers diagonal shots.
        var depth = instance.GetComponent<ActorDepthSorting>() ?? instance.AddComponent<ActorDepthSorting>();
        float launchHeight = spawnPosition.y - transform.position.y;
        depth.SetGroundOffset(instance.transform.InverseTransformVector(Vector3.down * launchHeight));
        var ownerGroup = GetComponent<UnityEngine.Rendering.SortingGroup>();
        if (ownerGroup) instance.GetComponent<UnityEngine.Rendering.SortingGroup>().sortingLayerID = ownerGroup.sortingLayerID;
        projectile.Initialize(
            direction,
            attack.AttackDamage,
            weapon.Speed,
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

    private ProjectileWeapon GetProjectileWeapon(int projectileIndex)
    {
        foreach (ProjectileWeapon weapon in projectileWeapons)
        {
            if (projectileIndex < weapon.Count)
            {
                return weapon;
            }

            projectileIndex -= weapon.Count;
        }

        return null;
    }

    private System.Collections.IEnumerator RemoveProjectileWeaponAfterDelay(ProjectileWeapon weapon, float duration)
    {
        yield return new WaitForSeconds(duration);
        projectileWeapons.Remove(weapon);
    }
}
