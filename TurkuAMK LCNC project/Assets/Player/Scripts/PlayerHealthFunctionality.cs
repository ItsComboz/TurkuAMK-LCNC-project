using System.Collections;
using UnityEngine;

public class PlayerHealthFunctionality : MonoBehaviour
{
    [SerializeField, Min(1)] private int maxHealth = 100;
    [SerializeField, Min(0f)] private float damageCooldown = 1f;
    [SerializeField, Min(0f)] private float redFlashDuration = 0.2f;

    public int CurrentHealth { get; private set; }
    public int MaxHealth => Mathf.Max(1, maxHealth);
    public float NormalizedHealth => Mathf.Clamp01((float)CurrentHealth / MaxHealth);

    private SpriteRenderer[] spriteRenderers;
    private Color[] originalSpriteColors;
    private float nextDamageTime;
    private Coroutine flashCoroutine;

    private void Awake()
    {
        CurrentHealth = Mathf.Max(1, maxHealth);

        spriteRenderers = GetComponentsInChildren<SpriteRenderer>(true);
        originalSpriteColors = new Color[spriteRenderers.Length];
        for (int i = 0; i < spriteRenderers.Length; i++)
        {
            originalSpriteColors[i] = spriteRenderers[i].color;
        }
    }

    public void TakeDamage(int damage)
    {
        if (damage <= 0 || CurrentHealth <= 0 || Time.time < nextDamageTime)
        {
            return;
        }

        nextDamageTime = Time.time + damageCooldown;
        CurrentHealth = Mathf.Max(0, CurrentHealth - damage);
        Debug.Log("Player health: " + CurrentHealth, this);
        FlashRed();

        if (CurrentHealth == 0)
        {
            Die();
        }
    }

    private void FlashRed()
    {
        if (redFlashDuration <= 0f || spriteRenderers.Length == 0)
        {
            return;
        }

        if (flashCoroutine != null)
        {
            StopCoroutine(flashCoroutine);
        }

        foreach (SpriteRenderer spriteRenderer in spriteRenderers)
        {
            spriteRenderer.color = Color.red;
        }

        flashCoroutine = StartCoroutine(RestoreSpriteColors());
    }

    private IEnumerator RestoreSpriteColors()
    {
        yield return new WaitForSeconds(redFlashDuration);

        for (int i = 0; i < spriteRenderers.Length; i++)
        {
            if (spriteRenderers[i] != null)
            {
                spriteRenderers[i].color = originalSpriteColors[i];
            }
        }

        flashCoroutine = null;
    }

    private void Die()
    {
        if (flashCoroutine != null) StopCoroutine(flashCoroutine);
        for (int i = 0; i < spriteRenderers.Length; i++)
            if (spriteRenderers[i]) spriteRenderers[i].color = originalSpriteColors[i];
        var movement = GetComponent<PlayerMovement>();
        var attack = GetComponent<PlayerAttack>();
        var animation = GetComponent<PlayerAnimator>();
        if (movement) movement.enabled = false;
        if (attack) attack.enabled = false;
        if (animation) animation.enabled = false;
        foreach (var animator in GetComponentsInChildren<Animator>()) animator.enabled = false;
        foreach (var collider in GetComponentsInChildren<Collider2D>()) collider.enabled = false;
        var body = GetComponent<Rigidbody2D>();
        if (body)
        {
            body.linearVelocity = Vector2.zero;
            body.angularVelocity = 0;
            body.simulated = false;
        }
        var deathSequence = GetComponent<PlayerDeathSequence>();
        if (!deathSequence || !deathSequence.Play()) Destroy(gameObject);
    }
}
