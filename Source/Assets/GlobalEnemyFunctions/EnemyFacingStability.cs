using UnityEngine;

/// <summary>Confirm a compass view over time instead of flickering at direction boundaries.</summary>
public sealed class EnemyFacingStability
{
    private int candidate = -1;
    private float candidateSince;
    private float lastSample = float.NegativeInfinity;

    public void Reset() => candidate = -1;

    public bool Confirm(int current, int requested, float confirmationTime, bool force = false)
    {
        if (force || confirmationTime <= 0) { Reset(); return true; }
        if (current == requested) { Reset(); return false; }
        if (candidate != requested || Time.time-lastSample > Mathf.Max(.12f, Time.deltaTime*2.5f))
        {
            candidate = requested;
            candidateSince = Time.time;
        }
        lastSample = Time.time;
        return Time.time-candidateSince >= confirmationTime;
    }
}
