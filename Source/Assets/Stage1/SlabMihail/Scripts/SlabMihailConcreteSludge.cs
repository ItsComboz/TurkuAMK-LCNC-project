using UnityEngine;

[DisallowMultipleComponent, RequireComponent(typeof(Rigidbody2D), typeof(Collider2D))]
public sealed class SlabMihailConcreteSludge : MonoBehaviour, HorsingAround.Networking.INetworkMotionSource
{
    [SerializeField, Min(.1f)] private float lifetime = 3f;
    [SerializeField] private Color sludgeColor = Color.white;
    [SerializeField] private LayerMask collisionLayers = ~0;
    [Tooltip("Swept collision radius in world units; matches the visible mortar ball.")]
    [SerializeField, Min(.01f)] private float collisionRadius = .24f;
    [SerializeField] private float artworkAngleOffset = -35;
    [SerializeField, Min(.02f)] private float impactFadeDuration = .1f;

    private Rigidbody2D body;
    private Vector2 direction;
    private float speed;
    private int damage;
    private float remainingLifetime;
    private Transform owner;
    private bool initialized;
    private Sprite fallbackSprite;
    private SpriteRenderer spriteRenderer;
    private Collider2D trigger;
    private readonly System.Collections.Generic.List<RaycastHit2D> sweepHits = new(32);
    private bool fading;
    private float fadeElapsed;
    public Vector2 NetworkVelocity => initialized ? direction * speed : Vector2.zero;

    private void Awake()
    {
        body = GetComponent<Rigidbody2D>();
        body.bodyType = RigidbodyType2D.Kinematic;
        body.gravityScale = 0;
        trigger = GetComponent<Collider2D>(); trigger.isTrigger = true;
        var renderer = GetComponent<SpriteRenderer>();
        if (renderer)
        {
            spriteRenderer = renderer;
            if (!renderer.sprite)
            {
                fallbackSprite = Sprite.Create(Texture2D.whiteTexture, new Rect(0, 0, 1, 1),
                    new Vector2(.5f, .5f), 1f);
                renderer.sprite = fallbackSprite;
            }
            renderer.color = sludgeColor;
            renderer.sortingOrder = 0;
        }
    }

    public void Initialize(Vector2 travelDirection, float projectileSpeed, int projectileDamage, Transform projectileOwner, float sizeMultiplier = 1)
    {
        if (travelDirection.sqrMagnitude < .0001f || projectileSpeed <= 0 || projectileDamage <= 0)
        {
            Destroy(gameObject);
            return;
        }

        direction = travelDirection.normalized;
        sizeMultiplier = Mathf.Clamp(sizeMultiplier, .5f, 2);
        transform.localScale *= sizeMultiplier;
        collisionRadius *= sizeMultiplier;
        speed = projectileSpeed;
        damage = projectileDamage;
        owner = projectileOwner;
        remainingLifetime = lifetime;
        initialized = true;
        transform.rotation = Quaternion.Euler(0,0,Mathf.Atan2(direction.y,direction.x)*Mathf.Rad2Deg+artworkAngleOffset);
        var sorting = GetComponent<ActorDepthSorting>();
        if (sorting) sorting.SetGroundOffset(Vector2.zero);
        if (owner)
            foreach (var collider in owner.GetComponentsInChildren<Collider2D>())
                Physics2D.IgnoreCollision(trigger,collider);
        HorsingAround.Networking.NetworkManager.Instance?.RegisterTransient(gameObject);
        GetComponent<ProjectileFlightSound>()?.Begin(projectileOwner ? projectileOwner.GetComponent<SlabMihailAttack>() : null);
    }

    private void FixedUpdate()
    {
        if (!initialized) return;
        float distance = speed * Time.fixedDeltaTime;
        var filter = new ContactFilter2D { useTriggers = true }; filter.SetLayerMask(collisionLayers);
        int count = Physics2D.CircleCast(body.position,collisionRadius,direction,filter,sweepHits,distance);
        RaycastHit2D nearest = default; float nearestDistance = float.PositiveInfinity;
        for (int i=0;i<count;i++)
            if (Blocks(sweepHits[i].collider) && sweepHits[i].distance < nearestDistance)
            { nearest=sweepHits[i]; nearestDistance=nearest.distance; }
        if (nearest.collider)
        {
            body.position += direction * Mathf.Max(0,nearestDistance-.01f);
            Impact(nearest.collider); return;
        }
        body.MovePosition(body.position + direction * distance);
    }

    private void Update()
    {
        if (fading)
        {
            fadeElapsed += Time.deltaTime;
            if (spriteRenderer) { Color color=sludgeColor; color.a*=1-Mathf.SmoothStep(0,1,fadeElapsed/impactFadeDuration); spriteRenderer.color=color; }
            if (fadeElapsed>=impactFadeDuration) Destroy(gameObject);
            return;
        }
        if (!initialized) return;
        remainingLifetime -= Time.deltaTime;
        if (remainingLifetime <= 0) BeginFade();
    }

    private void OnTriggerEnter2D(Collider2D other)
    {
        if (initialized && Blocks(other)) Impact(other);
    }

    private bool Blocks(Collider2D other)
    {
        if (!other || other==trigger || (owner && other.transform.IsChildOf(owner))) return false;
        if ((collisionLayers.value & (1 << other.gameObject.layer)) == 0) return false;
        if (other.GetComponentInParent<PlayerHealthFunctionality>()) return true;
        // Enemy ground bodies must not eat a shot immediately on release.
        if (other.GetComponentInParent<EnemyAudio>() || other.GetComponentInParent<SlabMihailHealth>()) return false;
        return !other.isTrigger;
    }

    private void Impact(Collider2D other)
    {
        if (!initialized) return;
        var player=other.GetComponentInParent<PlayerHealthFunctionality>();
        if (player && player.CurrentHealth>0) player.TakeBossDamage(damage, owner ? owner.GetComponent<SlabMihailHealth>() : null);
        BeginFade();
    }

    private void BeginFade()
    {
        GetComponent<ProjectileFlightSound>()?.End();
        initialized=false; fading=true; fadeElapsed=0;
        if (trigger) trigger.enabled=false;
        body.linearVelocity=Vector2.zero;
    }

    private void OnDestroy() { if (fallbackSprite) Destroy(fallbackSprite); }
}
