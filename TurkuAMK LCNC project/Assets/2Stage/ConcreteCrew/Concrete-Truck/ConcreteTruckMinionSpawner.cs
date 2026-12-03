using UnityEngine;

[DisallowMultipleComponent]
public sealed class ConcreteTruckMinionSpawner : MonoBehaviour
{
    private const int MinionSlotCount = 4;

    [SerializeField] private GameObject minionPrefab;
    [SerializeField] private GameObject concreteMixerPrefab;
    [SerializeField] private GameObject concreteDefenderPrefab;
    [SerializeField, Min(.1f)] private float spawnRadius = 7f;
    [SerializeField, Range(0, 89)] private float spawnAngleVariation = 60f;
    [SerializeField, Min(0)] private float defenderMixerClearance = 1f;

    private readonly GameObject[] minionSlots = new GameObject[MinionSlotCount];
    private bool loggedMissingPrefab;
    private bool loggedMissingMinionHealth;

    public int ActiveMinionCount
    {
        get
        {
            int count = 0;
            for (int i = 0; i < minionSlots.Length; i++)
            {
                if (minionSlots[i])
                {
                    count++;
                }
            }
            return count;
        }
    }

    public bool TrySpawnMinion()
    {
        int availableSlot = FindAvailableSlot();
        if (availableSlot < 0)
        {
            return false;
        }

        GameObject prefabToSpawn = !HasActiveConcreteMixer()
            ? concreteMixerPrefab
            : !HasActiveConcreteDefender()
                ? concreteDefenderPrefab
                : minionPrefab;
        if (!prefabToSpawn)
        {
            if (!loggedMissingPrefab)
            {
                Debug.LogError(
                    "Assign Concrete Mixer, Concrete Defender, and Trowel Maniac prefabs to ConcreteTruckMinionSpawner.",
                    this);
                loggedMissingPrefab = true;
            }
            return false;
        }

        Vector2 awayFromPlayer = GetDirectionAwayFromNearestPlayer();
        float angleVariation = Random.Range(-spawnAngleVariation, spawnAngleVariation);
        Vector2 spawnDirection = Quaternion.Euler(0, 0, angleVariation) * awayFromPlayer;
        Vector3 spawnPosition = transform.position + (Vector3)(spawnDirection * spawnRadius);
        if (prefabToSpawn.GetComponent<ConcreteDefenderMovement>())
        {
            spawnPosition = GetDefenderSpawnPosition(spawnPosition);
        }

        minionSlots[availableSlot] = Instantiate(
            prefabToSpawn,
            spawnPosition,
            prefabToSpawn.transform.rotation);
        return true;
    }

    private Vector3 GetDefenderSpawnPosition(Vector3 proposedPosition)
    {
        GameObject mixerObject = FindSpawnedMixer();
        if (!mixerObject)
        {
            return proposedPosition;
        }

        Collider2D mixerCollider = mixerObject.GetComponent<BoxCollider2D>();
        if (!mixerCollider)
        {
            mixerCollider = mixerObject.GetComponent<Collider2D>();
        }
        CircleCollider2D defenderCollider = concreteDefenderPrefab.GetComponent<CircleCollider2D>();
        if (!mixerCollider || !defenderCollider || mixerCollider.bounds.size.sqrMagnitude < .0001f)
        {
            return proposedPosition;
        }

        Bounds mixerBounds = mixerCollider.bounds;
        Vector2 direction = (Vector2)proposedPosition - (Vector2)mixerBounds.center;
        if (direction.sqrMagnitude < .0001f)
        {
            direction = GetDirectionAwayFromNearestPlayer();
        }
        direction.Normalize();

        float mixerExtentAlongDirection =
            Mathf.Abs(direction.x) * mixerBounds.extents.x
            + Mathf.Abs(direction.y) * mixerBounds.extents.y;
        float defenderRadius = defenderCollider.radius * Mathf.Max(
            Mathf.Abs(concreteDefenderPrefab.transform.lossyScale.x),
            Mathf.Abs(concreteDefenderPrefab.transform.lossyScale.y));
        float minimumDistance = mixerExtentAlongDirection + defenderRadius + defenderMixerClearance;
        float proposedDistance = Vector2.Dot(
            (Vector2)proposedPosition - (Vector2)mixerBounds.center,
            direction);
        float spawnDistance = Mathf.Max(proposedDistance, minimumDistance);
        return (Vector2)mixerBounds.center + direction * spawnDistance;
    }

    private GameObject FindSpawnedMixer()
    {
        for (int i = 0; i < minionSlots.Length; i++)
        {
            GameObject minion = minionSlots[i];
            if (minion && minion.GetComponent<ConcreteMixerCannon>())
            {
                return minion;
            }
        }

        return null;
    }

    private Vector2 GetDirectionAwayFromNearestPlayer()
    {
        GameObject[] players = GameObject.FindGameObjectsWithTag("Player");
        Transform nearestPlayer = null;
        float nearestDistance = float.PositiveInfinity;
        foreach (GameObject player in players)
        {
            PlayerHealthFunctionality health = player.GetComponent<PlayerHealthFunctionality>();
            if (health && health.CurrentHealth <= 0)
            {
                continue;
            }

            float distance = (player.transform.position - transform.position).sqrMagnitude;
            if (distance < nearestDistance)
            {
                nearestDistance = distance;
                nearestPlayer = player.transform;
            }
        }

        if (!nearestPlayer)
        {
            Vector2 randomDirection = Random.insideUnitCircle;
            return randomDirection.sqrMagnitude > .0001f ? randomDirection.normalized : Vector2.right;
        }

        Vector2 awayDirection = (Vector2)transform.position - (Vector2)nearestPlayer.position;
        return awayDirection.sqrMagnitude > .0001f ? awayDirection.normalized : Vector2.right;
    }

    private bool HasActiveConcreteMixer()
    {
        for (int i = 0; i < minionSlots.Length; i++)
        {
            GameObject minion = minionSlots[i];
            if (minion && minion.GetComponent<ConcreteMixerCannon>())
            {
                return true;
            }
        }

        return false;
    }

    private bool HasActiveConcreteDefender()
    {
        for (int i = 0; i < minionSlots.Length; i++)
        {
            GameObject minion = minionSlots[i];
            if (minion && minion.GetComponent<ConcreteDefenderMovement>())
            {
                return true;
            }
        }

        return false;
    }

    public bool IsSpawnedMinion(Collider2D other)
    {
        if (!other)
        {
            return false;
        }

        for (int i = 0; i < minionSlots.Length; i++)
        {
            GameObject minion = minionSlots[i];
            if (minion && (other.transform == minion.transform || other.transform.IsChildOf(minion.transform)))
            {
                return true;
            }
        }

        return false;
    }

    public bool DamageSpawnedMinion(
        Collider2D other,
        int damage,
        Vector2 hitOrigin,
        float knockbackSpeed)
    {
        if (!other)
        {
            return false;
        }

        for (int i = 0; i < minionSlots.Length; i++)
        {
            GameObject minion = minionSlots[i];
            if (!minion || (other.transform != minion.transform && !other.transform.IsChildOf(minion.transform)))
            {
                continue;
            }

            TrowelManiacHealth health = minion.GetComponent<TrowelManiacHealth>();
            if (!health)
            {
                if (!loggedMissingMinionHealth)
                {
                    Debug.LogError(
                        "A spawned minion is missing TrowelManiacHealth; truck contact cannot damage it.",
                        minion);
                    loggedMissingMinionHealth = true;
                }
                return true;
            }

            bool wasAlive = health.IsAlive;
            if (wasAlive)
            {
                health.TakeDamage(damage, hitOrigin, knockbackSpeed);
            }

            ConcreteDefenderMovement defender = minion.GetComponent<ConcreteDefenderMovement>();
            ConcreteMixerCannon mixer = minion.GetComponent<ConcreteMixerCannon>();
            if (health.IsAlive)
            {
                Vector2 knockbackDirection = (Vector2)minion.transform.position - hitOrigin;
                if (defender)
                {
                    defender.Knockback(knockbackDirection, knockbackSpeed);
                }
                if (mixer)
                {
                    mixer.Knockback(knockbackDirection, knockbackSpeed);
                }
            }
            else if (wasAlive)
            {
                if (defender)
                {
                    defender.enabled = false;
                }
                if (mixer)
                {
                    mixer.enabled = false;
                }
            }

            return true;
        }

        return false;
    }

    private int FindAvailableSlot()
    {
        for (int i = 0; i < minionSlots.Length; i++)
        {
            if (!minionSlots[i])
            {
                minionSlots[i] = null;
                return i;
            }
        }

        return -1;
    }
}
