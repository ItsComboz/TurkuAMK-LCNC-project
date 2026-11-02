using UnityEngine;

/// <summary>Scene transitions shared by the main menu and future game flow.</summary>
[DisallowMultipleComponent]
public sealed class GameFlow : MonoBehaviour
{
    public const string MainMenuScenePath = "Assets/Scenes/ItemsSetup.unity";
    public const string FirstStageScenePath = "Assets/Scenes/MapScenes/Stage1.unity";

    [SerializeField] private string singlePlayerScene = FirstStageScenePath;
    [Header("Quick blur dissolve")]
    [SerializeField] private Shader transitionBlurShader;
    [SerializeField, Min(.01f)] private float blurDuration = .16f;
    [SerializeField, Min(.01f)] private float dissolveDuration = .22f;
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
        loading = SceneTransition.LoadScene(singlePlayerScene, transitionBlurShader, blurDuration, dissolveDuration);
        if (loading)
        {
            ItemPoolRunState.BeginNewRun();
        }
    }
}
