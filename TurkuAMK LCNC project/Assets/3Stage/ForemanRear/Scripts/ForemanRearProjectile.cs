using UnityEngine;

public sealed class ForemanRearProjectile : MonoBehaviour
{
    private Vector2 direction; private float speed, lifetime, radius, gravity; private int damage; private Transform owner; private bool explosive;
    public void Initialize(Vector2 shotDirection, float shotSpeed, int shotDamage, float life, float hitRadius, float arcGravity, Transform projectileOwner, bool explosion = false)
    { direction = shotDirection.normalized; speed = shotSpeed; damage = shotDamage; lifetime = life; radius = hitRadius; gravity = arcGravity; owner = projectileOwner; explosive = explosion; }
    private void Update()
    {
        lifetime -= Time.deltaTime; if (lifetime <= 0) { if (explosive) Explode(); else Destroy(gameObject); return; }
        direction += Vector2.down * gravity * Time.deltaTime; direction.Normalize(); float distance = speed * Time.deltaTime;
        foreach (RaycastHit2D hit in Physics2D.CircleCastAll(transform.position, radius, direction, distance))
        { if (!hit.collider || (owner && hit.collider.transform.IsChildOf(owner))) continue; PlayerHealthFunctionality player = hit.collider.GetComponentInParent<PlayerHealthFunctionality>(); if (player) { player.TakeDamage(damage); if (explosive) Explode(); else Destroy(gameObject); return; } }
        transform.position += (Vector3)(direction * distance);
    }
    private void Explode()
    { foreach (Collider2D hit in Physics2D.OverlapCircleAll(transform.position, 1.35f)) { PlayerHealthFunctionality player = hit.GetComponentInParent<PlayerHealthFunctionality>(); if (player) player.TakeDamage(damage); } Destroy(gameObject); }
}
