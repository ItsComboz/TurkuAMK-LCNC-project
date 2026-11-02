using UnityEngine;

[System.Flags]
public enum ItemEffectType
{
    None = 0,
    StatBoost = 1 << 0,
    ProjectileWeapon = 1 << 1,
    FireDamage = 1 << 2,
    PoisonDamage = 1 << 3
}

[RequireComponent(typeof(Collider2D), typeof(SpriteRenderer))]
public sealed class ItemPickup : MonoBehaviour
{
    private static Sprite defaultSprite;

    [SerializeField] private ItemEffectType effects = ItemEffectType.StatBoost;
    [SerializeField, Min(1)] private int damageBonus = 5;
    [SerializeField, Min(0.01f)] private float movementSpeedBonus = 1f;
    [SerializeField, Min(1f)] private float maxHealthBonus = 25f;
    [SerializeField] private bool healAddedMaxHealth = true;
    [SerializeField, Min(0f)] private float healingBonus;
    [SerializeField, Min(0f), Tooltip("LifeSteal percentage of damage dealt. LifeSteal pickups add their percentages together.")]
    private float lifeStealPercent;
    [SerializeField] private GameObject projectilePrefab;
    [SerializeField, Min(1)] private int projectileDamage = 20;
    [SerializeField, Min(0.1f)] private float projectileSpeed = 8f;
    [SerializeField, Min(0f)] private float projectileDuration = 15f;
    [SerializeField, Min(1)] private int fireDamagePerTick = 5;
    [SerializeField, Min(0.01f)] private float fireTickInterval = 0.5f;
    [SerializeField, Min(0.01f)] private float fireEffectDuration = 3f;
    [SerializeField] private ParticleSystem fireEffectParticles;
    [SerializeField, Min(1)] private int poisonDamagePerTick = 5;
    [SerializeField, Min(0.01f)] private float poisonTickInterval = 0.5f;
    [SerializeField, Min(0.01f)] private float poisonEffectDuration = 3f;
    [SerializeField] private ParticleSystem poisonEffectParticles;
    [SerializeField] private Color pickupColor = new Color(0.3f, 0.9f, 0.35f, 1f);

    private bool collected;

    private void Reset()
    {
        GetComponent<Collider2D>().isTrigger = true;
    }

    private void Awake()
    {
        Collider2D pickupCollider = GetComponent<Collider2D>();
        if (!pickupCollider.isTrigger)
        {
            Debug.LogError("Item pickup colliders must have Is Trigger enabled.", this);
            enabled = false;
            return;
        }

        SpriteRenderer spriteRenderer = GetComponent<SpriteRenderer>();
        if (spriteRenderer.sprite == null)
        {
            if (defaultSprite == null)
            {
                defaultSprite = Sprite.Create(
                    Texture2D.whiteTexture,
                    new Rect(0f, 0f, 1f, 1f),
                    new Vector2(0.5f, 0.5f),
                    1f);
            }

            spriteRenderer.sprite = defaultSprite;
        }

        spriteRenderer.color = pickupColor;
        spriteRenderer.sortingOrder = Mathf.Max(spriteRenderer.sortingOrder, 1);
    }

    private void OnTriggerEnter2D(Collider2D other)
    {
        if (collected)
        {
            return;
        }

        ItemSystem itemSystem = other.GetComponentInParent<ItemSystem>();
        if (itemSystem == null)
        {
            if (other.CompareTag("Player"))
            {
                Debug.LogError("Player is missing an ItemSystem component.", other);
            }

            return;
        }

        const ItemEffectType supportedEffects =
            ItemEffectType.StatBoost | ItemEffectType.ProjectileWeapon
            | ItemEffectType.FireDamage | ItemEffectType.PoisonDamage;
        if (effects == ItemEffectType.None || (effects & ~supportedEffects) != 0)
        {
            Debug.LogError("Select at least one supported item effect.", this);
            return;
        }

        if ((effects & ItemEffectType.ProjectileWeapon) != 0
            && (projectilePrefab == null
                || projectilePrefab.GetComponent<ItemProjectile>() == null
                || projectileDamage <= 0
                || projectileSpeed <= 0f
                || projectileDuration < 0f))
        {
            Debug.LogError("Projectile weapon effects require a valid projectile prefab and positive damage and speed.", this);
            return;
        }

        if ((effects & ItemEffectType.FireDamage) != 0
            && (fireDamagePerTick <= 0 || fireTickInterval <= 0f || fireEffectDuration <= 0f))
        {
            Debug.LogError("Fire damage, tick interval, and effect duration must all be positive.", this);
            return;
        }

        if ((effects & ItemEffectType.PoisonDamage) != 0
            && (poisonDamagePerTick <= 0 || poisonTickInterval <= 0f || poisonEffectDuration <= 0f))
        {
            Debug.LogError("Poison damage, tick interval, and effect duration must all be positive.", this);
            return;
        }

        if ((effects & ItemEffectType.StatBoost) != 0
            && !IsStatBoostConfigurationValid())
        {
            Debug.LogError("Stat boost effects require positive damage, movement speed, and max health bonuses.", this);
            return;
        }

        if ((effects & ItemEffectType.StatBoost) != 0 && !ApplyStatBoost(itemSystem))
        {
            return;
        }

        if ((effects & ItemEffectType.ProjectileWeapon) != 0
            && !itemSystem.EquipProjectileWeapon(
                projectilePrefab,
                projectileDamage,
                projectileSpeed,
                projectileDuration))
        {
            return;
        }

        if ((effects & ItemEffectType.FireDamage) != 0
            && !itemSystem.EquipFireDamage(
                fireDamagePerTick,
                fireTickInterval,
                fireEffectDuration,
                fireEffectParticles))
        {
            return;
        }

        if ((effects & ItemEffectType.PoisonDamage) != 0
            && !itemSystem.EquipPoisonDamage(
                poisonDamagePerTick,
                poisonTickInterval,
                poisonEffectDuration,
                poisonEffectParticles))
        {
            return;
        }

        collected = true;
        Destroy(gameObject);
    }

    private bool IsStatBoostConfigurationValid()
    {
        return damageBonus > 0
            && movementSpeedBonus > 0f
            && !float.IsNaN(movementSpeedBonus)
            && !float.IsInfinity(movementSpeedBonus)
            && maxHealthBonus > 0
            && healingBonus >= 0
            && lifeStealPercent >= 0f
            && !float.IsNaN(lifeStealPercent)
            && !float.IsInfinity(lifeStealPercent);
    }

    private bool ApplyStatBoost(ItemSystem itemSystem)
    {
        return itemSystem.ApplyStatBoosts(
            damageBonus,
            movementSpeedBonus,
            maxHealthBonus,
            healAddedMaxHealth,
            healingBonus,
            lifeStealPercent);
    }
}
