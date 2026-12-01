using System.Collections.Generic;
using UnityEngine;

/// <summary>Small, once-only release corrections. Projectiles never home after release.</summary>
public static class AttackAimAssist
{
    public static Vector2 LimitCorrection(Vector2 intended, Vector2 desired, float maximumDegrees)
    {
        if (intended.sqrMagnitude < .0001f) return Vector2.zero;
        intended.Normalize();
        if (desired.sqrMagnitude < .0001f || maximumDegrees <= 0) return intended;
        float angle = Mathf.Clamp(Vector2.SignedAngle(intended, desired), -maximumDegrees, maximumDegrees) * Mathf.Deg2Rad;
        return new Vector2(intended.x * Mathf.Cos(angle) - intended.y * Mathf.Sin(angle),
            intended.x * Mathf.Sin(angle) + intended.y * Mathf.Cos(angle));
    }

    public static bool HasLineOfSight(Vector2 origin, Vector2 end, Transform owner, Transform target,
        LayerMask obstacles, List<RaycastHit2D> hits)
    {
        var filter = new ContactFilter2D { useTriggers = false };
        filter.SetLayerMask(obstacles);
        hits.Clear();
        Physics2D.Linecast(origin, end, filter, hits);
        foreach (var hit in hits)
        {
            var other = hit.collider;
            if (!other || other.transform.IsChildOf(owner) || (target && other.transform.IsChildOf(target))) continue;
            if (other.GetComponentInParent<PlayerHealthFunctionality>() || ItemDamageableUtility.TryGet(other, out _, out _)) continue;
            return false;
        }
        return true;
    }
}
