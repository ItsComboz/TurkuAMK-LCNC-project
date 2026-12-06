using UnityEngine;

/// <summary>A one-shot menu entrance, independent of gameplay time and ambient loops.</summary>
[DisallowMultipleComponent, RequireComponent(typeof(RectTransform), typeof(CanvasGroup))]
public sealed class MainMenuLogoIntro : MonoBehaviour
{
    [SerializeField, Min(0)] private float delay = .15f;
    [SerializeField, Min(.01f)] private float duration = 1.15f;
    [SerializeField, Min(0)] private float slideDistance = 36;
    [SerializeField] private bool interactiveOnComplete;

    private RectTransform rect;
    private CanvasGroup opacity;
    private Vector2 targetPosition;
    private double startedAt;
    private float progress = 1;

    private void OnEnable()
    {
        startedAt = Time.unscaledTimeAsDouble;
        SetElapsedTime(Application.isPlaying ? 0 : delay + duration);
    }

    private void LateUpdate()
    {
        if (Application.isPlaying && progress < 1)
            SetElapsedTime(Time.unscaledTimeAsDouble - startedAt);
    }

    public void SetTargetPosition(Vector2 position)
    {
        targetPosition = position;
        Apply();
    }

    public void SetInteractiveOnComplete(bool interactive)
    {
        interactiveOnComplete = interactive;
        Apply();
    }

    /// <summary>Preview a particular moment without starting or looping another animation.</summary>
    public void SetElapsedTime(double seconds)
    {
        progress = Mathf.Clamp01((float)((seconds - delay) / Mathf.Max(.01f, duration)));
        Apply();
    }

    private void Apply()
    {
        if (!rect) rect = (RectTransform)transform;
        if (!opacity) opacity = GetComponent<CanvasGroup>();
        opacity.interactable = interactiveOnComplete && progress >= 1;
        opacity.blocksRaycasts = opacity.interactable;
        opacity.alpha = Mathf.SmoothStep(0, 1, progress);
        // Match the slide to the fade, with zero velocity at both ends.
        float slide = progress * progress * progress * (progress * (progress * 6 - 15) + 10);
        rect.anchoredPosition = targetPosition + Vector2.up * (slideDistance * (1 - slide));
    }
}
