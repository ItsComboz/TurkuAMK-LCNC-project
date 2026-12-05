using System.Collections.Generic;
using UnityEngine;

[DisallowMultipleComponent]
public class MovementSlowdown : MonoBehaviour
{
    private readonly Dictionary<MonoBehaviour, float> slowdowns =
        new Dictionary<MonoBehaviour, float>();

    public float SpeedMultiplier { get; private set; } = 1f;

    public void ApplySlowdown(MonoBehaviour source, float speedMultiplier)
    {
        var network = HorsingAround.Networking.NetworkManager.Instance;
        if (network && network.ForwardSlowdown(this, source, speedMultiplier, true)) return;
        if (source == null)
        {
            return;
        }

        slowdowns[source] = Mathf.Clamp01(speedMultiplier);
        RecalculateSpeedMultiplier();
    }

    public void RemoveSlowdown(MonoBehaviour source)
    {
        var network = HorsingAround.Networking.NetworkManager.Instance;
        if (network && network.ForwardSlowdown(this, source, 1, false)) return;
        if (source != null && slowdowns.Remove(source))
        {
            RecalculateSpeedMultiplier();
        }
    }

    private void RecalculateSpeedMultiplier()
    {
        SpeedMultiplier = 1f;
        foreach (float multiplier in slowdowns.Values)
        {
            SpeedMultiplier = Mathf.Min(SpeedMultiplier, multiplier);
        }
    }
}
