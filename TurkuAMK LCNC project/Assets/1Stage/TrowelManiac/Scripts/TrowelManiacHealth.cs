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

    public int CurrentHealth { get; private set; }
    public float HealthRatio => (float)CurrentHealth / maxHealth;
    public event Action<float> HealthRatioChanged;
    public bool IsAlive => CurrentHealth > 0;
    private TrowelManiacMovement movement;
    private TrowelManiacAttack attack;
    private SpriteRenderer[] sprites;
    private Color[] colors;
    private Coroutine flashRoutine;

    private void Awake()
    {
        maxHealth = Mathf.Max(1, maxHealth);
        CurrentHealth = maxHealth;
        movement = GetComponent<TrowelManiacMovement>();
        attack = GetComponent<TrowelManiacAttack>();
        sprites = GetComponentsInChildren<SpriteRenderer>();
        colors = new Color[sprites.Length];
        for (int i = 0; i < sprites.Length; i++) colors[i] = sprites[i].color;
    }

    public void TakeDamage(int damage) => TakeDamage(damage, transform.position);

    public int TakeItemDamage(int damage, Vector2 hitOrigin) => ApplyDamage(damage, hitOrigin);

    public void TakeDamage(int damage, Vector2 hitOrigin) => ApplyDamage(damage, hitOrigin);

    private int ApplyDamage(int damage, Vector2 hitOrigin)
    {
        if (damage <= 0 || CurrentHealth <= 0) return 0;
        int damageDealt = Mathf.Min(CurrentHealth, damage);
        CurrentHealth -= damageDealt;
        HealthRatioChanged?.Invoke(HealthRatio);
        if (CurrentHealth == 0)
        {
            if (attack) attack.enabled = false;
            if (movement) movement.enabled = false;
            foreach (var collider in GetComponentsInChildren<Collider2D>()) collider.enabled = false;
            Destroy(gameObject);
            return damageDealt;
        }
        if (knockbackOnHit && movement) movement.Knockback((Vector2)transform.position - hitOrigin);
        if (flashRoutine != null) StopCoroutine(flashRoutine);
        flashRoutine = StartCoroutine(Flash());
        return damageDealt;
    }

    private IEnumerator Flash()
    {
        foreach (var sprite in sprites) sprite.color = damageFlashColor;
        yield return new WaitForSeconds(damageFlashDuration);
        for (int i = 0; i < sprites.Length; i++) if (sprites[i]) sprites[i].color = colors[i];
        flashRoutine = null;
    }
}
