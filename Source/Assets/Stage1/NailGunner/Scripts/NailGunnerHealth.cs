using System.Collections;
using UnityEngine;

[DisallowMultipleComponent]
public sealed class NailGunnerHealth : MonoBehaviour, IItemDamageable, IHealthBarSource
{
    [Header("Health")]
    [SerializeField, Min(1)] private int maxHealth = 100;
    [Header("Damage feedback")]
    [SerializeField, Min(0)] private float damageFlashDuration = .12f;
    [SerializeField] private Color damageFlashColor = new Color(1, .35f, .25f, 1);
    [Header("Corpse timing (after the death animation)")]
    [SerializeField, Min(0)] private float corpseHoldDuration = .15f;
    [SerializeField, Min(.01f)] private float corpseFadeDuration = .5f;
    [SerializeField] private bool knockbackOnDeath = true;
    [SerializeField] private Material corpseFadeMaterial;
    [SerializeField, Range(0, 3)] private float corpseBlurPixels = 2.5f;

    public int CurrentHealth { get; private set; }
    public bool KnockbackOnDeath => knockbackOnDeath;
    public int NetworkMaxHealth => maxHealth;
    public void ApplyNetworkHealth(int health, int maximum)
    {
        maxHealth = Mathf.Max(1, maximum); CurrentHealth = Mathf.Clamp(health, 0, maxHealth);
        HealthRatioChanged?.Invoke(HealthRatio);
    }

    public float HealthRatio => Mathf.Clamp01((float)CurrentHealth / Mathf.Max(1, maxHealth));
    public event System.Action<float> HealthRatioChanged;
    public bool IsAlive => CurrentHealth > 0;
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
        var network = HorsingAround.Networking.NetworkManager.Instance;
        if (network && network.ForwardHit(this, damage, hitOrigin, applyKnockback)) return 0;

        if (!IsAlive || damage <= 0) return 0;
        int dealt = Mathf.Min(CurrentHealth, damage);
        CurrentHealth -= dealt;
        HealthRatioChanged?.Invoke(HealthRatio);
        if (feedback != null) StopCoroutine(feedback);
        if (!IsAlive)
        {
            DamageFlashFeedback.Cancel(this);
            var attack = GetComponent<NailGunnerAttack>();
            if (attack) attack.enabled = false;
            GetComponent<NailGunnerMovement>()?.BeginDeath((Vector2)transform.position - hitOrigin,
                knockbackOnDeath && applyKnockback);
            foreach (var collider in GetComponentsInChildren<Collider2D>()) collider.enabled = false;
            RestoreColors(1);
            var animator = GetComponent<NailGunnerAnimator>();
            feedback = StartCoroutine(RemoveCorpse(animator ? animator.BeginDeath() : 0));
        }
        else
        {
            if (applyKnockback) GetComponent<NailGunnerMovement>()?.Knockback((Vector2)transform.position - hitOrigin);
            DamageFlashFeedback.Play(this, sprites, colors, damageFlashColor, damageFlashDuration);
        }
        return dealt;
    }


    private void RestoreColors(float alpha)
    {
        for (int i = 0; i < sprites.Length; i++)
            if (sprites[i]) { Color color = colors[i]; color.a *= alpha; sprites[i].color = color; }
    }

    private IEnumerator RemoveCorpse(float animationDuration)
    {
        RestoreColors(1);
        yield return new WaitForSecondsRealtime(animationDuration + corpseHoldDuration);
        var animator = GetComponent<NailGunnerAnimator>();
        if (animator) animator.HoldCorpse();
        var fades = new SpriteBlurFade[sprites.Length];
        for (int i = 0; i < sprites.Length; i++)
        {
            if (!sprites[i]) continue;
            fades[i] = sprites[i].gameObject.AddComponent<SpriteBlurFade>();
            fades[i].Begin(sprites[i], corpseFadeMaterial, corpseBlurPixels);
        }
        float duration = Mathf.Max(.01f, corpseFadeDuration);
        for (float elapsed = 0; elapsed < duration; elapsed += Time.unscaledDeltaTime)
        {
            foreach (var fade in fades) if (fade) fade.SetProgress(elapsed / duration);
            yield return null;
        }
        foreach (var fade in fades) if (fade) fade.SetProgress(1);
        Destroy(gameObject);
    }
}
