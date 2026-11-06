using UnityEngine;

[DisallowMultipleComponent, RequireComponent(typeof(PourGuyMovement))]
public class PourGuyAttack : MonoBehaviour
{
    [Header("Attack")]
    [SerializeField, Min(0f)] private float attackRange = 8f;
    [SerializeField, Min(0f)] private float windupDuration = 2f;
    [SerializeField, Min(0f)] private float attackCooldown = 3f;
    [SerializeField, Min(0)] private int projectileDamage = 10;

    [Header("Projectile")]
    [SerializeField, Min(0.01f)] private float projectileFlightTime = 2f;
    [SerializeField, Min(0.01f)] private float projectileScale = 0.25f;
    [SerializeField, Min(0f)] private float throwHeight = 1.5f;
    [SerializeField, Min(0.01f)] private float impactRadius = 0.5f;

    [Header("Puddle")]
    [SerializeField] private Sprite puddleSprite;
    [SerializeField, Min(0.01f)] private float puddleDuration = 5f;
    [SerializeField, Min(0.01f)] private float puddleRadius = 1.5f;
    [SerializeField, Range(0.01f, 1f)] private float movementSpeedMultiplier = 0.5f;

    private Transform player;
    private SpriteRenderer spriteRenderer;
    private Animator animator;
    private float windupTimer;
    private float nextAttackTime;
    private bool windingUp;
    private PourGuyMovement movement;
    public bool IsWindingUp => windingUp;

    private void Start()
    {
        spriteRenderer = GetComponentInChildren<SpriteRenderer>();
        animator = GetComponentInChildren<Animator>();
        movement = GetComponent<PourGuyMovement>();

        GameObject playerObject = GameObject.FindGameObjectWithTag("Player");
        if (playerObject != null)
        {
            player = playerObject.transform;
        }
    }

    private void Update()
    {
        player = movement.Target;
        if (player == null || !player.gameObject.activeInHierarchy)
        {
            windingUp = false;
            SetWindingUpAnimation(false);
            return;
        }

        if (movement.IsDead || movement.IsKnockedBack)
        {
            windingUp = false;
            SetWindingUpAnimation(false);
            return;
        }

        if (spriteRenderer != null)
        {
            spriteRenderer.flipX = player.position.x < transform.position.x;
        }

        if (!windingUp)
        {
            float distance = Vector2.Distance(transform.position, player.position);
            if (Time.time < nextAttackTime || distance > attackRange)
            {
                return;
            }

            windingUp = true;
            SetWindingUpAnimation(true);
            windupTimer = windupDuration;
            return;
        }

        windupTimer -= Time.deltaTime;
        if (windupTimer > 0f)
        {
            return;
        }

        var targetCollider = player.GetComponent<Collider2D>();
        FireProjectile(targetCollider ? (Vector2)targetCollider.bounds.center : (Vector2)player.position);
        windingUp = false;
        SetWindingUpAnimation(false);
        nextAttackTime = Time.time + attackCooldown;
    }

    private void SetWindingUpAnimation(bool isWindingUp)
    {
        if (animator != null)
        {
            animator.SetBool("IsWindingUp", isWindingUp);
        }
    }

    private void FireProjectile(Vector2 landingPosition)
    {
        if (spriteRenderer == null || spriteRenderer.sprite == null)
        {
            Debug.LogError("PourGuyAttack needs a SpriteRenderer with a sprite to create its projectile.", this);
            return;
        }

        if (puddleSprite == null)
        {
            Debug.LogError("Assign a puddle sprite to PourGuyAttack.", this);
            return;
        }

        GameObject projectileObject = new GameObject("Pour Guy Projectile");
        projectileObject.transform.position = transform.position;
        projectileObject.transform.localScale = Vector3.one * projectileScale;

        SpriteRenderer projectileRenderer = projectileObject.AddComponent<SpriteRenderer>();
        projectileRenderer.sprite = spriteRenderer.sprite;
        projectileRenderer.color = new Color(0.65f, 0.85f, 1f);
        projectileRenderer.sortingLayerID = spriteRenderer.sortingLayerID;
        projectileRenderer.sortingOrder = spriteRenderer.sortingOrder + 1;

        PourGuyProjectile projectile = projectileObject.AddComponent<PourGuyProjectile>();
        projectileObject.AddComponent<ActorDepthSorting>();
        projectile.Initialize(
            landingPosition,
            projectileFlightTime,
            throwHeight,
            projectileDamage,
            impactRadius,
            puddleDuration,
            puddleRadius,
            movementSpeedMultiplier,
            puddleSprite,
            projectileRenderer.sortingLayerID,
            projectileRenderer.sortingOrder);
    }

    private void OnDisable()
    {
        windingUp = false;
        SetWindingUpAnimation(false);
    }
}
