using UnityEngine;

namespace HorsingAround.Networking
{
    /// <summary>Keeps early network receive and late animation capture on separate phases.</summary>
    [DefaultExecutionOrder(30000), DisallowMultipleComponent]
    public sealed class NetworkReplicationTick : MonoBehaviour
    {
        private NetworkManager manager;
        private void Awake() => manager = GetComponent<NetworkManager>();
        private void LateUpdate() { if (manager) manager.PublishFrame(); }
    }
}
