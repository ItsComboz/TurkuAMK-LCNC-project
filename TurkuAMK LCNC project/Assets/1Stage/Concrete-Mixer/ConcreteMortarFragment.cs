using System.Collections.Generic;
using UnityEngine;

public sealed class ConcreteMortarFragment : MonoBehaviour
{
    private static readonly Collider2D[] ImpactColliders = new Collider2D[32];

    private Vector2 launchPosition;
    private Vector2 landingPosition;
    private float flightDuration;
    private float arcHeight;
    private float damage;
    private float impactRadius;
    private GameObject slowPuddlePrefab;
    private float puddleLifetime;
    private float puddleRadius;
    private float elapsed;
    private bool initialized;
    private bool impacted;

    private void Awake()
    {
        Rigidbody2D body = GetComponent<Rigidbody2D>();
        if (body)
        {
            body.simulated = false;
        }

        foreach (Collider2D projectileCollider in GetComponentsInChildren<Collider2D>())
        {
            projectileCollider.enabled = false;
        }
    }

    public void Launch(
        Vector2 start,
        Vector2 landing,
        float duration,
        float projectileArcHeight,
        float impactDamage,
        float damageRadius,
        GameObject puddlePrefab,
        float puddleDuration,
        float slowRadius)
    {
        if (duration <= 0)
        {
            Debug.LogError("Mortar fragment requires a positive flight duration.", this);
            Destroy(gameObject);
            return;
        }

        launchPosition = start;
        landingPosition = landing;
        flightDuration = duration;
        arcHeight = Mathf.Max(0, projectileArcHeight);
        damage = Mathf.Max(0, impactDamage);
        impactRadius = Mathf.Max(0, damageRadius);
        slowPuddlePrefab = puddlePrefab;
        puddleLifetime = Mathf.Max(.1f, puddleDuration);
        puddleRadius = Mathf.Max(.05f, slowRadius);
        elapsed = 0;
        initialized = true;
        transform.position = start;
    }

    private void Update()
    {
        if (!initialized || impacted)
        {
            return;
        }

        elapsed += Time.deltaTime;
        float progress = Mathf.Clamp01(elapsed / flightDuration);
        Vector2 position = Vector2.Lerp(launchPosition, landingPosition, progress);
        position.y += 4f * arcHeight * progress * (1f - progress);
        transform.position = position;

        if (progress >= 1f)
        {
            Impact();
        }
    }

    private void Impact()
    {
        if (impacted)
        {
            return;
        }

        impacted = true;
        transform.position = landingPosition;
        DamagePlayersAtImpact();
        SpawnSlowPuddle();
        Destroy(gameObject);
    }

    private void DamagePlayersAtImpact()
    {
        if (damage <= 0 || impactRadius <= 0)
        {
            return;
        }

        int count = Physics2D.OverlapCircleNonAlloc(landingPosition, impactRadius, ImpactColliders);
        HashSet<PlayerHealthFunctionality> damaged = new HashSet<PlayerHealthFunctionality>();
        for (int i = 0; i < count; i++)
        {
            Collider2D hit = ImpactColliders[i];
            PlayerHealthFunctionality health = hit
                ? hit.GetComponentInParent<PlayerHealthFunctionality>()
                : null;
            if (health && health.CompareTag("Player") && damaged.Add(health))
            {
                health.TakeDamage(Mathf.RoundToInt(damage));
            }
            ImpactColliders[i] = null;
        }
    }

    private void SpawnSlowPuddle()
    {
        if (!slowPuddlePrefab)
        {
            return;
        }

        GameObject puddle = Instantiate(
            slowPuddlePrefab,
            landingPosition,
            slowPuddlePrefab.transform.rotation);
        Collider2D puddleCollider = puddle.GetComponent<Collider2D>();
        if (!puddleCollider)
        {
            CircleCollider2D circle = puddle.AddComponent<CircleCollider2D>();
            puddleCollider = circle;
        }
        puddleCollider.isTrigger = true;
        if (puddleCollider is CircleCollider2D circleCollider)
        {
            float scale = Mathf.Max(.001f, Mathf.Abs(puddle.transform.lossyScale.x));
            circleCollider.radius = puddleRadius / scale;
        }

        if (!puddle.GetComponent<MovementSlow>())
        {
            puddle.AddComponent<MovementSlow>();
        }

        Destroy(puddle, puddleLifetime);
    }
}
