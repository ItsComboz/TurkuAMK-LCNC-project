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
            Require(!controller.GetComponentsInChildren<Image>().Any(image => image.name.StartsWith("foliage-")), "Wind layers remain active");
            var logoIntro = controller.GetComponentInChildren<MainMenuLogoIntro>();
            Require(logoIntro, "Logo intro missing");
            var logoImage = logoIntro.GetComponent<Image>();
            Require(logoImage.sprite && logoImage.preserveAspect, "Logo sprite/aspect ratio missing");
            Require(logoImage.sprite.texture.width == 2172 && logoImage.sprite.texture.height == 724, "Logo texture was resized on import");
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
                Require(logoImage.rectTransform.anchorMin == new Vector2(.5f, 1) &&
                    logoImage.rectTransform.anchorMax == new Vector2(.5f, 1), "Logo not anchored top-center");
                Require(logoImage.rectTransform.rect.width <= size.x * .8f + .01f, "Logo overflows narrow viewport");
                Require(Mathf.Abs(logoImage.rectTransform.rect.width / logoImage.rectTransform.rect.height -
                    logoImage.sprite.rect.width / logoImage.sprite.rect.height) < .001f, "Logo stretched");
            }

            ValidateLogoIntro(logoIntro);

            controller.Tick(0);
            var images = controller.GetComponentsInChildren<Image>();
            Require(!images.Any(image => image.name.StartsWith("Dust ")), "Dust particles still present");
            Require(images.Count(image => image.name.StartsWith("Exhaust 656 ")) == 3, "Generator exhaust missing");
            Require(images.Where(image => image is MainMenuLayerImage)
                .All(image => image.mainTexture.filterMode == FilterMode.Bilinear), "Animated texture can shimmer under subpixel motion");
            var initial = images.Select(image => image.rectTransform.anchoredPosition).ToArray();
            controller.Tick(1.4);
            Require(images.Where((image, index) => Vector2.Distance(initial[index], image.rectTransform.anchoredPosition) > .01f).Any(), "No animated layers");
            for (int i = 0; i < images.Length; i++)
                if (images[i].name == "horse" || images[i].name == "generator")
                    Require(images[i].rectTransform.anchoredPosition == initial[i], "Silhouette moved off the original background");
            Require(images.Where(image => image.name.StartsWith("Exhaust 656 "))
                .Any(image => image.color.a > .15f), "Generator exhaust is too faint");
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
            ValidateSpritePlacement(controller);
            for (int i = 0; i < images.Length; i++)
            {
                if (images[i] is MainMenuLayerImage)
                    Require(images[i].rectTransform.anchoredPosition == initial[i], "Static mode moved artwork");
                if (images[i].name.StartsWith("Exhaust "))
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
            foreach (double time in new[] { 0d, .15d, .4d, .725d, 1.3d, 1.4d, 2d })
            {
                Canvas.ForceUpdateCanvases();
                controller.Tick(time);
                controller.GetComponentInChildren<MainMenuLogoIntro>().SetElapsedTime(time);
                Canvas.ForceUpdateCanvases();
                camera.Render();
                RenderTexture previous = RenderTexture.active;
                RenderTexture.active = target;
                var texture = new Texture2D(1920,1080,TextureFormat.RGB24,false);
                texture.ReadPixels(new Rect(0,0,1920,1080),0,0);
                texture.Apply();
                File.WriteAllBytes(Path.Combine(output, "background-" + time.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture) + ".png"), texture.EncodeToPNG());
                if (time == 0 || time == 1.4)
                    ValidateFaceRendering(controller, camera, texture);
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

    private static void ValidateLogoIntro(MainMenuLogoIntro intro)
    {
        var opacity = intro.GetComponent<CanvasGroup>();
        var rect = (RectTransform)intro.transform;
        intro.SetElapsedTime(0);
        Vector2 start = rect.anchoredPosition;
        Require(opacity.alpha == 0, "Logo visible before entrance");
        intro.SetElapsedTime(.725);
        Require(opacity.alpha > .4f && opacity.alpha < .6f, "Logo does not fade gradually");
        Require(rect.anchoredPosition.y < start.y, "Logo does not slide down");
        Vector2 midway = rect.anchoredPosition;
        intro.SetTargetPosition(new Vector2(0, -12));
        Require(Mathf.Abs(opacity.alpha - .5f) < .01f && rect.anchoredPosition.y < midway.y,
            "Layout update restarted the intro");
        intro.SetTargetPosition(Vector2.zero);
        intro.SetElapsedTime(2);
        Vector2 settled = rect.anchoredPosition;
        Require(opacity.alpha == 1 && start.y > settled.y + 20, "Logo did not settle");
        intro.SetElapsedTime(100);
        Require(opacity.alpha == 1 && rect.anchoredPosition == settled, "Logo intro loops");
        Require(!opacity.blocksRaycasts && !opacity.interactable, "Logo intercepts input");
    }

    private static void ValidateFaceRendering(MainMenuBackground controller, Camera camera, Texture2D frame)
    {
        var horse = controller.GetComponentsInChildren<MainMenuLayerImage>()
            .Single(image => image.name == "horse");
        Color32[] withLayer = frame.GetPixels32();
        try
        {
            horse.enabled = false;
            Canvas.ForceUpdateCanvases();
            camera.Render();
            frame.ReadPixels(new Rect(0, 0, frame.width, frame.height), 0, 0);
            frame.Apply();
            Color32[] withoutLayer = frame.GetPixels32();
            float scale = Mathf.Min(frame.width / 1672f, frame.height / 941f);
            Vector2 origin = new Vector2((frame.width - 1672 * scale) / 2,
                (frame.height - 941 * scale) / 2);
            int minX = Mathf.CeilToInt(origin.x + 1172 * scale);
            int maxX = Mathf.FloorToInt(origin.x + 1283 * scale);
            int minY = Mathf.CeilToInt(origin.y + (941 - 719) * scale);
            int maxY = Mathf.FloorToInt(origin.y + (941 - 632) * scale);
            for (int y = minY; y <= maxY; y++)
                for (int x = minX; x <= maxX; x++)
                {
                    int index = y * frame.width + x;
                    Color32 a = withLayer[index], b = withoutLayer[index];
                    Require(Math.Abs(a.r - b.r) <= 1 && Math.Abs(a.g - b.g) <= 1 &&
                        Math.Abs(a.b - b.b) <= 1, "Horse animation paints over the face");
                }
        }
        finally
        {
            horse.enabled = true;
            Canvas.ForceUpdateCanvases();
        }
    }

    private static void ValidateSpritePlacement(MainMenuBackground controller)
    {
        foreach (var image in controller.GetComponentsInChildren<MainMenuLayerImage>())
        {
            image.canvasRenderer.cull = false;
            image.SetVerticesDirty();
            image.Rebuild(CanvasUpdate.PreRender);
            Mesh mesh = image.canvasRenderer.GetMesh();
            Require(mesh && mesh.vertexCount > 0, "Missing layer mesh: " + image.name);
            Rect rect = image.GetPixelAdjustedRect();
            Vector4 padding = UnityEngine.Sprites.DataUtility.GetPadding(image.sprite);
            Vector2 size = image.sprite.rect.size;
            Vector2 expectedMin = rect.min + Vector2.Scale(rect.size,
                new Vector2(padding.x / size.x, padding.y / size.y));
            Vector2 expectedMax = rect.max - Vector2.Scale(rect.size,
                new Vector2(padding.z / size.x, padding.w / size.y));
            Require(Vector2.Distance(mesh.bounds.min, expectedMin) < .01f &&
                Vector2.Distance(mesh.bounds.max, expectedMax) < .01f,
                "Trimmed sprite stretched outside its original position: " + image.name);
        }
    }
}
