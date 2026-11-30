using System.Collections;
using UnityEngine;

public class PlayerHealthFunctionality : MonoBehaviour
{
    [SerializeField, Min(1f)] private float maxHealth = 100f;
    [SerializeField] private float currentHealth;
    [SerializeField, Min(0f)] private float damageCooldown = 1f;
    [SerializeField, Min(0f)] private float redFlashDuration = 0.2f;

    public float CurrentHealth => currentHealth;
    public float MaxHealth => Mathf.Max(1f, maxHealth);
    public float NormalizedHealth => Mathf.Clamp01(CurrentHealth / MaxHealth);

    private SpriteRenderer[] spriteRenderers;
    private Color[] originalSpriteColors;
    private float nextDamageTime;
    private Coroutine flashCoroutine;

    private void Awake()
    {
        maxHealth = Mathf.Max(1f, maxHealth);
        currentHealth = maxHealth;

        spriteRenderers = GetComponentsInChildren<SpriteRenderer>(true);
        originalSpriteColors = new Color[spriteRenderers.Length];
        for (int i = 0; i < spriteRenderers.Length; i++)
        {
            originalSpriteColors[i] = spriteRenderers[i].color;
        }
    }

    public bool IncreaseMaxHealth(float amount, bool healAddedHealth)
    {
        float updatedMaxHealth = maxHealth + amount;
        if (float.IsNaN(amount) || float.IsInfinity(amount)
            || float.IsInfinity(updatedMaxHealth))
        {
            Debug.LogError("Max health change must be finite.", this);
            return false;
        }

        maxHealth = Mathf.Max(1f, updatedMaxHealth);
        if (amount > 0f && healAddedHealth)
        {
            currentHealth += amount;
        }
        else if (amount < 0f)
        {
            currentHealth = Mathf.Min(currentHealth, maxHealth);
        }

        return true;
    }

    public void Heal(float amount)
    {
        if (amount <= 0f || float.IsNaN(amount) || float.IsInfinity(amount))
        {
            Debug.LogError("Healing amount must be positive and finite.", this);
            return;
        }

        if (currentHealth > 0)
        {
            currentHealth += Mathf.Min(amount, maxHealth - currentHealth);
        }
    }

    public void TakeDamage(int damage)
    {
        if (damage <= 0 || currentHealth <= 0 || Time.time < nextDamageTime)
        {
            return;
        }

        nextDamageTime = Time.time + damageCooldown;
        currentHealth = Mathf.Max(0, currentHealth - damage);
        Debug.Log("Player health: " + currentHealth, this);
        FlashRed();

        if (currentHealth == 0)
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
        float deathAnimationDuration = animation ? animation.BeginDeath() : 0;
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
        if (!deathSequence || !deathSequence.Play()) Destroy(gameObject, deathAnimationDuration);
    }
}
