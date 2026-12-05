using System.Collections;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Each stage owns its title, entrance sound and looping music.</summary>
[DisallowMultipleComponent, RequireComponent(typeof(Canvas), typeof(CanvasScaler))]
public sealed class StagePresentation : MonoBehaviour
{
    [SerializeField] private Sprite stageTitle;
    [SerializeField] private AudioSource introAudio;
    [SerializeField] private AudioSource musicAudio;
    [SerializeField] private Material pixelArtMaterial;
    [SerializeField, Min(1)] private float titleWidth = 1200;
    [SerializeField, Min(.01f)] private float dropDuration = .45f;
    [SerializeField, Min(.01f)] private float titleFadeDuration = .4f;
    [SerializeField, Min(.01f)] private float musicFadeDuration = .9f;
    [Header("Player control")]
    [SerializeField, Min(0), Tooltip("Keep movement, facing and attacks locked this long after the title has faded out.")]
    private float controlReleaseDelay = 0;

    public AudioSource MusicSource => musicAudio;
    public float MusicVolume => musicVolume;
    public bool MusicReady { get; private set; }
    public bool IsExiting { get; private set; }
    public bool MusicSuppressed { get; private set; }
    public bool ControlsLocked { get; private set; }

    private Image title;
    private CanvasGroup titleOpacity;
    private Material runtimeMaterial;
    private Coroutine sequence;
    private float dropProgress, musicVolume;
    private Coroutine silence;

    private void OnEnable()
    {
        if (!Application.isPlaying) return;
        if (!stageTitle || !introAudio || !introAudio.clip || !musicAudio || !musicAudio.clip)
        {
            Debug.LogError("Stage title, entrance sound and music must be assigned.", this);
            return;
        }

        MusicReady=false;IsExiting=false;MusicSuppressed=false;
        ControlsLocked = true;
        GameplayInputGate.Acquire(this);
        GameAudio.Route(musicAudio, GameAudioBus.Music);
        GameAudio.Route(introAudio, GameAudioBus.Outcome);
        musicVolume = musicAudio.volume;
        musicAudio.Stop();
        musicAudio.volume = 0;
        introAudio.Stop();
        // Preload before the scene dissolve finishes, so the sound and drop start together.
        introAudio.clip.LoadAudioData();
        musicAudio.clip.LoadAudioData();
        CreateTitle();
        sequence = StartCoroutine(PlayEntrance());
    }

    private void CreateTitle()
    {
        dropProgress = 0;
        var root = new GameObject("Stage title (generated)", typeof(RectTransform), typeof(CanvasGroup), typeof(Image));
        root.hideFlags = HideFlags.DontSave;
        root.transform.SetParent(transform, false);
        title = root.GetComponent<Image>();
        title.sprite = stageTitle;
        title.preserveAspect = true;
        title.raycastTarget = false;
        title.rectTransform.anchorMin = title.rectTransform.anchorMax = title.rectTransform.pivot = new Vector2(.5f, .5f);
        titleOpacity = root.GetComponent<CanvasGroup>();
        titleOpacity.blocksRaycasts = titleOpacity.interactable = false;
        if (pixelArtMaterial)
        {
            runtimeMaterial = new Material(pixelArtMaterial) { hideFlags = HideFlags.HideAndDontSave };
            title.material = runtimeMaterial;
        }
        FitTitle();
    }

    private IEnumerator PlayEntrance()
    {
        // The title and sound must be visible/audible together, after the outgoing snapshot is gone.
        while (SceneTransition.IsTransitioning) yield return null;
        while (introAudio.clip.loadState == AudioDataLoadState.Loading) yield return null;
        introAudio.Play();
        double started = Time.unscaledTimeAsDouble;
        float soundDuration = introAudio.clip.length / Mathf.Max(.01f, Mathf.Abs(introAudio.pitch));
        float dropSeconds = Mathf.Min(dropDuration, soundDuration * .45f);
        double elapsed;
        do
        {
            elapsed = Time.unscaledTimeAsDouble - started;
            float t = Mathf.Clamp01((float)elapsed / Mathf.Max(.01f, dropSeconds));
            dropProgress = 1 - Mathf.Pow(1 - t, 3);
            FitTitle();
            yield return null;
        } while (elapsed < soundDuration || (introAudio.isPlaying && elapsed < soundDuration + .25f));
        // Muted editor audio can suspend its clock; do not let that freeze the UI or replay the sting later.
        introAudio.Stop();
        dropProgress = 1;

        // Only start the loop after the entrance sound has finished; fade the title out alongside it.
        while (musicAudio.clip.loadState == AudioDataLoadState.Loading) yield return null;
        musicAudio.loop = true;
        musicAudio.Play();
        float duration = Mathf.Max(titleFadeDuration + controlReleaseDelay, musicFadeDuration);
        double fadeStarted = Time.unscaledTimeAsDouble;
        float time = 0;
        while (time < duration)
        {
            // Catch up after a slow frame instead of stretching the title and
            // its input lock over many frames. Music may keep fading after unlock.
            time = (float)(Time.unscaledTimeAsDouble - fadeStarted);
            titleOpacity.alpha = 1 - Mathf.SmoothStep(0, 1, time / titleFadeDuration);
            musicAudio.volume = musicVolume * Mathf.SmoothStep(0, 1, time / musicFadeDuration);
            if (time >= titleFadeDuration + controlReleaseDelay) ReleaseControls();
            yield return null;
        }
        titleOpacity.alpha = 0;
        title.gameObject.SetActive(false);
        musicAudio.volume = musicVolume;
        sequence = null;
        MusicReady=true;
        ReleaseControls();
    }

    private void ReleaseControls()
    {
        ControlsLocked = false;
        GameplayInputGate.Release(this);
    }

    private void LateUpdate()
    {
        if (title && title.gameObject.activeSelf) FitTitle();
    }

    /// <summary>Boss death is permanent for this stage, even while pursuers remain.</summary>
    public void SilenceAfterBossDefeat(AudioSource bossLoop = null, float fadeDuration = .35f)
    {
        if (MusicSuppressed) return;
        MusicSuppressed = true; MusicReady = false;
        ReleaseControls();
        if (sequence != null) StopCoroutine(sequence);
        sequence = null;
        if (introAudio) introAudio.Stop();
        if (title) title.gameObject.SetActive(false);
        silence = StartCoroutine(SilenceLoops(bossLoop, Mathf.Max(.01f, fadeDuration)));
    }

    private IEnumerator SilenceLoops(AudioSource bossLoop, float duration)
    {
        float normal = musicAudio ? musicAudio.volume : 0, boss = bossLoop ? bossLoop.volume : 0;
        double started = Time.unscaledTimeAsDouble;
        while (Time.unscaledTimeAsDouble - started < duration)
        {
            float gain = 1 - Mathf.SmoothStep(0, 1, (float)(Time.unscaledTimeAsDouble - started) / duration);
            if (musicAudio) musicAudio.volume = normal * gain;
            if (bossLoop) bossLoop.volume = boss * gain;
            yield return null;
        }
        if (musicAudio) { musicAudio.Stop(); musicAudio.volume = 0; }
        if (bossLoop) { bossLoop.Stop(); bossLoop.volume = 0; }
        silence = null;
    }

    private void FitTitle()
    {
        if (!title) return;
        Vector2 available = ((RectTransform)transform).rect.size;
        Vector2 center = Vector2.zero;
        float ratio = stageTitle.rect.height / stageTitle.rect.width;
        float width = Mathf.Max(1, Mathf.Min(titleWidth, available.x * .85f,
            available.y * .4f / ratio));
        title.rectTransform.sizeDelta = new Vector2(width, width * ratio);
        Vector2 start = new Vector2(center.x, available.y / 2 + width * ratio / 2 + 40);
        title.rectTransform.anchoredPosition = Vector2.Lerp(start, center, dropProgress);
        if (runtimeMaterial)
            runtimeMaterial.SetFloat("_PixelSize", GamePixelGridSettings.ScreenPixelSize);
    }

    /// <summary>Let SceneTransition fade the current audio without the entrance sequence raising its volume again.</summary>
    public void PrepareForSceneExit()
    {
        IsExiting=true;MusicReady=false;
        ReleaseControls();
        if (sequence != null) StopCoroutine(sequence);
        sequence = null;
    }

    public void PrepareForGameOver()
    {
        PrepareForSceneExit();
        var healthBar = GetComponent<StageHealthBar>();
        if (healthBar) healthBar.Hide();
        if (title) title.gameObject.SetActive(false);
        if (introAudio) introAudio.Stop();
    }

    private void OnDisable()
    {
        if (silence != null) StopCoroutine(silence);
        silence = null;
        PrepareForSceneExit();
        if (introAudio) introAudio.Stop();
        if (musicAudio && Application.isPlaying)
        {
            musicAudio.Stop();
            musicAudio.volume = musicVolume;
        }
        if (title)
        {
            if (Application.isPlaying) Destroy(title.gameObject);
            else DestroyImmediate(title.gameObject);
        }
        if (runtimeMaterial)
        {
            if (Application.isPlaying) Destroy(runtimeMaterial);
            else DestroyImmediate(runtimeMaterial);
        }
        title = null;
        runtimeMaterial = null;
    }
}
