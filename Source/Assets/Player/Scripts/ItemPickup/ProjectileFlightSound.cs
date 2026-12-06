using System.Collections.Generic;
using UnityEngine;

/// <summary>One quiet flight accent per release cluster, never a loop on every projectile.</summary>
[DisallowMultipleComponent]
public sealed class ProjectileFlightSound : MonoBehaviour
{
    [SerializeField] private AudioClip flight;
    [SerializeField, Range(0, 1)] private float volume = .035f;
    [SerializeField, Min(0)] private float startTime;
    [SerializeField, Min(.05f)] private float duration = .55f;
    [SerializeField, Range(0, .1f)] private float pitchVariation = .025f;
    [SerializeField, Min(0)] private float releaseClusterSpacing = .065f;
    private static readonly Dictionary<(AudioClip, GameAudioBus), double> Last = new();
    private static readonly System.Random Random = new();
    private GameAudio.Handle voice;
    private bool started;
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatic() => Last.Clear();
    public void Configure(AudioClip clip, float gain, float offset, float seconds)
    {
        if (started) return;
        flight = clip; volume = Mathf.Clamp01(gain);
        startTime = Mathf.Max(0, offset); duration = Mathf.Max(.05f, seconds);
    }
    public void Begin(Component owner)
    {
        if (started || !flight || !owner) return; started = true;
        var bus = owner.GetComponent<PlayerMovement>() ? GameAudioBus.PlayerProjectile : GameAudioBus.WorldProjectile;
        var key = (flight, bus);
        if (Last.TryGetValue(key, out double previous) && Time.unscaledTimeAsDouble - previous < releaseClusterSpacing) return;
        Last[key] = Time.unscaledTimeAsDouble;
        float pitch = 1 + ((float)Random.NextDouble() * 2 - 1) * pitchVariation;
        voice = GameAudio.PlaySynced(owner, flight, bus, transform.position, volume, duration, startTime, pitch, transform, bus == GameAudioBus.PlayerProjectile ? 110 : 175);
    }
    public void End() => voice.Stop(.06f);
    private void OnDestroy() => End();
}
