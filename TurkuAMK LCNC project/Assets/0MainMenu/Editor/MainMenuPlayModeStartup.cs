using UnityEditor;
using UnityEditor.SceneManagement;

/// <summary>Play enters the menu even while a gameplay scene is open for editing.</summary>
[InitializeOnLoad]
public static class MainMenuPlayModeStartup
{
    static MainMenuPlayModeStartup()
    {
        EditorSceneManager.playModeStartScene =
            AssetDatabase.LoadAssetAtPath<SceneAsset>(GameFlow.MainMenuScenePath);
    }
}
