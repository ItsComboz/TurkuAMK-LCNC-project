using UnityEngine;

public sealed class ConcreteMortarShell : MonoBehaviour
{
    private Vector2 launchPosition;
    private Vector2 targetPosition;
    private float flightDuration;
    private float arcHeight;
    private float elapsed;
    private GameObject fragmentPrefab;
    private int fragmentCount;
    private float scatterRadius;
    private float fragmentFlightDuration;
    private float fragmentArcHeight;
    private float impactDamage;
    private float impactRadius;
    private GameObject slowPuddlePrefab;
    private float puddleLifetime;
    private float puddleRadius;
    private bool initialized;
    private bool burst;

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
        Vector2 destination,
        float duration,
        float shellHeight,
        GameObject fragments,
        int numberOfFragments,
        float fragmentScatterRadius,
        float fragmentDuration,
        float fragmentHeight,
        float damage,
        float damageRadius,
        GameObject puddlePrefab,
        float puddleDuration,
        float slowRadius)
    {
        if (duration <= 0 || !fragments || numberOfFragments <= 0)
        {
            Debug.LogError("Mortar shell requires a positive flight duration and a fragment prefab/count.", this);
            Destroy(gameObject);
            return;
        }

        launchPosition = start;
        targetPosition = destination;
        flightDuration = duration;
        arcHeight = Mathf.Max(0, shellHeight);
        fragmentPrefab = fragments;
        fragmentCount = numberOfFragments;
        scatterRadius = Mathf.Max(0, fragmentScatterRadius);
        fragmentFlightDuration = Mathf.Max(.1f, fragmentDuration);
        fragmentArcHeight = Mathf.Max(0, fragmentHeight);
        impactDamage = Mathf.Max(0, damage);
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
        if (!initialized || burst)
        {
            return;
        }

        elapsed += Time.deltaTime;
        float progress = Mathf.Clamp01(elapsed / flightDuration);
        Vector2 position = Vector2.Lerp(launchPosition, targetPosition, progress);
        position.y += 4f * arcHeight * progress * (1f - progress);
        transform.position = position;

        if (progress >= 1f)
        {
            Burst();
        }
    }

    private void Burst()
    {
        if (burst)
        {
            return;
        }

        burst = true;
        for (int i = 0; i < fragmentCount; i++)
        {
            Vector2 scatter = Random.insideUnitCircle * scatterRadius;
            Vector2 landingPosition = targetPosition + scatter;
            GameObject fragmentObject = Instantiate(
                fragmentPrefab,
                transform.position,
                fragmentPrefab.transform.rotation);
            ConcreteMortarFragment fragment = fragmentObject.GetComponent<ConcreteMortarFragment>();
            if (!fragment)
            {
                fragment = fragmentObject.AddComponent<ConcreteMortarFragment>();
            }

            fragment.Launch(
                transform.position,
                landingPosition,
                fragmentFlightDuration * Random.Range(.8f, 1.2f),
                fragmentArcHeight,
                impactDamage,
                impactRadius,
                slowPuddlePrefab,
                puddleLifetime,
                puddleRadius);
        }

        Destroy(gameObject);
    }
}
