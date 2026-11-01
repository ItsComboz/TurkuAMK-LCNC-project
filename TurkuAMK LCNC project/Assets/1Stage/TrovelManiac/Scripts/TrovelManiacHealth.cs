using System.Collections;
using UnityEngine;
using UnityEngine.Scripting.APIUpdating;

[MovedFrom(true, null, null, "EnemyHealth")]
[DisallowMultipleComponent]
public sealed class TrovelManiacHealth : MonoBehaviour
{
    [Header("Health")]
    [SerializeField, Min(1)] private int maxHealth = 100;
    [SerializeField] private bool knockbackOnHit = true;
    [Header("Damage feedback")]
    [SerializeField, Min(0)] private float damageFlashDuration = .12f;
    [SerializeField] private Color damageFlashColor = new Color(1, .35f, .25f, 1);

    public int CurrentHealth { get; private set; }
    private TrovelManiacMovement movement;
    private TrovelManiacAttack attack;
    private SpriteRenderer[] sprites;
    private Color[] colors;
    private Coroutine flashRoutine;

    private void Awake()
    {
        CurrentHealth = maxHealth;
        movement = GetComponent<TrovelManiacMovement>();
        attack = GetComponent<TrovelManiacAttack>();
        sprites = GetComponentsInChildren<SpriteRenderer>();
        colors = new Color[sprites.Length];
        for (int i = 0; i < sprites.Length; i++) colors[i] = sprites[i].color;
    }

    public void TakeDamage(int damage) => TakeDamage(damage, transform.position);

    public void TakeDamage(int damage, Vector2 hitOrigin)
    {
        if (damage <= 0 || CurrentHealth <= 0) return;
        CurrentHealth = Mathf.Max(0, CurrentHealth - damage);
        if (CurrentHealth == 0)
        {
            if (attack) attack.enabled = false;
            if (movement) movement.enabled = false;
            foreach (var collider in GetComponentsInChildren<Collider2D>()) collider.enabled = false;
            Destroy(gameObject);
            return;
        }
        if (knockbackOnHit && movement) movement.Knockback((Vector2)transform.position - hitOrigin);
        if (flashRoutine != null) StopCoroutine(flashRoutine);
        flashRoutine = StartCoroutine(Flash());
    }

    private IEnumerator Flash()
    {
        foreach (var sprite in sprites) sprite.color = damageFlashColor;
        yield return new WaitForSeconds(damageFlashDuration);
        for (int i = 0; i < sprites.Length; i++) if (sprites[i]) sprites[i].color = colors[i];
        flashRoutine = null;
    }
}
