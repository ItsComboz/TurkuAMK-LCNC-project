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

    private float nextAttackTime;
    private float attackPoseUntil;
    public Vector2 AttackDirection { get; private set; } = Vector2.down;
    public bool IsAttacking => Time.time < attackPoseUntil;
    private readonly List<Collider2D> overlappingColliders = new List<Collider2D>();
    private readonly HashSet<TrowelManiacHealth> damagedEnemies = new HashSet<TrowelManiacHealth>();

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

        Vector3 spawnPosition = transform.position + (Vector3)(direction * hitboxDistance);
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
            TrowelManiacHealth enemyHealth = overlappingCollider.GetComponentInParent<TrowelManiacHealth>();
            if (enemyHealth != null
                && enemyHealth.CompareTag("Enemy")
                && damagedEnemies.Add(enemyHealth))
            {
                enemyHealth.TakeDamage(attackDamage, transform.position);
            }
        }

        Destroy(hitbox, hitboxLifetime);
    }
}
