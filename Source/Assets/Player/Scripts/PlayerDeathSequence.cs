using System.Collections;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>Death or victory voice, stage-style title drop, then the existing menu dissolve.</summary>
[DisallowMultipleComponent]
public sealed class PlayerDeathSequence : MonoBehaviour
{
    [Header("Death and win assets")]
    [SerializeField] private AudioClip deathSound;
    [SerializeField] private AudioClip winSound;
    [SerializeField] private Sprite gameOverTitle;
    [SerializeField] private Sprite winTitle;
    [SerializeField] private Shader transitionBlurShader;
    [SerializeField] private Material pixelArtMaterial;
    [SerializeField, Range(0,1)] private float deathVolume = .85f;
    [SerializeField, Range(0,1)] private float winVolume = .2f;
    [Header("Stage-style title")]
    [SerializeField, Min(1)] private float titleWidth = 1200;
    [SerializeField, Min(.01f)] private float dropDuration = .65f;
    [SerializeField, Min(0)] private float titleDelay = 1f;
    [SerializeField, Range(0,1)] private float backgroundDimAmount = .2f;
    [Header("Audio and return timing (unscaled seconds)")]
    [SerializeField, Min(.01f)] private float musicFadeDuration = .35f;
    [Tooltip("Total duration from the death/victory event, including the title delay and drop.")]
    [SerializeField, Min(.01f)] private float returnDelay = 4.5f;
    [SerializeField, Min(.01f)] private float deathSoundFadeDuration = .35f;
    [SerializeField, Min(.01f)] private float blurDuration = .16f;
    [SerializeField, Min(.01f)] private float dissolveDuration = .22f;

    public static bool IsPlaying => active;
    public static bool IsWinning => active && active.winning;
    private static PlayerDeathSequence active;
    private RectTransform overlay, titleRect;
    private Canvas canvas;
    private Image backdrop;
    private CanvasGroup titleOpacity;
    private AudioSource audioSource;
    private Material runtimeMaterial;
    private Sprite activeTitle;
    private AudioClip activeSound;
    private float activeSoundVolume;
    private float progress, previousTimeScale;
    private bool ownsPause, soundStarted;
    private bool winning, escapeStarted;
    private PlayerVictoryEscape escape;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetState() => active = null;

    private void Awake()
    {
        if (deathSound) deathSound.LoadAudioData();
        if (winSound) winSound.LoadAudioData();
    }

    public bool Play()
    {
        var network = HorsingAround.Networking.NetworkManager.Instance;
        if (network && !network.ApplyingOutcome)
        {
            network.Lobby.ReturnAfterDeath();
            return true;
        }
        return Play(false);
    }

    public bool PlayWin()
    {
        var network = HorsingAround.Networking.NetworkManager.Instance;
        if (network && !network.ApplyingOutcome) { network.CompleteStage(true); return true; }
        return Play(true);
    }

    public bool PlayNetworkOutcome(bool win) => Play(win);

    private bool Play(bool win)
    {
        if (!Application.isPlaying || active || SceneTransition.IsTransitioning) return false;
        activeTitle = win ? winTitle : gameOverTitle;
        activeSound = win ? winSound : deathSound;
        activeSoundVolume = win ? winVolume : deathVolume;
        if (!activeSound || !activeTitle)
        {
            Debug.LogError(win
                ? "Win sound and You Win title must be assigned."
                : "Player death sound and Game Over title must be assigned.", this);
            return false;
        }
        active = this;
        winning = win;
        escapeStarted = false;
        GameplayInputGate.Acquire(this);
        GetComponent<PlayerAttack>()?.CancelAttack();
        double started = Time.unscaledTimeAsDouble;
        float returnAfter = Mathf.Max(Mathf.Max(0, titleDelay) + dropDuration, returnDelay);
        previousTimeScale = Time.timeScale;
        ownsPause = true;
        progress = 0;
        soundStarted = false;
        CreateOverlay(win ? "You Win (generated)" : "Game Over (generated)");
        // Death reacts immediately; victory accompanies the descending title.
        if (!win) StartVoice(returnAfter);
        var stageSounds = new List<AudioSource>();
        foreach (var stage in FindObjectsByType<StagePresentation>())
        {
            stage.PrepareForGameOver();
            stageSounds.AddRange(stage.GetComponentsInChildren<AudioSource>());
        }
        // Boss loops and enemy voices live outside the stage presentation root.
        // Fade those too so the outcome voice has a clean, quiet foreground.
        foreach (var source in FindObjectsByType<AudioSource>())
            if (source != audioSource && source.gameObject.scene == gameObject.scene
                && !GameAudio.CompletesAfterSceneExit(source) && !stageSounds.Contains(source)) stageSounds.Add(source);
        // Clear keyboard/gamepad selection as well as pointer input. Otherwise
        // a selected Quit button could skip the death title and its sound.
        if (EventSystem.current) EventSystem.current.SetSelectedGameObject(null);
        foreach (var quit in FindObjectsByType<StageQuitButton>()) quit.enabled = false;
        if (win)
        {
            escape = GetComponent<PlayerVictoryEscape>();
        }
        StartCoroutine(PlaySequence(stageSounds, started, returnAfter));
        return true;
    }

    private void StartVoice(float remainingSeconds)
    {
        if (soundStarted || !audioSource) return;
        soundStarted = true;
        audioSource.Play();
        audioSource.SetScheduledEndTime(AudioSettings.dspTime + Mathf.Max(.01f, remainingSeconds));
    }

    private void CreateOverlay(string overlayName)
    {
        overlay = new GameObject("Game Over (generated)", typeof(RectTransform), typeof(Canvas),
            typeof(CanvasScaler), typeof(GraphicRaycaster), typeof(Image), typeof(AudioSource)).GetComponent<RectTransform>();
        overlay.gameObject.name = overlayName;
        overlay.gameObject.hideFlags = HideFlags.DontSave;
        overlay.gameObject.layer = 5;
        canvas = overlay.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = short.MaxValue-1;
        var scaler = overlay.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920,1080);
        scaler.matchWidthOrHeight = .5f;
        backdrop = overlay.GetComponent<Image>();
        backdrop.color = Color.clear;
        backdrop.raycastTarget = true;

        titleRect = new GameObject("Game Over title", typeof(RectTransform), typeof(CanvasGroup), typeof(Image)).GetComponent<RectTransform>();
        titleRect.SetParent(overlay,false);
        titleRect.gameObject.layer = 5;
        titleRect.anchorMin = titleRect.anchorMax = titleRect.pivot = new Vector2(.5f,.5f);
        titleOpacity = titleRect.GetComponent<CanvasGroup>();
        titleOpacity.alpha = 0;
        titleOpacity.blocksRaycasts = titleOpacity.interactable = false;
        var image = titleRect.GetComponent<Image>();
        image.sprite = activeTitle;
        image.preserveAspect = true;
        image.raycastTarget = false;
        if (pixelArtMaterial)
        {
            runtimeMaterial = new Material(pixelArtMaterial) { hideFlags = HideFlags.HideAndDontSave };
            image.material = runtimeMaterial;
        }
        audioSource = overlay.GetComponent<AudioSource>();
        audioSource.playOnAwake = false;
        audioSource.loop = false;
        audioSource.spatialBlend = 0;
        audioSource.ignoreListenerPause = true;
        audioSource.priority = 32;
        GameAudio.Route(audioSource, GameAudioBus.Outcome);
        audioSource.volume = activeSoundVolume;
        audioSource.clip = activeSound;
        Canvas.ForceUpdateCanvases();
        FitTitle();
    }

    private IEnumerator PlaySequence(List<AudioSource> stageSounds, double started, float returnAfter)
    {
        var volumes = new float[stageSounds.Count];
        for (int i=0;i<volumes.Length;i++) volumes[i] = stageSounds[i] ? stageSounds[i].volume : 0;
        float soundFadeDuration = Mathf.Min(returnAfter,Mathf.Max(.01f,deathSoundFadeDuration));
        while (Time.unscaledTimeAsDouble-started < returnAfter)
        {
            float elapsed = (float)(Time.unscaledTimeAsDouble-started);
            // Let the character's animation finish before the title enters.
            float titleElapsed = elapsed - Mathf.Max(0, titleDelay);
            if (titleElapsed >= 0)
            {
                StartVoice(returnAfter - elapsed);
                if (winning)
                {
                    // Walk only during the existing title/voice window. The
                    // return timer never waits for a player or partner to arrive.
                    if (!escapeStarted) { escapeStarted = true; if (escape) escape.BeginEscape(); }
                }
                else Time.timeScale = 0;
            }
            float t = Mathf.Clamp01(titleElapsed/Mathf.Max(.01f,dropDuration));
            progress = 1-Mathf.Pow(1-t,3);
            titleOpacity.alpha = Mathf.SmoothStep(0,1,t*3);
            backdrop.color = new Color(0,0,0,backgroundDimAmount*progress);
            float fade = 1-Mathf.SmoothStep(0,1,elapsed/Mathf.Max(.01f,musicFadeDuration));
            for (int i=0;i<stageSounds.Count;i++)
                if (stageSounds[i]) stageSounds[i].volume = volumes[i]*fade;
            audioSource.volume = activeSoundVolume*(1-Mathf.SmoothStep(0,1,
                (elapsed-(returnAfter-soundFadeDuration))/soundFadeDuration));
            FitTitle();
            yield return null;
        }
        // Return before the clip's second loud sound, even while gameplay is paused.
        audioSource.Stop();
        Time.timeScale = 1;
        ownsPause = false;
        if (HorsingAround.Networking.NetworkManager.Instance)
        {
            HorsingAround.Networking.NetworkManager.Instance.Lobby.ReturnToLobby(transitionBlurShader);
            yield break;
        }
        if (transitionBlurShader && transitionBlurShader.isSupported &&
            SceneTransition.LoadScene(GameFlow.MainMenuScenePath,transitionBlurShader,blurDuration,dissolveDuration)) yield break;
        SceneManager.LoadScene(GameFlow.MainMenuScenePath);
    }

    private void LateUpdate()
    {
        if (overlay) FitTitle();
    }

    private void FitTitle()
    {
        if (!titleRect || !overlay) return;
        Vector2 available = overlay.rect.size;
        Vector2 center = Vector2.zero;
        float ratio = activeTitle.rect.height/activeTitle.rect.width;
        float width = Mathf.Max(1,Mathf.Min(titleWidth,available.x*.85f,available.y*.4f/ratio));
        titleRect.sizeDelta = new Vector2(width,width*ratio);
        Vector2 start = new Vector2(center.x,available.y/2+width*ratio/2+40);
        titleRect.anchoredPosition = Vector2.Lerp(start,center,progress);
        if (runtimeMaterial) runtimeMaterial.SetFloat("_PixelSize", GamePixelGridSettings.ScreenPixelSize);
    }

    private void OnDisable()
    {
        GameplayInputGate.Release(this);
        if (active != this) return;
        StopAllCoroutines();
        if (audioSource) audioSource.Stop();
        if (overlay) Destroy(overlay.gameObject);
        if (runtimeMaterial) Destroy(runtimeMaterial);
        if (escape) escape.CancelEscape();
        if (ownsPause) Time.timeScale = previousTimeScale;
        ownsPause = false;
        active = null;
    }
}
