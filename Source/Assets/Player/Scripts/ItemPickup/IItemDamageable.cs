using UnityEngine;

/// <summary>Implement on enemy health components to support item and projectile damage effects.</summary>
public interface IItemDamageable
{
    bool IsAlive { get; }
    int TakeItemDamage(int damage, Vector2 hitOrigin, bool applyKnockback = true);
}

public static class ItemDamageableUtility
{
    public static bool TryGet(Collider2D collider, out IItemDamageable damageable, out Component damageableComponent)
    {
        Transform current = collider != null ? collider.transform : null;
        while (current != null)
        {
            MonoBehaviour[] behaviours = current.GetComponents<MonoBehaviour>();
            foreach (MonoBehaviour behaviour in behaviours)
            {
                if (behaviour is IItemDamageable foundDamageable)
                {
                    damageable = foundDamageable;
                    damageableComponent = behaviour;
                    return true;
                }
            }

            current = current.parent;
        }

        damageable = null;
        damageableComponent = null;
        return false;
    }
}
