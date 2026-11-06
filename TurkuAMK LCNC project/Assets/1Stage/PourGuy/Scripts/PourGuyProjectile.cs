using System.Collections.Generic;
using UnityEngine;

public class PourGuyProjectile : MonoBehaviour
{
    private Vector2 startPosition;
    private Vector2 landingPosition;
    private float flightTime;
    private float throwHeight;
    private int damage;
    private float impactRadius;
    private float puddleDuration;
    private float puddleRadius;
    private float movementSpeedMultiplier;
    private Sprite puddleSprite;
    private int sortingLayerId;
    private int sortingOrder;
    private float elapsedFlightTime;

    public void Initialize(
        Vector2 destination,
        float duration,
        float height,
        int projectileDamage,
        float damageRadius,
        float puddleLifetime,
        float puddleSize,
        float speedMultiplier,
        Sprite puddleSprite,
        int projectileSortingLayerId,
        int projectileSortingOrder)
    {
        startPosition = transform.position;
        landingPosition = destination;
        flightTime = Mathf.Max(0.01f, duration);
        throwHeight = height;
        damage = projectileDamage;
        impactRadius = damageRadius;
        puddleDuration = puddleLifetime;
        puddleRadius = puddleSize;
        movementSpeedMultiplier = speedMultiplier;
        this.puddleSprite = puddleSprite;
        sortingLayerId = projectileSortingLayerId;
        sortingOrder = projectileSortingOrder;
    }

    private void Update()
    {
        elapsedFlightTime += Time.deltaTime;
        float progress = Mathf.Clamp01(elapsedFlightTime / flightTime);
        Vector2 position = Vector2.Lerp(startPosition, landingPosition, progress);
        position.y += Mathf.Sin(progress * Mathf.PI) * throwHeight;
        transform.position = position;

        if (progress >= 1f)
        {
            Land();
        }
    }

    private void Land()
    {
        Collider2D[] overlappingColliders =
            Physics2D.OverlapCircleAll(landingPosition, impactRadius);
        var damagedPlayers = new HashSet<PlayerHealthFunctionality>();

        foreach (Collider2D overlappingCollider in overlappingColliders)
        {
            PlayerHealthFunctionality playerHealth =
                overlappingCollider.GetComponentInParent<PlayerHealthFunctionality>();
            if (playerHealth != null
                && playerHealth.CompareTag("Player")
                && damagedPlayers.Add(playerHealth))
            {
                playerHealth.TakeDamage(damage);
            }
        }

        CreatePuddle();
        Destroy(gameObject);
    }

    private void CreatePuddle()
    {
        GameObject puddleObject = new GameObject("Pour Guy Puddle");
        puddleObject.transform.position = landingPosition;
        // Radius is in world units, independent of the imported sprite's PPU.
        float diameter = Mathf.Max(.01f, puddleRadius * 2);
        puddleObject.transform.localScale = new Vector3(diameter / Mathf.Max(.01f, puddleSprite.bounds.size.x),
            diameter / Mathf.Max(.01f, puddleSprite.bounds.size.y), 1);

        SpriteRenderer puddleRenderer = puddleObject.AddComponent<SpriteRenderer>();
        puddleRenderer.sprite = puddleSprite;
        puddleRenderer.sortingLayerID = sortingLayerId;
        puddleRenderer.sortingOrder = 10;

        int physicsShapeCount = puddleSprite.GetPhysicsShapeCount();
        if (physicsShapeCount == 0)
        {
            Debug.LogError("The puddle sprite needs a physics shape to create its hitbox.", puddleSprite);
            Destroy(puddleObject);
            return;
        }

        PolygonCollider2D puddleCollider = puddleObject.AddComponent<PolygonCollider2D>();
        puddleCollider.isTrigger = true;
        puddleCollider.pathCount = physicsShapeCount;

        var physicsShape = new List<Vector2>();
        for (int i = 0; i < physicsShapeCount; i++)
        {
            physicsShape.Clear();
            puddleSprite.GetPhysicsShape(i, physicsShape);
            puddleCollider.SetPath(i, physicsShape);
        }

        PourGuyPuddle puddle = puddleObject.AddComponent<PourGuyPuddle>();
        puddle.Initialize(puddleDuration, movementSpeedMultiplier);
    }
}
