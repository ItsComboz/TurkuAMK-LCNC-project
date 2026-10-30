using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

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
            var flow = controller.GetComponent<GameFlow>();
            Require(flow, "Main menu GameFlow missing");
            var setup = controller.GetComponent<P2PSetupMenu>();
            Require(setup && controller.CoOpClicked.GetPersistentTarget(0) == setup &&
                controller.CoOpClicked.GetPersistentMethodName(0) == nameof(P2PSetupMenu.Open), "Co-op does not open the same-scene setup menu");
            var flowSettings = new SerializedObject(flow);
            var blurShader = flowSettings.FindProperty("transitionBlurShader").objectReferenceValue as Shader;
            Require(blurShader && blurShader.isSupported && !UnityEditor.ShaderUtil.ShaderHasError(blurShader),
                "Scene transition blur shader is missing or failed to compile");
            Require(controller.SinglePlayerClicked.GetPersistentEventCount() == 1 &&
                controller.SinglePlayerClicked.GetPersistentTarget(0) == flow &&
                controller.SinglePlayerClicked.GetPersistentMethodName(0) == nameof(GameFlow.StartSinglePlayer),
                "Single Player is not wired to GameFlow.StartSinglePlayer");
            var buildScenes = EditorBuildSettings.scenes.Where(entry => entry.enabled).ToArray();
            Require(buildScenes.Length >= 2 && buildScenes[0].path == GameFlow.MainMenuScenePath &&
                buildScenes.Any(entry => entry.path == GameFlow.FirstStageScenePath), "Menu/stage build scene setup");
            Require(AssetDatabase.GetAssetPath(EditorSceneManager.playModeStartScene) == GameFlow.MainMenuScenePath,
                "Editor Play does not start in MainMenu");
            controller.Rebuild();
            ValidateGeneratorAudio(controller);
            var canvas = controller.GetComponent<Canvas>();
            var scaler = controller.GetComponent<CanvasScaler>();
            Require(scaler.referenceResolution == new Vector2(1920, 1080), "Reference resolution");
            Require(controller.GetComponentsInChildren<Button>().Length == 2, "Expected two menu buttons");
            Require(controller.GetComponent<GraphicRaycaster>(), "Menu raycaster missing");
            Require(controller.GetComponentsInChildren<Image>().All(image => image.raycastTarget ==
                (image.GetComponentInParent<Button>() != null)), "Only button artwork should receive raycasts");
            var events = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<EventSystem>()).Single();
            Require(events.GetComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>(), "Input System UI module missing");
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
                Require(Mathf.Abs(fitted.x - size.x) < .01f || Mathf.Abs(fitted.y - size.y) < .01f, "Artwork not fitted");
                Require(logoImage.rectTransform.anchorMin == new Vector2(.5f, 1) &&
                    logoImage.rectTransform.anchorMax == new Vector2(.5f, 1), "Logo not anchored top-center");
                Require(logoImage.rectTransform.rect.width <= size.x * .8f + .01f, "Logo overflows narrow viewport");
                Require(Mathf.Abs(logoImage.rectTransform.rect.width / logoImage.rectTransform.rect.height -
                    logoImage.sprite.rect.width / logoImage.sprite.rect.height) < .001f, "Logo stretched");
                var buttons = controller.GetComponentsInChildren<Button>();
                var first = (RectTransform)buttons.Single(button => button.name == "Single Player Button").transform;
                var second = (RectTransform)buttons.Single(button => button.name == "Co-op Button").transform;
                Require(Mathf.Abs(first.anchoredPosition.x - second.anchoredPosition.x) < .01f, "Buttons not centered");
                Require(first.anchoredPosition.y - first.rect.height / 2 >
                    second.anchoredPosition.y + second.rect.height / 2, "Buttons overlap or order is wrong");
                Require(buttons.All(button => ((RectTransform)button.transform).rect.width * 1.06f <= size.x + .01f),
                    "Hovered button overflows viewport");
            }

            ValidateLogoIntro(logoIntro);
            ValidateButtons(controller, events);

            controller.Tick(0);
            var images = controller.GetComponentsInChildren<Image>();
            var cloudForeground = images.Single(image => image.name == "Foreground above clouds");
            Require(cloudForeground.sprite.rect.size == new Vector2(1672, 108) &&
                !cloudForeground.raycastTarget, "Cloud foreground artwork or size missing");
            Require(images.Where(image => image.name.StartsWith("cloud-"))
                .All(image => image.transform.parent == cloudForeground.transform.parent &&
                    image.transform.GetSiblingIndex() < cloudForeground.transform.GetSiblingIndex()),
                "Clouds must render behind the original foreground silhouettes");
            Require(!images.Any(image => image.name.StartsWith("Dust ")), "Dust particles still present");
            Require(images.Count(image => image.name.StartsWith("Exhaust 656 ")) == 3, "Generator exhaust missing");
            Require(images.All(image => image.material && image.material.shader.name == "UI/MainMenuPixelArt"),
                "Menu artwork does not share the pixel-art shader");
            Require(images.Where(image => image.sprite).All(image => image.mainTexture.filterMode == FilterMode.Point),
                "Menu artwork has inconsistent texture filtering");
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
                    Require(dx < .01f || Mathf.Abs(dx - 1672) < .01f, "Cloud seam discontinuity");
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
            ValidateP2PPanel(controller);
            RenderPreview(controller, canvas);
        }
        finally { EditorSceneManager.ClosePreviewScene(scene); }
    }

    private static void ValidateP2PPanel(MainMenuBackground controller)
    {
        var setup = controller.GetComponent<P2PSetupMenu>();
        var background = controller.GetComponentsInChildren<Image>().Single(image => image.name == "Original background");
        var sounds = controller.GetComponentsInChildren<AudioSource>();
        int create = 0, accept = 0;
        UnityEngine.Events.UnityAction created = () => create++;
        UnityEngine.Events.UnityAction accepted = () => accept++;
        setup.CreateOfferClicked.AddListener(created);
        setup.AcceptOfferClicked.AddListener(accepted);
        try
        {
            controller.SetP2PVisible(true);
            var buttons = controller.GetComponentsInChildren<Button>();
            Require(buttons.Length == 3, "Setup needs Create Offer, Accept Offer and Return");
            var first = buttons.Single(button => button.name == "Create Offer Button");
            var second = buttons.Single(button => button.name == "Accept Offer Button");
            var back = buttons.Single(button => button.name == "Return Button");
            first.onClick.Invoke();
            second.onClick.Invoke();
            Require(create == 1 && accept == 1, "Setup click events do not route independently");
            Require(first.navigation.selectOnUp == back && second.navigation.selectOnDown == back &&
                back.navigation.selectOnDown == first, "Three-button navigation");
            foreach (Vector2 size in new[] { new Vector2(1920, 1080), new Vector2(1024, 768), new Vector2(2560, 1080), new Vector2(1080, 1920) })
            {
                ((RectTransform)controller.transform).sizeDelta = size;
                controller.Tick(0);
                var a = (RectTransform)first.transform;
                var b = (RectTransform)second.transform;
                var c = (RectTransform)back.transform;
                Require(a.anchoredPosition.y - a.rect.height / 2 > b.anchoredPosition.y + b.rect.height / 2 &&
                    b.anchoredPosition.y - b.rect.height / 2 > c.anchoredPosition.y + c.rect.height / 2, "Setup buttons overlap");
                Require(buttons.All(button => ((RectTransform)button.transform).rect.width * 1.06f <= size.x), "Setup hover overflows");
            }
            Require(controller.GetComponentsInChildren<Image>().Single(image => image.name == "P2P Setup Title").sprite.texture.filterMode == FilterMode.Point,
                "Setup title pixel style");
            controller.SetP2PVisible(false);
            Require(controller.GetComponentsInChildren<Button>().Length == 2 &&
                controller.GetComponentsInChildren<Image>().Contains(background) &&
                controller.GetComponentsInChildren<AudioSource>().SequenceEqual(sounds), "Menu swap recreated background or sounds");
        }
        finally
        {
            setup.CreateOfferClicked.RemoveListener(created);
            setup.AcceptOfferClicked.RemoveListener(accepted);
            if (controller.IsP2PVisible) controller.SetP2PVisible(false);
        }
    }

    private static void ValidateGeneratorAudio(MainMenuBackground controller)
    {
        var audio = new SerializedObject(controller).FindProperty("generatorAudio").objectReferenceValue as AudioSource;
        Require(audio && audio.clip && audio.loop && audio.playOnAwake, "Generator loop audio missing");
        Require(audio.spatialBlend == 0, "Menu generator audio should be audible in 2D");
        Require(AssetDatabase.GetAssetPath(audio.clip) ==
            "Assets/Audio/agregate/freesound_community-diesel-power-generator-33638.mp3", "Wrong generator clip");
        for (Transform parent = audio.transform; parent; parent = parent.parent)
            Require((parent.gameObject.hideFlags & HideFlags.DontSave) == 0, "Generator audio is on an unsaved generated object");

        float volume = audio.volume;
        audio.volume = .27f;
        controller.Rebuild();
        controller.enabled = false;
        Require(audio, "Disabling background deleted generator audio");
        controller.enabled = true;
        Require(controller.GetComponentsInChildren<AudioSource>().Contains(audio) &&
            Mathf.Approximately(audio.volume, .27f), "Rebuilding background replaced generator audio/settings");
        audio.volume = volume;
        controller.Tick(0);
        var visual = controller.GetComponentsInChildren<MainMenuLayerImage>().Single(image => image.name == "generator");
        Require(Vector3.Distance(audio.transform.position, visual.transform.position) < .01f,
            "Audio object does not follow generator position");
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
            foreach (double time in new[] { 0d, .15d, .4d, .725d, 1.3d, 1.4d, 2d, 600d, 1200d, 1799d })
            {
                Canvas.ForceUpdateCanvases();
                controller.Tick(time);
                foreach (var intro in controller.GetComponentsInChildren<MainMenuLogoIntro>()) intro.SetElapsedTime(time);
                Canvas.ForceUpdateCanvases();
                camera.Render();
                if (time == 0 || time == 1.4) ValidateButtonRaycasts(controller, camera, time > 1.3);
                RenderTexture previous = RenderTexture.active;
                RenderTexture.active = target;
                var texture = new Texture2D(1920, 1080, TextureFormat.RGB24, false);
                texture.ReadPixels(new Rect(0, 0, 1920, 1080), 0, 0);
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

    private static void ValidateButtons(MainMenuBackground controller, EventSystem events)
    {
        int singles = 0, coops = 0;
        UnityEngine.Events.UnityAction onSingle = () => singles++;
        UnityEngine.Events.UnityAction onCoop = () => coops++;
        controller.SinglePlayerClicked.AddListener(onSingle);
        controller.CoOpClicked.AddListener(onCoop);
        try
        {
            var buttons = controller.GetComponentsInChildren<Button>();
            var single = buttons.Single(button => button.name == "Single Player Button");
            var coop = buttons.Single(button => button.name == "Co-op Button");
            var pointer = new PointerEventData(events) { button = PointerEventData.InputButton.Left };
            foreach (Button button in buttons)
            {
                var intro = button.GetComponent<MainMenuLogoIntro>();
                intro.SetElapsedTime(0);
                button.OnPointerClick(pointer);
                Require(singles == 0 && coops == 0, "Invisible button can be clicked");
            }
            foreach (Button button in buttons) button.GetComponent<MainMenuLogoIntro>().SetElapsedTime(2);
            single.OnPointerClick(pointer);
            Require(singles == 1 && coops == 0, "Single player click routing");
            coop.OnPointerClick(pointer);
            Require(singles == 1 && coops == 1, "Co-op click routing");
            Require(single.navigation.selectOnDown == coop && coop.navigation.selectOnUp == single, "Button navigation");
            foreach (Button button in buttons)
            {
                var hover = button.GetComponent<MainMenuButtonHover>();
                var visual = button.targetGraphic.rectTransform;
                Vector2 position = ((RectTransform)button.transform).anchoredPosition;
                ExecuteEvents.Execute(button.gameObject, pointer, ExecuteEvents.pointerEnterHandler);
                hover.AdvanceHover(1f / 60);
                Require(visual.localScale.x > 1 && visual.localScale.x < 1.06f, "Hover scale jumps instantly");
                for (int i = 0; i < 30; i++) hover.AdvanceHover(1f / 60);
                float enlarged = visual.localScale.x;
                Require(enlarged > 1.055f && enlarged <= 1.06f, "Hover scale missing");
                ExecuteEvents.Execute(button.gameObject, pointer, ExecuteEvents.pointerExitHandler);
                hover.AdvanceHover(1f / 60);
                Require(visual.localScale.x < enlarged && visual.localScale.x > 1, "Hover exit jumps instantly");
                for (int i = 0; i < 60; i++) hover.AdvanceHover(1f / 60);
                Require(Mathf.Abs(visual.localScale.x - 1) < .001f, "Hover exit did not settle");
                Require(((RectTransform)button.transform).anchoredPosition == position, "Hover changed button layout");
            }
            controller.Rebuild();
            controller.GetComponentsInChildren<Button>().Single(button => button.name == "Single Player Button").OnPointerClick(pointer);
            Require(singles == 2 && coops == 1, "Rebuild lost or duplicated click event listeners");
        }
        finally
        {
            controller.SinglePlayerClicked.RemoveListener(onSingle);
            controller.CoOpClicked.RemoveListener(onCoop);
        }
    }

    private static void ValidateButtonRaycasts(MainMenuBackground controller, Camera camera, bool visible)
    {
        var events = controller.gameObject.scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<EventSystem>()).Single();
        foreach (Button button in controller.GetComponentsInChildren<Button>())
        {
            var pointer = new PointerEventData(events)
            {
                position = RectTransformUtility.WorldToScreenPoint(camera, button.transform.position)
            };
            var hits = new System.Collections.Generic.List<RaycastResult>();
            controller.GetComponent<GraphicRaycaster>().Raycast(pointer, hits);
            Require(hits.Any(hit => hit.gameObject.GetComponentInParent<Button>() == button) == visible,
                visible ? "Visible menu button is not receiving pointer input" : "Hidden button blocks pointer input");
        }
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
