using UnityEngine;

[DisallowMultipleComponent]
public sealed class ItemPreviewProximity : MonoBehaviour
{
    private ItemPickup itemPickup;

    public void Initialize(ItemPickup pickup)
    {
        itemPickup = pickup;
    }

    private void OnTriggerEnter2D(Collider2D other)
    {
        ItemSystem player = other.GetComponentInParent<ItemSystem>();
        if (player != null && itemPickup != null)
        {
            itemPickup.RegisterPreviewPlayer(player, true);
        }
    }

    private void OnTriggerExit2D(Collider2D other)
    {
        ItemSystem player = other.GetComponentInParent<ItemSystem>();
        if (player != null && itemPickup != null)
        {
            itemPickup.RegisterPreviewPlayer(player, false);
        }
    }
}
