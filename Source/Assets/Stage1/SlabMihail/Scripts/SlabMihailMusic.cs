using UnityEngine;

/// <summary>Two continuing loops crossfade with Mihail's actual combat state.</summary>
[DisallowMultipleComponent, RequireComponent(typeof(SlabMihailMovement))]
public sealed class SlabMihailMusic : MonoBehaviour
{
    [Header("Boss loop")]
    [SerializeField] private AudioClip bossMusic;
    [SerializeField, Range(0,1)] private float bossVolume = .66f;
    [SerializeField, Min(.05f)] private float crossfadeDuration = 1.1f;
    [SerializeField, Min(.01f)] private float deathFadeDuration = .35f;
    private SlabMihailMovement movement;
    private StagePresentation presentation;
    private AudioSource source;
    private float blend;
    public float Blend => blend;
    public AudioSource BossSource => source;
    public void BossDefeated()
    {
        if (!presentation) presentation = FindAnyObjectByType<StagePresentation>();
        if (presentation) presentation.SilenceAfterBossDefeat(source, deathFadeDuration);
        else if (source) source.Stop();
    }

    private void Awake()
    {
        movement=GetComponent<SlabMihailMovement>();
        source=gameObject.AddComponent<AudioSource>();
        source.clip=bossMusic;source.loop=true;source.playOnAwake=false;
        source.spatialBlend=0;source.volume=0;source.priority=64;
        GameAudio.Route(source, GameAudioBus.Music);
        if(bossMusic)bossMusic.LoadAudioData();
    }

    private void Update()
    {
        if(!presentation)presentation=FindAnyObjectByType<StagePresentation>();
        if(!presentation || presentation.IsExiting || presentation.MusicSuppressed || SceneTransition.IsTransitioning || !presentation.MusicReady || !bossMusic)return;
        float target=movement.IsEngaged?1:0;
        if(target>0 && !source.isPlaying)source.Play();
        blend=Mathf.MoveTowards(blend,target,Time.unscaledDeltaTime/Mathf.Max(.05f,crossfadeDuration));
        float eased=Mathf.SmoothStep(0,1,blend);
        // Both loops keep their playheads: changing proximity never restarts either track.
        source.volume=bossVolume*Mathf.Sin(eased*Mathf.PI*.5f);
        if(presentation.MusicSource)presentation.MusicSource.volume=presentation.MusicVolume*Mathf.Max(0,Mathf.Cos(eased*Mathf.PI*.5f));
    }

    private void OnDisable()
    {
        if(source)source.Stop();
        if(presentation && !presentation.IsExiting && !presentation.MusicSuppressed && presentation.MusicReady && presentation.MusicSource)
            presentation.MusicSource.volume=presentation.MusicVolume;
    }
}
