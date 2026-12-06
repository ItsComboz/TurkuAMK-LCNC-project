using UnityEngine;

[DisallowMultipleComponent]
public sealed class SlabMihailAudio : MonoBehaviour
{
    [Header("Hammer: wind-up swoosh, contact thud, separate ultimate landing")]
    [SerializeField] private AudioClip swing;
    [SerializeField, Range(0, 1)] private float swingVolume = .15f;
    [SerializeField, Min(0)] private float swingPeakTime = .13f;
    [SerializeField] private AudioClip impact;
    [SerializeField, Range(0, 1)] private float impactVolume = .055f;
    [SerializeField, Min(0)] private float impactStart = .32f;
    [SerializeField] private AudioClip ultimateImpact;
    [SerializeField, Range(0, 1)] private float ultimateImpactVolume = .095f;
    [Header("Short, varied hurt voices")]
    [SerializeField] private AudioClip[] hurt;
    [SerializeField, Range(0, 1)] private float hurtVolume = .16f;
    [SerializeField, Min(0)] private float hurtSpacing = .8f;
    [SerializeField, Min(.05f)] private float hurtDuration = .65f;
    [Header("Death")]
    [SerializeField] private AudioClip death;
    [SerializeField, Range(0, 1)] private float deathVolume = .1f;
    [Header("Low voice; small variation without changing gameplay randomness")]
    [SerializeField, Range(.5f, 1.5f)] private float voicePitch = .89f;
    [SerializeField, Range(0, .1f)] private float pitchVariation = .035f;
    private readonly System.Random random = new();
    private int lastHurt = -1;
    private double nextHurt;
    private bool deathPlayed;
    private GameAudio.Handle swingVoice, hurtVoice;
    private float Pitch(float center = 1) => center + ((float)random.NextDouble() * 2 - 1) * pitchVariation;
    public bool IsDeathClip(AudioClip clip) => death && clip == death;
    private void Awake() { if (death) death.LoadAudioData(); }
    public void Swing(float windup)
    {
        swingVoice.Stop();
        swingVoice = GameAudio.PlaySynced(this, swing, GameAudioBus.Boss, transform.position, swingVolume,
            .45f, pitch: Pitch(.94f), priority: 140, delay: Mathf.Max(0, windup - swingPeakTime));
    }
    public void Contact(Vector2 point) => GameAudio.PlaySynced(this, impact, GameAudioBus.Boss, point,
        impactVolume, .8f, impactStart, Pitch(.95f), priority: 135);
    public void Land(Vector2 point) => GameAudio.PlaySynced(this, ultimateImpact, GameAudioBus.Boss, point,
        ultimateImpactVolume, 1.6f, pitch: Pitch(.97f), priority: 100);
    public void Hurt()
    {
        if (deathPlayed || Time.unscaledTimeAsDouble < nextHurt || hurt == null || hurt.Length == 0) return;
        int selected = random.Next(hurt.Length);
        if (hurt.Length > 1 && selected == lastHurt) selected = (selected + 1 + random.Next(hurt.Length - 1)) % hurt.Length;
        lastHurt = selected; nextHurt = Time.unscaledTimeAsDouble + hurtSpacing;
        hurtVoice = GameAudio.PlaySynced(this, hurt[selected], GameAudioBus.Boss, transform.position, hurtVolume,
            hurtDuration, pitch: Pitch(voicePitch), priority: 145);
    }
    public void Die()
    {
        if (deathPlayed) return; deathPlayed = true; swingVoice.Stop(); hurtVoice.Stop();
        if (!death) return;
        float pitch = Pitch(voicePitch);
        GameAudio.PlaySynced(this, death, GameAudioBus.Boss, transform.position, deathVolume,
            death.length / pitch, pitch: pitch, priority: 105, completeAcrossScenes: true);
    }
    public void CancelSwing() => swingVoice.Stop();
    private void OnDisable() => CancelSwing();
}
