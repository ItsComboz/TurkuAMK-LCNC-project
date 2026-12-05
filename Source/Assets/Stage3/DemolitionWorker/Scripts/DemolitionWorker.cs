using System.Collections;
using UnityEngine;

[DisallowMultipleComponent]
public sealed class DemolitionWorker : MonoBehaviour, IItemDamageable
{
    [SerializeField, Min(1)] private int maxHealth = 220;
    [SerializeField, Min(.1f)] private float throwInterval = 1.35f;
    [SerializeField, Min(.1f)] private float dynamiteSpeed = 4.8f;
    [SerializeField, Min(1)] private int dynamiteDamage = 24;
    public int CurrentHealth { get; private set; } public bool IsAlive => CurrentHealth > 0;
    private Transform target;
    private void Awake() { CurrentHealth = maxHealth; target = FindPlayer(); }
    private void Start() => StartCoroutine(ThrowLoop());
    private IEnumerator ThrowLoop()
    { yield return new WaitForSeconds(.5f); while (IsAlive) { target = target ? target : FindPlayer(); if (target) Throw(); yield return new WaitForSeconds(throwInterval); } }
    private void Throw()
    { GameObject dynamite = new GameObject("Dynamite"); dynamite.transform.position = transform.position; ForemanRearProjectile projectile = dynamite.AddComponent<ForemanRearProjectile>(); Vector2 direction = ((Vector2)target.position - (Vector2)transform.position).normalized; projectile.Initialize(direction, dynamiteSpeed, dynamiteDamage, 2.5f, .22f, 1.8f, transform, true); SpriteRenderer renderer = dynamite.AddComponent<SpriteRenderer>(); renderer.sprite = RuntimeSprite.White; renderer.color = new Color(.9f, .15f, .08f); dynamite.transform.localScale = new Vector2(.24f, .5f); }
    private static Transform FindPlayer() { GameObject player = GameObject.FindGameObjectWithTag("Player"); return player ? player.transform : null; }
    public int TakeItemDamage(int damage, Vector2 hitOrigin, bool applyKnockback = true) { if (!IsAlive || damage <= 0) return 0; int dealt = Mathf.Min(CurrentHealth, damage); CurrentHealth -= dealt; if (!IsAlive) Destroy(gameObject); return dealt; }
}
