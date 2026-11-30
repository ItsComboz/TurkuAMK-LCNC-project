using UnityEngine;

[DisallowMultipleComponent, RequireComponent(typeof(Rigidbody2D), typeof(Collider2D))]
public sealed class JackBossProjectile : MonoBehaviour
{
    private Rigidbody2D body;
    private Vector2 direction;
    private float speed;
    private int damage;
    private float remainingLifetime;
    private Transform owner;
    private bool initialized;

    private void Awake()
    {
        body = GetComponent<Rigidbody2D>();
        body.bodyType = RigidbodyType2D.Kinematic;
        body.gravityScale = 0;
        GetComponent<Collider2D>().isTrigger = true;
        var renderer = GetComponent<SpriteRenderer>();
        if (renderer && !renderer.sprite)
        {
            renderer.sprite = Sprite.Create(Texture2D.whiteTexture, new Rect(0, 0, 1, 1),
                new Vector2(.5f, .5f), 1f);
        }
    }

    public void Initialize(Vector2 travelDirection, float projectileSpeed, int projectileDamage,
        float lifetime, Transform projectileOwner, Color color, float size)
    {
        if (travelDirection.sqrMagnitude < .0001f || projectileSpeed <= 0 || projectileDamage <= 0)
        {
            Destroy(gameObject);
            return;
        }

        direction = travelDirection.normalized;
        speed = projectileSpeed;
        damage = projectileDamage;
        remainingLifetime = Mathf.Max(.05f, lifetime);
        owner = projectileOwner;
        initialized = true;
        transform.localScale = Vector3.one * Mathf.Max(.05f, size);
        transform.right = direction;
        var renderer = GetComponent<SpriteRenderer>();
        if (renderer) { renderer.color = color; renderer.sortingOrder = 8; }
    }

    private void FixedUpdate()
    {
        if (initialized) body.MovePosition(body.position + direction * speed * Time.fixedDeltaTime);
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
}
