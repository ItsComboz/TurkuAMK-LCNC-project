using UnityEngine;

public static class ConcreteDefenderWallAvoidance
{
    private static readonly RaycastHit2D[] Hits = new RaycastHit2D[32];

    public static Vector2 GetSafeDisplacement(Rigidbody2D body, Vector2 displacement, float skin = .02f)
    {
        if (!body || displacement.sqrMagnitude < .000001f)
        {
            return displacement;
        }

        float distance = displacement.magnitude;
        Vector2 direction = displacement / distance;
        ContactFilter2D filter = new ContactFilter2D { useTriggers = false };
        filter.SetLayerMask(~0);
        int hitCount = body.Cast(direction, filter, Hits, distance);
        RaycastHit2D nearestWallHit = default;
        float nearestDistance = float.PositiveInfinity;

        for (int i = 0; i < hitCount; i++)
        {
            RaycastHit2D hit = Hits[i];
            if (!hit.collider
                || !hit.collider.GetComponentInParent<ConcreteDefenderWallHealth>()
                || Vector2.Dot(direction, hit.normal) >= -.0001f
                || hit.distance >= nearestDistance)
            {
                continue;
            }

            nearestWallHit = hit;
            nearestDistance = hit.distance;
        }

        if (!nearestWallHit.collider)
        {
            return displacement;
        }

        float allowedDistance = Mathf.Max(0, nearestWallHit.distance - Mathf.Max(0, skin));
        Vector2 safeMovement = direction * allowedDistance;
        Vector2 remainingMovement = displacement - safeMovement;
        float intoWall = Vector2.Dot(remainingMovement, nearestWallHit.normal);
        if (intoWall < 0)
        {
            remainingMovement -= nearestWallHit.normal * intoWall;
        }

        return safeMovement + remainingMovement;
    }
}
