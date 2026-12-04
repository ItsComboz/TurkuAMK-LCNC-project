using System;
using UnityEngine;

/// <summary>Relative pose timing without changing a gameplay action's duration.</summary>
public static class ActorPoseTiming
{
    public static int Index(float progress, int count, float[] weights = null) =>
        RangeIndex(progress, weights, 0, count);

    public static int RangeIndex(float progress, float[] weights, int begin, int end)
    {
        int count = end - begin;
        if (count <= 1) return begin;
        progress = float.IsNaN(progress) ? 0 : Mathf.Clamp01(progress);
        if (!TryTotal(weights, begin, end, out double total))
            return begin + Mathf.Min(count - 1, Mathf.FloorToInt(progress * count));
        double position = progress * total;
        for (int i = begin; i < end - 1; i++)
        {
            if (position < weights[i]) return i;
            position -= weights[i];
        }
        return end - 1;
    }

    public static float PhaseAtPose(int pose, int count, float[] weights)
    {
        if (count <= 0) return 0;
        pose = Mathf.Clamp(pose, 0, count - 1);
        if (!TryTotal(weights, 0, count, out double total)) return (pose + .5f) / count;
        double position = weights[pose] * .5;
        for (int i = 0; i < pose; i++) position += weights[i];
        return (float)(position / total);
    }

    private static bool TryTotal(float[] weights, int begin, int end, out double total)
    {
        total = 0;
        if (weights == null || begin < 0 || end > weights.Length) return false;
        for (int i = begin; i < end; i++)
        {
            float value = weights[i];
            if (value <= 0 || float.IsNaN(value) || float.IsInfinity(value)) return false;
            total += value;
        }
        return total > 0;
    }
}

/// <summary>A shared stride phase survives turns, short stops and reverse walking.</summary>
public sealed class ActorStridePlayback
{
    [Serializable]
    public sealed class Settings
    {
        [Tooltip("World speed at the configured walk frame rate.")]
        [Min(.01f)] public float referenceSpeed = 2;
        [Tooltip("Reference poses per complete stride. Directions with extra poses retain the same stride duration.")]
        [Min(1)] public int referencePoseCount = 4;
        [Range(0, .2f)] public float stopSettleDuration = .06f;
        [Min(.01f)] public float restartDelay = .18f;
        [Range(1, 3)] public float maximumSpeedMultiplier = 1.6f;
    }

    public float Phase { get; private set; }
    private bool wasMoving;
    private float stoppedAt = float.NegativeInfinity;
    private int stoppedPose;

    public void Reset()
    {
        Phase = 0;
        wasMoving = false;
        stoppedAt = float.NegativeInfinity;
    }

    public int Sample(bool moving, float speedMultiplier, float framesPerSecond, float deltaTime,
        float now, int count, float[] weights, int[] plants, Settings settings, bool reverse = false)
    {
        if (count <= 0) { Reset(); return -1; }
        int sign = reverse ? -1 : 1;
        float resetDelay = Mathf.Max(.01f, settings.restartDelay);
        int selected;
        if (moving)
        {
            if (!wasMoving && now - stoppedAt >= resetDelay)
                Phase = ActorPoseTiming.PhaseAtPose(Plant(0, count, plants, sign), count, weights);
            selected = ActorPoseTiming.Index(Phase, count, weights);
            float cadence = Mathf.Max(0, framesPerSecond) / Mathf.Max(1, settings.referencePoseCount);
            Phase = Mathf.Repeat(Phase + sign * Mathf.Max(0, deltaTime) * cadence * Mathf.Max(0, speedMultiplier), 1);
        }
        else
        {
            if (wasMoving)
            {
                stoppedAt = now;
                stoppedPose = Plant(ActorPoseTiming.Index(Phase, count, weights), count, plants, sign);
                Phase = ActorPoseTiming.PhaseAtPose(stoppedPose, count, weights);
            }
            // A stationary actor may turn into a direction with a different
            // pose count. Resolve the plant in that view before indexing it.
            if (now - stoppedAt < resetDelay)
            {
                stoppedPose = Plant(ActorPoseTiming.Index(Phase, count, weights), count, plants, sign);
                Phase = ActorPoseTiming.PhaseAtPose(stoppedPose, count, weights);
            }
            selected = now - stoppedAt < Mathf.Max(0, settings.stopSettleDuration) ? stoppedPose : -1;
            if (now - stoppedAt >= resetDelay) Phase = 0;
        }
        wasMoving = moving;
        return selected;
    }

    private static int Plant(int pose, int count, int[] plants, int sign)
    {
        if (plants == null || plants.Length == 0) return 0;
        for (int step = 0; step < count; step++)
        {
            int candidate = (pose + step * sign + count) % count;
            if (Array.IndexOf(plants, candidate) >= 0) return candidate;
        }
        return 0;
    }
}
