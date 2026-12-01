using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace HorsingAround.Editor
{
    // Included in the editor only. Both the menu command and Scripts/Build-Windows.ps1
    // use this entry point; ordinary Windows builds also get the packaging hook.
    public sealed class WindowsBuild : IPostprocessBuildWithReport
    {
        private const string ProductName = "Horsing Around";
        private const string ExecutableName = "HorsingAround.exe";
        private const string IconPath = "Assets/Settings/HorsingAroundIcon.png";
        private static bool buildingFromCommand;

        public int callbackOrder => 1000;

        [MenuItem("Build/Horsing Around/Windows + ZIP")]
        public static void Build()
        {
            try
            {
                BuildWindows();
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                if (Application.isBatchMode)
                    EditorApplication.Exit(1);
                else
                    throw;
            }
        }

        private static void BuildWindows()
        {
            if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Standalone, BuildTarget.StandaloneWindows64))
                throw new BuildFailedException("Install Windows Build Support in Unity Hub first.");
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.StandaloneWindows64)
                throw new BuildFailedException("Select Windows x86_64 first, or launch Unity with -buildTarget Win64.");

            ConfigureBranding();
            var scenes = EditorBuildSettings.scenes.Where(scene => scene.enabled).Select(scene => scene.path).ToArray();
            if (scenes.Length == 0 || scenes[0] != "Assets/Scenes/MainMenu.unity")
                throw new BuildFailedException("MainMenu must be the first enabled build scene.");
            if (!scenes.Contains("Assets/Scenes/MapScenes/Stage1.unity") || scenes.Any(scene => !File.Exists(scene)))
                throw new BuildFailedException("Stage1 or another enabled build scene is missing.");

            string executable = Path.GetFullPath(Argument("-horsingAroundBuildPath") ??
                Path.Combine(Application.dataPath, "../Builds/Windows", ExecutableName));
            if (Path.GetFileName(executable) != ExecutableName)
                throw new BuildFailedException("The Windows executable must be named " + ExecutableName);
            Directory.CreateDirectory(Path.GetDirectoryName(executable));
            buildingFromCommand = true;
            BuildReport report;
            try
            {
                report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = scenes,
                    locationPathName = executable,
                    target = BuildTarget.StandaloneWindows64,
                    subtarget = (int)StandaloneBuildSubtarget.Player,
                    options = BuildOptions.CompressWithLz4HC
                });
            }
            finally
            {
                buildingFromCommand = false;
            }

            var summary = report.summary;
            Debug.Log($"WINDOWS_BUILD: {summary.result}; errors={summary.totalErrors}; warnings={summary.totalWarnings}; bytes={summary.totalSize}; time={summary.totalTime}");
            if (summary.result != BuildResult.Succeeded || summary.totalErrors != 0)
                throw new BuildFailedException("Windows build failed. See the Unity build log.");

            string archive = Package(executable);
            string manifestPath = Argument("-horsingAroundReportPath");
            if (!string.IsNullOrEmpty(manifestPath))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(manifestPath)));
                File.WriteAllText(manifestPath, JsonUtility.ToJson(new BuildManifest
                {
                    result = summary.result.ToString(),
                    productName = PlayerSettings.productName,
                    executable = executable,
                    archive = archive,
                    unityVersion = Application.unityVersion,
                    scenes = scenes,
                    iconSizes = PlayerSettings.GetIconSizes(NamedBuildTarget.Standalone, IconKind.Any),
                    playerSubtarget = (int)StandaloneBuildSubtarget.Player,
                    errors = summary.totalErrors,
                    warnings = summary.totalWarnings,
                    bytes = summary.totalSize,
                    seconds = summary.totalTime.TotalSeconds
                }, true));
            }
        }

        private static void ConfigureBranding()
        {
            var icon = AssetDatabase.LoadAssetAtPath<Texture2D>(IconPath);
            if (icon == null)
                throw new BuildFailedException("Missing application icon: " + IconPath);
            PlayerSettings.productName = ProductName;
            foreach (var target in new[] { NamedBuildTarget.Unknown, NamedBuildTarget.Standalone })
            {
                var sizes = PlayerSettings.GetIconSizes(target, IconKind.Any);
                PlayerSettings.SetIcons(target, Enumerable.Repeat(icon, sizes.Length).ToArray(), IconKind.Any);
            }
            EditorUserBuildSettings.standaloneBuildSubtarget = StandaloneBuildSubtarget.Player;
            AssetDatabase.SaveAssets();
        }

        public void OnPostprocessBuild(BuildReport report)
        {
            if (buildingFromCommand || report.summary.platform != BuildTarget.StandaloneWindows64 ||
                report.summary.platformGroup != BuildTargetGroup.Standalone || report.summary.totalErrors != 0)
                return;
            Package(report.summary.outputPath);
        }

        private static string Package(string executable)
        {
            string directory = Path.GetDirectoryName(Path.GetFullPath(executable));
            if (!File.Exists(executable) || !Directory.Exists(Path.Combine(directory, Path.GetFileNameWithoutExtension(executable) + "_Data")))
                throw new BuildFailedException("Refusing to package an incomplete Windows player.");
            string repository = Argument("-horsingAroundRepository") ?? Path.GetFullPath(Path.Combine(Application.dataPath, "../.."));
            string installDirectory = Path.Combine(repository, "Install");
            Directory.CreateDirectory(installDirectory);
            string destination = Path.Combine(installDirectory, "Windows.zip");
            string temporary = destination + ".building";
            try
            {
                using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write))
                using (var archive = new ZipArchive(stream, ZipArchiveMode.Create))
                {
                    foreach (string file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).OrderBy(path => path, StringComparer.Ordinal))
                    {
                        if (string.Equals(file, destination, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(file, temporary, StringComparison.OrdinalIgnoreCase))
                            continue;
                        string relative = file.Substring(directory.Length + 1).Replace('\\', '/');
                        if (relative.Split('/').Any(part => part.EndsWith("_BurstDebugInformation_DoNotShip", StringComparison.OrdinalIgnoreCase) ||
                            part.EndsWith("_BackUpThisFolder_ButDontShipItWithYourGame", StringComparison.OrdinalIgnoreCase)))
                            continue;
                        archive.CreateEntryFromFile(file, relative, System.IO.Compression.CompressionLevel.Optimal);
                    }
                }
                if (File.Exists(destination))
                    File.Replace(temporary, destination, null);
                else
                    File.Move(temporary, destination);
            }
            finally
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
            }
            Debug.Log("WINDOWS_ZIP: " + destination);
            return destination;
        }

        private static string Argument(string name)
        {
            var arguments = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(arguments, name);
            return index >= 0 && index + 1 < arguments.Length ? arguments[index + 1] : null;
        }

        [Serializable]
        private sealed class BuildManifest
        {
            public string result, productName, executable, archive, unityVersion;
            public string[] scenes;
            public int[] iconSizes;
            public int playerSubtarget, errors, warnings;
            public ulong bytes;
            public double seconds;
        }
    }
}
