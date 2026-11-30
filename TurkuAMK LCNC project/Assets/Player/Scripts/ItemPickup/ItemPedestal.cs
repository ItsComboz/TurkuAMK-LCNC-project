using UnityEngine;

[DisallowMultipleComponent]
public sealed class ItemPedestal : MonoBehaviour
{
    [SerializeField] private ItemPoolDefinition itemPool;
    [SerializeField] private Vector3 itemLocalOffset = new Vector3(0f, 0.65f, 0f);
    [SerializeField, Min(0f)] private float itemBobHeight = 0.1f;
    [SerializeField, Min(0f)] private float itemBobFrequency = 1f;

    public bool HasCollectedItem { get; private set; }

    private Transform spawnedItem;
    private ItemPickup observedPickup;
    private Vector3 spawnedItemBaseLocalPosition;

    /// <summary>Call while the pedestal is inactive, before Awake rolls its item.</summary>
    public void ConfigurePoolBeforeSpawn(ItemPoolDefinition pool)
    {
        if (spawnedItem) return;
        itemPool = pool;
    }

    private void Awake()
    {
        if (itemPool == null)
        {
            Debug.LogError("Assign an item pool to this pedestal.", this);
            return;
        }

        if (!ItemPoolRunState.TryRoll(itemPool, out GameObject itemPrefab))
        {
            return;
        }

        spawnedItem = Instantiate(
            itemPrefab,
            transform.TransformPoint(itemLocalOffset),
            transform.rotation,
            transform).transform;
        spawnedItemBaseLocalPosition = spawnedItem.localPosition;
        observedPickup = spawnedItem.GetComponent<ItemPickup>();
        if (observedPickup) observedPickup.Collected += OnItemCollected;
    }

    private void OnItemCollected(ItemPickup item) => HasCollectedItem = true;

    private void OnDestroy()
    {
        if (observedPickup) observedPickup.Collected -= OnItemCollected;
    }

    private void Update()
    {
        if (spawnedItem == null || itemBobHeight <= 0f || itemBobFrequency <= 0f)
        {
            return;
        }

        Vector3 localPosition = spawnedItemBaseLocalPosition;
        localPosition.y += Mathf.Sin(Time.time * itemBobFrequency * Mathf.PI * 2f) * itemBobHeight;
        spawnedItem.localPosition = localPosition;
    }
}
