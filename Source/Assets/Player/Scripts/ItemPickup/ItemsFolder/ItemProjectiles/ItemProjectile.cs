using System.Collections.Generic;
using UnityEngine;

[RequireComponent(typeof(Rigidbody2D), typeof(Collider2D), typeof(SpriteRenderer))]
public sealed class ItemProjectile : MonoBehaviour, HorsingAround.Networking.INetworkMotionSource
{
    private static Sprite defaultSprite;

    [SerializeField, Min(0.1f)] private float lifetime = 4f;
    [SerializeField] private Color projectileColor = new Color(1f, 0.75f, 0.2f, 1f);
    [Header("Hit forgiveness (artwork size stays unchanged)")]
    [SerializeField, Range(1, 1.5f)] private float hitboxScale = 1.15f;
    [Header("Swept collision (world units, independent of rendering)")]
    [SerializeField] private LayerMask collisionLayers = ~0;
    [SerializeField, Min(0)] private float contactSkin = .001f;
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
    private Collider2D projectileCollider;
    private bool initialized;
    private HorsingAround.Networking.NetworkEntity networkEntity;
    private readonly List<RaycastHit2D> sweepHits = new List<RaycastHit2D>(32);
    private readonly List<Collider2D> overlaps = new List<Collider2D>(16);
    public int CollisionMask => collisionLayers.value & Physics2D.GetLayerCollisionMask(gameObject.layer);
    public Vector2 NetworkVelocity => hasHit ? Vector2.zero : direction * speed;
    public ParticleSystem ImpactEffect => enemyImpactEffect;
    public Color ProjectileTint => projectileColor;
    public float Lifetime => lifetime;
    private static readonly Collider2D[] ImpactSurfaces = new Collider2D[32];
    public static uint ImpactSeed(uint projectileId) { uint seed = unchecked(projectileId * 2654435761u); return seed == 0 ? 1 : seed; }
    public static Component FindImpactSurface(Vector2 point, Component projectile)
    {
        var image = projectile.GetComponentInChildren<SpriteRenderer>();
        float radius = image ? Mathf.Clamp(image.bounds.extents.magnitude, .15f, 3) : .5f;
        var filter = new ContactFilter2D { useTriggers = false }; filter.SetLayerMask(Physics2D.AllLayers);
        int count = Physics2D.OverlapCircle(point, radius, filter, ImpactSurfaces);
        Collider2D nearest = null; float distance = float.PositiveInfinity;
        for (int i = 0; i < count; i++)
        {
            var collider = ImpactSurfaces[i];
            if (!collider || collider.GetComponentInParent<HorsingAround.Networking.NetworkEntity>()) continue;
            float squared = (collider.ClosestPoint(point) - point).sqrMagnitude;
            if (squared < distance) { nearest = collider; distance = squared; }
        }
        return nearest;
    }

    private void Awake()
    {
        body = GetComponent<Rigidbody2D>();
        body.bodyType = RigidbodyType2D.Kinematic;
        body.gravityScale = 0f;

        projectileCollider = GetComponent<Collider2D>();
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
        initialized = true;
        HorsingAround.Networking.NetworkManager.Instance?.RegisterTransient(gameObject);
        networkEntity = GetComponent<HorsingAround.Networking.NetworkEntity>();
        GetComponent<ProjectileFlightSound>()?.Begin(projectileOwner);
    }

    private void FixedUpdate()
    {
        if (!CanSimulate) return;
        var filter = new ContactFilter2D { useTriggers = true }; filter.SetLayerMask(CollisionMask);
        // Test the launch footprint too: a hammer can release partly inside a
        // target or prop, before Unity has produced a trigger callback.
        int count = projectileCollider.Overlap(filter, overlaps);
        for (int i = 0; i < count; i++)
            if (IsBlockingContact(overlaps[i])) { Impact(overlaps[i]); return; }
        float distance = speed * Time.fixedDeltaTime;
        count = projectileCollider.Cast(direction, filter, sweepHits, distance);
        RaycastHit2D nearest = default; float nearestDistance = float.PositiveInfinity;
        for (int i = 0; i < count; i++)
            if (IsBlockingContact(sweepHits[i].collider) && sweepHits[i].distance < nearestDistance)
            { nearest = sweepHits[i]; nearestDistance = nearest.distance; }
        if (nearest.collider)
        {
            body.position += direction * Mathf.Max(0, nearestDistance - contactSkin);
            Impact(nearest.collider); return;
        }
        body.MovePosition(body.position + direction * distance);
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
        if (CanSimulate && IsBlockingContact(other)) Impact(other);
    }

    private bool CanSimulate => enabled && initialized && !hasHit && body.simulated && projectileCollider.enabled
        && (!networkEntity || networkEntity.IsOwner);

    // Shared by the authoritative sweep and the peer's cosmetic sweep. Boss
    // hurt triggers count; pickups, other shots, players and corpses do not.
    public bool IsBlockingContact(Collider2D other)
    {
        // The Stage1 feet are an untagged child collider. A downward hammer
        // release overlaps those feet before leaving the player; ignore the
        // complete player hierarchy, not just its tagged root hurtbox.
        if (!other || !other.enabled || !other.gameObject.activeInHierarchy || other == projectileCollider
            || other.transform.IsChildOf(transform) || other.CompareTag("Player")
            || (owner && other.transform.IsChildOf(owner.transform))
            || other.GetComponentInParent<PlayerHealthFunctionality>())
        {
            return false;
        }
        if ((CollisionMask & (1 << other.gameObject.layer)) == 0 || Physics2D.GetIgnoreCollision(projectileCollider, other)) return false;
        var entity = other.GetComponentInParent<HorsingAround.Networking.NetworkEntity>();
        if (entity && entity.Target.Kind == HorsingAround.Networking.NetworkTargetKind.Projectile) return false;
        if (other.GetComponentInParent<ItemProjectile>()) return false;
        if (ItemDamageableUtility.TryGet(other, out var target, out _)) return target.IsAlive;
        return !other.isTrigger;
    }

    private void Impact(Collider2D other)
    {
        if (!CanSimulate) return;
        hasHit = true;
        body.linearVelocity = Vector2.zero; projectileCollider.enabled = false;
        if (ItemDamageableUtility.TryGet(other, out IItemDamageable damageable, out Component damageableComponent)
            && damageable.IsAlive)
        {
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

        PlayImpactEffect(other);
        Destroy(gameObject);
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

        var network = HorsingAround.Networking.NetworkManager.Instance;
        uint seed = network ? network.NotifyProjectileImpact(this, enemyImpactEffect, hitTarget) : 0;
        PlayImpact(enemyImpactEffect, transform.position, hitTarget, seed, gameObject.scene);
    }

    /// <summary>Identical cosmetic burst on the owner and peer; never runs a second damage query.</summary>
    public static ParticleSystem PlayImpact(ParticleSystem prefab, Vector3 position, Component hitTarget, uint seed,
        UnityEngine.SceneManagement.Scene scene)
    {
        ParticleSystem effect = Instantiate(prefab, position, Quaternion.identity);
        if (scene.IsValid() && scene.isLoaded) UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(effect.gameObject, scene);
        effect.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        if (seed != 0) { effect.useAutoRandomSeed = false; effect.randomSeed = seed; }
        var fireImpact = effect.GetComponent<FireballImpactEffect>();
        if (fireImpact) fireImpact.Initialize(hitTarget);
        var targetGroup = hitTarget ? hitTarget.GetComponentInParent<UnityEngine.Rendering.SortingGroup>() : null;
        var targetRenderer = hitTarget ? hitTarget.GetComponentInChildren<SpriteRenderer>() : null;
        foreach (var renderer in effect.GetComponentsInChildren<ParticleSystemRenderer>())
        {
            if (targetGroup) { renderer.sortingLayerID = targetGroup.sortingLayerID; renderer.sortingOrder = targetGroup.sortingOrder + 1; }
            else if (targetRenderer) { renderer.sortingLayerID = targetRenderer.sortingLayerID; renderer.sortingOrder = targetRenderer.sortingOrder + 1; }
        }
        effect.Play(true);

        ParticleSystem.MainModule main = effect.main;
        float effectLifetime = Mathf.Max(0.1f, main.duration + main.startLifetime.constantMax + 0.1f);
        if (fireImpact) effectLifetime = Mathf.Max(effectLifetime, fireImpact.WispLifetime);
        Destroy(effect.gameObject, effectLifetime);
        return effect;
    }
}
