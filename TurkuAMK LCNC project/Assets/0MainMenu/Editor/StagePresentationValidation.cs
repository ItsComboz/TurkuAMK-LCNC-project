using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Checks saved stage setup and audio references without changing open scenes.</summary>
public static class StagePresentationValidation
{
    [MenuItem("Tools/Stages/Validate presentation and audio")]
    public static void Run()
    {
        try
        {
            foreach (string guid in AssetDatabase.FindAssets("t:AudioClip", new[] { "Assets/Audio" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
                Require(clip && clip.length > 0 && clip.frequency > 0, "Audio import failed: " + path);
                Debug.Log("AUDIO_ASSET_VALID: " + path + " (" + clip.length.ToString("F3") + "s)");
            }

            foreach (var entry in EditorBuildSettings.scenes.Where(scene => scene.enabled))
            {
                var scene = EditorSceneManager.OpenPreviewScene(entry.path);
                try
                {
                    var roots = scene.GetRootGameObjects();
                    var sources = roots.SelectMany(root => root.GetComponentsInChildren<AudioSource>(true)).ToArray();
                    Require(sources.All(source => source.clip && source.enabled && !source.mute && source.volume > 0),
                        "Missing or muted saved audio in " + entry.path);
                    Require(roots.SelectMany(root => root.GetComponentsInChildren<AudioListener>()).Count(listener => listener.enabled) == 1,
                        "Expected exactly one audio listener in " + entry.path);
                    if (entry.path == GameFlow.MainMenuScenePath)
                    {
                        Require(sources.Length == 2 && sources.All(source => source.loop && source.playOnAwake), "Menu ambient loops");
                        Require(sources.Any(source => AssetDatabase.GetAssetPath(source.clip).StartsWith("Assets/Audio/menu_background/")),
                            "Menu ambience reference did not follow the renamed folder");
                    }
                    else
                    {
                        var presentation = roots.SelectMany(root => root.GetComponentsInChildren<StagePresentation>()).Single();
                        var settings = new SerializedObject(presentation);
                        var sprite = settings.FindProperty("stageTitle").objectReferenceValue as Sprite;
                        var intro = settings.FindProperty("introAudio").objectReferenceValue as AudioSource;
                        var music = settings.FindProperty("musicAudio").objectReferenceValue as AudioSource;
                        Require(sprite && sprite.texture.filterMode == FilterMode.Point &&
                            sprite.rect.size == new Vector2(sprite.texture.width, sprite.texture.height),
                            "Stage title is missing, sliced into pieces or resized");
                        Require(intro && intro.clip && !intro.loop && !intro.playOnAwake && intro.spatialBlend == 0, "Stage entrance audio");
                        Require(music && music.clip && music.loop && !music.playOnAwake && music.spatialBlend == 0, "Stage music loop");
                        Require(intro != music && intro.clip != music.clip, "Stage intro/music must use separate sources");
                        Require(presentation.GetComponent<CanvasScaler>().referenceResolution == new Vector2(1920, 1080), "Stage UI reference size");
                        var quit = presentation.GetComponent<StageQuitButton>();
                        Require(quit, "Stage Quit control missing");
                        var button = quit.GetComponentsInChildren<Button>().Single();
                        var quitImage = button.targetGraphic as Image;
                        Require(quitImage && quitImage.sprite && quitImage.sprite.texture.filterMode == FilterMode.Point,
                            "Quit sprite/pixel filtering missing");
                        Require(button.GetComponent<MainMenuButtonHover>() &&
                            button.GetComponentInParent<Canvas>().sortingOrder == short.MaxValue - 1,
                            "Quit hover or foreground sorting missing");
                    }
                }
                finally { EditorSceneManager.ClosePreviewScene(scene); }
            }
            Debug.Log("STAGE_PRESENTATION_AUDIO_VALIDATION_PASS");
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }
        catch (Exception error)
        {
            Debug.LogException(error);
            if (Application.isBatchMode) EditorApplication.Exit(1);
            else throw;
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
