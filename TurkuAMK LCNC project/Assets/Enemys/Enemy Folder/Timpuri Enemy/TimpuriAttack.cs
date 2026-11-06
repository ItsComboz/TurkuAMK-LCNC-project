using UnityEngine;

[RequireComponent(typeof(TimpuriMovement))]
public class TimpuriAttack : MonoBehaviour
{
    [Header("Attack")]
    [SerializeField, Min(0f)] private float attackRange = 8f;
    [SerializeField, Min(0f)] private float windupDuration = 2f;
    [SerializeField, Min(0f)] private float attackCooldown = 3f;
    [SerializeField, Min(0)] private int projectileDamage = 10;

    [Header("Projectile")]
    [SerializeField, Min(0.01f)] private float projectileSpeed = 2f;
    [SerializeField, Min(0.01f)] private float projectileLifetime = 8f;
    [SerializeField, Min(0.01f)] private float projectileScale = 0.25f;
    [SerializeField, Min(0.01f)] private float projectileHitRadius = 0.5f;

    private Transform player;
    private TimpuriMovement movement;
    private SpriteRenderer spriteRenderer;
    private float windupTimer;
    private float nextAttackTime;
    private bool windingUp;

    private void Start()
    {
        movement = GetComponent<TimpuriMovement>();
        spriteRenderer = GetComponentInChildren<SpriteRenderer>();

        GameObject playerObject = GameObject.FindGameObjectWithTag("Player");
        if (playerObject != null)
        {
            player = playerObject.transform;
        }
    }

    private void Update()
    {
        if (player == null || !player.gameObject.activeInHierarchy)
        {
            CancelWindup();
            return;
        }

        if (!windingUp)
        {
            float distance = Vector2.Distance(transform.position, player.position);
            if (Time.time < nextAttackTime
                || distance > attackRange)
            {
                return;
            }

            windingUp = true;
            windupTimer = windupDuration;
            movement.SetAttacking(true);
            return;
        }

        windupTimer -= Time.deltaTime;
        if (windupTimer > 0f)
        {
            return;
        }

        Vector2 direction = (Vector2)player.position - (Vector2)transform.position;
        if (direction.sqrMagnitude == 0f)
        {
            direction = Vector2.right;
        }

        FireProjectile(direction.normalized);
        windingUp = false;
        nextAttackTime = Time.time + attackCooldown;
        movement.SetAttacking(false);
    }

    private void FireProjectile(Vector2 direction)
    {
        if (spriteRenderer == null || spriteRenderer.sprite == null)
        {
            Debug.LogError("TimpuriAttack needs a SpriteRenderer with a sprite to create its projectile.", this);
            return;
        }

        GameObject projectileObject = new GameObject("Timpuri Projectile");
        projectileObject.transform.position =
            transform.position + (Vector3)(direction * projectileScale);
        projectileObject.transform.localScale = Vector3.one * projectileScale;

        SpriteRenderer projectileRenderer = projectileObject.AddComponent<SpriteRenderer>();
        projectileRenderer.sprite = spriteRenderer.sprite;
        projectileRenderer.color = new Color(1f, 0.65f, 0.2f);
        projectileRenderer.sortingLayerID = spriteRenderer.sortingLayerID;
        projectileRenderer.sortingOrder = spriteRenderer.sortingOrder + 1;

        TimpuriProjectile projectile = projectileObject.AddComponent<TimpuriProjectile>();
        projectile.Initialize(
            direction,
            player,
            projectileSpeed,
            projectileDamage,
            projectileLifetime,
            projectileHitRadius
        );
    }

    private void CancelWindup()
    {
        if (!windingUp)
        {
            return;
        }

        windingUp = false;
        movement.SetAttacking(false);
    }
}
