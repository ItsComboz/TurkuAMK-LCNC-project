using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace HorsingAround.ApprovedArtV2.Editor
{
    public sealed class HAWalkFramesFix : EditorWindow
    {
        private const string Root = "Assets/HorsingAround/ApprovedHorseArtV2";
        private static readonly string[] Directions = { "Down", "Up", "Left", "Right" };
        private Animator target;
        private string status = "Select Horse in the Hierarchy, then USE SELECTED PLAYER.";
        private sealed class Plan
        {
            public AnimationClip clip;
            public EditorCurveBinding binding;
            public Sprite[] steps;
            public float duration;
            public bool needsFix;
        }
        [MenuItem("Tools/Horsing Around/Fix Walk Frames (No Idle)")]
        public static void Open()
        {
            var window = GetWindow<HAWalkFramesFix>("Walk Frames Fix");
            window.minSize = new Vector2(450, 290);
            window.UseSelection();
        }
        private void OnGUI()
        {
            EditorGUILayout.LabelField("WALK ONLY - NO STANDING FRAME", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("Removes the standing _03 frame from the four ACTIVE Walk clips. " +
                "Idle clips keep their standing pose. Artwork, pivots, PPU, controller and movement stay unchanged.", MessageType.Info);
            if (GUILayout.Button("1. USE SELECTED PLAYER", GUILayout.Height(32))) UseSelection();
            target = (Animator)EditorGUILayout.ObjectField("Player Animator", target, typeof(Animator), true);
            using (new EditorGUI.DisabledScope(!target || EditorApplication.isPlayingOrWillChangePlaymode))
                if (GUILayout.Button("2. FIX WALK FRAMES", GUILayout.Height(42))) Apply();
            EditorGUILayout.HelpBox(status, MessageType.Info);
            EditorGUILayout.LabelField("Creates clip backups before editing. Ctrl+Z can undo the edit. " +
                "Stop Play mode first. Do not rerun UPDATE SPRITES after this fix.", EditorStyles.wordWrappedLabel);
        }
        private void UseSelection()
        {
            var selected = Selection.activeGameObject;
            if (!selected || !selected.scene.IsValid()) return;
            target = null;
            var driver = selected.GetComponentsInParent<MonoBehaviour>(true)
                .FirstOrDefault(b => b && b.GetType().Name == "PlayerAnimator");
            if (driver)
            {
                var field = new SerializedObject(driver).FindProperty("animator");
                if (field != null) target = field.objectReferenceValue as Animator;
            }
            if (!target) target = selected.GetComponent<Animator>();
            if (!target)
            {
                var choices = selected.GetComponentsInChildren<Animator>(true)
                    .Where(a => a.runtimeAnimatorController).ToArray();
                if (choices.Length == 1) target = choices[0];
                else status = "Select the exact player Animator; more than one or none was found.";
            }
            if (target) status = "Selected " + target.name + ". Press FIX WALK FRAMES.";
        }
        private void Apply()
        {
            int undoGroup = -1;
            string folder = null;
            try
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Stop Play mode first.");
                if (!target || !target.gameObject.scene.IsValid() || !target.runtimeAnimatorController)
                    throw new InvalidOperationException("Select the player's scene Animator with its working controller.");
                var current = target.runtimeAnimatorController;
                var controller = GetBase(current);
                if (!controller) throw new InvalidOperationException("Unsupported controller. Nothing changed.");
                var walks = new List<AnimatorState>();
                var idles = new List<AnimatorState>();
                foreach (var layer in controller.layers) FindStates(layer.stateMachine, walks, idles);
                if (walks.Count != 1 || idles.Count != 1)
                    throw new InvalidOperationException("Expected exactly one Walk and one Idle state. Nothing changed.");
                var originals = new List<AnimationClip>();
                CollectClips(walks[0].motion, originals);
                var activeWalk = originals.Select(c => EffectiveClip(current, c)).Distinct().ToArray();
                var idleOriginals = new List<AnimationClip>();
                CollectClips(idles[0].motion, idleOriginals);
                var activeIdle = idleOriginals.Select(c => EffectiveClip(current, c)).Distinct().ToArray();
                if (activeWalk.Length != 4 || activeWalk.Any(c => activeIdle.Contains(c)))
                    throw new InvalidOperationException("Expected four Walk clips separate from Idle. Nothing changed.");
                var plans = activeWalk.Select(BuildPlan).ToArray();
                if (plans.Select(p => p.steps[0].name).Distinct().Count() != 4)
                    throw new InvalidOperationException("Four different directions were not found. Nothing changed.");
                var changes = plans.Where(p => p.needsFix).ToArray();
                if (changes.Length == 0)
                {
                    status = "Already fixed: Walk uses only _00, _01, _02. No standing _03 frame.";
                    EditorUtility.DisplayDialog("Already fixed", status, "OK"); return;
                }
                if (!EditorUtility.DisplayDialog("Remove standing frames from Walk?",
                    "Updates " + changes.Length + " active Walk clips. Each will loop _00 > _01 > _02 > _00, " +
                    "at the same total cycle duration. Idle remains unchanged.\n\nBackups are created first. " +
                    "Other players sharing these exact clips also receive this change.", "Fix", "Cancel")) return;
                EnsureFolder(Root + "/WalkFixBackups");
                folder = AssetDatabase.GenerateUniqueAssetPath(Root + "/WalkFixBackups/BeforeWalkFix");
                EnsureFolder(folder);
                var notes = new List<string> { "Backups before removing standing frames from Walk:", "" };
                foreach (var plan in changes)
                {
                    string source = AssetDatabase.GetAssetPath(plan.clip);
                    string backup = folder + "/" + Path.GetFileName(source);
                    if (!AssetDatabase.CopyAsset(source, backup)) throw new IOException("Could not back up: " + source);
                    notes.Add(source + " <- " + backup);
                }
                File.WriteAllLines(folder + "/OriginalPaths.txt", notes);
                AssetDatabase.ImportAsset(folder + "/OriginalPaths.txt");
                AssetDatabase.SaveAssets();
                Undo.IncrementCurrentGroup(); undoGroup = Undo.GetCurrentGroup();
                Undo.SetCurrentGroupName("Remove standing frames from horse Walk");
                Undo.RegisterCompleteObjectUndo(changes.Select(p => (UnityEngine.Object)p.clip).ToArray(),
                    "Remove standing frames from horse Walk");
                foreach (var plan in changes)
                {
                    var keys = new ObjectReferenceKeyframe[4];
                    for (int i = 0; i < 3; i++)
                        keys[i] = new ObjectReferenceKeyframe { time = plan.duration * i / 3f, value = plan.steps[i] };
                    keys[3] = new ObjectReferenceKeyframe { time = plan.duration, value = plan.steps[0] };
                    AnimationUtility.SetObjectReferenceCurve(plan.clip, plan.binding, keys);
                    var settings = AnimationUtility.GetAnimationClipSettings(plan.clip);
                    settings.loopTime = true;
                    AnimationUtility.SetAnimationClipSettings(plan.clip, settings);
                    EditorUtility.SetDirty(plan.clip);
                }
                AssetDatabase.SaveAssets();
                Undo.CollapseUndoOperations(undoGroup); undoGroup = -1;
                status = "FIXED: Walk loops 00 > 01 > 02. Standing 03 remains Idle-only. Backups: " + folder;
                Debug.Log(status, target);
                EditorUtility.DisplayDialog("Walk fixed", "Test all four directions in Play Mode. " +
                    "Standing pose should appear only after stopping. No new art was generated.\n\nBackups: " + folder, "OK");
            }
            catch (Exception e)
            {
                if (undoGroup >= 0) { Undo.RevertAllDownToGroup(undoGroup); AssetDatabase.SaveAssets(); }
                status = "Stopped: " + e.Message;
                Debug.LogException(e);
                EditorUtility.DisplayDialog("Walk fix stopped", status +
                    "\n\nDo not replace your movement scripts. Send this message if needed.", "OK");
            }
        }
        private static Plan BuildPlan(AnimationClip clip)
        {
            if (!clip) throw new InvalidOperationException("Missing Walk clip.");
            string path = AssetDatabase.GetAssetPath(clip);
            if (!path.StartsWith(Root + "/Generated/", StringComparison.Ordinal) ||
                !path.EndsWith(".anim", StringComparison.OrdinalIgnoreCase) || AssetDatabase.IsSubAsset(clip))
                throw new InvalidOperationException("Only the approved package's generated .anim clips are supported: " + path);
            var bindings = AnimationUtility.GetObjectReferenceCurveBindings(clip)
                .Where(b => b.type == typeof(SpriteRenderer) && b.propertyName == "m_Sprite").ToArray();
            if (bindings.Length != 1) throw new InvalidOperationException("Expected one body sprite curve: " + clip.name);
            var keys = AnimationUtility.GetObjectReferenceCurve(clip, bindings[0]);
            if (keys == null || keys.Length < 3 || keys.Any(k => !(k.value is Sprite)))
                throw new InvalidOperationException("Unexpected sprite keys in " + clip.name);
            var sprites = keys.Select(k => (Sprite)k.value).Distinct().ToArray();
            string direction = Directions.FirstOrDefault(d => sprites.Any(s => s.name == "Horse_" + d + "_00"));
            if (direction == null) throw new InvalidOperationException("Unrecognised approved frames: " + clip.name);
            string prefix = "Horse_" + direction + "_";
            string[] allowed = { prefix + "00", prefix + "01", prefix + "02", prefix + "03" };
            if (sprites.Any(s => !allowed.Contains(s.name))) throw new InvalidOperationException("Mixed or unknown frames: " + clip.name);
            var steps = new Sprite[3];
            for (int i = 0; i < 3; i++)
            {
                var matches = sprites.Where(s => s.name == prefix + i.ToString("00")).ToArray();
                if (matches.Length != 1) throw new InvalidOperationException("Missing/ambiguous step " + i + " in " + clip.name);
                steps[i] = matches[0];
            }
            float duration = Mathf.Max(clip.length, keys.Max(k => k.time));
            if (duration <= 0 || float.IsNaN(duration) || float.IsInfinity(duration))
                throw new InvalidOperationException("Invalid duration: " + clip.name);
            return new Plan { clip = clip, binding = bindings[0], steps = steps, duration = duration,
                needsFix = sprites.Any(s => s.name == prefix + "03") };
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
            var inner = EffectiveClip(over.runtimeAnimatorController, original);
            var pairs = new List<KeyValuePair<AnimationClip, AnimationClip>>(); over.GetOverrides(pairs);
            foreach (var pair in pairs)
                if ((pair.Key == original || pair.Key == inner) && pair.Value) return pair.Value;
            return inner;
        }
        private static void FindStates(AnimatorStateMachine sm, List<AnimatorState> walk, List<AnimatorState> idle)
        {
            foreach (var child in sm.states)
            {
                if (string.Equals(child.state.name, "Walk", StringComparison.OrdinalIgnoreCase)) walk.Add(child.state);
                if (string.Equals(child.state.name, "Idle", StringComparison.OrdinalIgnoreCase)) idle.Add(child.state);
            }
            foreach (var child in sm.stateMachines) FindStates(child.stateMachine, walk, idle);
        }
        private static void CollectClips(Motion motion, List<AnimationClip> result)
        {
            if (motion is AnimationClip clip) { result.Add(clip); return; }
            if (motion is BlendTree tree)
            {
                foreach (var child in tree.children) CollectClips(child.motion, result);
                return;
            }
            throw new InvalidOperationException("Missing/unsupported state motion.");
        }
        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            if (string.IsNullOrEmpty(parent)) throw new IOException("Invalid backup folder.");
            EnsureFolder(parent); AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }
    }
}
