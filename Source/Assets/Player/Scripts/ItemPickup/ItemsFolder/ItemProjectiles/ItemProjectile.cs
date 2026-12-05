using System.Collections.Generic;
using UnityEngine;

[RequireComponent(typeof(Rigidbody2D), typeof(Collider2D), typeof(SpriteRenderer))]
public sealed class ItemProjectile : MonoBehaviour
{
    private static Sprite defaultSprite;

    [SerializeField, Min(0.1f)] private float lifetime = 4f;
    [SerializeField] private Color projectileColor = new Color(1f, 0.75f, 0.2f, 1f);
    [Header("Hit forgiveness (artwork size stays unchanged)")]
    [SerializeField, Range(1, 1.5f)] private float hitboxScale = 1.15f;
    [Header("Impact")]
    [Tooltip("One-shot particle effect spawned when this projectile hits an enemy or solid object.")]
    [SerializeField] private ParticleSystem enemyImpactEffect;
    [Header("Area of Effect")]
    [SerializeField] private bool areaOfEffect;
    [SerializeField, Min(0.01f)] private float areaOfEffectRadius = 1f;

    private Rigidbody2D body;
    private Vector2 direction;
    private float speed;
    private int damage;
    private float remainingLifetime;
    private bool hasHit;
    private int fireDamagePerTick;
    private float fireTickInterval;
    private float fireEffectDuration;
    private ParticleSystem fireEffectParticles;
    private int poisonDamagePerTick;
    private float poisonTickInterval;
    private float poisonEffectDuration;
    private ParticleSystem poisonEffectParticles;
    private ItemSystem owner;

    private void Awake()
    {
        body = GetComponent<Rigidbody2D>();
        body.bodyType = RigidbodyType2D.Kinematic;
        body.gravityScale = 0f;

        Collider2D projectileCollider = GetComponent<Collider2D>();
        projectileCollider.isTrigger = true;
        float scale = Mathf.Clamp(hitboxScale, 1, 1.5f);
        if (projectileCollider is CapsuleCollider2D capsule) capsule.size *= scale;
        else if (projectileCollider is BoxCollider2D box) box.size *= scale;
        else if (projectileCollider is CircleCollider2D circle) circle.radius *= scale;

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

        spriteRenderer.color = projectileColor;
        spriteRenderer.sortingOrder = Mathf.Max(spriteRenderer.sortingOrder, 2);
        remainingLifetime = lifetime;
    }

    public void Initialize(
        Vector2 travelDirection,
        int projectileDamage,
        float projectileSpeed,
        int burnDamagePerTick,
        float burnTickInterval,
        float burnDuration,
        ParticleSystem burnParticles,
        int poisonDamage,
        float poisonInterval,
        float poisonDuration,
        ParticleSystem poisonParticles,
        ItemSystem projectileOwner)
    {
        if (travelDirection.sqrMagnitude < 0.0001f
            || projectileDamage <= 0
            || projectileSpeed <= 0f
            || burnDamagePerTick < 0
            || (burnDamagePerTick > 0 && (burnTickInterval <= 0f || burnDuration <= 0f))
            || poisonDamage < 0
            || (poisonDamage > 0 && (poisonInterval <= 0f || poisonDuration <= 0f)))
        {
            Debug.LogError("Projectile initialization requires a direction, positive damage, and positive speed.", this);
            Destroy(gameObject);
            return;
        }

        direction = travelDirection.normalized;
        // Projectile artwork is authored facing right, so rotate its visual
        // to match the direction it travels (right=0, up=90, left=180, down=-90).
        float rotation = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;
        transform.rotation = Quaternion.Euler(0f, 0f, rotation);
        damage = projectileDamage;
        speed = projectileSpeed;
        fireDamagePerTick = burnDamagePerTick;
        fireTickInterval = burnTickInterval;
        fireEffectDuration = burnDuration;
        fireEffectParticles = burnParticles;
        poisonDamagePerTick = poisonDamage;
        poisonTickInterval = poisonInterval;
        poisonEffectDuration = poisonDuration;
        poisonEffectParticles = poisonParticles;
        owner = projectileOwner;
        HorsingAround.Networking.NetworkManager.Instance?.RegisterTransient(gameObject);
        GetComponent<ProjectileFlightSound>()?.Begin(projectileOwner);
    }

    private void FixedUpdate()
    {
        if (direction.sqrMagnitude > 0f)
        {
            body.MovePosition(body.position + direction * speed * Time.fixedDeltaTime);
        }
    }

    private void Update()
    {
        remainingLifetime -= Time.deltaTime;
        if (remainingLifetime <= 0f)
        {
            Destroy(gameObject);
        }
    }

    private void OnTriggerEnter2D(Collider2D other)
    {
        // The Stage1 feet are an untagged child collider. A downward hammer
        // release overlaps those feet before leaving the player; ignore the
        // complete player hierarchy, not just its tagged root hurtbox.
        if (hasHit || other.CompareTag("Player")
            || (owner && other.transform.IsChildOf(owner.transform))
            || other.GetComponentInParent<PlayerHealthFunctionality>())
        {
            return;
        }

        if (ItemDamageableUtility.TryGet(other, out IItemDamageable damageable, out Component damageableComponent)
            && damageable.IsAlive)
        {
            hasHit = true;
            Vector2 impactPosition = transform.position;
            if (areaOfEffect)
            {
                ApplyAreaDamage(impactPosition, damageable, damageableComponent);
            }
            else
            {
                ApplyDamageToTarget(damageable, damageableComponent, impactPosition);
            }

            PlayImpactEffect(damageableComponent);

            Destroy(gameObject);
            return;
        }

        if (!other.isTrigger)
        {
            hasHit = true;
            PlayImpactEffect(other);
            Destroy(gameObject);
        }
    }

    private void ApplyAreaDamage(Vector2 impactPosition, IItemDamageable initialTarget, Component initialComponent)
    {
        // Capture every collider before applying knockback. Applying the first
        // target's knockback can move it and must not change the AoE query.
        Collider2D[] hits = Physics2D.OverlapCircleAll(
            impactPosition,
            Mathf.Max(0.01f, areaOfEffectRadius),
            Physics2D.AllLayers);
        var affectedTargets = new HashSet<IItemDamageable>();
        ApplyDamageToTarget(initialTarget, initialComponent, impactPosition, affectedTargets);

        foreach (Collider2D hit in hits)
        {
            if (!ItemDamageableUtility.TryGet(hit, out IItemDamageable target, out Component targetComponent)
                || !target.IsAlive)
            {
                continue;
            }

            ApplyDamageToTarget(target, targetComponent, impactPosition, affectedTargets);
        }
    }

    private void ApplyDamageToTarget(
        IItemDamageable target,
        Component targetComponent,
        Vector2 impactPosition,
        HashSet<IItemDamageable> affectedTargets = null)
    {
        if (affectedTargets != null && !affectedTargets.Add(target))
        {
            return;
        }

        int damageDealt = target.TakeItemDamage(damage, impactPosition, applyKnockback: false);
        if (owner != null)
        {
            owner.RegisterDamageDealt(damageDealt);
        }

        if (target.IsAlive && fireDamagePerTick > 0)
        {
            FireDamageEffect.TryApply(
                targetComponent,
                fireDamagePerTick,
                fireTickInterval,
                fireEffectDuration,
                fireEffectParticles,
                owner);
        }

        if (target.IsAlive && poisonDamagePerTick > 0)
        {
            PoisonDamageEffect.TryApply(
                targetComponent,
                poisonDamagePerTick,
                poisonTickInterval,
                poisonEffectDuration,
                poisonEffectParticles,
                owner);
        }
    }

    private void PlayImpactEffect(Component hitTarget)
    {
        if (!enemyImpactEffect)
        {
            return;
        }

        ParticleSystem effect = Instantiate(enemyImpactEffect, transform.position, Quaternion.identity);
        var fireImpact = effect.GetComponent<FireballImpactEffect>();
        if (fireImpact) fireImpact.Initialize(hitTarget);
        effect.Play(true);

        ParticleSystem.MainModule main = effect.main;
        float effectLifetime = Mathf.Max(0.1f, main.duration + main.startLifetime.constantMax + 0.1f);
        if (fireImpact) effectLifetime = Mathf.Max(effectLifetime, fireImpact.WispLifetime);
        Destroy(effect.gameObject, effectLifetime);
    }
}
