using System.Collections.Generic;
using HorsingAround.Networking;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>Separate mix buses, gentle player-focus ducking and bounded, scene-aware one-shots.</summary>
[DefaultExecutionOrder(-150)]
public sealed class GameAudio : MonoBehaviour
{
    private static GameAudio instance;
    private static GameAudioSettings settings;
    public static GameAudioSettings Settings => settings ? settings : settings = Resources.Load<GameAudioSettings>("GameAudioSettings");
    private sealed class Voice
    {
        public AudioSource source;
        public GameAudioBus bus;
        public Scene scene;
        public Transform follow;
        public bool follows, active, completeAcrossScenes;
        public uint version;
        public double started, ends, stopped = double.PositiveInfinity;
        public float volume, fadeIn, fadeOut, releaseVolume;
    }
    public readonly struct Handle
    {
        private readonly GameAudio director;
        private readonly int slot;
        private readonly uint version;
        internal Handle(GameAudio owner, int index, uint generation) { director = owner; slot = index; version = generation; }
        public void Stop(float fade = .06f)
        {
            if (!director || slot >= director.voices.Count) return;
            var voice = director.voices[slot];
            if (!voice.active || voice.version != version || !double.IsPositiveInfinity(voice.stopped)) return;
            voice.releaseVolume = voice.source.volume;
            voice.stopped = Time.unscaledTimeAsDouble; voice.ends = System.Math.Min(voice.ends, voice.stopped + Mathf.Max(.01f, fade));
            voice.fadeOut = Mathf.Max(.01f, fade);
        }
    }
    private readonly List<Voice> voices = new();
    private readonly Dictionary<string, float> levels = new();
    private double focusUntil;
    private float focus;
    private Camera listenerCamera;
    private double nextCameraSearch;
    public static int ActiveVoiceCount
    { get { int count = 0; if (instance) foreach (var voice in instance.voices) if (voice.active) count++; return count; } }

    public static bool CompletesAfterSceneExit(AudioSource source)
    {
        if (instance && source)
            foreach (var voice in instance.voices)
                if (voice.active && voice.source == source) return voice.completeAcrossScenes;
        return false;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatic() { instance = null; settings = null; }
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Bootstrap() => Ensure();
    private static GameAudio Ensure()
    {
        if (!Application.isPlaying) return null;
        if (!instance) { var root = new GameObject("Game audio mix"); instance = root.AddComponent<GameAudio>(); DontDestroyOnLoad(root); }
        return instance;
    }
    private void Awake() => SceneManager.sceneLoaded += RouteScene;
    private void RouteScene(Scene scene, LoadSceneMode mode)
    {
        foreach (var root in scene.GetRootGameObjects())
            foreach (var source in root.GetComponentsInChildren<AudioSource>(true))
                if (!source.outputAudioMixerGroup) Route(source, source.loop ? GameAudioBus.Ambience : GameAudioBus.UI);
    }
    public static void Route(AudioSource source, GameAudioBus bus)
    {
        if (!source) return;
        var channel = Settings ? Settings.Find(bus) : null;
        if (channel != null && channel.group) source.outputAudioMixerGroup = channel.group;
        source.ignoreListenerVolume = false;
    }
    public static void FocusPlayer(float seconds = .14f)
    {
        var director = Ensure(); if (director) director.focusUntil = System.Math.Max(director.focusUntil, Time.unscaledTimeAsDouble + seconds);
    }
    public static bool LocallyAudible(Scene scene)
    {
        var network = NetworkManager.Instance;
        return scene.IsValid() && scene.isLoaded && !(scene.path == GameFlow.FirstStageScenePath
            && (PlayerDeathSequence.IsPlaying || (network && network.Lobby.LocalInLobby)));
    }
    private Vector2 ListenerPosition
    {
        get
        {
            if (!listenerCamera && Time.unscaledTimeAsDouble >= nextCameraSearch)
            { listenerCamera = Camera.main; nextCameraSearch = Time.unscaledTimeAsDouble + .25; }
            return listenerCamera ? (Vector2)listenerCamera.transform.position : Vector2.zero;
        }
    }
    public static float DistanceGain(Vector2 position)
    {
        var director = Ensure(); if (!director || !Settings) return 1;
        float distance = Vector2.Distance(position, director.ListenerPosition);
        return 1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(Settings.worldFullVolumeDistance,
            Mathf.Max(Settings.worldFullVolumeDistance + .01f, Settings.worldAudibleDistance), distance));
    }
    private static bool IsWorld(GameAudioBus bus) => bus == GameAudioBus.Enemy || bus == GameAudioBus.Boss
        || bus == GameAudioBus.WorldProjectile || bus == GameAudioBus.Partner;
    public static Handle PlaySynced(Component actor, AudioClip clip, GameAudioBus bus, Vector2 position, float volume,
        float duration = 1, float start = 0, float pitch = 1, Transform follow = null, int priority = 150, float delay = 0,
        bool completeAcrossScenes = false)
    {
        if (!actor) return default;
        NetworkManager.Instance?.NotifySound(actor, clip, bus, position, volume, duration, start, pitch, delay, follow, priority);
        return Play(clip, bus, actor.gameObject.scene, position, volume, duration, start, pitch, follow, priority, delay, completeAcrossScenes);
    }
    public static Handle Play(AudioClip clip, GameAudioBus bus, Scene scene, Vector2 position, float volume,
        float duration = 1, float start = 0, float pitch = 1, Transform follow = null, int priority = 150, float delay = 0,
        bool completeAcrossScenes = false)
    {
        if (!clip || volume <= 0 || !LocallyAudible(scene)) return default;
        var director = Ensure(); if (!director) return default;
        if (IsWorld(bus)) volume *= DistanceGain(position);
        if (volume < .001f) return default;
        var channel = Settings ? Settings.Find(bus) : null;
        int count = 0, slot = -1;
        for (int i = 0; i < director.voices.Count; i++)
        {
            var candidate = director.voices[i];
            if (candidate.active && candidate.bus == bus) count++;
            if (!candidate.active && slot < 0) slot = i;
        }
        if (count >= (channel != null ? channel.simultaneousVoices : 4))
        {
            slot = -1;
            for (int i = 0; i < director.voices.Count; i++)
                if (director.voices[i].active && !director.voices[i].completeAcrossScenes
                    && director.voices[i].bus == bus && director.voices[i].source.priority > priority)
                { slot = i; break; }
            if (slot < 0) return default;
        }
        if (slot < 0)
        {
            if (director.voices.Count >= (Settings ? Settings.maximumVoices : 20))
            {
                // Preserve important player feedback by replacing a quieter world cue.
                for (int i = 0; i < director.voices.Count; i++)
                    if (!director.voices[i].completeAcrossScenes && director.voices[i].source.priority > priority) { slot = i; break; }
                if (slot < 0) return default;
            }
            else
            {
                slot = director.voices.Count;
                var root = new GameObject("Game sound voice " + slot); root.transform.SetParent(director.transform, false);
                var audio = root.AddComponent<AudioSource>(); audio.playOnAwake = false; audio.loop = false;
                audio.spatialBlend = 0; audio.dopplerLevel = 0;
                director.voices.Add(new Voice { source = audio });
            }
        }
        var voice = director.voices[slot]; voice.source.Stop(); voice.active = true; ++voice.version;
        voice.bus = bus; voice.scene = scene; voice.follow = follow; voice.follows = follow;
        voice.completeAcrossScenes = completeAcrossScenes;
        voice.started = Time.unscaledTimeAsDouble + Mathf.Clamp(delay, 0, 2); voice.stopped = double.PositiveInfinity;
        voice.volume = Mathf.Clamp01(volume);
        pitch = Mathf.Clamp(pitch, .5f, 2); start = Mathf.Clamp(start, 0, Mathf.Max(0, clip.length - .01f));
        duration = Mathf.Min(Mathf.Max(.01f, duration), (clip.length - start) / pitch);
        float fadeIn = bus == GameAudioBus.PlayerProjectile ? (Settings ? Settings.playerProjectileFadeIn : .24f)
            : bus == GameAudioBus.WorldProjectile ? (Settings ? Settings.worldProjectileFadeIn : .16f) : .008f;
        voice.fadeIn = bus == GameAudioBus.PlayerProjectile || bus == GameAudioBus.WorldProjectile
            ? Mathf.Clamp(fadeIn, .001f, Mathf.Max(.001f, duration * .75f)) : .008f;
        voice.ends = voice.started + duration; voice.fadeOut = Mathf.Min(.09f, duration * .2f);
        var source = voice.source; Route(source, bus); source.clip = clip; source.pitch = pitch; source.priority = priority;
        source.ignoreListenerPause = completeAcrossScenes;
        source.transform.position = position; source.panStereo = IsWorld(bus) && Settings
            ? Mathf.Clamp((position.x - director.ListenerPosition.x) / 12, -1, 1) * Settings.worldStereoWidth : 0;
        source.volume = 0; source.time = start;
        if (delay > 0) source.PlayScheduled(AudioSettings.dspTime + delay); else source.Play();
        return new Handle(director, slot, voice.version);
    }
    private void LateUpdate()
    {
        if (Settings && Settings.mixer)
        {
            float target = Time.unscaledTimeAsDouble < focusUntil ? 1 : 0;
            focus = Mathf.MoveTowards(focus, target, Time.unscaledDeltaTime / Mathf.Max(.01f, target > focus ? Settings.duckAttack : Settings.duckRelease));
            SetLevel("MasterGain", Mathf.Max(-80, Settings.masterHeadroomDb
                + 20 * Mathf.Log10(Mathf.Max(.0001f, Settings.overallVolume))));
            foreach (var channel in Settings.channels)
            {
                float duck = channel.bus == GameAudioBus.Music || channel.bus == GameAudioBus.Ambience ? Settings.musicDuckDb
                    : channel.bus == GameAudioBus.Enemy || channel.bus == GameAudioBus.WorldProjectile ? Settings.enemyDuckDb : 0;
                SetLevel(channel.Parameter, channel.gainDb + duck * Mathf.SmoothStep(0, 1, focus));
            }
        }
        double now = Time.unscaledTimeAsDouble;
        foreach (var voice in voices)
        {
            if (!voice.active) continue;
            if ((!voice.scene.isLoaded && !voice.completeAcrossScenes) || now >= voice.ends)
            { voice.source.Stop(); voice.source.clip = null; voice.follow = null; voice.active = false; continue; }
            if (voice.follows && !voice.follow && double.IsPositiveInfinity(voice.stopped))
            { voice.releaseVolume = voice.source.volume; voice.stopped = now; voice.ends = System.Math.Min(voice.ends, now + .06); voice.fadeOut = .06f; }
            if (voice.follow) voice.source.transform.position = voice.follow.position;
            // A projectile that hits during its fade-in must release from the
            // gain it already reached, rather than swelling after the impact.
            float enter = Mathf.SmoothStep(0, 1, (float)(now - voice.started) / voice.fadeIn);
            float leave = Mathf.SmoothStep(0, 1, (float)(voice.ends - now) / Mathf.Max(.001f, voice.fadeOut));
            voice.source.volume = (double.IsPositiveInfinity(voice.stopped) ? voice.volume * enter : voice.releaseVolume) * leave;
            voice.source.mute = !voice.completeAcrossScenes && !LocallyAudible(voice.scene);
        }
    }
    private void SetLevel(string parameter, float value)
    {
        if (levels.TryGetValue(parameter, out float before) && Mathf.Abs(before - value) < .02f) return;
        if (Settings.mixer.SetFloat(parameter, value)) levels[parameter] = value;
    }
    private void OnDestroy() { SceneManager.sceneLoaded -= RouteScene; if (instance == this) instance = null; }
}
