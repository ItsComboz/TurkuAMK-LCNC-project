using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;

/// <summary>Connection-choice menu; actions can be bound independently of its artwork and layout.</summary>
[DisallowMultipleComponent, RequireComponent(typeof(MainMenuBackground))]
public sealed class P2PSetupMenu : MonoBehaviour
{
    [SerializeField] private UnityEvent onCreateOfferClicked = new UnityEvent();
    [SerializeField] private UnityEvent onAcceptOfferClicked = new UnityEvent();
    [SerializeField] private Shader transitionBlurShader;
    [SerializeField, Min(.01f)] private float blurDuration = .16f;
    [SerializeField, Min(.01f)] private float dissolveDuration = .22f;

    public UnityEvent CreateOfferClicked => onCreateOfferClicked;
    public UnityEvent AcceptOfferClicked => onAcceptOfferClicked;

    public void CreateOffer()
    {
        if (Application.isPlaying) GetComponent<P2PContractDialog>().OpenOffer();
        onCreateOfferClicked.Invoke();
    }
    public void AcceptOffer()
    {
        if (Application.isPlaying) GetComponent<P2PContractDialog>().OpenAccept();
        onAcceptOfferClicked.Invoke();
    }
    public void Open() => Switch(true);
    public void Back()
    {
        var dialog = GetComponent<P2PContractDialog>();
        if (dialog && dialog.IsOpen) { dialog.CloseTopLayer(); return; }
        Switch(false);
    }

    private void Switch(bool showP2P)
    {
        var menu = GetComponent<MainMenuBackground>();
        if (!Application.isPlaying || menu.IsP2PVisible == showP2P) return;
        SceneTransition.ChangeMenu(() => menu.SetP2PVisible(showP2P), transitionBlurShader, blurDuration, dissolveDuration);
    }

    private void Update()
    {
        if (GetComponent<MainMenuBackground>().IsP2PVisible && Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame) Back();
    }
}
