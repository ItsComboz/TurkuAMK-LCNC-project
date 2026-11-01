using System.Collections.Generic;
using UnityEngine;

public class EnemyAttack : MonoBehaviour
{
    [Header("Attack")]
    [SerializeField, Min(0)] private int attackDamage = 10;
    [SerializeField, Min(0f)] private float attackRange = 1f;
    [SerializeField, Min(0f)] private float attackCooldown = 1.5f;
    [SerializeField] private GameObject attackHitboxPrefab;
    [SerializeField, Min(0f)] private float hitboxDistance = 0.75f;
    [SerializeField, Min(0.01f)] private float hitboxLifetime = 0.2f;

    private float nextAttackTime;
    private readonly List<Collider2D> overlappingColliders = new List<Collider2D>();
    private readonly HashSet<PlayerHealthFunctionality> damagedPlayers =
        new HashSet<PlayerHealthFunctionality>();

    private void Start()
    {
        if (attackHitboxPrefab == null)
        {
            Debug.LogError("Assign an attack hitbox prefab to EnemyAttack.", this);
        }
    }

    private void Update()
    {
        if (Time.time < nextAttackTime || attackHitboxPrefab == null)
        {
            return;
        }

        Transform closestPlayer = FindClosestPlayerInRange();
        if (closestPlayer != null)
        {
            Attack(closestPlayer);
        }
    }

    private Transform FindClosestPlayerInRange()
    {
        GameObject[] players = GameObject.FindGameObjectsWithTag("Player");
        Transform closestPlayer = null;
        float closestDistanceSquared = attackRange * attackRange;

        foreach (GameObject player in players)
        {
            float distanceSquared =
                ((Vector2)player.transform.position - (Vector2)transform.position).sqrMagnitude;

            if (distanceSquared <= closestDistanceSquared)
            {
                closestDistanceSquared = distanceSquared;
                closestPlayer = player.transform;
            }
        }

        return closestPlayer;
    }

    private void Attack(Transform target)
    {
        nextAttackTime = Time.time + attackCooldown;

        Vector2 direction = ((Vector2)target.position - (Vector2)transform.position).normalized;
        Vector3 hitboxPosition = transform.position + (Vector3)(direction * hitboxDistance);
        float rotation = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;
        GameObject hitbox = Instantiate(
            attackHitboxPrefab,
            hitboxPosition,
            Quaternion.Euler(0f, 0f, rotation));

        Collider2D hitboxCollider = hitbox.GetComponent<Collider2D>();
        if (hitboxCollider == null)
        {
            Debug.LogError("The enemy attack hitbox prefab must have a Collider2D.", attackHitboxPrefab);
            Destroy(hitbox);
            return;
        }

        hitboxCollider.isTrigger = true;

        var contactFilter = new ContactFilter2D
        {
            useTriggers = true
        };
        contactFilter.SetLayerMask(Physics2D.AllLayers);
        overlappingColliders.Clear();
        damagedPlayers.Clear();
        Physics2D.OverlapCollider(hitboxCollider, contactFilter, overlappingColliders);

        foreach (Collider2D overlappingCollider in overlappingColliders)
        {
            PlayerHealthFunctionality playerHealth =
                overlappingCollider.GetComponentInParent<PlayerHealthFunctionality>();
            if (playerHealth != null
                && playerHealth.CompareTag("Player")
                && damagedPlayers.Add(playerHealth))
            {
                playerHealth.TakeDamage(attackDamage);
            }
        }

        Destroy(hitbox, hitboxLifetime);
    }
}