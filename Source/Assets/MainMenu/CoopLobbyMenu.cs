using System.Collections;
using HorsingAround.Networking;
using UnityEngine;

/// <summary>Connection handoff and lobby navigation inside the existing menu.</summary>
[DisallowMultipleComponent]
public sealed class CoopLobbyMenu : MonoBehaviour
{
    private MainMenuBackground menu;
    private P2PSession peer;
    private bool joining;
    private void Awake() { menu = GetComponent<MainMenuBackground>(); peer = GetComponent<P2PSession>(); }
    private void Update()
    {
        var network = NetworkManager.Instance;
        if (!network && peer && peer.IsConnected && !joining) StartCoroutine(Join());
        if (network && network.Lobby.LocalInLobby && !menu.IsLobbyVisible && !SceneTransition.IsTransitioning)
            Switch(true);
        else if (!network && menu.IsLobbyVisible && !SceneTransition.IsTransitioning) Switch(false);
        if (menu.IsLobbyVisible && network) menu.RefreshLobby(network);
    }
    private IEnumerator Join()
    {
        joining = true;
        while (peer && peer.IsBusy) yield return null;
        var dialog = GetComponent<P2PContractDialog>();
        if (dialog && dialog.IsOpen) { dialog.Close(); while (dialog.IsOpen) yield return null; }
        while (SceneTransition.IsTransitioning) yield return null;
        if (peer && peer.IsConnected && !NetworkManager.Instance) NetworkManager.Attach(peer);
        joining = false;
    }
    private void Switch(bool lobby)
    {
        var shader = NetworkManager.Instance ? NetworkManager.Instance.Catalog.TransitionBlur : transitionShader;
        if (!shader) shader = Shader.Find("UI/SceneTransitionBlur");
        if (!SceneTransition.ChangeMenu(() => menu.SetLobbyVisible(lobby), shader)) menu.SetLobbyVisible(lobby);
        transitionShader = shader;
    }
    private Shader transitionShader;
    public void ReadyUp() => NetworkManager.Instance?.Lobby.ReadyUp();
    public void LeaveLobby() => NetworkManager.Instance?.Lobby.Leave();
}
