using UnityEngine;
using Unity.WebRTC;

public class p2p : MonoBehaviour
{
    private RTCPeerConnection connection;

    void Start()
    {
        connection = new RTCPeerConnection();
    }

    void OnDestroy()
    {
        connection?.Close();
        connection?.Dispose();
    }
}
