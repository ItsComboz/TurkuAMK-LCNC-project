using UnityEngine;

[DisallowMultipleComponent]
public sealed class ConcreteDefenderWallHealth : MonoBehaviour, IItemDamageable
{
    [SerializeField, Min(1)] private int maxHealth = 25;

    public int CurrentHealth { get; private set; }
    public bool IsAlive => CurrentHealth > 0;

    private void Awake()
    {
        maxHealth = Mathf.Max(1, maxHealth);
        CurrentHealth = maxHealth;
    }

    public int TakeItemDamage(int damage, Vector2 hitOrigin, bool applyKnockback = true)
    {
        if (damage <= 0 || !IsAlive)
        {
            return 0;
        }

        int damageDealt = Mathf.Min(damage, CurrentHealth);
        CurrentHealth -= damageDealt;
        if (CurrentHealth == 0)
        {
            Destroy(gameObject);
        }

        return damageDealt;
    }
}
