using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace HorsingAround.ApprovedArtV2.Editor
{
    public sealed class HAApprovedArtUpdater : EditorWindow
    {
        private const string Root = "Assets/HorsingAround/ApprovedHorseArtV2";
        private static readonly string[] Directions = { "Down", "Up", "Left", "Right" };
        private GameObject player;
        private Animator animator;
        private SpriteRenderer body;
        private Vector2 scroll;
        private string message = "Select your real player in the Hierarchy.";
        private sealed class Slot
        {
            public AnimationClip original;
            public AnimationClip effective;
            public int direction;
            public bool idle;
        }
        private struct Fit
        {
            public float ppu;
            public float pivotY;
            public int bottomPadding;
            public int topPadding;
            public int Height { get { return 256 + bottomPadding + topPadding; } }
        }

        [MenuItem("Tools/Horsing Around/Update to Approved Horse")]
        public static void Open()
        {
            var window = GetWindow<HAApprovedArtUpdater>("Approved Horse Art");
            window.minSize = new Vector2(480, 430);
            window.UseSelection();
        }
        private void OnGUI()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.LabelField("APPROVED HORSE - PIVOT FIX 2.1", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("Keeps your working movement and controller. " +
                "Matches visible height; automatically pads sprites if the old pivot is outside the new frame. " +
                "No Transform or collider edits.", MessageType.Info);
            if (GUILayout.Button("1. USE SELECTED PLAYER", GUILayout.Height(32))) UseSelection();
            player = (GameObject)EditorGUILayout.ObjectField("Player root", player, typeof(GameObject), true);
            animator = (Animator)EditorGUILayout.ObjectField("Existing Animator", animator, typeof(Animator), true);
            body = (SpriteRenderer)EditorGUILayout.ObjectField("Body SpriteRenderer", body, typeof(SpriteRenderer), true);
            EditorGUILayout.HelpBox("Stop Play mode. Select the real player, not the old test character. " +
                "If several SpriteRenderers exist, select the body explicitly.", MessageType.None);
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode || !player || !animator || !body))
                if (GUILayout.Button("2. UPDATE SPRITES", GUILayout.Height(42))) RunUpdate();
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode || !player || !player.GetComponent<HAApprovedArtBackup>()))
                if (GUILayout.Button("RESTORE PREVIOUS ART", GUILayout.Height(28))) Restore();
            EditorGUILayout.HelpBox(message, MessageType.Info);
            EditorGUILayout.LabelField("Save with Ctrl+S, then test four directions, stopping and existing attacks. " +
                "Do not run the original animation installer again.", EditorStyles.wordWrappedLabel);
            EditorGUILayout.EndScrollView();
        }
        private static bool Within(Transform t, Transform parent)
        {
            return t == parent || t.IsChildOf(parent);
        }
        private void UseSelection()
        {
            var selected = Selection.activeGameObject;
            if (!selected || !selected.scene.IsValid()) return;
            player = selected;
            var driver = selected.GetComponentsInParent<MonoBehaviour>(true)
                .FirstOrDefault(b => b && b.GetType().Name == "PlayerAnimator");
            if (driver) player = driver.gameObject;
            animator = null; body = null;
            if (driver)
            {
                var so = new SerializedObject(driver);
                var ap = so.FindProperty("animator");
                var sp = so.FindProperty("spriteRenderer");
                if (ap != null) animator = ap.objectReferenceValue as Animator;
                if (sp != null) body = sp.objectReferenceValue as SpriteRenderer;
            }
            var backup = player.GetComponent<HAApprovedArtBackup>();
            if (backup) { animator = backup.targetAnimator; body = backup.targetRenderer; }
            if (!body) body = player.GetComponentsInChildren<SpriteRenderer>(true)
                .FirstOrDefault(s => s.sprite && !s.GetComponentInParent<ParticleSystem>());
            if (!animator && body)
                for (Transform t = body.transform; t && Within(t, player.transform); t = t.parent)
                {
                    animator = t.GetComponent<Animator>();
                    if (animator) break;
                }
            message = backup ? "Already updated. Restore previous art before updating again."
                : "Pivot Fix 2.1 ready. Check the fields, then press UPDATE SPRITES.";
        }
        private void ValidateTargets()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Stop Play mode first.");
            if (!player || !player.scene.IsValid() || EditorUtility.IsPersistent(player))
                throw new InvalidOperationException("Select the player in the Hierarchy, not a Project asset.");
            if (player.GetComponent<HAApprovedArtBackup>()) throw new InvalidOperationException("Already updated. Use RESTORE PREVIOUS ART first.");
            if (!animator || !body || !Within(animator.transform, player.transform) || !Within(body.transform, animator.transform))
                throw new InvalidOperationException("Animator must belong to the player and be on the body renderer or a parent of it.");
            if (body.GetComponentsInParent<Animator>(true).FirstOrDefault() != animator)
                throw new InvalidOperationException("Select the Animator closest to the body renderer.");
            if (!animator.runtimeAnimatorController || !body.sprite)
                throw new InvalidOperationException("Assign the working controller and normal idle sprite first.");
        }
        private void RunUpdate()
        {
            int undoGroup = -1;
            try
            {
                ValidateTargets();
                var current = animator.runtimeAnimatorController;
                var baseController = GetBase(current);
                if (!baseController) throw new InvalidOperationException("Unsupported controller. No player changes made.");
                var idleStates = new List<AnimatorState>();
                var walkStates = new List<AnimatorState>();
                foreach (var layer in baseController.layers) FindStates(layer.stateMachine, idleStates, walkStates);
                if (idleStates.Count != 1 || walkStates.Count != 1)
                    throw new InvalidOperationException("Expected one Idle and one Walk state. Found Idle=" +
                        idleStates.Count + ", Walk=" + walkStates.Count + ". No player changes made.");
                string path = AnimationUtility.CalculateTransformPath(body.transform, animator.transform);
                var slots = new List<Slot>();
                Gather(idleStates[0].motion, true, -1, slots);
                Gather(walkStates[0].motion, false, -1, slots);
                if (slots.Count != 8 || slots.Select(s => s.original).Distinct().Count() != 8 ||
                    Enumerable.Range(0, 4).Any(d => slots.Count(s => s.idle && s.direction == d) != 1 ||
                        slots.Count(s => !s.idle && s.direction == d) != 1))
                    throw new InvalidOperationException("Idle/Walk need four separate directional clips each. No changes made.");
                foreach (var slot in slots)
                {
                    slot.effective = EffectiveClip(current, slot.original);
                    var bindings = AnimationUtility.GetObjectReferenceCurveBindings(slot.effective)
                        .Where(b => b.type == typeof(SpriteRenderer) && b.propertyName == "m_Sprite").ToArray();
                    if (bindings.Length != 1 || bindings[0].path != path)
                        throw new InvalidOperationException("Sprite path mismatch in " + slot.effective.name +
                            ". Check the Animator and body renderer selections.");
                }
                float oldHeight, oldBottom;
                bool measuredAlpha = TryVisibleMetrics(body.sprite, out oldHeight, out oldBottom);
                if (!measuredAlpha)
                {
                    oldHeight = body.sprite.bounds.size.y;
                    oldBottom = body.sprite.bounds.min.y;
                }
                if (!Finite(oldHeight) || oldHeight <= 0 || !Finite(oldBottom))
                    throw new InvalidOperationException("The old sprite has invalid bounds. Select its normal idle sprite first.");
                Fit fit = CalculateFit(oldHeight, oldBottom);
                for (int d = 0; d < 4; d++)
                    for (int f = 0; f < 4; f++)
                        if (!File.Exists(Root + "/Art/Frames/Horse_" + Directions[d] + "_" + f.ToString("00") + ".png"))
                            throw new FileNotFoundException("Approved frames missing. Keep the full previous ApprovedHorseArtV2 package installed.");
                string details = "Old height=" + oldHeight.ToString("G6") + ", old bottom=" + oldBottom.ToString("G6") +
                    ", PPU=" + fit.ppu.ToString("G6") + ", pivot=" + fit.pivotY.ToString("G6") +
                    ", padding(bottom/top)=" + fit.bottomPadding + "/" + fit.topPadding +
                    ", measurement=" + (measuredAlpha ? "source alpha" : "sprite bounds fallback");
                if (!EditorUtility.DisplayDialog("Update approved horse (Pivot Fix 2.1)?", "Player: " + player.name +
                    "\n\nOnly Idle/Walk sprite clips and the preview sprite change. Movement, physics and Transform stay unchanged. " +
                    (measuredAlpha ? "" : "\nNote: using full sprite bounds because source alpha could not be read. ") +
                    "\n" + details, "Update", "Cancel")) return;
                string generatedRoot = Root + "/Generated";
                EnsureFolder(generatedRoot);
                string folder = AssetDatabase.GenerateUniqueAssetPath(generatedRoot + "/" + SafeName(player.name) + "_PivotFix");
                EnsureFolder(folder); EnsureFolder(folder + "/Frames"); EnsureFolder(folder + "/Clips");
                var sprites = ImportFrames(folder, fit);
                var overrides = new AnimatorOverrideController(baseController) { name = "ApprovedHorse_PivotFix" };
                var pairs = new List<KeyValuePair<AnimationClip, AnimationClip>>();
                overrides.GetOverrides(pairs);
                for (int i = 0; i < pairs.Count; i++)
                {
                    AnimationClip original = pairs[i].Key;
                    var slot = slots.FirstOrDefault(s => s.original == original);
                    AnimationClip replacement = slot == null ? EffectiveClip(current, original)
                        : MakeClip(slot, sprites[slot.direction], folder, path);
                    pairs[i] = new KeyValuePair<AnimationClip, AnimationClip>(original, replacement);
                }
                overrides.ApplyOverrides(pairs);
                AssetDatabase.CreateAsset(overrides, folder + "/ApprovedHorse.overrideController");
                File.WriteAllText(folder + "/FitDiagnostics.txt", details);
                AssetDatabase.ImportAsset(folder + "/FitDiagnostics.txt");
                AssetDatabase.SaveAssets();
                Undo.IncrementCurrentGroup(); undoGroup = Undo.GetCurrentGroup();
                Undo.SetCurrentGroupName("Update approved horse - pivot fix");
                var backup = Undo.AddComponent<HAApprovedArtBackup>(player);
                Undo.RecordObject(backup, "Save previous art");
                backup.targetAnimator = animator; backup.targetRenderer = body;
                backup.previousController = current; backup.installedController = overrides;
                backup.previousSprite = body.sprite;
                backup.previousFlipX = body.flipX; backup.previousFlipY = body.flipY;
                backup.generatedFolder = folder;
                Undo.RecordObject(animator, "Assign approved art");
                animator.runtimeAnimatorController = overrides;
                Undo.RecordObject(body, "Assign approved idle");
                body.sprite = sprites[0][3]; body.flipX = false; body.flipY = false;
                Mark(backup); Mark(animator); Mark(body);
                EditorSceneManager.MarkSceneDirty(player.scene);
                Undo.CollapseUndoOperations(undoGroup); undoGroup = -1;
                message = "UPDATED (2.1). Ctrl+S, then test all directions and stopping. " + details;
                Debug.Log(message, player);
                EditorUtility.DisplayDialog("Approved horse updated", "Ctrl+S to save. Test all directions, stopping, size and attacks. " +
                    "If needed, this window's RESTORE PREVIOUS ART restores the prior visuals.", "OK");
            }
            catch (Exception e)
            {
                if (undoGroup >= 0) Undo.RevertAllDownToGroup(undoGroup);
                message = "Update stopped: " + e.Message;
                Debug.LogException(e);
                EditorUtility.DisplayDialog("Art update stopped", e.Message +
                    "\n\nKeep your movement scripts. Send the first Console error. Unused generated assets may remain.", "OK");
            }
        }
        private static bool Finite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
        private static Fit CalculateFit(float oldHeight, float oldBottom)
        {
            // 256px source frame; visible art runs from y=16 to y=239 inclusive.
            double ppu = 224.0 / oldHeight;
            double pivotPixel = 16.0 - oldBottom * ppu;
            if (double.IsNaN(ppu) || double.IsInfinity(ppu) || ppu <= 0 ||
                double.IsNaN(pivotPixel) || double.IsInfinity(pivotPixel))
                throw new InvalidOperationException("Invalid sprite metrics. No player changes made.");
            double addBottom = pivotPixel < 0 ? Math.Ceiling(16 - pivotPixel) : 0;
            double addTop = pivotPixel > 256 ? Math.Ceiling(pivotPixel - 240) : 0;
            if (256 + addBottom + addTop > 8192 || ppu > float.MaxValue)
                throw new InvalidOperationException("The old pivot would need over 8192px of transparent canvas. " +
                    "No changes made. Send the original sprite's import settings (PPU and pivot).");
            int bottom = (int)addBottom, top = (int)addTop;
            return new Fit { ppu = (float)ppu, bottomPadding = bottom, topPadding = top,
                pivotY = (float)((pivotPixel + bottom) / (256 + bottom + top)) };
        }
        private static AnimatorController GetBase(RuntimeAnimatorController controller)
        {
            while (controller is AnimatorOverrideController over) controller = over.runtimeAnimatorController;
            return controller as AnimatorController;
        }
        private static AnimationClip EffectiveClip(RuntimeAnimatorController controller, AnimationClip original)
        {
            var over = controller as AnimatorOverrideController;
            if (!over) return original;
            AnimationClip inner = EffectiveClip(over.runtimeAnimatorController, original);
            var pairs = new List<KeyValuePair<AnimationClip, AnimationClip>>(); over.GetOverrides(pairs);
            foreach (var pair in pairs)
                if ((pair.Key == original || pair.Key == inner) && pair.Value) return pair.Value;
            return inner;
        }
        private static void FindStates(AnimatorStateMachine sm, List<AnimatorState> idle, List<AnimatorState> walk)
        {
            foreach (var child in sm.states)
            {
                if (string.Equals(child.state.name, "Idle", StringComparison.OrdinalIgnoreCase)) idle.Add(child.state);
                if (string.Equals(child.state.name, "Walk", StringComparison.OrdinalIgnoreCase)) walk.Add(child.state);
            }
            foreach (var child in sm.stateMachines) FindStates(child.stateMachine, idle, walk);
        }
        private static void Gather(Motion motion, bool idle, int direction, List<Slot> slots)
        {
            if (motion is AnimationClip clip)
            {
                if (direction < 0) throw new InvalidOperationException("Expected four-direction Blend Trees.");
                slots.Add(new Slot { original = clip, direction = direction, idle = idle }); return;
            }
            var tree = motion as BlendTree;
            if (!tree || tree.blendType != BlendTreeType.SimpleDirectional2D ||
                tree.blendParameter != "MoveX" || tree.blendParameterY != "MoveY")
                throw new InvalidOperationException("Expected 2D Simple Directional trees using MoveX and MoveY.");
            foreach (var child in tree.children)
            {
                if (child.position.sqrMagnitude < .1f || Mathf.Abs(Mathf.Abs(child.position.x) - Mathf.Abs(child.position.y)) < .1f)
                    throw new InvalidOperationException("Unsupported centre/diagonal tree child. No changes made.");
                int d = Mathf.Abs(child.position.x) > Mathf.Abs(child.position.y)
                    ? (child.position.x < 0 ? 2 : 3) : (child.position.y < 0 ? 0 : 1);
                Gather(child.motion, idle, d, slots);
            }
        }
        private static Sprite[][] ImportFrames(string folder, Fit fit)
        {
            var result = new Sprite[4][];
            for (int d = 0; d < 4; d++)
            {
                result[d] = new Sprite[4];
                for (int f = 0; f < 4; f++)
                {
                    string file = "Horse_" + Directions[d] + "_" + f.ToString("00") + ".png";
                    string source = Root + "/Art/Frames/" + file;
                    string dest = folder + "/Frames/" + file;
                    WritePaddedCopy(source, dest, fit);
                    AssetDatabase.ImportAsset(dest, ImportAssetOptions.ForceSynchronousImport);
                    var importer = AssetImporter.GetAtPath(dest) as TextureImporter;
                    if (!importer) throw new IOException("Texture importer missing: " + dest);
                    importer.textureType = TextureImporterType.Sprite;
                    importer.spriteImportMode = SpriteImportMode.Single;
                    importer.spritePixelsPerUnit = fit.ppu;
                    var settings = new TextureImporterSettings(); importer.ReadTextureSettings(settings);
                    settings.spriteAlignment = (int)SpriteAlignment.Custom;
                    settings.spritePivot = new Vector2(.5f, fit.pivotY);
                    settings.spriteMeshType = SpriteMeshType.FullRect;
                    importer.SetTextureSettings(settings);
                    importer.filterMode = FilterMode.Bilinear;
                    importer.textureCompression = TextureImporterCompression.Uncompressed;
                    importer.mipmapEnabled = false; importer.alphaIsTransparency = true;
                    importer.npotScale = TextureImporterNPOTScale.None;
                    importer.wrapMode = TextureWrapMode.Clamp;
                    importer.maxTextureSize = Mathf.NextPowerOfTwo(Mathf.Max(256, fit.Height));
                    importer.SaveAndReimport();
                    result[d][f] = AssetDatabase.LoadAssetAtPath<Sprite>(dest);
                    if (!result[d][f]) throw new IOException("Sprite import failed: " + dest);
                }
            }
            return result;
        }
        private static void WritePaddedCopy(string source, string dest, Fit fit)
        {
            Texture2D original = null, padded = null;
            try
            {
                original = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!ImageConversion.LoadImage(original, File.ReadAllBytes(source), false))
                    throw new IOException("Could not read PNG: " + source);
                if (original.width != 256 || original.height != 256)
                    throw new IOException("Expected 256x256 approved frame: " + source);
                if (fit.Height == 256) { File.Copy(source, dest, false); return; }
                padded = new Texture2D(256, fit.Height, TextureFormat.RGBA32, false);
                var input = original.GetPixels32();
                var output = new Color32[256 * fit.Height];
                Array.Copy(input, 0, output, fit.bottomPadding * 256, input.Length);
                padded.SetPixels32(output); padded.Apply();
                File.WriteAllBytes(dest, ImageConversion.EncodeToPNG(padded));
            }
            finally
            {
                if (original) Object.DestroyImmediate(original);
                if (padded) Object.DestroyImmediate(padded);
            }
        }
        private static AnimationClip MakeClip(Slot slot, Sprite[] frames, string folder, string path)
        {
            var clip = Object.Instantiate(slot.effective);
            clip.name = "Approved_" + (slot.idle ? "Idle" : "Walk") + Directions[slot.direction];
            float duration = Mathf.Max(slot.effective.length, .1f);
            ObjectReferenceKeyframe[] keys;
            if (slot.idle)
                keys = new[] { new ObjectReferenceKeyframe { time = 0, value = frames[3] },
                    new ObjectReferenceKeyframe { time = duration, value = frames[3] } };
            else
            {
                keys = new ObjectReferenceKeyframe[5];
                for (int f = 0; f < 4; f++) keys[f] = new ObjectReferenceKeyframe { time = duration * f / 4f, value = frames[f] };
                keys[4] = new ObjectReferenceKeyframe { time = duration, value = frames[0] };
            }
            AnimationUtility.SetObjectReferenceCurve(clip, EditorCurveBinding.PPtrCurve(path, typeof(SpriteRenderer), "m_Sprite"), keys);
            var settings = AnimationUtility.GetAnimationClipSettings(clip); settings.loopTime = true;
            AnimationUtility.SetAnimationClipSettings(clip, settings);
            AssetDatabase.CreateAsset(clip, folder + "/Clips/" + clip.name + ".anim");
            return clip;
        }
        private static bool TryVisibleMetrics(Sprite sprite, out float height, out float bottom)
        {
            height = 0; bottom = 0;
            if (!sprite || !sprite.texture || sprite.packed || sprite.pixelsPerUnit <= 0) return false;
            Texture2D source = null;
            try
            {
                string path = AssetDatabase.GetAssetPath(sprite.texture);
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;
                source = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!ImageConversion.LoadImage(source, File.ReadAllBytes(path), false)) return false;
                float sx = (float)source.width / sprite.texture.width;
                float sy = (float)source.height / sprite.texture.height;
                Rect rect = sprite.rect;
                int x0 = Mathf.Clamp(Mathf.FloorToInt(rect.xMin * sx), 0, source.width);
                int x1 = Mathf.Clamp(Mathf.CeilToInt(rect.xMax * sx), 0, source.width);
                int y0 = Mathf.Clamp(Mathf.FloorToInt(rect.yMin * sy), 0, source.height);
                int y1 = Mathf.Clamp(Mathf.CeilToInt(rect.yMax * sy), 0, source.height);
                var pixels = source.GetPixels32(); int lo = y1, hi = -1;
                for (int y = y0; y < y1; y++)
                    for (int x = x0; x < x1; x++)
                    {
                        Color32 c = pixels[y * source.width + x];
                        if (c.a < 128 || (c.r > 235 && c.g > 235 && c.b > 235)) continue;
                        lo = Mathf.Min(lo, y); hi = Mathf.Max(hi, y);
                    }
                if (hi < lo) return false;
                height = (hi - lo + 1) / sy / sprite.pixelsPerUnit;
                bottom = (lo / sy - rect.yMin - sprite.pivot.y) / sprite.pixelsPerUnit;
                return Finite(height) && height > 0 && Finite(bottom);
            }
            catch (Exception) { return false; }
            finally { if (source) Object.DestroyImmediate(source); }
        }
        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            if (string.IsNullOrEmpty(parent)) throw new IOException("Invalid output folder.");
            EnsureFolder(parent); AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }
        private static string SafeName(string value)
        {
            return new string(value.Select(c => char.IsLetterOrDigit(c) || c == '_' ? c : '_').ToArray());
        }
        private static void Mark(Object obj)
        {
            EditorUtility.SetDirty(obj);
            if (PrefabUtility.IsPartOfPrefabInstance(obj)) PrefabUtility.RecordPrefabInstancePropertyModifications(obj);
        }
        private void Restore()
        {
            var backup = player ? player.GetComponent<HAApprovedArtBackup>() : null;
            if (!backup || EditorApplication.isPlayingOrWillChangePlaymode) return;
            if (!backup.targetAnimator || !backup.targetRenderer)
            { EditorUtility.DisplayDialog("Restore stopped", "Stored scene references missing. Use your Git backup.", "OK"); return; }
            if (backup.targetAnimator.runtimeAnimatorController != backup.installedController)
            { EditorUtility.DisplayDialog("Restore stopped", "Controller changed after this update. Restore later edits first.", "OK"); return; }
            if (!EditorUtility.DisplayDialog("Restore previous art?", "Restores the previous controller, sprite and flip flags. " +
                "Generated assets remain to protect other instances.", "Restore", "Cancel")) return;
            Undo.IncrementCurrentGroup(); int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Restore previous horse art");
            Undo.RecordObject(backup.targetAnimator, "Restore controller");
            backup.targetAnimator.runtimeAnimatorController = backup.previousController;
            Undo.RecordObject(backup.targetRenderer, "Restore sprite");
            backup.targetRenderer.sprite = backup.previousSprite;
            backup.targetRenderer.flipX = backup.previousFlipX; backup.targetRenderer.flipY = backup.previousFlipY;
            Mark(backup.targetAnimator); Mark(backup.targetRenderer);
            Undo.DestroyObjectImmediate(backup);
            EditorSceneManager.MarkSceneDirty(player.scene);
            Undo.CollapseUndoOperations(group);
            message = "Previous working art restored. Save with Ctrl+S.";
        }
    }
}
