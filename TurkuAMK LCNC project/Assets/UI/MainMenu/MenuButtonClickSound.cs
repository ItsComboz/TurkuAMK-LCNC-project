using System.Collections;
using UnityEngine;

/// <summary>A quiet, short UI accent that can finish while the clicked menu scene unloads.</summary>
public sealed class MenuButtonClickSound : MonoBehaviour
{
    private static double lastPlayedAt = double.NegativeInfinity;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetState() => lastPlayedAt = double.NegativeInfinity;

    public static void Play(AudioClip clip, float volume)
    {
        if (!Application.isPlaying || !clip || volume <= 0 || Time.realtimeSinceStartupAsDouble - lastPlayedAt < .1) return;
        lastPlayedAt = Time.realtimeSinceStartupAsDouble;
        var sound = new GameObject("Menu button click").AddComponent<MenuButtonClickSound>();
        DontDestroyOnLoad(sound.gameObject);
        var source = sound.gameObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.spatialBlend = 0;
        source.dopplerLevel = 0;
        source.clip = clip;
        source.volume = Mathf.Clamp01(volume);
        source.Play();
        sound.StartCoroutine(sound.Finish(source));
    }

    private IEnumerator Finish(AudioSource source)
    {
        float volume = source.volume;
        float duration = Mathf.Min(source.clip.length, .45f);
        float fadeDuration = Mathf.Min(.12f, duration * .3f);
        double started = Time.realtimeSinceStartupAsDouble;
        while (Time.realtimeSinceStartupAsDouble - started < duration)
        {
            float elapsed = (float)(Time.realtimeSinceStartupAsDouble - started);
            source.volume = volume * (1 - Mathf.SmoothStep(0, 1, (elapsed - duration + fadeDuration) / fadeDuration));
            yield return null;
        }
        Destroy(gameObject);
    }
}
