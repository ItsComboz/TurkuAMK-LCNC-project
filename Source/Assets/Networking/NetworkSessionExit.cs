using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace HorsingAround.Networking
{
    /// <summary>Finish an interrupted transition before removing the disconnected peer's hidden world.</summary>
    public sealed class NetworkSessionExit : MonoBehaviour
    {
        private Shader blur;
        internal static void ReturnToMenu(Shader shader)
        {
            var exit = new GameObject("Co-op session exit").AddComponent<NetworkSessionExit>();
            exit.blur = shader;
            DontDestroyOnLoad(exit.gameObject);
        }
        private IEnumerator Start()
        {
            Time.timeScale = 1;
            while (SceneTransition.IsTransitioning) yield return null;
            var menu = SceneManager.GetSceneByPath(GameFlow.MainMenuScenePath);
            if (!menu.isLoaded)
            {
                if (blur && SceneTransition.LoadScene(GameFlow.MainMenuScenePath, blur))
                    while (SceneTransition.IsTransitioning) yield return null;
                else yield return SceneManager.LoadSceneAsync(GameFlow.MainMenuScenePath);
            }
            else
            {
                SceneManager.SetActiveScene(menu);
                var stage = SceneManager.GetSceneByPath(GameFlow.FirstStageScenePath);
                if (stage.isLoaded) yield return SceneManager.UnloadSceneAsync(stage);
            }
            Time.timeScale = 1;
            Destroy(gameObject);
        }
    }
}
