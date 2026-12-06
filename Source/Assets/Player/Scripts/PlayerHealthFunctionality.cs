using System.Collections;
using UnityEngine;

public class PlayerHealthFunctionality : MonoBehaviour
{
    [SerializeField, Min(1f)] private float maxHealth = 100f;
    [SerializeField] private float currentHealth;
    [SerializeField, Min(0f)] private float damageCooldown = 1f;
    [SerializeField, Min(0f)] private float redFlashDuration = 0.2f;
    [Header("Short hurt voices")]
    [Tooltip("The first entry plays on the first hit. Later hits avoid immediately repeating a voice.")]
    [SerializeField] private HurtVoice[] hurtSounds;
    [SerializeField, Range(0, 1)] private float hurtSoundVolume = .16f;
    [Tooltip("Skip the quiet lead-in so the whinny or snort responds directly to damage.")]
    [SerializeField, Min(0)] private float hurtSoundStartTime = .3f;
    [SerializeField, Min(.05f)] private float hurtSoundMaxDuration = .85f;
    [SerializeField, Range(0, .05f)] private float hurtSoundFadeInDuration = .01f;
    [SerializeField, Range(.01f, .25f)] private float hurtSoundFadeDuration = .1f;
    [SerializeField, Min(0)] private float hurtSoundCooldown = .8f;
    [SerializeField, Range(0, .1f)] private float hurtSoundPitchVariation = .025f;

    [System.Serializable]
    public sealed class HurtVoice
    {
        public AudioClip clip;
        [Tooltip("Balances quieter recordings against the other hurt voices without raising every sound.")]
        [Range(0, 4)] public float volumeGain = 1;
    }

    public float CurrentHealth => currentHealth;
    public float MaxHealth => Mathf.Max(1f, maxHealth);
    public float NormalizedHealth => Mathf.Clamp01(CurrentHealth / MaxHealth);
    public void ApplyNetworkHealth(float health, float maximum)
    {
        maxHealth = Mathf.Max(1, maximum); currentHealth = Mathf.Clamp(health, 0, maxHealth);
    }

    private SpriteRenderer[] spriteRenderers;
    private Color[] originalSpriteColors;
    private float nextDamageTime;
    private float reviveProtectedUntil;
    private Coroutine flashCoroutine;
    private AudioSource hurtAudioSource;
    private Coroutine hurtCoroutine;
    private float nextHurtSoundTime;
    private float activeHurtSoundVolume;
    private int lastHurtSound = -1;
    private readonly System.Random audioRandom = new System.Random();

    private void Awake()
    {
        maxHealth = Mathf.Max(1f, maxHealth);
        currentHealth = maxHealth;

        spriteRenderers = GetComponentsInChildren<SpriteRenderer>(true);
        originalSpriteColors = new Color[spriteRenderers.Length];
        for (int i = 0; i < spriteRenderers.Length; i++)
        {
            originalSpriteColors[i] = spriteRenderers[i].color;
        }
    }

    public bool IncreaseMaxHealth(float amount, bool healAddedHealth)
    {
        float updatedMaxHealth = maxHealth + amount;
        if (float.IsNaN(amount) || float.IsInfinity(amount)
            || float.IsInfinity(updatedMaxHealth))
        {
            Debug.LogError("Max health change must be finite.", this);
            return false;
        }

        maxHealth = Mathf.Max(1f, updatedMaxHealth);
        if (amount > 0f && healAddedHealth)
        {
            currentHealth += amount;
        }
        else if (amount < 0f)
        {
            currentHealth = Mathf.Min(currentHealth, maxHealth);
        }

        return true;
    }

    public void Heal(float amount)
    {
        if (amount <= 0f || float.IsNaN(amount) || float.IsInfinity(amount))
        {
            Debug.LogError("Healing amount must be positive and finite.", this);
            return;
        }

        if (currentHealth > 0)
        {
            currentHealth += Mathf.Min(amount, maxHealth - currentHealth);
        }
    }

    public void TakeDamage(int damage) => TakeDamage(damage, false);

    /// <summary>Committed boss impacts can bypass the brief cooldown from an ordinary hit.</summary>
    public void TakeDamage(int damage, bool ignoreDamageCooldown)
        => ApplyDamage(damage, ignoreDamageCooldown, null);

    /// <summary>Boss recovery uses actual lost health, only on the boss authority.</summary>
    public float TakeBossDamage(int damage, SlabMihailHealth source, bool ignoreDamageCooldown = false)
        => ApplyDamage(damage, ignoreDamageCooldown, source);

    private float ApplyDamage(int damage, bool ignoreDamageCooldown, SlabMihailHealth source)
    {
        if (PlayerDeathSequence.IsWinning) return 0;
        var network = HorsingAround.Networking.NetworkManager.Instance;
        if (network && network.ForwardPlayerDamage(this, damage, ignoreDamageCooldown, source)) return 0;
        if (damage <= 0 || currentHealth <= 0 || Time.time < reviveProtectedUntil || (!ignoreDamageCooldown && Time.time < nextDamageTime))
        {
            return 0;
        }

        nextDamageTime = Time.time + damageCooldown;
        float dealt = Mathf.Min(currentHealth, damage);
        currentHealth = Mathf.Max(0, currentHealth - damage);
        if (source) source.RecoverFromDamage(dealt);
        FlashRed();

        if (currentHealth == 0)
        {
            Die();
        }
        else PlayHurtSound();
        return dealt;
    }

    private void PlayHurtSound()
    {
        if (hurtSounds == null || hurtSounds.Length == 0 || hurtSoundVolume <= 0
            || Time.timeScale <= 0 || Time.time < nextHurtSoundTime || (hurtAudioSource && hurtAudioSource.isPlaying)) return;
        int index = lastHurtSound < 0 ? 0 : audioRandom.Next(hurtSounds.Length);
        if (lastHurtSound >= 0 && hurtSounds.Length > 1)
        {
            index = audioRandom.Next(hurtSounds.Length - 1);
            if (index >= lastHurtSound) index++;
        }
        var voice = hurtSounds[index];
        if (voice == null || !voice.clip) return;
        var clip = voice.clip;
        StopHurtSound();
        if (!hurtAudioSource)
        {
            hurtAudioSource = new GameObject("Player hurt audio").AddComponent<AudioSource>();
            hurtAudioSource.transform.SetParent(transform, false);
            hurtAudioSource.playOnAwake = false;
            hurtAudioSource.loop = false;
            hurtAudioSource.spatialBlend = 0;
            hurtAudioSource.dopplerLevel = 0;
            hurtAudioSource.priority = 45;
            GameAudio.Route(hurtAudioSource, GameAudioBus.Player);
            hurtAudioSource.ignoreListenerVolume = false;
            hurtAudioSource.ignoreListenerPause = false;
        }
        lastHurtSound = index;
        nextHurtSoundTime = Time.time + hurtSoundCooldown;
        activeHurtSoundVolume = Mathf.Clamp01(hurtSoundVolume * Mathf.Max(0, voice.volumeGain));
        hurtAudioSource.clip = clip;
        hurtAudioSource.volume = hurtSoundFadeInDuration > 0 ? 0 : activeHurtSoundVolume;
        hurtAudioSource.pitch = 1 + ((float)audioRandom.NextDouble() * 2 - 1) * hurtSoundPitchVariation;
        float startTime = Mathf.Clamp(hurtSoundStartTime, 0, Mathf.Max(0, clip.length - .05f));
        hurtAudioSource.Play();
        hurtAudioSource.timeSamples = Mathf.Clamp(Mathf.RoundToInt(startTime * clip.frequency), 0, Mathf.Max(0, clip.samples - 1));
        float duration = Mathf.Min(Mathf.Max(.05f, hurtSoundMaxDuration), (clip.length - startTime) / hurtAudioSource.pitch);
        // The audio thread enforces the end even during a slow rendering frame.
        hurtAudioSource.SetScheduledEndTime(AudioSettings.dspTime + duration);
        GameAudio.FocusPlayer(.35f);
        HorsingAround.Networking.NetworkManager.Instance?.NotifySound(this, clip, GameAudioBus.Player,
            transform.position, activeHurtSoundVolume, duration, startTime, hurtAudioSource.pitch);
        hurtCoroutine = StartCoroutine(FadeHurtSound(duration));
    }

    private IEnumerator FadeHurtSound(float duration)
    {
        // Audio time follows listener pause and keeps the excerpt short even
        // when gameplay time slows down. Fade the tail instead of hard-cutting it.
        double started = AudioSettings.dspTime;
        float fadeStart = Mathf.Max(0, duration - hurtSoundFadeDuration);
        while (hurtAudioSource && AudioSettings.dspTime - started < duration)
        {
            float elapsed = (float)(AudioSettings.dspTime - started);
            float fadeIn = hurtSoundFadeInDuration <= 0 ? 1 : Mathf.SmoothStep(0, 1, elapsed / hurtSoundFadeInDuration);
            float fade = Mathf.InverseLerp(fadeStart, duration, elapsed);
            hurtAudioSource.volume = activeHurtSoundVolume * fadeIn * (1 - Mathf.SmoothStep(0, 1, fade));
            yield return null;
        }
        if (hurtAudioSource) hurtAudioSource.Stop();
        hurtCoroutine = null;
    }

    private void StopHurtSound()
    {
        if (hurtCoroutine != null) StopCoroutine(hurtCoroutine);
        hurtCoroutine = null;
        if (hurtAudioSource) hurtAudioSource.Stop();
    }

    private void OnDisable() => StopHurtSound();

    private void FlashRed()
    {
        if (redFlashDuration <= 0f || spriteRenderers.Length == 0)
        {
            return;
        }

        if (flashCoroutine != null)
        {
            StopCoroutine(flashCoroutine);
        }

        foreach (SpriteRenderer spriteRenderer in spriteRenderers)
        {
            spriteRenderer.color = Color.red;
        }

        flashCoroutine = StartCoroutine(RestoreSpriteColors());
    }

    private IEnumerator RestoreSpriteColors()
    {
        yield return new WaitForSeconds(redFlashDuration);

        for (int i = 0; i < spriteRenderers.Length; i++)
        {
            if (spriteRenderers[i] != null)
            {
                spriteRenderers[i].color = originalSpriteColors[i];
            }
        }

        flashCoroutine = null;
    }

    private void Die()
    {
        StopHurtSound();
        if (flashCoroutine != null) StopCoroutine(flashCoroutine);
        for (int i = 0; i < spriteRenderers.Length; i++)
            if (spriteRenderers[i]) spriteRenderers[i].color = originalSpriteColors[i];
        var rescue = GetComponent<HorsingAround.Networking.CoopRevive>();
        if (rescue && rescue.TryBeginDown()) return;
        var movement = GetComponent<PlayerMovement>();
        var attack = GetComponent<PlayerAttack>();
        var animation = GetComponent<PlayerAnimator>();
        if (movement) movement.enabled = false;
        if (attack) attack.enabled = false;
        float deathAnimationDuration = animation ? animation.BeginDeath() : 0;
        foreach (var animator in GetComponentsInChildren<Animator>()) animator.enabled = false;
        foreach (var collider in GetComponentsInChildren<Collider2D>()) collider.enabled = false;
        var body = GetComponent<Rigidbody2D>();
        if (body)
        {
            body.linearVelocity = Vector2.zero;
            body.angularVelocity = 0;
            body.simulated = false;
        }
        var deathSequence = GetComponent<PlayerDeathSequence>();
        if (!deathSequence || !deathSequence.Play()) Destroy(gameObject, deathAnimationDuration);
    }

    internal void RestoreAfterRevive(float healthFraction, float protection)
    {
        currentHealth = Mathf.Clamp(maxHealth * healthFraction, 1, maxHealth);
        reviveProtectedUntil = Time.time + Mathf.Max(0, protection);
        nextDamageTime = reviveProtectedUntil;
        for (int i = 0; i < spriteRenderers.Length; i++) if (spriteRenderers[i]) spriteRenderers[i].color = originalSpriteColors[i];
    }
}
