using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Run via menu or -executeMethod MainMenuBackgroundValidation.Run.</summary>
public static class MainMenuBackgroundValidation
{
    [MenuItem("Tools/Main Menu/Validate responsive background")]
    public static void Run()
    {
        try
        {
            Validate();
            Debug.Log("MAIN_MENU_VALIDATION_PASS");
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }
        catch (Exception error)
        {
            Debug.LogException(error);
            if (Application.isBatchMode) EditorApplication.Exit(1);
            else throw;
        }
    }

    private static void Validate()
    {
        // A preview scene keeps the user's currently open scenes untouched.
        var scene = EditorSceneManager.OpenPreviewScene("Assets/Scenes/MainMenu.unity");
        try
        {
            var controller = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<MainMenuBackground>()).Single();
            controller.Rebuild();
            var canvas = controller.GetComponent<Canvas>();
            var scaler = controller.GetComponent<CanvasScaler>();
            Require(scaler.referenceResolution == new Vector2(1920, 1080), "Reference resolution");
            Require(!controller.GetComponentsInChildren<Selectable>().Any(), "Background has interactive UI");
            Require(controller.GetComponentsInChildren<Image>().All(image => !image.raycastTarget), "Raycast target");
            Require(controller.GetComponentsInChildren<Image>().All(image => image.sprite || image.transform == controller.transform.GetChild(0)), "Missing sprite reference");
            Require(controller.GetComponentsInChildren<RectMask2D>().Length == 1, "Cloud clipping mask");
            var stage = controller.transform.GetChild(0).GetChild(0) as RectTransform;
            Require(stage != null && stage.sizeDelta == new Vector2(1672, 941), "Source-pixel stage");

            // Temporarily use world-space layout so editor Game View size cannot override test dimensions.
            canvas.renderMode = RenderMode.WorldSpace;
            scaler.enabled = false;
            var canvasRect = (RectTransform)controller.transform;
            foreach (Vector2 size in new[] { new Vector2(1920,1080), new Vector2(1280,720),
                new Vector2(1024,768), new Vector2(2560,1080), new Vector2(1080,1920) })
            {
                canvasRect.sizeDelta = size;
                controller.Tick(0);
                Vector2 fitted = Vector2.Scale(stage.sizeDelta, stage.localScale);
                Require(fitted.x <= size.x + .01f && fitted.y <= size.y + .01f, "Artwork cropped at " + size);
                Require(Mathf.Abs(stage.localScale.x - stage.localScale.y) < .00001f, "Artwork stretched");
                Require(Mathf.Abs(fitted.x-size.x) < .01f || Mathf.Abs(fitted.y-size.y) < .01f, "Artwork not fitted");
            }

            controller.Tick(0);
            var images = controller.GetComponentsInChildren<Image>();
            var initial = images.Select(image => image.rectTransform.anchoredPosition).ToArray();
            controller.Tick(1.4);
            Require(images.Where((image, index) => Vector2.Distance(initial[index], image.rectTransform.anchoredPosition) > .01f).Any(), "No animated layers");
            // At a cloud wrap, the second copy must take over at the same position.
            foreach (double seam in new[] { 1800d, 2400d })
            {
                controller.Tick(seam - .001);
                var before = images.Where(image => image.name.StartsWith("cloud-")).ToArray();
                var positions = before.Select(image => image.rectTransform.anchoredPosition).ToArray();
                controller.Tick(seam);
                for (int i = 0; i < before.Length; i++)
                {
                    float dx = Mathf.Abs(before[i].rectTransform.anchoredPosition.x - positions[i].x);
                    Require(dx < .01f || Mathf.Abs(dx-1672) < .01f, "Cloud seam discontinuity");
                }
            }
            for (int i = 0; i <= 360; i++)
            {
                controller.Tick(i / 30d);
                foreach (Image image in images)
                {
                    Vector2 position = image.rectTransform.anchoredPosition;
                    Require(!float.IsNaN(position.x) && !float.IsInfinity(position.y), "Invalid animation value");
                    Require(image.color.a >= 0 && image.color.a <= 1, "Invalid opacity");
                }
            }
            Require(controller.GetComponentsInChildren<Image>().Length == images.Length, "Animation created objects");

            var settings = new SerializedObject(controller);
            settings.FindProperty("motionStrength").floatValue = 0;
            settings.ApplyModifiedPropertiesWithoutUndo();
            controller.Tick(123);
            for (int i = 0; i < images.Length; i++)
            {
                if (images[i] is MainMenuLayerImage)
                    Require(images[i].rectTransform.anchoredPosition == initial[i], "Static mode moved artwork");
                if (images[i].name.StartsWith("Dust ") || images[i].name.StartsWith("Exhaust "))
                    Require(images[i].color.a == 0, "Static mode retained particles");
            }
            settings.FindProperty("motionStrength").floatValue = 1;
            settings.ApplyModifiedPropertiesWithoutUndo();

            // Verify disabling/rebuilding doesn't leave duplicate layers.
            controller.Rebuild();
            Require(controller.GetComponentsInChildren<Image>().Length == images.Length, "Duplicate generated layers");
            RenderPreview(controller, canvas);
        }
        finally { EditorSceneManager.ClosePreviewScene(scene); }
    }

    private static void RenderPreview(MainMenuBackground controller, Canvas canvas)
    {
        string output = Environment.GetEnvironmentVariable("LCNC_MENU_VALIDATION_OUTPUT");
        if (string.IsNullOrEmpty(output)) return;
        Directory.CreateDirectory(output);
        var cameraObject = new GameObject("Validation camera");
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(cameraObject, controller.gameObject.scene);
        var camera = cameraObject.AddComponent<Camera>();
        camera.orthographic = true;
        camera.orthographicSize = 540;
        camera.transform.position = new Vector3(0, 0, -100);
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = Color.black;
        camera.scene = controller.gameObject.scene;
        canvas.renderMode = RenderMode.ScreenSpaceCamera;
        canvas.worldCamera = camera;
        canvas.planeDistance = 10;
        var target = new RenderTexture(1920, 1080, 24);
        target.Create();
        camera.targetTexture = target;
        try
        {
            // Warm up the camera-backed canvas after changing its render mode.
            camera.Render();
            foreach (double time in new[] { 0d, 1.4d, 20d })
            {
                Canvas.ForceUpdateCanvases();
                controller.Tick(time);
                Canvas.ForceUpdateCanvases();
                camera.Render();
                RenderTexture previous = RenderTexture.active;
                RenderTexture.active = target;
                var texture = new Texture2D(1920,1080,TextureFormat.RGB24,false);
                texture.ReadPixels(new Rect(0,0,1920,1080),0,0);
                texture.Apply();
                File.WriteAllBytes(Path.Combine(output, "background-" + time.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + ".png"), texture.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(texture);
                RenderTexture.active = previous;
            }
        }
        finally
        {
            camera.targetTexture = null;
            target.Release();
            UnityEngine.Object.DestroyImmediate(target);
            UnityEngine.Object.DestroyImmediate(cameraObject);
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
