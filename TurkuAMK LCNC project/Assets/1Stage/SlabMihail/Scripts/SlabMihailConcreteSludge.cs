using UnityEngine;

[DisallowMultipleComponent, RequireComponent(typeof(Rigidbody2D), typeof(Collider2D))]
public sealed class SlabMihailConcreteSludge : MonoBehaviour
{
    [SerializeField, Min(.1f)] private float lifetime = 3f;
    [SerializeField] private Color sludgeColor = new Color(.34f, .38f, .32f, 1f);

    private Rigidbody2D body;
    private Vector2 direction;
    private float speed;
    private int damage;
    private float remainingLifetime;
    private Transform owner;
    private bool initialized;
    private Sprite fallbackSprite;

    private void Awake()
    {
        body = GetComponent<Rigidbody2D>();
        body.bodyType = RigidbodyType2D.Kinematic;
        body.gravityScale = 0;
        GetComponent<Collider2D>().isTrigger = true;
        var renderer = GetComponent<SpriteRenderer>();
        if (renderer)
        {
            if (!renderer.sprite)
            {
                fallbackSprite = Sprite.Create(Texture2D.whiteTexture, new Rect(0, 0, 1, 1),
                    new Vector2(.5f, .5f), 1f);
                renderer.sprite = fallbackSprite;
            }
            renderer.color = sludgeColor;
            renderer.sortingOrder = 1000;
        }
    }

    public void Initialize(Vector2 travelDirection, float projectileSpeed, int projectileDamage, Transform projectileOwner)
    {
        if (travelDirection.sqrMagnitude < .0001f || projectileSpeed <= 0 || projectileDamage <= 0)
        {
            Destroy(gameObject);
            return;
        }

        direction = travelDirection.normalized;
        speed = projectileSpeed;
        damage = projectileDamage;
        owner = projectileOwner;
        remainingLifetime = lifetime;
        initialized = true;
        transform.right = direction;
    }

    private void FixedUpdate()
    {
        if (!initialized) return;
        body.MovePosition(body.position + direction * speed * Time.fixedDeltaTime);
    }

    private void Update()
    {
        if (!initialized) return;
        remainingLifetime -= Time.deltaTime;
        if (remainingLifetime <= 0) Destroy(gameObject);
    }

    private void OnTriggerEnter2D(Collider2D other)
    {
        if (!initialized || (owner && (other.transform == owner || other.transform.IsChildOf(owner)))) return;

        var player = other.GetComponentInParent<PlayerHealthFunctionality>();
        if (player && player.CurrentHealth > 0)
        {
            player.TakeDamage(damage);
            Destroy(gameObject);
            return;
        }

        if (!other.isTrigger) Destroy(gameObject);
    }

    private void OnDestroy() { if (fallbackSprite) Destroy(fallbackSprite); }
}
