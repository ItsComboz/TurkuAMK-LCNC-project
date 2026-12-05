using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>Quiet hurt and death voices for the enemy prefabs that explicitly opt in.</summary>
[DisallowMultipleComponent]
public sealed class EnemyAudio : MonoBehaviour
{
    [Header("Damage voices")]
    [SerializeField] private AudioClip[] damageClips;
    [SerializeField, Range(0, 1)] private float damageVolume = .12f;
    [SerializeField, Min(0)] private float damageCooldown = .65f;
    [Tooltip("Minimum spacing between damage voices across all enemies sharing this component.")]
    [SerializeField, Min(0)] private float globalDamageSpacing = .12f;
    [Header("Death voice")]
    [SerializeField] private AudioClip deathClip;
    [SerializeField, Range(0, 1)] private float deathVolume = .11f;
    [Header("Voice mix")]
    [SerializeField, Range(0, .2f)] private float pitchVariation = .04f;
    [Tooltip("Shared voice limit to keep groups of enemies from overwhelming the music and combat.")]
    [SerializeField, Min(1)] private int maxSimultaneousVoices = 4;

    private IHealthBarSource healthSource;
    private bool deathPlayed;
    private float lastHealthRatio, nextDamageTime;
    private int lastDamageClip = -1;
    private AudioSource damageVoice;
    private static readonly List<AudioSource> ActiveVoices = new List<AudioSource>();
    private static float nextGlobalDamageTime;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetVoiceState()
    {
        ActiveVoices.Clear();
        nextGlobalDamageTime = float.NegativeInfinity;
    }

    private void OnEnable()
    {
        foreach (var component in GetComponents<MonoBehaviour>())
            if (component is IHealthBarSource source) { healthSource = source; break; }
        if (healthSource == null) return;
        // A newly enabled prefab's health Awake may still be pending.
        lastHealthRatio = healthSource.HealthRatio;
        if (!deathPlayed && lastHealthRatio <= 0) lastHealthRatio = 1;
        healthSource.HealthRatioChanged += OnHealthRatioChanged;
    }

    private void OnDisable()
    {
        if (healthSource != null) healthSource.HealthRatioChanged -= OnHealthRatioChanged;
        healthSource = null;
    }

    private void OnHealthRatioChanged(float ratio)
    {
        float previous = lastHealthRatio;
        lastHealthRatio = ratio;
        if (deathPlayed) return;
        if (ratio <= 0)
        {
            deathPlayed = true;
            if (damageVoice) { damageVoice.Stop(); Destroy(damageVoice.gameObject); }
            PlayVoice(deathClip, deathVolume, true);
            return;
        }
        if (ratio >= previous || Time.time < nextDamageTime || Time.time < nextGlobalDamageTime
            || (damageVoice && damageVoice.isPlaying) || damageClips == null || damageClips.Length == 0) return;
        int index = Random.Range(0, damageClips.Length);
        if (lastDamageClip >= 0 && damageClips.Length > 1)
        {
            index = Random.Range(0, damageClips.Length - 1);
            if (index >= lastDamageClip) index++;
        }
        damageVoice = PlayVoice(damageClips[index], damageVolume, false);
        if (!damageVoice) return;
        lastDamageClip = index;
        nextDamageTime = Time.time + damageCooldown;
        nextGlobalDamageTime = Time.time + globalDamageSpacing;
    }

    private AudioSource PlayVoice(AudioClip clip, float volume, bool isDeath)
    {
        if (!clip || volume <= 0) return null;
        if (!GameAudio.LocallyAudible(gameObject.scene)) return null;
        volume *= GameAudio.DistanceGain(transform.position);
        if (volume < .001f) return null;
        ActiveVoices.RemoveAll(source => !source || !source.isPlaying);
        if (ActiveVoices.Count >= Mathf.Max(1, maxSimultaneousVoices))
        {
            if (!isDeath) return null;
            // A death replaces the oldest hurt voice first. Even simultaneous
            // group kills stay within the same quiet voice budget.
            int index = ActiveVoices.FindIndex(source => source.name == "Enemy damage audio");
            if (index < 0) index = 0;
            var oldest = ActiveVoices[index];
            ActiveVoices.RemoveAt(index);
            oldest.Stop();
            Destroy(oldest.gameObject);
        }

        // The voice survives the corpse's fade, but belongs to this scene so it
        // cannot carry over into the main menu. Master volume applies normally.
        var voice = new GameObject(isDeath ? "Enemy death audio" : "Enemy damage audio");
        voice.transform.position = transform.position;
        SceneManager.MoveGameObjectToScene(voice, gameObject.scene);
        var audio = voice.AddComponent<AudioSource>();
        audio.playOnAwake = false;
        audio.loop = false;
        audio.spatialBlend = 0;
        audio.dopplerLevel = 0;
        audio.volume = volume;
        audio.pitch = 1 + Random.Range(-pitchVariation, pitchVariation);
        audio.priority = isDeath ? 160 : 180;
        GameAudio.Route(audio, GameAudioBus.Enemy);
        audio.clip = clip;
        audio.Play();
        ActiveVoices.Add(audio);
        Destroy(voice, clip.length / audio.pitch + .1f);
        return audio;
    }
}
