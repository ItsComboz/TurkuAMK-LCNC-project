using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(fileName = "ItemPoolDefinition", menuName = "Items/Item Pool Definition")]
public sealed class ItemPoolDefinition : ScriptableObject
{
    [Header("Rarity drop rates (used as weights and normalized if they do not total 100%)")]
    [SerializeField, Range(0f, 100f)] private float commonDropRatePercent = 70f;
    [SerializeField, Range(0f, 100f)] private float rareDropRatePercent = 25f;
    [SerializeField, Range(0f, 100f)] private float legendaryDropRatePercent = 5f;

    [Header("Unique items for this run")]
    [SerializeField] private List<GameObject> commonItems = new List<GameObject>();
    [SerializeField] private List<GameObject> rareItems = new List<GameObject>();
    [SerializeField] private List<GameObject> legendaryItems = new List<GameObject>();

    [Header("Repeatable fallback when all unique items have been shown")]
    [SerializeField] private GameObject defaultItem;

    internal float CommonDropRatePercent => commonDropRatePercent;
    internal float RareDropRatePercent => rareDropRatePercent;
    internal float LegendaryDropRatePercent => legendaryDropRatePercent;
    internal List<GameObject> CommonItems => commonItems;
    internal List<GameObject> RareItems => rareItems;
    internal List<GameObject> LegendaryItems => legendaryItems;
    internal GameObject DefaultItem => defaultItem;
}

public static class ItemPoolRunState
{
    private static readonly Dictionary<ItemPoolDefinition, HashSet<GameObject>> shownItems =
        new Dictionary<ItemPoolDefinition, HashSet<GameObject>>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetForPlaySession()
    {
        shownItems.Clear();
    }

    public static void BeginNewRun()
    {
        shownItems.Clear();
    }

    public static bool TryRoll(ItemPoolDefinition definition, out GameObject itemPrefab)
    {
        itemPrefab = null;
        if (definition == null)
        {
            Debug.LogError("Cannot roll an item without an ItemPoolDefinition.");
            return false;
        }

        float[] dropRates =
        {
            definition.CommonDropRatePercent,
            definition.RareDropRatePercent,
            definition.LegendaryDropRatePercent
        };
        float totalDropRate = 0f;
        foreach (float rate in dropRates)
        {
            if (rate < 0f || float.IsNaN(rate) || float.IsInfinity(rate))
            {
                Debug.LogError("Item pool drop rates must be finite and non-negative.", definition);
                return TryUseDefault(definition, out itemPrefab);
            }

            totalDropRate += rate;
        }

        if (totalDropRate <= 0f || float.IsNaN(totalDropRate) || float.IsInfinity(totalDropRate))
        {
            Debug.LogError("At least one item pool drop rate must be greater than zero.", definition);
            return TryUseDefault(definition, out itemPrefab);
        }

        if (!shownItems.TryGetValue(definition, out HashSet<GameObject> shown))
        {
            shown = new HashSet<GameObject>();
            shownItems.Add(definition, shown);
        }

        List<GameObject>[] available =
        {
            GetAvailableItems(definition.CommonItems, shown, definition),
            GetAvailableItems(definition.RareItems, shown, definition),
            GetAvailableItems(definition.LegendaryItems, shown, definition)
        };

        int selectedTier = RollTier(dropRates, null);
        if (available[selectedTier].Count == 0)
        {
            bool[] otherAvailableTiers = new bool[available.Length];
            for (int i = 0; i < available.Length; i++)
            {
                otherAvailableTiers[i] = i != selectedTier && available[i].Count > 0;
            }

            selectedTier = RollTier(dropRates, otherAvailableTiers);
        }

        if (selectedTier < 0)
        {
            return TryUseDefault(definition, out itemPrefab);
        }

        List<GameObject> candidates = available[selectedTier];
        itemPrefab = candidates[Random.Range(0, candidates.Count)];
        shown.Add(itemPrefab);
        return true;
    }

    private static List<GameObject> GetAvailableItems(
        List<GameObject> items,
        HashSet<GameObject> shown,
        ItemPoolDefinition definition)
    {
        var available = new List<GameObject>();
        var uniqueItems = new HashSet<GameObject>();
        foreach (GameObject item in items)
        {
            if (item == null)
            {
                continue;
            }

            if (item.GetComponent<ItemPickup>() == null)
            {
                Debug.LogError("Every item pool entry must have an ItemPickup component.", definition);
                continue;
            }

            if (!shown.Contains(item) && uniqueItems.Add(item))
            {
                available.Add(item);
            }
        }

        return available;
    }

    private static int RollTier(float[] dropRates, bool[] allowedTiers)
    {
        float totalWeight = 0f;
        int availableTierCount = 0;
        int onlyTier = -1;
        for (int i = 0; i < dropRates.Length; i++)
        {
            if (allowedTiers != null && !allowedTiers[i])
            {
                continue;
            }

            availableTierCount++;
            onlyTier = i;
            totalWeight += dropRates[i];
        }

        if (availableTierCount == 0)
        {
            return -1;
        }

        if (totalWeight <= 0f)
        {
            int choice = Random.Range(0, availableTierCount);
            for (int i = 0; i < dropRates.Length; i++)
            {
                if (allowedTiers != null && !allowedTiers[i])
                {
                    continue;
                }

                if (choice-- == 0)
                {
                    return i;
                }
            }
        }

        float roll = Random.value * totalWeight;
        for (int i = 0; i < dropRates.Length; i++)
        {
            if (allowedTiers != null && !allowedTiers[i])
            {
                continue;
            }

            if (dropRates[i] > 0f && roll < dropRates[i])
            {
                return i;
            }

            roll -= dropRates[i];
        }

        for (int i = dropRates.Length - 1; i >= 0; i--)
        {
            if ((allowedTiers == null || allowedTiers[i]) && dropRates[i] > 0f)
            {
                return i;
            }
        }

        return onlyTier;
    }

    private static bool TryUseDefault(ItemPoolDefinition definition, out GameObject itemPrefab)
    {
        itemPrefab = definition.DefaultItem;
        if (itemPrefab == null || itemPrefab.GetComponent<ItemPickup>() == null)
        {
            Debug.LogError("The item pool needs a default prefab with an ItemPickup component.", definition);
            itemPrefab = null;
            return false;
        }

        return true;
    }
}
