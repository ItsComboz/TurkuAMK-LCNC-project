using UnityEngine;

namespace HorsingAround.Networking
{
    /// <summary>Authored flight velocity, including the first frame before physics has advanced.</summary>
    public interface INetworkMotionSource
    {
        Vector2 NetworkVelocity { get; }
    }
}
