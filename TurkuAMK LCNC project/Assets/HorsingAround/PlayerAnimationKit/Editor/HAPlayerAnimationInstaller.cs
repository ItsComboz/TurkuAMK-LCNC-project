using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace HorsingAround.AnimationKit.Editor
{
    public sealed class HAPlayerAnimationInstaller : EditorWindow
    {
        private const string KitRoot = "Assets/HorsingAround/PlayerAnimationKit";
        private static readonly string[] Directions = { "Down", "Up", "Left", "Right" };
        private static readonly Vector2[] Positions = { Vector2.down, Vector2.up, Vector2.left, Vector2.right };
        private GameObject player;
        private Animator animator;
        private SpriteRenderer rendererTarget;
        private float fps = 10f;
        private bool matchCurrentHeight = true;
        private Vector2 scroll;
        private string status = "Select the real player in the Hierarchy, then click USE SELECTED PLAYER.";

        [MenuItem("Tools/Horsing Around/Install Player Animations")]
        public static void Open()
        {
            var window = GetWindow<HAPlayerAnimationInstaller>("Player Animations");
            window.minSize = new Vector2(460, 430);
            window.UseSelection();
        }

        private void OnGUI()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.LabelField("HORSING AROUND - PLAYER ANIMATIONS", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("Four-direction idle + walk. No manual slicing or Blend Tree wiring. " +
                "Existing movement, physics, attack scripts and original assets are not replaced.", MessageType.Info);
            if (GUILayout.Button("1. USE SELECTED PLAYER", GUILayout.Height(32))) UseSelection();
            player = (GameObject)EditorGUILayout.ObjectField("Player root", player, typeof(GameObject), true);
            animator = (Animator)EditorGUILayout.ObjectField("Animator", animator, typeof(Animator), true);
            rendererTarget = (SpriteRenderer)EditorGUILayout.ObjectField("Body SpriteRenderer", rendererTarget, typeof(SpriteRenderer), true);
            fps = EditorGUILayout.Slider("Walk FPS", fps, 4f, 16f);
            matchCurrentHeight = EditorGUILayout.Toggle("Match current visual height", matchCurrentHeight);
            EditorGUILayout.Space();
            EditorGUILayout.HelpBox("The Animator must be on the body renderer or one of its parents. " +
                "If your character has several renderers, check the Body SpriteRenderer above. " +
                "Stop Play mode before installing.", MessageType.None);
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode || !player || !rendererTarget))
                if (GUILayout.Button("2. INSTALL ANIMATIONS", GUILayout.Height(42))) InstallWithDialog();
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode || !player || !player.GetComponent<HAPlayerAnimationLink>()))
                if (GUILayout.Button("RESTORE PREVIOUS SETUP", GUILayout.Height(26))) Restore();
            EditorGUILayout.Space();
            EditorGUILayout.HelpBox(status, MessageType.Info);
            EditorGUILayout.LabelField("After install: Ctrl+S, then test the player's usual movement keys.", EditorStyles.wordWrappedLabel);
            EditorGUILayout.EndScrollView();
        }

        private void UseSelection()
        {
            var selected = Selection.activeGameObject;
            if (!selected || !selected.scene.IsValid()) return;
            player = selected;
            foreach (var behaviour in selected.GetComponentsInParent<MonoBehaviour>(true))
                if (behaviour && (behaviour.GetType().Name == "PlayerMovement" || behaviour.GetType().Name == "PlayerAnimator"))
                { player = behaviour.gameObject; break; }
            var driver = FindDriver(player);
            if (driver)
            {
                var serialized = new SerializedObject(driver);
                animator = ReadReference<Animator>(serialized, "animator");
                rendererTarget = ReadReference<SpriteRenderer>(serialized, "spriteRenderer");
            }
            else { animator = null; rendererTarget = null; }
            if (!rendererTarget)
            {
                var candidates = player.GetComponentsInChildren<SpriteRenderer>(true)
                    .Where(s => s.GetComponentInParent<ParticleSystem>() == null).ToArray();
                rendererTarget = candidates.FirstOrDefault(s => s.gameObject == player) ??
                    candidates.FirstOrDefault(s => s.name.ToLowerInvariant().Contains("visual")) ?? candidates.FirstOrDefault();
            }
            if (!animator && rendererTarget)
            {
                Transform t = rendererTarget.transform;
                while (t && (t == player.transform || t.IsChildOf(player.transform)))
                {
                    animator = t.GetComponent<Animator>();
                    if (animator || t == player.transform) break;
                    t = t.parent;
                }
            }
            status = player.GetComponent<HAPlayerAnimationLink>()
                ? "This player already has the kit. Restore the previous setup before reinstalling."
                : "Check the player and body renderer above, then press INSTALL ANIMATIONS.";
            Repaint();
        }

        private static Behaviour FindDriver(GameObject root)
        {
            return root.GetComponents<MonoBehaviour>().FirstOrDefault(b => b && b.GetType().Name == "PlayerAnimator");
        }

        private static T ReadReference<T>(SerializedObject serialized, string name) where T : Object
        {
            var property = serialized.FindProperty(name);
            return property != null && property.propertyType == SerializedPropertyType.ObjectReference
                ? property.objectReferenceValue as T : null;
        }

        private void InstallWithDialog()
        {
            try { Install(); }
            catch (Exception e)
            {
                status = "Installation stopped: " + e.Message;
                Debug.LogException(e);
                EditorUtility.DisplayDialog("Player animation installation stopped", e.Message +
                    "\n\nOriginal assets are not overwritten. If scene settings changed, use RESTORE PREVIOUS SETUP.", "OK");
            }
        }

        private void Install()
        {
            if (!player || !player.scene.IsValid() || EditorUtility.IsPersistent(player))
                throw new InvalidOperationException("Select a player instance in an open scene or Prefab Mode.");
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Stop Play mode first.");
            if (player.GetComponent<HAPlayerAnimationLink>())
                throw new InvalidOperationException("Already installed. Use RESTORE PREVIOUS SETUP before reinstalling.");
            if (!rendererTarget || !(rendererTarget.transform == player.transform || rendererTarget.transform.IsChildOf(player.transform)))
                throw new InvalidOperationException("Body renderer must belong to the selected player.");
            if (animator && !(rendererTarget.transform == animator.transform || rendererTarget.transform.IsChildOf(animator.transform)))
                throw new InvalidOperationException("Animator must be on the body renderer or one of its parents.");
            if (animator && !(animator.transform == player.transform || animator.transform.IsChildOf(player.transform)))
                throw new InvalidOperationException("Animator must belong to the selected player.");
            if (animator && rendererTarget.GetComponentsInParent<Animator>(true).Any(a => a != animator && a.transform.IsChildOf(animator.transform)))
                throw new InvalidOperationException("There is another Animator between the chosen Animator and body. Choose the closest Animator.");

            var driver = FindDriver(player);
            var previousKit = player.GetComponent<HAPlayerAnimationLink>();
            if (previousKit) throw new InvalidOperationException("Restore the previous installation first.");
            if (driver)
            {
                var so = new SerializedObject(driver);
                if (so.FindProperty("animator") == null || so.FindProperty("spriteRenderer") == null)
                    throw new InvalidOperationException("PlayerAnimator fields differ from the supplied script. Do not install over an unknown driver.");
            }
            RuntimeAnimatorController oldController = animator ? animator.runtimeAnimatorController : null;
            AnimatorController sourceController = UnwrapController(oldController);
            List<AnimatorState> idleStates = new List<AnimatorState>();
            List<AnimatorState> walkStates = new List<AnimatorState>();
            if (sourceController)
            {
                foreach (var layer in sourceController.layers) FindLocomotion(layer.stateMachine, idleStates, walkStates);
                if (idleStates.Count != 1 || walkStates.Count != 1)
                    throw new InvalidOperationException("Existing controller must contain exactly one Idle state and one Walk state. " +
                        "Installation stopped to protect custom attack states. Found Idle=" + idleStates.Count + ", Walk=" + walkStates.Count);
                CheckParameter(sourceController, "MoveX", AnimatorControllerParameterType.Float);
                CheckParameter(sourceController, "MoveY", AnimatorControllerParameterType.Float);
                CheckParameter(sourceController, "IsMoving", AnimatorControllerParameterType.Bool);
            }
            if (oldController && !sourceController)
                throw new InvalidOperationException("Unsupported controller type. Original setup has not been changed.");
            if (!EditorUtility.DisplayDialog("Install player animations?",
                "Player: " + player.name + "\nBody: " + rendererTarget.name +
                "\n\nA new controller copy and clips will be created. Old assets, movement and physics are kept. " +
                "Idle uses a still pose from the new art so proportions stay consistent.", "Install", "Cancel")) return;

            string generatedRoot = KitRoot + "/Generated";
            EnsureFolder(generatedRoot);
            string folder = AssetDatabase.GenerateUniqueAssetPath(generatedRoot + "/" + SafeName(player.name));
            EnsureFolder(folder);
            EnsureFolder(folder + "/Frames");
            EnsureFolder(folder + "/Clips");
            string bindingPath = animator ? AnimationUtility.CalculateTransformPath(rendererTarget.transform, animator.transform) : "";
            float ppu = 128f;
            float pivotY = 0.5f;
            float oldBottom;
            float oldHeight;
            if (matchCurrentHeight && TryVisibleMetrics(rendererTarget.sprite, out oldHeight, out oldBottom))
            {
                ppu = Mathf.Clamp(104f / oldHeight, 1f, 16384f);
                pivotY = Mathf.Clamp01((12f - oldBottom * ppu) / 128f);
            }
            var sprites = new Sprite[4][];
            for (int d = 0; d < 4; d++)
            {
                sprites[d] = new Sprite[8];
                for (int f = 0; f < 8; f++)
                {
                    string file = "Horse_Walk" + Directions[d] + "_" + f.ToString("00") + ".png";
                    string source = KitRoot + "/Art/Frames/" + file;
                    string dest = folder + "/Frames/" + file;
                    if (!AssetDatabase.CopyAsset(source, dest))
                        throw new IOException("Could not copy frame: " + source);
                    var importer = AssetImporter.GetAtPath(dest) as TextureImporter;
                    if (!importer) throw new IOException("Could not import: " + dest);
                    importer.textureType = TextureImporterType.Sprite;
                    importer.spriteImportMode = SpriteImportMode.Single;
                    importer.spritePixelsPerUnit = ppu;
                    importer.spritePivot = new Vector2(0.5f, pivotY);
                    var settings = new TextureImporterSettings();
                    importer.ReadTextureSettings(settings);
                    settings.spriteAlignment = (int)SpriteAlignment.Custom;
                    settings.spritePivot = new Vector2(0.5f, pivotY);
                    settings.spriteMeshType = SpriteMeshType.FullRect;
                    importer.SetTextureSettings(settings);
                    importer.filterMode = FilterMode.Point;
                    importer.textureCompression = TextureImporterCompression.Uncompressed;
                    importer.mipmapEnabled = false;
                    importer.alphaIsTransparency = true;
                    importer.npotScale = TextureImporterNPOTScale.None;
                    importer.wrapMode = TextureWrapMode.Clamp;
                    importer.maxTextureSize = 128;
                    importer.SaveAndReimport();
                    sprites[d][f] = AssetDatabase.LoadAssetAtPath<Sprite>(dest);
                    if (!sprites[d][f]) throw new IOException("Sprite did not import: " + dest);
                }
            }
            var idleClips = new AnimationClip[4];
            var walkClips = new AnimationClip[4];
            for (int d = 0; d < 4; d++)
            {
                idleClips[d] = CreateClip(folder + "/Clips/Horse_Idle" + Directions[d] + ".anim",
                    new[] { sprites[d][5] }, bindingPath, 1f);
                walkClips[d] = CreateClip(folder + "/Clips/Horse_Walk" + Directions[d] + ".anim",
                    sprites[d], bindingPath, fps);
            }
            string controllerPath = folder + "/Horse_Player.controller";
            AnimatorController controller;
            AnimatorState idle;
            AnimatorState walk;
            if (sourceController)
            {
                if (!AssetDatabase.CopyAsset(AssetDatabase.GetAssetPath(sourceController), controllerPath))
                    throw new IOException("Could not copy the current controller.");
                controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(controllerPath);
                idleStates.Clear(); walkStates.Clear();
                foreach (var layer in controller.layers) FindLocomotion(layer.stateMachine, idleStates, walkStates);
                idle = idleStates[0]; walk = walkStates[0];
                BakeExistingOverrides(oldController as AnimatorOverrideController, controller);
            }
            else
            {
                controller = AnimatorController.CreateAnimatorControllerAtPath(controllerPath);
                var sm = controller.layers[0].stateMachine;
                idle = sm.AddState("Idle", new Vector3(250, 80, 0));
                walk = sm.AddState("Walk", new Vector3(500, 80, 0));
                sm.defaultState = idle;
            }
            EnsureParameter(controller, "MoveX", AnimatorControllerParameterType.Float);
            EnsureParameter(controller, "MoveY", AnimatorControllerParameterType.Float);
            EnsureParameter(controller, "IsMoving", AnimatorControllerParameterType.Bool);
            idle.motion = CreateTree(controller, "Idle directions", idleClips);
            walk.motion = CreateTree(controller, "Walk directions", walkClips);
            idle.writeDefaultValues = walk.writeDefaultValues = false;
            ConfigureTransition(idle, walk, AnimatorConditionMode.If);
            ConfigureTransition(walk, idle, AnimatorConditionMode.IfNot);
            EditorUtility.SetDirty(idle); EditorUtility.SetDirty(walk); EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssets();

            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Install horse player animations");
            bool addedAnimator = !animator;
            if (!animator) animator = Undo.AddComponent<Animator>(rendererTarget.gameObject);
            var link = Undo.AddComponent<HAPlayerAnimationLink>(player);
            Undo.RecordObject(link, "Store previous animation setup");
            link.targetAnimator = animator;
            link.targetRenderer = rendererTarget;
            link.previousController = oldController;
            link.previousSprite = rendererTarget.sprite;
            link.previousAnimatorEnabled = animator.enabled;
            link.previousRootMotion = animator.applyRootMotion;
            link.previousFlipX = rendererTarget.flipX;
            link.previousFlipY = rendererTarget.flipY;
            link.addedAnimator = addedAnimator;
            link.generatedFolder = folder;
            link.installed = true;
            link.driveParameters = !driver;
            if (driver)
            {
                var serialized = new SerializedObject(driver);
                link.existingDriver = driver;
                link.previousDriverEnabled = driver.enabled;
                link.previousDriverAnimator = ReadReference<Animator>(serialized, "animator");
                link.previousDriverRenderer = ReadReference<SpriteRenderer>(serialized, "spriteRenderer");
                link.changedDriverReferences = true;
                serialized.FindProperty("animator").objectReferenceValue = animator;
                serialized.FindProperty("spriteRenderer").objectReferenceValue = rendererTarget;
                serialized.ApplyModifiedProperties();
                Undo.RecordObject(driver, "Enable existing player animation driver");
                driver.enabled = true;
                Mark(driver);
            }
            Undo.RecordObject(animator, "Assign horse controller");
            animator.runtimeAnimatorController = controller;
            animator.enabled = true;
            animator.applyRootMotion = false;
            Undo.RecordObject(rendererTarget, "Set horse idle sprite");
            rendererTarget.sprite = sprites[0][5];
            rendererTarget.flipX = rendererTarget.flipY = false;
            Mark(animator); Mark(rendererTarget); Mark(link);
            EditorSceneManager.MarkSceneDirty(player.scene);
            Undo.CollapseUndoOperations(undoGroup);
            AssetDatabase.SaveAssets();
            status = "INSTALLED. " + folder + "\nPPU: " + ppu.ToString("0.##") +
                ". 32 frames, 4 walk clips, 4 still idle clips. Save the scene and test all four directions.";
            Debug.Log(status, player);
            EditorUtility.DisplayDialog("Installed - save and test", status +
                "\n\nUse Ctrl+S. For prefab reuse: apply only animation-related Overrides after testing. " +
                "Attack visuals were not generated. Test attacks separately.", "OK");
        }

        private static void Mark(Object obj)
        {
            EditorUtility.SetDirty(obj);
            if (PrefabUtility.IsPartOfPrefabInstance(obj)) PrefabUtility.RecordPrefabInstancePropertyModifications(obj);
        }
        private static string SafeName(string value)
        {
            return new string(value.Select(c => char.IsLetterOrDigit(c) || c == '_' ? c : '_').ToArray());
        }
        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }
        private static AnimatorController UnwrapController(RuntimeAnimatorController controller)
        {
            while (controller is AnimatorOverrideController over) controller = over.runtimeAnimatorController;
            return controller as AnimatorController;
        }
        private static void FindLocomotion(AnimatorStateMachine sm, List<AnimatorState> idle, List<AnimatorState> walk)
        {
            foreach (var child in sm.states)
            {
                if (string.Equals(child.state.name, "Idle", StringComparison.OrdinalIgnoreCase)) idle.Add(child.state);
                if (string.Equals(child.state.name, "Walk", StringComparison.OrdinalIgnoreCase)) walk.Add(child.state);
            }
            foreach (var child in sm.stateMachines) FindLocomotion(child.stateMachine, idle, walk);
        }
        private static void CheckParameter(AnimatorController controller, string name, AnimatorControllerParameterType type)
        {
            if (controller.parameters.Any(p => p.name == name && p.type != type))
                throw new InvalidOperationException("Controller parameter has the wrong type: " + name);
        }
        private static void EnsureParameter(AnimatorController controller, string name, AnimatorControllerParameterType type)
        {
            if (controller.parameters.All(p => p.name != name))
                controller.AddParameter(new AnimatorControllerParameter { name = name, type = type,
                    defaultFloat = name == "MoveY" ? -1f : 0f });
        }
        private static AnimationClip CreateClip(string path, Sprite[] frames, string bindingPath, float fps)
        {
            var clip = new AnimationClip { name = Path.GetFileNameWithoutExtension(path), frameRate = fps };
            var keys = new ObjectReferenceKeyframe[frames.Length + 1];
            for (int i = 0; i < frames.Length; i++)
                keys[i] = new ObjectReferenceKeyframe { time = i / fps, value = frames[i] };
            keys[frames.Length] = new ObjectReferenceKeyframe { time = frames.Length / fps, value = frames[0] };
            AnimationUtility.SetObjectReferenceCurve(clip,
                EditorCurveBinding.PPtrCurve(bindingPath, typeof(SpriteRenderer), "m_Sprite"), keys);
            var settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.loopTime = true;
            AnimationUtility.SetAnimationClipSettings(clip, settings);
            AssetDatabase.CreateAsset(clip, path);
            return clip;
        }
        private static BlendTree CreateTree(AnimatorController controller, string name, AnimationClip[] clips)
        {
            var tree = new BlendTree { name = name, blendType = BlendTreeType.SimpleDirectional2D,
                blendParameter = "MoveX", blendParameterY = "MoveY", useAutomaticThresholds = false };
            AssetDatabase.AddObjectToAsset(tree, controller);
            for (int i = 0; i < 4; i++) tree.AddChild(clips[i], Positions[i]);
            EditorUtility.SetDirty(tree);
            return tree;
        }
        private static void ConfigureTransition(AnimatorState from, AnimatorState to, AnimatorConditionMode mode)
        {
            // Only replace a plain locomotion toggle; preserve any custom-condition transitions.
            foreach (var existing in from.transitions.ToArray())
                if (existing.destinationState == to && existing.conditions.Length == 1 &&
                    existing.conditions[0].parameter == "IsMoving") from.RemoveTransition(existing);
            var transition = from.AddTransition(to);
            transition.hasExitTime = false;
            transition.hasFixedDuration = true;
            transition.duration = 0f;
            transition.canTransitionToSelf = false;
            transition.AddCondition(mode, 0f, "IsMoving");
        }
        private static void BakeExistingOverrides(AnimatorOverrideController overrides, AnimatorController target)
        {
            if (!overrides) return;
            var map = new List<KeyValuePair<AnimationClip, AnimationClip>>();
            overrides.GetOverrides(map);
            foreach (var obj in AssetDatabase.LoadAllAssetsAtPath(AssetDatabase.GetAssetPath(target)))
            {
                if (obj is AnimatorState state && state.motion is AnimationClip clip)
                {
                    var replacement = map.FirstOrDefault(p => p.Key == clip).Value;
                    if (replacement) { state.motion = replacement; EditorUtility.SetDirty(state); }
                }
                if (obj is BlendTree tree)
                {
                    var children = tree.children;
                    for (int i = 0; i < children.Length; i++)
                        if (children[i].motion is AnimationClip childClip)
                        {
                            var replacement = map.FirstOrDefault(p => p.Key == childClip).Value;
                            if (replacement) children[i].motion = replacement;
                        }
                    tree.children = children;
                    EditorUtility.SetDirty(tree);
                }
            }
        }
        private static bool TryVisibleMetrics(Sprite sprite, out float height, out float bottom)
        {
            height = 0f; bottom = 0f;
            if (!sprite || !sprite.texture || sprite.packed) return false;
            Texture2D readable = null;
            RenderTexture temporary = null;
            RenderTexture previous = RenderTexture.active;
            try
            {
                Texture2D texture = sprite.texture;
                temporary = RenderTexture.GetTemporary(texture.width, texture.height, 0, RenderTextureFormat.ARGB32);
                Graphics.Blit(texture, temporary);
                RenderTexture.active = temporary;
                readable = new Texture2D(texture.width, texture.height, TextureFormat.RGBA32, false);
                readable.ReadPixels(new Rect(0, 0, texture.width, texture.height), 0, 0);
                readable.Apply();
                var pixels = readable.GetPixels32();
                Rect rect = sprite.rect;
                int minY = Mathf.FloorToInt(rect.yMax), maxY = -1;
                for (int y = Mathf.FloorToInt(rect.yMin); y < Mathf.CeilToInt(rect.yMax); y++)
                    for (int x = Mathf.FloorToInt(rect.xMin); x < Mathf.CeilToInt(rect.xMax); x++)
                    {
                        Color32 c = pixels[y * texture.width + x];
                        if (c.a < 128 || (c.r > 235 && c.g > 235 && c.b > 235)) continue;
                        minY = Mathf.Min(minY, y); maxY = Mathf.Max(maxY, y);
                    }
                if (maxY < minY) return false;
                height = (maxY - minY + 1) / sprite.pixelsPerUnit;
                bottom = (minY - rect.yMin - sprite.pivot.y) / sprite.pixelsPerUnit;
                return height > 0.0001f;
            }
            catch (Exception) { return false; }
            finally
            {
                RenderTexture.active = previous;
                if (temporary) RenderTexture.ReleaseTemporary(temporary);
                if (readable) DestroyImmediate(readable);
            }
        }
        private void Restore()
        {
            var link = player ? player.GetComponent<HAPlayerAnimationLink>() : null;
            if (!link || !link.installed) return;
            if (!EditorUtility.DisplayDialog("Restore previous setup?", "Previous controller, sprite and driver references will be restored. " +
                "Generated files stay in the project; movement and physics are unchanged.", "Restore", "Cancel")) return;
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Restore player animations");
            if (link.targetAnimator)
            {
                Undo.RecordObject(link.targetAnimator, "Restore controller");
                link.targetAnimator.runtimeAnimatorController = link.previousController;
                link.targetAnimator.enabled = link.previousAnimatorEnabled;
                link.targetAnimator.applyRootMotion = link.previousRootMotion;
                Mark(link.targetAnimator);
            }
            if (link.targetRenderer)
            {
                Undo.RecordObject(link.targetRenderer, "Restore sprite");
                link.targetRenderer.sprite = link.previousSprite;
                link.targetRenderer.flipX = link.previousFlipX;
                link.targetRenderer.flipY = link.previousFlipY;
                Mark(link.targetRenderer);
            }
            if (link.existingDriver && link.changedDriverReferences)
            {
                var serialized = new SerializedObject(link.existingDriver);
                var animatorField = serialized.FindProperty("animator");
                var rendererField = serialized.FindProperty("spriteRenderer");
                if (animatorField != null) animatorField.objectReferenceValue = link.previousDriverAnimator;
                if (rendererField != null) rendererField.objectReferenceValue = link.previousDriverRenderer;
                serialized.ApplyModifiedProperties();
                Undo.RecordObject(link.existingDriver, "Restore driver enabled state");
                link.existingDriver.enabled = link.previousDriverEnabled;
                Mark(link.existingDriver);
            }
            if (link.addedAnimator && link.targetAnimator) Undo.DestroyObjectImmediate(link.targetAnimator);
            Undo.DestroyObjectImmediate(link);
            EditorSceneManager.MarkSceneDirty(player.scene);
            Undo.CollapseUndoOperations(group);
            status = "Previous setup restored. Save with Ctrl+S.";
        }
    }
}
