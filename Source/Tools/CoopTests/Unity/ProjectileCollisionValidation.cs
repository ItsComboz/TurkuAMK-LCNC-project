using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

[InitializeOnLoad]
public static class ProjectileCollisionValidation
{
    static ProjectileCollisionValidation()
    {
        EditorApplication.playModeStateChanged += s => {
            if (s != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool("ProjectileCollisionReview", false)) return;
            SessionState.SetBool("ProjectileCollisionReview", false);
            new GameObject("Projectile collision matrix").AddComponent<ProjectileCollisionPlayer>();
        };
    }
    public static void Run()
    {
        if (!Application.dataPath.Contains("LCNC-MergeVerification-")) throw new Exception("Owned clone only");
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        EditorSceneManager.playModeStartScene = null;
        SessionState.SetBool("ProjectileCollisionReview", true); EditorApplication.EnterPlaymode();
    }
    public static void Build()
    {
        HorsingAround.Networking.Editor.NetworkCatalogBuilder.Rebuild();
        CoopPerformanceBuild.Build();
    }
}
