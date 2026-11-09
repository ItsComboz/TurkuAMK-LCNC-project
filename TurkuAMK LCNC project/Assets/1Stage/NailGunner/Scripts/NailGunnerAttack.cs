using UnityEngine;
using UnityEngine.Scripting.APIUpdating;

[MovedFrom(true, null, null, "TimpuriAttack")]
[DisallowMultipleComponent, RequireComponent(typeof(NailGunnerMovement))]
public class NailGunnerAttack : MonoBehaviour
{
    [Header("Attack")]
    [SerializeField, Min(0f)] private float attackRange = 8f;
    [SerializeField, Min(0f)] private float windupDuration = 2f;
    [SerializeField, Min(0f)] private float attackCooldown = 3f;
    [SerializeField, Min(0)] private int projectileDamage = 10;

    [Header("Projectile")]
    [SerializeField] private Sprite projectileSprite;
    [SerializeField, Min(0.01f)] private float projectileSpeed = 2f;
    [SerializeField, Min(0.01f)] private float projectileLifetime = 8f;
    [SerializeField, Min(0.01f)] private float projectileScale = 0.65f;
    [SerializeField, Min(0f)] private float projectileSpawnOffset = 0.55f;
    [SerializeField, Min(0.01f)] private float projectileHitRadius = 0.1f;

    private Transform player;
    private NailGunnerMovement movement;
    private SpriteRenderer spriteRenderer;
    private float windupTimer;
    private float nextAttackTime;
    private bool windingUp;
    public bool IsWindingUp => windingUp;

    private void Start()
    {
        movement = GetComponent<NailGunnerMovement>();
        spriteRenderer = GetComponentInChildren<SpriteRenderer>();

        GameObject playerObject = GameObject.FindGameObjectWithTag("Player");
        if (playerObject != null)
        {
            player = playerObject.transform;
        }
    }

    private void Update()
    {
        player = movement.Target;
        if (movement.IsDead || movement.IsKnockedBack || player == null || !player.gameObject.activeInHierarchy)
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

        var targetCollider = player.GetComponent<Collider2D>();
        Vector2 targetCenter = targetCollider ? (Vector2)targetCollider.bounds.center : (Vector2)player.position;
        Vector2 direction = targetCenter - (Vector2)transform.position;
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
        if (projectileSprite == null || spriteRenderer == null)
        {
            Debug.LogError("Assign NailGunner's projectile sprite and visual SpriteRenderer before firing.", this);
            return;
        }

        GameObject projectileObject = new GameObject("NailGunner Projectile");
        projectileObject.transform.position =
            transform.position + (Vector3)(direction * projectileSpawnOffset);
        projectileObject.transform.localScale = Vector3.one * projectileScale;

        SpriteRenderer projectileRenderer = projectileObject.AddComponent<SpriteRenderer>();
        projectileRenderer.sprite = projectileSprite;
        projectileRenderer.sharedMaterial = spriteRenderer.sharedMaterial;
        projectileRenderer.color = Color.white;
        projectileRenderer.sortingLayerID = spriteRenderer.sortingLayerID;
        projectileRenderer.sortingOrder = spriteRenderer.sortingOrder + 1;

        NailGunnerProjectile projectile = projectileObject.AddComponent<NailGunnerProjectile>();
        projectile.Initialize(
            direction,
            player,
            projectileSpeed,
            projectileDamage,
            projectileLifetime,
            projectileHitRadius,
            transform
        );
    }

    public void CancelWindup()
    {
        if (!windingUp)
        {
            return;
        }

        windingUp = false;
        if (movement) movement.SetAttacking(false);
    }

    private void OnDisable() => CancelWindup();
}
