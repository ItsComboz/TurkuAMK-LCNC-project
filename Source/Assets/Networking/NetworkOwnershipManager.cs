using UnityEngine;

namespace HorsingAround.Networking
{
    [DisallowMultipleComponent]
    public sealed class NetworkOwnershipManager : MonoBehaviour
    {
        [Tooltip("Keep disabled until measurements justify migration and full AI state adapters are installed.")]
        [SerializeField] private bool dynamicOwnershipEnabled;
        [SerializeField, Min(.5f)] private float ownershipConfirmationSeconds = 2;
        [SerializeField, Min(.1f)] private float closerByWorldUnits = 2;
        public bool DynamicOwnershipEnabled => dynamicOwnershipEnabled;
        public bool CanTransfer(NetworkEntity entity) => dynamicOwnershipEnabled && NetworkManager.Instance
            && NetworkManager.Instance.IsHost && entity && entity.State.Target.Kind == NetworkTargetKind.Enemy
            && !entity.State.Boss && entity.State.Alive && entity.SupportsOwnershipTransfer;
        // No proximity-only toggling of MonoBehaviours: that would restart
        // attacks and lose pending damage/status timers. The replica store
        // already fences ownership versions; complete AI adapters must opt in.
    }
}
