using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>Scene transitions shared by the main menu and future game flow.</summary>
[DisallowMultipleComponent]
public sealed class GameFlow : MonoBehaviour
{
    public const string MainMenuScenePath = "Assets/Scenes/MainMenu.unity";
    public const string FirstStageScenePath = "Assets/Scenes/Map Scenes/Stage 1.unity";

    [SerializeField] private string singlePlayerScene = FirstStageScenePath;
    private bool loading;

    public void StartSinglePlayer()
    {
        if (!Application.isPlaying || loading) return;
        if (!Application.CanStreamedLevelBeLoaded(singlePlayerScene))
        {
            Debug.LogError("Single-player scene is missing from the enabled build scenes: " + singlePlayerScene, this);
            return;
        }

        loading = true;
        Time.timeScale = 1;
        SceneManager.LoadSceneAsync(singlePlayerScene, LoadSceneMode.Single);
    }
}
