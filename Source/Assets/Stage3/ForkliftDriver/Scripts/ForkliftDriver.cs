using System.Collections;
using UnityEngine;

[DisallowMultipleComponent]
public sealed class ForkliftDriver : MonoBehaviour, IItemDamageable
{
    [SerializeField, Min(1)] private int maxHealth = 260;
    [SerializeField, Min(.1f)] private float chargeSpeed = 6.5f;
    [SerializeField, Min(1)] private int chargeDamage = 28;
    [SerializeField, Min(.1f)] private float chargeDuration = 1.2f;
    [SerializeField, Min(.1f)] private float spinDuration = 2.4f;
    public int CurrentHealth { get; private set; } public bool IsAlive => CurrentHealth > 0;
    private Transform target; private int attack; private SpriteRenderer visual;
    private void Awake() { CurrentHealth = maxHealth; target = FindPlayer(); visual = GetComponentInChildren<SpriteRenderer>(); }
    private void Start() => StartCoroutine(AttackLoop());
    private IEnumerator AttackLoop()
    { yield return new WaitForSeconds(.35f); while (IsAlive) { target = target ? target : FindPlayer(); if (!target) { yield return null; continue; } if (attack < 2) yield return Charge(); else yield return SpinOut(); attack = (attack + 1) % 3; yield return new WaitForSeconds(.35f); } }
    private IEnumerator Charge()
    { float end = Time.time + chargeDuration; Vector2 direction = ((Vector2)target.position - (Vector2)transform.position).normalized; if (visual) visual.transform.localScale = new Vector3(-1, 1, 1); while (IsAlive && target && Time.time < end) { transform.position += (Vector3)(direction * chargeSpeed * Time.deltaTime); DamagePlayer(.75f, chargeDamage); yield return null; } }
    private IEnumerator SpinOut()
    { float end = Time.time + spinDuration; Vector2 direction = ((Vector2)target.position - (Vector2)transform.position).normalized; while (IsAlive && target && Time.time < end) { transform.position += (Vector3)(direction * chargeSpeed * .65f * Time.deltaTime); transform.Rotate(Vector3.forward, 1200f * Time.deltaTime); DamagePlayer(1.15f, 42); yield return null; } }
    private void DamagePlayer(float radius, int damage) { foreach (Collider2D hit in Physics2D.OverlapCircleAll(transform.position, radius)) { PlayerHealthFunctionality player = hit.GetComponentInParent<PlayerHealthFunctionality>(); if (player) player.TakeDamage(damage); } }
    private static Transform FindPlayer() { GameObject player = GameObject.FindGameObjectWithTag("Player"); return player ? player.transform : null; }
    public int TakeItemDamage(int damage, Vector2 hitOrigin, bool applyKnockback = true) { if (!IsAlive || damage <= 0) return 0; int dealt = Mathf.Min(CurrentHealth, damage); CurrentHealth -= dealt; if (!IsAlive) Destroy(gameObject); return dealt; }
}
