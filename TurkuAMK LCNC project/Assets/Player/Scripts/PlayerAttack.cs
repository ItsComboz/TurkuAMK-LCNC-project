using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

public class PlayerAttack : MonoBehaviour
{
    [SerializeField] private GameObject hitboxPrefab;
    [SerializeField, Min(0f)] private float hitboxDistance = 1f;
    [SerializeField, Min(0.01f)] private float hitboxLifetime = 0.2f;
    [SerializeField, Min(0f)] private float attackCooldown = 0.5f;
    [SerializeField, Min(0)] private int attackDamage = 10;
    [SerializeField, Range(0f, 180f), Tooltip("Angle between projectile paths. The pattern is centered on the attack direction and capped at 180 degrees.")]
    private float projectileSeparationDegrees = 15f;

    private float nextAttackTime;
    private float attackPoseUntil;
    private ItemSystem itemSystem;
    private Collider2D playerCollider;
    public Vector2 AttackDirection { get; private set; } = Vector2.down;
    public int AttackDamage => attackDamage;
    public bool IsAttacking => Time.time < attackPoseUntil;
    private readonly List<Collider2D> overlappingColliders = new List<Collider2D>();
    private readonly HashSet<Component> damagedEnemies = new HashSet<Component>();

    private void Awake()
    {
        itemSystem = GetComponent<ItemSystem>();
        playerCollider = GetComponent<Collider2D>();
    }

    public bool AddAttackDamage(int damage)
    {
        if (damage <= 0 || attackDamage > int.MaxValue - damage)
        {
            Debug.LogError("Attack damage increase must be positive and cannot exceed the integer limit.", this);
            return false;
        }

        attackDamage += damage;
        return true;
    }

    private void Update()
    {
        Keyboard keyboard = Keyboard.current;
        if (keyboard == null)
        {
            return;
        }

        if (keyboard.upArrowKey.isPressed)
        {
            Attack(Vector2.up);
        }
        else if (keyboard.downArrowKey.isPressed)
        {
            Attack(Vector2.down);
        }
        else if (keyboard.leftArrowKey.isPressed)
        {
            Attack(Vector2.left);
        }
        else if (keyboard.rightArrowKey.isPressed)
        {
            Attack(Vector2.right);
        }
    }

    private void Attack(Vector2 direction)
    {
        if (Time.time < nextAttackTime)
        {
            return;
        }

        if (hitboxPrefab == null)
        {
            Debug.LogError("Assign a hitbox prefab to PlayerAttack.", this);
            return;
        }

        nextAttackTime = Time.time + attackCooldown;
        AttackDirection = direction;
        attackPoseUntil = Time.time + hitboxLifetime;
        if (itemSystem != null && itemSystem.HasProjectileWeapon)
        {
            FireProjectiles(direction);
        }

        Vector3 attackOrigin = playerCollider != null
            ? playerCollider.bounds.center
            : transform.position;
        Vector3 spawnPosition = attackOrigin + (Vector3)(direction * hitboxDistance);
        float rotation = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;
        GameObject hitbox = Instantiate(
            hitboxPrefab,
            spawnPosition,
            Quaternion.Euler(0f, 0f, rotation));

        Collider2D hitboxCollider = hitbox.GetComponent<Collider2D>();
        if (hitboxCollider == null)
        {
            Debug.LogError("The hitbox prefab must have a Collider2D.", hitboxPrefab);
            Destroy(hitbox);
            return;
        }

        var contactFilter = new ContactFilter2D();
        contactFilter.useTriggers = true;
        contactFilter.SetLayerMask(Physics2D.AllLayers);
        overlappingColliders.Clear();
        damagedEnemies.Clear();
        Physics2D.OverlapCollider(hitboxCollider, contactFilter, overlappingColliders);

        foreach (Collider2D overlappingCollider in overlappingColliders)
        {
            if (ItemDamageableUtility.TryGet(
                    overlappingCollider,
                    out IItemDamageable damageable,
                    out Component damageableComponent)
                && damageable.IsAlive
                && damagedEnemies.Add(damageableComponent))
            {
                int damageDealt = damageable.TakeItemDamage(attackDamage, attackOrigin);
                if (itemSystem != null)
                {
                    itemSystem.RegisterDamageDealt(damageDealt);
                }

                if (damageable.IsAlive && itemSystem != null)
                {
                    itemSystem.ApplyFireDamage(damageableComponent);
                    itemSystem.ApplyPoisonDamage(damageableComponent);
                }
            }
        }

        Destroy(hitbox, hitboxLifetime);
    }

    private void FireProjectiles(Vector2 direction)
    {
        int projectileCount = itemSystem.ProjectileCount;
        if (projectileCount <= 0)
        {
            return;
        }

        const float maximumProjectileSpread = 180f;
        float configuredSeparation = Mathf.Max(0f, projectileSeparationDegrees);
        float maximumSeparation = projectileCount > 1
            ? maximumProjectileSpread / (projectileCount - 1)
            : configuredSeparation;
        float separation = Mathf.Min(configuredSeparation, maximumSeparation);
        float totalSpread = separation * (projectileCount - 1);
        float firstOffset = -totalSpread * 0.5f;

        for (int i = 0; i < projectileCount; i++)
        {
            float offset = firstOffset + separation * i;
            float radians = offset * Mathf.Deg2Rad;
            Vector2 projectileDirection = new Vector2(
                direction.x * Mathf.Cos(radians) - direction.y * Mathf.Sin(radians),
                direction.x * Mathf.Sin(radians) + direction.y * Mathf.Cos(radians));
            itemSystem.TryFireProjectile(projectileDirection, i);
        }
    }
}
