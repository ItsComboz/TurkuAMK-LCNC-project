using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>One continuous whoosh-and-splat, timed so its impact matches the mortar landing.</summary>
public static class PourGuyConcreteAudio
{
    [Serializable]
    public sealed class Settings
    {
        public AudioClip clip;
        [Range(0, 1)] public float volume = .065f;
        [Tooltip("Ground-impact time inside the recording, in seconds. The whole cue plays once at its original pitch.")]
        [Min(0)] public float impactTimeInClip = .43f;
        [Min(0)] public float fullVolumeDistance = 8;
        [Min(.1f)] public float audibleDistance = 24;
        [Min(1)] public int maximumVoices = 4;
        [Min(0)] public float minimumSpacing = .08f;
    }

    private struct Voice { public AudioSource source; public float expiresAt; }
    private static readonly List<Voice> Voices = new List<Voice>();
    private static float nextCue;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Reset()
    {
        Voices.Clear();
        nextCue = float.NegativeInfinity;
    }

    public static void Play(Settings settings, Vector2 position, float flightTime, Scene scene, Component owner = null)
    {
        if (settings == null || !settings.clip || Time.unscaledTime < nextCue) return;
        float cueImpact = Mathf.Clamp(settings.impactTimeInClip, 0, settings.clip.length);
        HorsingAround.Networking.NetworkManager.Instance?.NotifySound(owner, settings.clip, GameAudioBus.Enemy, position,
            settings.volume, Mathf.Min(5, settings.clip.length - Mathf.Max(0, cueImpact - flightTime)),
            Mathf.Max(0, cueImpact - flightTime), 1, Mathf.Max(0, flightTime - cueImpact));
        if (!GameAudio.LocallyAudible(scene)) return;
        float volume = settings.volume;
        var camera = Camera.main;
        if (camera)
        {
            // Screen-space gameplay: ignore the camera's Z distance from the 2D world.
            float distance = Vector2.Distance(position, camera.transform.position);
            float far = Mathf.Max(settings.fullVolumeDistance + .01f, settings.audibleDistance);
            volume *= 1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(settings.fullVolumeDistance, far, distance));
        }
        if (volume <= .001f) return;
        // Include scheduled voices in the budget, even before their playheads start.
        Voices.RemoveAll(voice => !voice.source || Time.unscaledTime >= voice.expiresAt);
        if (Voices.Count >= Mathf.Max(1, settings.maximumVoices)) return;

        float impact = Mathf.Clamp(settings.impactTimeInClip, 0, settings.clip.length);
        float duration = Mathf.Max(.01f, flightTime);
        float delay = Mathf.Max(0, duration - impact);
        // Extremely short configured flights skip the beginning instead of pitching up the recording.
        float offset = Mathf.Max(0, impact - duration);
        float lifetime = delay + settings.clip.length - offset + .1f;
        var root = new GameObject("PourGuy mortar flight and splash");
        root.transform.position = position;
        if (scene.IsValid() && scene.isLoaded) SceneManager.MoveGameObjectToScene(root, scene);
        var audio = root.AddComponent<AudioSource>();
        audio.playOnAwake = false;
        audio.loop = false;
        audio.spatialBlend = 0;
        audio.dopplerLevel = 0;
        audio.priority = 190;
        GameAudio.Route(audio, GameAudioBus.Enemy);
        audio.volume = Mathf.Clamp01(volume);
        audio.pitch = 1;
        audio.clip = settings.clip;
        audio.time = offset;
        audio.PlayScheduled(AudioSettings.dspTime + delay);
        Voices.Add(new Voice { source = audio, expiresAt = Time.unscaledTime + lifetime });
        nextCue = Time.unscaledTime + settings.minimumSpacing;
        UnityEngine.Object.Destroy(root, lifetime);
    }
}
