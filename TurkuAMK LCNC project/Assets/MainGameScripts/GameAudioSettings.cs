using System;
using UnityEngine;
using UnityEngine.Audio;

public enum GameAudioBus { Player, Partner, Enemy, Boss, PlayerProjectile, WorldProjectile, UI, Music, Ambience, Outcome }

[CreateAssetMenu(menuName = "Horsing Around/Audio mix")]
public sealed class GameAudioSettings : ScriptableObject
{
    [Serializable] public sealed class Channel
    {
        public GameAudioBus bus;
        public AudioMixerGroup group;
        [Range(-40, 6)] public float gainDb;
        [Min(1)] public int simultaneousVoices = 4;
        [NonSerialized] private string parameter;
        public string Parameter => parameter ??= bus + "Gain";
    }
    [Header("Mix buses; individual source levels and scene fades remain independent")]
    public AudioMixer mixer;
    public Channel[] channels;
    [Range(-12, 0)] public float masterHeadroomDb = -2.5f;
    [Header("Brief space for local player actions, never a hard music cut")]
    [Range(-12, 0)] public float musicDuckDb = -4;
    [Range(-8, 0)] public float enemyDuckDb = -2;
    [Min(.01f)] public float duckAttack = .025f;
    [Min(.01f)] public float duckRelease = .24f;
    [Header("Pooled one-shots")]
    [Range(8, 48)] public int maximumVoices = 20;
    [Min(0)] public float worldFullVolumeDistance = 8;
    [Min(.1f)] public float worldAudibleDistance = 25;
    [Range(0, .5f)] public float worldStereoWidth = .24f;

    public Channel Find(GameAudioBus bus)
    { if (channels != null) foreach (var channel in channels) if (channel.bus == bus) return channel; return null; }
}
