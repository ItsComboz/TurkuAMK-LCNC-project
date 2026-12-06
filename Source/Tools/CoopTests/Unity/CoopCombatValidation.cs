using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

[InitializeOnLoad]
public static class CoopCombatValidation
{
    static CoopCombatValidation() { EditorApplication.playModeStateChanged += s => {
        if (s != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool("CombatReview", false)) return;
        SessionState.SetBool("CombatReview", false);
        new GameObject("Co-op combat review").AddComponent<CoopCombatPlayer>().Initialize(SessionState.GetBool("CombatHost", false));
    }; }
    public static void Host() => Begin(true);
    public static void Guest() => Begin(false);
    static void Begin(bool host)
    {
        if (!Application.dataPath.Contains("LCNC-MergeVerification-")) throw new Exception("Owned clone only");
        SessionState.SetBool("CombatReview", true); SessionState.SetBool("CombatHost", host);
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single); EditorSceneManager.playModeStartScene = null;
        EditorApplication.EnterPlaymode();
    }
}
