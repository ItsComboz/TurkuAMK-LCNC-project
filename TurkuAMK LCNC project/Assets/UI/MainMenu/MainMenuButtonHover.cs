using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>Pointer feedback on the artwork, independent of the entrance/layout transform.</summary>
[DisallowMultipleComponent, RequireComponent(typeof(Button))]
public sealed class MainMenuButtonHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    [SerializeField] private RectTransform visual;
    [SerializeField, Range(1, 1.2f)] private float hoverScale = 1.06f;
    [SerializeField, Min(.01f)] private float smoothingTime = .075f;

    private Button button;
    private bool pointerInside;
    private float currentScale = 1;

    public void Configure(RectTransform artwork)
    {
        visual = artwork;
        button = GetComponent<Button>();
        ResetScale();
    }

    private void OnEnable()
    {
        button = GetComponent<Button>();
        ResetScale();
    }

    private void OnDisable() => ResetScale();

    public void OnPointerEnter(PointerEventData eventData) => pointerInside = true;
    public void OnPointerExit(PointerEventData eventData) => pointerInside = false;

    private void LateUpdate() => AdvanceHover(Time.unscaledDeltaTime);

    public void AdvanceHover(float deltaSeconds)
    {
        if (!visual || !button) return;
        float target = pointerInside && button.IsInteractable() ? hoverScale : 1;
        float blend = 1 - Mathf.Exp(-Mathf.Max(0, deltaSeconds) / Mathf.Max(.01f, smoothingTime));
        currentScale = Mathf.Lerp(currentScale, target, blend);
        if (Mathf.Abs(currentScale - target) < .0001f) currentScale = target;
        visual.localScale = Vector3.one * currentScale;
    }

    private void ResetScale()
    {
        pointerInside = false;
        currentScale = 1;
        if (visual) visual.localScale = Vector3.one;
    }
}
