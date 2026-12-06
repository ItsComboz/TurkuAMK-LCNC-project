using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace HorsingAround.Networking.Editor
{
    public sealed class NetworkCatalogBuilder : IPreprocessBuildWithReport
    {
        public int callbackOrder => -1000;
        public void OnPreprocessBuild(BuildReport report) => Rebuild();
        [MenuItem("Tools/Horsing Around/Rebuild Co-op Catalog")]
        public static void Rebuild()
        {
            const string path = "Assets/Networking/Resources/CoopNetworkCatalog.asset";
            Directory.CreateDirectory("Assets/Networking/Resources");
            AssetDatabase.Refresh();
            var catalog = AssetDatabase.LoadAssetAtPath<NetworkCatalog>(path);
            if (!catalog) { catalog = ScriptableObject.CreateInstance<NetworkCatalog>(); AssetDatabase.CreateAsset(catalog, path); }
            catalog.PlayerOneIndicator = LoadSprite("Assets/Player/Indicators/P1.png");
            catalog.PlayerTwoIndicator = LoadSprite("Assets/Player/Indicators/P2.png");
            catalog.LobbyTitle = LoadSprite("Assets/MainMenu/P2PSetupAssets/LobbyTitle.png");
            catalog.LobbyWaitTitle = LoadSprite("Assets/MainMenu/P2PSetupAssets/LobbyWaitTitle.png");
            catalog.ReadyButton = LoadSprite("Assets/MainMenu/P2PSetupAssets/ReadyUpButton.png");
            catalog.LeaveLobbyButton = LoadSprite("Assets/MainMenu/P2PSetupAssets/LeaveLobbyButton.png");
            catalog.LobbyHorse = LoadSprite("Assets/Player/SpriteFrames/Default/SouthEast.png");
            catalog.MenuPixelMaterial = AssetDatabase.LoadAssetAtPath<Material>("Assets/MainMenu/MainMenuPixelArt.mat");
            catalog.TransitionBlur = AssetDatabase.LoadAssetAtPath<Shader>("Assets/MainGameScripts/SceneTransitionBlur.shader");
            var roots = new[] { GameFlow.FirstStageScenePath, GameFlow.MainMenuScenePath, "Assets/Player/Prefabs/Player.prefab", "Assets/MainGameScripts/Resources/GameAudioSettings.asset" }
                .Concat(new[] { catalog.PlayerOneIndicator, catalog.PlayerTwoIndicator, catalog.LobbyTitle, catalog.LobbyWaitTitle, catalog.ReadyButton, catalog.LeaveLobbyButton }.Select(AssetDatabase.GetAssetPath)).ToArray();
            var dependencies = AssetDatabase.GetDependencies(roots, true)
                .Where(p => p.StartsWith("Assets/", StringComparison.Ordinal) && File.Exists(p) && p != path).OrderBy(p => p, StringComparer.Ordinal).ToArray();
            // Scene files belong in the content fingerprint, but must never
            // be deserialized as sub-assets during a build preprocessor.
            // Unity rejects that with ReadObjectThreaded errors.
            var textureAssets = dependencies.Where(p => AssetDatabase.GetMainAssetTypeAtPath(p) == typeof(Texture2D));
            var sprites = textureAssets.SelectMany(AssetDatabase.LoadAllAssetsAtPath).OfType<Sprite>()
                .Select(s => { AssetDatabase.TryGetGUIDAndLocalFileIdentifier(s, out string guid, out long id); return new { Sprite = s, Key = guid + ":" + id }; })
                .OrderBy(v => v.Key, StringComparer.Ordinal).ToArray();
            catalog.Sprites = sprites.Select(s => s.Sprite).ToArray();
            // Font assets and prefabs can contain legitimate material sub-assets.
            // Keep those stable IDs too, while excluding scene files themselves.
            catalog.Materials = dependencies.Where(p => !p.EndsWith(".unity", StringComparison.OrdinalIgnoreCase))
                .SelectMany(AssetDatabase.LoadAllAssetsAtPath).OfType<Material>()
                .OrderBy(m => AssetDatabase.GetAssetPath(m), StringComparer.Ordinal).ToArray();
            catalog.Prefabs = dependencies.Where(p => p.EndsWith(".prefab", StringComparison.Ordinal))
                .Select(p => new NetworkCatalog.PrefabEntry { Id = AssetDatabase.AssetPathToGUID(p), Prefab = AssetDatabase.LoadAssetAtPath<GameObject>(p) }).ToArray();
            // Ambiguous names cannot be used to identify instantiated objects.
            var duplicate = catalog.Prefabs.GroupBy(p => p.Prefab.name).FirstOrDefault(g => g.Select(e => e.Id).Distinct().Count() > 1);
            if (duplicate != null) throw new BuildFailedException("Ambiguous co-op prefab name: " + duplicate.Key);
            catalog.Player = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Player/Prefabs/Player.prefab");
            catalog.AudioClips = dependencies.Where(p => AssetDatabase.GetMainAssetTypeAtPath(p) == typeof(AudioClip))
                .Select(AssetDatabase.LoadAssetAtPath<AudioClip>).ToArray();
            using (var hash = SHA256.Create())
            {
                var fingerprint = new StringBuilder("HorsingAround-Coop-" + NetworkMessage.CurrentProtocol + "\n");
                var fingerprintFiles = dependencies.Concat(dependencies.Select(p => p + ".meta"))
                    .Concat(Directory.GetFiles("Assets/Networking", "*.cs", SearchOption.AllDirectories))
                    .Concat(new[] { "Assets/MainGameScripts/P2PSession.cs", "Assets/MainGameScripts/P2PInvitation.cs", "Assets/MainGameScripts/GameAudio.cs", "Packages/manifest.json", "Packages/packages-lock.json", "ProjectSettings/Physics2DSettings.asset", "ProjectSettings/TagManager.asset" })
                    .Where(File.Exists).Distinct().OrderBy(p => p, StringComparer.Ordinal);
                foreach (string dependency in fingerprintFiles)
                    fingerprint.Append(dependency).Append(':').Append(Convert.ToBase64String(hash.ComputeHash(FingerprintBytes(dependency, File.ReadAllBytes(dependency))))).Append('\n');
                catalog.ContentHash = Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(fingerprint.ToString())));
            }
            EditorUtility.SetDirty(catalog); AssetDatabase.SaveAssets();
            Debug.Log("COOP_CATALOG_READY: sprites=" + catalog.Sprites.Length + " prefabs=" + catalog.Prefabs.Length + " hash=" + catalog.ContentHash);
        }
        // URP fills this derived runtime-membership list on the first player build.
        // Its settings objects are still fingerprinted below, but editor/build
        // bookkeeping must not make identical Windows/Linux/macOS peers incompatible.
        internal static byte[] FingerprintBytes(string path, byte[] bytes)
        {
            if (!path.EndsWith("UniversalRenderPipelineGlobalSettings.asset", StringComparison.Ordinal)) return bytes;
            string text = Encoding.UTF8.GetString(bytes).Replace("\r\n", "\n");
            text = Regex.Replace(text,
                @"(?m)^(?<indent> *)m_RuntimeSettings:\n\k<indent>  m_List:(?: \[\])?\n(?:\k<indent>  - rid: [^\n]*\n)*",
                match => match.Groups["indent"].Value + "m_RuntimeSettings:\n" + match.Groups["indent"].Value + "  m_List: []\n");
            return Encoding.UTF8.GetBytes(text);
        }
        private static Sprite LoadSprite(string path) => AssetDatabase.LoadAllAssetsAtPath(path).OfType<Sprite>().OrderByDescending(s => s.rect.width * s.rect.height).FirstOrDefault();
    }
}
