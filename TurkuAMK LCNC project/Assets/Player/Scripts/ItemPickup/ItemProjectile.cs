using UnityEngine;

[RequireComponent(typeof(Rigidbody2D), typeof(Collider2D), typeof(SpriteRenderer))]
public sealed class ItemProjectile : MonoBehaviour
{
    private static Sprite defaultSprite;

    [SerializeField, Min(0.1f)] private float lifetime = 4f;
    [SerializeField] private Color projectileColor = new Color(1f, 0.75f, 0.2f, 1f);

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
        if (hasHit || other.CompareTag("Player"))
        {
            return;
        }

        if (ItemDamageableUtility.TryGet(other, out IItemDamageable damageable, out Component damageableComponent)
            && damageable.IsAlive)
        {
            hasHit = true;
            int damageDealt = damageable.TakeItemDamage(damage, transform.position, applyKnockback: false);
            if (owner != null)
            {
                owner.RegisterDamageDealt(damageDealt);
            }

            if (damageable.IsAlive && fireDamagePerTick > 0)
            {
                FireDamageEffect.TryApply(
                    damageableComponent,
                    fireDamagePerTick,
                    fireTickInterval,
                    fireEffectDuration,
                    fireEffectParticles,
                    owner);
            }

            if (damageable.IsAlive && poisonDamagePerTick > 0)
            {
                PoisonDamageEffect.TryApply(
                    damageableComponent,
                    poisonDamagePerTick,
                    poisonTickInterval,
                    poisonEffectDuration,
                    poisonEffectParticles,
                    owner);
            }

            Destroy(gameObject);
            return;
        }

        if (!other.isTrigger)
        {
            hasHit = true;
            Destroy(gameObject);
        }
    }
}
