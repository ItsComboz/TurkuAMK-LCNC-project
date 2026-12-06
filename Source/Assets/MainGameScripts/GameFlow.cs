using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>Scene transitions shared by the main menu and future game flow.</summary>
[DisallowMultipleComponent]
public sealed class GameFlow : MonoBehaviour
{
    public const string MainMenuScenePath = "Assets/Scenes/MainMenu.unity";
    public const string FirstStageScenePath = "Assets/Scenes/MapScenes/Stage1.unity";

    [SerializeField] private string singlePlayerScene = FirstStageScenePath;
    [Header("Quick blur dissolve")]
    [SerializeField] private Shader transitionBlurShader;
    [SerializeField, Min(.01f)] private float blurDuration = .16f;
    [SerializeField, Min(.01f)] private float dissolveDuration = .22f;
    private bool loading;

    private void Update()
    {
        if (GameplayInputGate.IsBlocked) return;
        var menu = GetComponent<MainMenuBackground>();
        if (menu && !menu.IsP2PVisible && !menu.IsLobbyVisible && Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
            QuitGame();
    }

    public void QuitGame()
    {
        if (!Application.isPlaying || loading || SceneTransition.IsTransitioning) return;
#if UNITY_EDITOR
        UnityEditor.EditorApplication.ExitPlaymode();
#else
        Application.Quit();
#endif
    }

    public void StartSinglePlayer()
    {
        if (!Application.isPlaying || loading) return;
        if (!Application.CanStreamedLevelBeLoaded(singlePlayerScene))
        {
            Debug.LogError("Single-player scene is missing from the enabled build scenes: " + singlePlayerScene, this);
            return;
        }

        if (HorsingAround.Networking.NetworkManager.Instance) HorsingAround.Networking.NetworkManager.Instance.StopSession();
        loading = true;
        Time.timeScale = 1;
        loading = SceneTransition.LoadScene(singlePlayerScene, transitionBlurShader, blurDuration, dissolveDuration);
        if (loading)
        {
            ItemPoolRunState.BeginNewRun();
        }
    }

    /// <summary>UI entry point on BOTH peers, once the existing P2P contract is connected.</summary>
    public void StartTwoPlayerCoop()
    {
        if (loading || !Application.isPlaying) return;
        if (HorsingAround.Networking.NetworkManager.Instance)
        { HorsingAround.Networking.NetworkManager.Instance.Lobby.ReadyUp(); return; }
        HorsingAround.Networking.NetworkManager.StartCoop(GetComponent<P2PSession>());
    }
}
