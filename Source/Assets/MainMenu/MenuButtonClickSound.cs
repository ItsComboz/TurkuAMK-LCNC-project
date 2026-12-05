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
        StartSound(clip, volume, .45f, "Menu button click");
    }

    // Motion is independent of click throttling: closing a paper plays both accents together.
    public static void PlayMotion(AudioClip clip, float volume, float duration, float startTime = 0)
    {
        if (!Application.isPlaying || !clip || volume <= 0) return;
        StartSound(clip, volume, Mathf.Max(.01f, duration), "Paper motion", startTime);
    }

    private static void StartSound(AudioClip clip, float volume, float duration, string soundName, float startTime = 0)
    {
        var sound = new GameObject(soundName).AddComponent<MenuButtonClickSound>();
        DontDestroyOnLoad(sound.gameObject);
        var source = sound.gameObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.spatialBlend = 0;
        source.dopplerLevel = 0;
        GameAudio.Route(source, GameAudioBus.UI);
        source.clip = clip;
        float clipStart = Mathf.Clamp(startTime, 0, Mathf.Max(0, clip.length - .01f));
        source.time = clipStart;
        source.volume = Mathf.Clamp01(volume);
        source.Play();
        sound.StartCoroutine(sound.Finish(source, Mathf.Min(duration, clip.length - clipStart)));
    }

    private IEnumerator Finish(AudioSource source, float maxDuration)
    {
        float volume = source.volume;
        float duration = Mathf.Min(source.clip.length, maxDuration);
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
