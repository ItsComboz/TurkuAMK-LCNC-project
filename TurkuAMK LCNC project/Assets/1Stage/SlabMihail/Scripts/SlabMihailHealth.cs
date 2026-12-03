using System.Collections;
using UnityEngine;

[DisallowMultipleComponent]
public sealed class SlabMihailHealth : MonoBehaviour, IItemDamageable
{
    [Header("Health")]
    [SerializeField, Min(1)] private int maxHealth = 1500;
    [Header("Enrage")]
    [Tooltip("Health percentage at which Mihail reaches his maximum attack speed.")]
    [SerializeField, Range(.01f, 1f)] private float criticalHealthThreshold = .2f;
    [Tooltip("Attack speed multiplier at or below the critical health threshold.")]
    [SerializeField, Min(1f)] private float criticalAttackSpeedMultiplier = 1.8f;
    [Header("Damage feedback")]
    [SerializeField, Min(0)] private float damageFlashDuration = .12f;
    [SerializeField] private Color damageFlashColor = new Color(1, .35f, .25f, 1);
    [Header("Corpse timing after the death animation (unscaled seconds)")]
    [SerializeField, Min(0)] private float corpseHoldDuration = .2f;
    [SerializeField, Min(.01f)] private float corpseFadeDuration = .55f;

    public int CurrentHealth { get; private set; }
    public bool IsAlive => CurrentHealth > 0;
    public float HealthNormalized => maxHealth > 0 ? Mathf.Clamp01((float)CurrentHealth / maxHealth) : 0f;
    public float AttackSpeedMultiplier
    {
        get
        {
            float threshold = Mathf.Max(.01f, criticalHealthThreshold);
            float progress = Mathf.InverseLerp(0f, threshold, HealthNormalized);
            return Mathf.Lerp(Mathf.Max(1f, criticalAttackSpeedMultiplier), 1f, progress);
        }
    }
    private SpriteRenderer[] sprites;
    private Color[] colors;
    private Coroutine feedback;

    private void Awake()
    {
        CurrentHealth = maxHealth;
        sprites = GetComponentsInChildren<SpriteRenderer>();
        colors = new Color[sprites.Length];
        for (int i = 0; i < sprites.Length; i++) colors[i] = sprites[i].color;
    }

    public void TakeDamage(int damage) => TakeItemDamage(damage, transform.position);
    public int TakeItemDamage(int damage, Vector2 hitOrigin, bool applyKnockback = true)
    {
        if (!IsAlive || damage <= 0) return 0;
        int dealt = Mathf.Min(CurrentHealth, damage);
        CurrentHealth -= dealt;
        if (feedback != null) StopCoroutine(feedback);
        if (!IsAlive)
        {
            DamageFlashFeedback.Cancel(this);
            var attack = GetComponent<SlabMihailAttack>();
            if (attack) attack.enabled = false;
            GetComponent<SlabMihailMovement>()?.BeginDeath();
            RestoreColors(1);
            var visual = GetComponent<SlabMihailAnimator>();
            float animationDuration = visual ? visual.BeginDeath() : 0;
            foreach (var collider in GetComponentsInChildren<Collider2D>()) collider.enabled = false;
            TriggerVictorySequence();
            feedback = StartCoroutine(RemoveCorpse(visual, animationDuration));
        }
        else
        {
            GetComponent<SlabMihailMovement>()?.NotifyDamaged(hitOrigin);
            if (applyKnockback) GetComponent<SlabMihailMovement>()?.Knockback((Vector2)transform.position - hitOrigin);
            DamageFlashFeedback.Play(this, sprites, colors, damageFlashColor, damageFlashDuration);
        }
        return dealt;
    }

    private static void TriggerVictorySequence()
    {
        foreach (var deathSequence in FindObjectsByType<PlayerDeathSequence>())
        {
            if (deathSequence && deathSequence.PlayWin()) return;
        }
    }


    private void RestoreColors(float alpha)
    {
        for (int i = 0; i < sprites.Length; i++)
            if (sprites[i]) { Color color = colors[i]; color.a *= alpha; sprites[i].color = color; }
    }

    private IEnumerator RemoveCorpse(SlabMihailAnimator visual, float animationDuration)
    {
        // Victory pauses gameplay when its title enters. The death cycle and
        // final blur must still finish, even if its timing is changed later.
        yield return new WaitForSecondsRealtime(animationDuration + corpseHoldDuration);
        if (visual) visual.BeginCorpseFade();
        float duration = Mathf.Max(.01f, corpseFadeDuration);
        for (float elapsed = 0; elapsed < duration; elapsed += Time.unscaledDeltaTime)
        {
            if (visual) visual.SetCorpseFade(elapsed / duration);
            else RestoreColors(1 - Mathf.SmoothStep(0, 1, elapsed / duration));
            yield return null;
        }
        if (visual) visual.SetCorpseFade(1);
        Destroy(gameObject);
    }
}
