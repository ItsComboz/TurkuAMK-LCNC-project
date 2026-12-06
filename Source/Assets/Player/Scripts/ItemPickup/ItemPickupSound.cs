using System.Collections;
using UnityEngine;

/// <summary>A short local reward accent; outlives the collected pickup, belongs to its stage.</summary>
public sealed class ItemPickupSound : MonoBehaviour
{
    public static float PlaybackDuration(AudioClip clip, float start, float duration)
    {
        if (!clip || duration <= 0) return 0;
        float offset = Mathf.Clamp(start, 0, Mathf.Max(0, clip.length - .01f));
        return Mathf.Min(duration, clip.length - offset);
    }

    public static float Play(AudioClip clip, float volume, float start, float duration)
    {
        if (!clip || volume <= 0) return 0;
        var sound = new GameObject("Item pickup sound").AddComponent<ItemPickupSound>();
        var source = sound.gameObject.AddComponent<AudioSource>();
        source.playOnAwake = false; source.spatialBlend = 0; source.dopplerLevel = 0;
        GameAudio.Route(source, GameAudioBus.Player);
        GameAudio.FocusPlayer(.18f);
        source.clip = clip; source.volume = Mathf.Clamp01(volume);
        source.time = Mathf.Clamp(start, 0, Mathf.Max(0, clip.length - .01f));
        source.Play();
        float seconds = Mathf.Min(duration, clip.length - source.time);
        sound.StartCoroutine(sound.Finish(source, seconds));
        return seconds;
    }

    private IEnumerator Finish(AudioSource source, float duration)
    {
        float volume = source.volume, fade = Mathf.Min(.12f, duration * .25f);
        double started = Time.realtimeSinceStartupAsDouble;
        while (Time.realtimeSinceStartupAsDouble - started < duration)
        {
            float elapsed = (float)(Time.realtimeSinceStartupAsDouble - started);
            source.volume = volume * (1 - Mathf.SmoothStep(0, 1, (elapsed - duration + fade) / Mathf.Max(.001f, fade)));
            yield return null;
        }
        Destroy(gameObject);
    }
}
