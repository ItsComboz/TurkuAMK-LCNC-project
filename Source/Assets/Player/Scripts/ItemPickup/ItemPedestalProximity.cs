using UnityEngine;

/// <summary>Ground-space pickup sensor; icon animation and the tall hurtbox do not affect reach.</summary>
[DisallowMultipleComponent]
public sealed class ItemPedestalProximity : MonoBehaviour
{
    private ItemPedestal pedestal;
    public void Initialize(ItemPedestal owner) => pedestal = owner;
    private void OnTriggerEnter2D(Collider2D other) { if (pedestal) pedestal.TryCollectNearby(other); }
    private void OnTriggerStay2D(Collider2D other) { if (pedestal) pedestal.TryCollectNearby(other); }
}
