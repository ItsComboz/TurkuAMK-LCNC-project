using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Scripting.APIUpdating;

[MovedFrom(true, null, null, "EnemyHealth")]
[DisallowMultipleComponent]
public sealed class TrowelManiacHealth : MonoBehaviour, IItemDamageable, IHealthBarSource
{
    [Header("Health")]
    [SerializeField, Min(1)] private int maxHealth = 100;
    [SerializeField] private bool knockbackOnHit = true;
    [Header("Damage feedback")]
    [SerializeField, Min(0)] private float damageFlashDuration = .12f;
    [SerializeField] private Color damageFlashColor = new Color(1, .35f, .25f, 1);
    [Header("Corpse timing (after the death animation)")]
    [SerializeField, Min(0)] private float corpseHoldDuration = .15f;
    [SerializeField, Min(.01f)] private float corpseFadeDuration = .5f;

    public int CurrentHealth { get; private set; }
    public bool KnockbackOnHit => knockbackOnHit;
    public int NetworkMaxHealth => maxHealth;
    public void ApplyNetworkHealth(int health, int maximum)
    {
        maxHealth = Mathf.Max(1, maximum); CurrentHealth = Mathf.Clamp(health, 0, maxHealth);
        HealthRatioChanged?.Invoke(HealthRatio);
    }

    public float HealthRatio => (float)CurrentHealth / maxHealth;
    public event Action<float> HealthRatioChanged;
    public bool IsAlive => CurrentHealth > 0;
    private TrowelManiacMovement movement;
    private TrowelManiacAttack attack;
    private TrowelManiacAnimator spriteAnimator;
    private SpriteRenderer[] sprites;
    private Color[] colors;

    private void Awake()
    {
        maxHealth = Mathf.Max(1, maxHealth);
        CurrentHealth = maxHealth;
        movement = GetComponent<TrowelManiacMovement>();
        attack = GetComponent<TrowelManiacAttack>();
        spriteAnimator = GetComponent<TrowelManiacAnimator>();
        sprites = GetComponentsInChildren<SpriteRenderer>();
        colors = new Color[sprites.Length];
        for (int i = 0; i < sprites.Length; i++) colors[i] = sprites[i].color;
    }

    public void TakeDamage(int damage) =>
        ApplyDamage(damage, transform.position, MovementKnockbackSpeed, forceKnockback: false);

    public int TakeItemDamage(int damage, Vector2 hitOrigin, bool applyKnockback = true) =>
        ApplyDamage(damage, hitOrigin, MovementKnockbackSpeed, forceKnockback: false, applyKnockback: applyKnockback);

    public void TakeDamage(int damage, Vector2 hitOrigin) =>
        ApplyDamage(damage, hitOrigin, MovementKnockbackSpeed, forceKnockback: false);

    public void TakeDamage(int damage, Vector2 hitOrigin, float knockbackSpeed) =>
        ApplyDamage(damage, hitOrigin, knockbackSpeed, forceKnockback: true);

    private int ApplyDamage(int damage, Vector2 hitOrigin, float knockbackSpeed, bool forceKnockback,
        bool applyKnockback = true)
    {
        var network = HorsingAround.Networking.NetworkManager.Instance;
        if (network && network.ForwardHit(this, damage, hitOrigin, applyKnockback)) return 0;

        if (damage <= 0 || CurrentHealth <= 0) return 0;
        float effectiveKnockbackSpeed = Mathf.Max(0, knockbackSpeed);
        // Explicit item-effect opt-outs also apply to the fatal hit; truck
        // collisions may supply a stronger knockback than ordinary attacks.
        bool shouldKnockback = applyKnockback && (knockbackOnHit || forceKnockback);
        int damageDealt = Mathf.Min(CurrentHealth, damage);
        CurrentHealth -= damageDealt;
        HealthRatioChanged?.Invoke(HealthRatio);
        if (CurrentHealth == 0)
        {
            DamageFlashFeedback.Cancel(this);
            for (int i=0;i<sprites.Length;i++) if (sprites[i]) sprites[i].color = colors[i];
            if (attack) attack.enabled = false;
            foreach (var collider in GetComponentsInChildren<Collider2D>()) collider.enabled = false;
            if (movement) movement.BeginDeath(
                (Vector2)transform.position - hitOrigin,
                shouldKnockback,
                effectiveKnockbackSpeed);
            float animationDuration = spriteAnimator ? spriteAnimator.BeginDeath() : 0;
            StartCoroutine(RemoveCorpse(animationDuration));
            return damageDealt;
        }
        if (shouldKnockback && movement)
        {
            movement.Knockback((Vector2)transform.position - hitOrigin, effectiveKnockbackSpeed);
        }
        DamageFlashFeedback.Play(this, sprites, colors, damageFlashColor, damageFlashDuration);
        return damageDealt;
    }

    private float MovementKnockbackSpeed => movement ? movement.DefaultKnockbackSpeed : 8f;

    private IEnumerator RemoveCorpse(float animationDuration)
    {
        yield return new WaitForSecondsRealtime(animationDuration+corpseHoldDuration);
        if (spriteAnimator) spriteAnimator.BeginCorpseFade();
        float duration = Mathf.Max(.01f,corpseFadeDuration);
        for (float elapsed=0;elapsed<duration;elapsed+=Time.unscaledDeltaTime)
        {
            if (spriteAnimator) spriteAnimator.SetCorpseFade(elapsed/duration);
            yield return null;
        }
        if (spriteAnimator) spriteAnimator.SetCorpseFade(1);
        Destroy(gameObject);
    }

}
