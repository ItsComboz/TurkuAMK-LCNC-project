using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace HorsingAround.Editor
{
    public sealed class DesktopBuild : IPostprocessBuildWithReport
    {
        private const string ProductName = "Horsing Around";
        private const string IconPath = "Assets/Settings/HorsingAroundIcon.png";
        private const string DefaultVersion = "1.0.0-beta.2";
        private static bool buildingFromCommand;
        public int callbackOrder => 1000;
        private sealed class DesktopTarget
        {
            public string id, os, architecture, player;
            public BuildTarget target;
        }
        private static DesktopTarget Target(string id) => id switch
        {
            "windows-x64" => new DesktopTarget { id=id, os="windows", architecture="x64", player="HorsingAround.exe", target=BuildTarget.StandaloneWindows64 },
            "linux-x64" => new DesktopTarget { id=id, os="linux", architecture="x64", player="HorsingAround.x86_64", target=BuildTarget.StandaloneLinux64 },
            "macos-universal" => new DesktopTarget { id=id, os="macos", architecture="x64ARM64", player="HorsingAround.app", target=BuildTarget.StandaloneOSX },
            "macos-x64" => new DesktopTarget { id=id, os="macos", architecture="x64", player="HorsingAround.app", target=BuildTarget.StandaloneOSX },
            "macos-arm64" => new DesktopTarget { id=id, os="macos", architecture="ARM64", player="HorsingAround.app", target=BuildTarget.StandaloneOSX },
            _ => throw new BuildFailedException("Unsupported desktop target: " + id)
        };
        [MenuItem("Build/Horsing Around/Windows + ZIP")]
        public static void Build() => Run(Argument("-horsingAroundTarget") ?? "windows-x64");
        [MenuItem("Build/Horsing Around/Linux + ZIP")]
        public static void BuildLinux() => Run("linux-x64");
        [MenuItem("Build/Horsing Around/macOS Universal + ZIP")]
        public static void BuildMac() => Run("macos-universal");
        // Recover packaging without rebuilding a successfully compiled player.
        public static void PackageLastBuild()
        {
            try
            {
                var target=Target(Argument("-horsingAroundTarget") ?? "windows-x64");
                var report=BuildReport.GetLatestReport();
                string path=Argument("-horsingAroundBuildPath");
                if(!report||report.summary.result!=BuildResult.Succeeded||report.summary.platform!=target.target
                    ||string.IsNullOrEmpty(path)||!string.Equals(Path.GetFullPath(path),Path.GetFullPath(report.summary.outputPath),StringComparison.OrdinalIgnoreCase))
                    throw new BuildFailedException("The latest successful report does not match the requested player.");
                WritePackageReport(report,target,ReleaseVersion());
            }
            catch(Exception exception)
            {Debug.LogException(exception);if(Application.isBatchMode)EditorApplication.Exit(1);else throw;}
        }
        private static void Run(string id)
        {
            try { BuildDesktop(Target(id)); }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                if (Application.isBatchMode) EditorApplication.Exit(1);
                else throw;
            }
        }
        private static string ReleaseVersion()
        {
            string version=Argument("-horsingAroundVersion") ?? PlayerSettings.bundleVersion;
            if(string.IsNullOrEmpty(version)||version=="1.0")version=DefaultVersion;
            if(!Regex.IsMatch(version,@"^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(?:-[0-9A-Za-z]+(?:[.-][0-9A-Za-z]+)*)?$"))
                throw new BuildFailedException("Use a release version such as 1.0.0-beta.2, without a leading v.");
            return version;
        }
        private static void BuildDesktop(DesktopTarget target)
        {
            if(!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Standalone,target.target))
                throw new BuildFailedException("Install Unity Hub Build Support for "+target.id+" first.");
            if(EditorUserBuildSettings.activeBuildTarget!=target.target)
                throw new BuildFailedException("Select "+target.target+" first, or use Scripts/Build-Distribution.ps1 -Targets "+target.id);
            string version=ReleaseVersion();ConfigureBranding(version);
            if(target.target==BuildTarget.StandaloneWindows64)
            {
                // Keep the 2D renderer on the API validated by the native co-op
                // stress runs, including integrated GPUs and WebRTC effects.
                PlayerSettings.SetUseDefaultGraphicsAPIs(target.target,false);
                PlayerSettings.SetGraphicsAPIs(target.target,new[]{UnityEngine.Rendering.GraphicsDeviceType.Direct3D11});
            }
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone,ScriptingImplementation.Mono2x);
            string platform=BuildPipeline.GetBuildTargetName(target.target);
            EditorUserBuildSettings.SetPlatformSettings(platform,"Architecture",target.architecture);
            if(EditorUserBuildSettings.GetPlatformSettings(platform,"Architecture")!=target.architecture)
                throw new BuildFailedException("Could not select the requested architecture: "+target.id);
            var scenes=EditorBuildSettings.scenes.Where(scene=>scene.enabled).Select(scene=>scene.path).ToArray();
            if(scenes.Length==0||scenes[0]!="Assets/Scenes/MainMenu.unity")
                throw new BuildFailedException("MainMenu must be the first enabled build scene.");
            if(!scenes.Contains("Assets/Scenes/MapScenes/Stage1.unity")||scenes.Any(scene=>!File.Exists(scene)))
                throw new BuildFailedException("Stage1 or another enabled build scene is missing.");
            string executable=Path.GetFullPath(Argument("-horsingAroundBuildPath") ?? Path.Combine(Application.dataPath,"../Builds",target.id,target.player));
            if(Path.GetFileName(executable)!=target.player)throw new BuildFailedException("The player must be named "+target.player);
            Directory.CreateDirectory(Path.GetDirectoryName(executable));
            buildingFromCommand=true;BuildReport report;
            try
            {
                report=BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes=scenes,locationPathName=executable,target=target.target,
                    subtarget=(int)StandaloneBuildSubtarget.Player,options=BuildOptions.CompressWithLz4HC
                });
            }
            finally { buildingFromCommand=false; }
            var summary=report.summary;
            Debug.Log($"DESKTOP_BUILD: {target.id}; {summary.result}; errors={summary.totalErrors}; warnings={summary.totalWarnings}; bytes={summary.totalSize}; time={summary.totalTime}");
            if(summary.result!=BuildResult.Succeeded||summary.totalErrors!=0)
                throw new BuildFailedException(target.id+" build failed. See the Unity build log.");
            WritePackageReport(report,target,version);
        }
        private static void WritePackageReport(BuildReport report,DesktopTarget target,string version)
        {
            var summary=report.summary;string executable=summary.outputPath;
            string archive=Package(executable,target,version);
            string manifestPath=Argument("-horsingAroundReportPath");
            if(!string.IsNullOrEmpty(manifestPath))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(manifestPath)));
                File.WriteAllText(manifestPath,JsonUtility.ToJson(new BuildManifest
                {
                    result=summary.result.ToString(),productName=ProductName,version=version,target=target.id,
                    operatingSystem=target.os,architecture=target.architecture,backend="Mono",
                    graphicsApis=PlayerSettings.GetGraphicsAPIs(target.target).Select(api=>api.ToString()).ToArray(),
                    executable=executable,archive=archive,unityVersion=Application.unityVersion,
                    gameplayContentHash=AssetDatabase.LoadAssetAtPath<HorsingAround.Networking.NetworkCatalog>("Assets/Networking/Resources/CoopNetworkCatalog.asset").ContentHash,
                    scenes=EditorBuildSettings.scenes.Where(scene=>scene.enabled).Select(scene=>scene.path).ToArray(),
                    iconSizes=PlayerSettings.GetIconSizes(NamedBuildTarget.Standalone,IconKind.Any),
                    playerSubtarget=(int)StandaloneBuildSubtarget.Player,errors=summary.totalErrors,
                    warnings=summary.totalWarnings,bytes=summary.totalSize,seconds=summary.totalTime.TotalSeconds
                },true));
            }
        }
        private static void ConfigureBranding(string version)
        {
            var icon=AssetDatabase.LoadAssetAtPath<Texture2D>(IconPath);
            if(!icon)throw new BuildFailedException("Missing application icon: "+IconPath);
            PlayerSettings.productName=ProductName;PlayerSettings.bundleVersion=version;
            foreach(var target in new[]{NamedBuildTarget.Unknown,NamedBuildTarget.Standalone})
            {
                var sizes=PlayerSettings.GetIconSizes(target,IconKind.Any);
                PlayerSettings.SetIcons(target,Enumerable.Repeat(icon,sizes.Length).ToArray(),IconKind.Any);
            }
            EditorUserBuildSettings.standaloneBuildSubtarget=StandaloneBuildSubtarget.Player;AssetDatabase.SaveAssets();
        }
        public void OnPostprocessBuild(BuildReport report)
        {
            if(buildingFromCommand||report.summary.result!=BuildResult.Succeeded||report.summary.totalErrors!=0)return;
            string id=report.summary.platform switch
            {
                BuildTarget.StandaloneWindows64=>"windows-x64",BuildTarget.StandaloneLinux64=>"linux-x64",
                BuildTarget.StandaloneOSX=>EditorUserBuildSettings.GetPlatformSettings("OSXUniversal","Architecture") switch
                {"x64"=>"macos-x64","ARM64"=>"macos-arm64",_=>"macos-universal"},_=>null
            };
            if(id!=null)Package(report.summary.outputPath,Target(id),ReleaseVersion());
        }
        private static string Package(string executable,DesktopTarget target,string version)
        {
            string directory=Path.GetDirectoryName(Path.GetFullPath(executable));
            bool complete=target.os=="macos"?MacPlayerExists(executable)
                :File.Exists(executable)&&Directory.Exists(Path.Combine(directory,Path.GetFileNameWithoutExtension(executable)+"_Data"));
            if(!complete)throw new BuildFailedException("Refusing to package an incomplete player: "+executable);
            string repository=Argument("-horsingAroundRepository") ?? Path.GetFullPath(Path.Combine(Application.dataPath,"../.."));
            string install=Argument("-horsingAroundArchiveDirectory") ?? Path.Combine(repository,"Install");Directory.CreateDirectory(install);
            string release="HorsingAround-v"+version+"-"+target.id;
            string destination=Path.Combine(install,release+".zip"),temporary=destination+".building";
            try
            {
                using(var stream=new FileStream(temporary,FileMode.Create,FileAccess.Write))
                using(var archive=new ZipArchive(stream,ZipArchiveMode.Create))
                {
                    foreach(string file in Directory.EnumerateFiles(directory,"*",SearchOption.AllDirectories).OrderBy(path=>path,StringComparer.Ordinal))
                    {
                        if(string.Equals(file,destination,StringComparison.OrdinalIgnoreCase)||string.Equals(file,temporary,StringComparison.OrdinalIgnoreCase))continue;
                        string relative=file.Substring(directory.Length+1).Replace('\\','/');
                        if(relative.Split('/').Any(part=>part.EndsWith("_BurstDebugInformation_DoNotShip",StringComparison.OrdinalIgnoreCase)
                            ||part.EndsWith("_BackUpThisFolder_ButDontShipItWithYourGame",StringComparison.OrdinalIgnoreCase)))continue;
                        var entry=archive.CreateEntryFromFile(file,release+"/"+relative,System.IO.Compression.CompressionLevel.Optimal);
                        if(target.os!="windows")entry.ExternalAttributes=(IsUnixExecutable(file)?0x81ed:0x81a4)<<16;
                    }
                }
                if(target.os!="windows")MarkUnixArchive(temporary);
                if(File.Exists(destination))File.Replace(temporary,destination,null);else File.Move(temporary,destination);
            }
            finally { if(File.Exists(temporary))File.Delete(temporary); }
            Debug.Log("DESKTOP_ZIP: "+destination);return destination;
        }
        private static bool MacPlayerExists(string app)
        {
            string path=Path.Combine(app,"Contents/Info.plist");if(!File.Exists(path))return false;
            var plist=new System.Xml.XmlDocument { XmlResolver=null };plist.Load(path);
            string name=plist.SelectSingleNode("/plist/dict/key[.='CFBundleExecutable']/following-sibling::string[1]")?.InnerText;
            return !string.IsNullOrEmpty(name)&&Path.GetFileName(name)==name&&File.Exists(Path.Combine(app,"Contents/MacOS",name));
        }
        private static bool IsUnixExecutable(string path)
        {
            using var reader=new BinaryReader(File.OpenRead(path));if(reader.BaseStream.Length<4)return false;
            uint magic=reader.ReadUInt32();
            return magic==0x464c457f||magic==0xfeedfacf||magic==0xcffaedfe||magic==0xbebafeca||magic==0xcafebabe||path.EndsWith(".sh",StringComparison.OrdinalIgnoreCase);
        }
        // ZIP creation on Windows must preserve executable permission bits for macOS/Linux.
        private static void MarkUnixArchive(string path)
        {
            using var stream=new FileStream(path,FileMode.Open,FileAccess.ReadWrite);
            using var reader=new BinaryReader(stream);using var writer=new BinaryWriter(stream);long end=-1;
            for(long at=stream.Length-22;at>=Math.Max(0,stream.Length-65557);at--)
            { stream.Position=at;if(reader.ReadUInt32()==0x06054b50){end=at;break;} }
            if(end<0)throw new BuildFailedException("Missing ZIP directory.");
            stream.Position=end+10;ushort count=reader.ReadUInt16();stream.Position=end+16;uint offset=reader.ReadUInt32();
            if(count==ushort.MaxValue||offset==uint.MaxValue)throw new BuildFailedException("Unix packaging requires a ZIP smaller than the ZIP64 limit.");
            stream.Position=offset;
            for(int i=0;i<count;i++)
            {
                long at=stream.Position;if(reader.ReadUInt32()!=0x02014b50)throw new BuildFailedException("Invalid ZIP entry.");
                stream.Position=at+5;writer.Write((byte)3);
                stream.Position=at+28;int length=reader.ReadUInt16()+reader.ReadUInt16()+reader.ReadUInt16();stream.Position=at+46+length;
            }
        }
        private static string Argument(string name)
        {var arguments=Environment.GetCommandLineArgs();int index=Array.IndexOf(arguments,name);return index>=0&&index+1<arguments.Length?arguments[index+1]:null;}
        [Serializable] private sealed class BuildManifest
        {
            public string result,productName,version,target,operatingSystem,architecture,backend,executable,archive,unityVersion,gameplayContentHash;
            public string[] scenes,graphicsApis;public int[] iconSizes;public int playerSubtarget,errors,warnings;public ulong bytes;public double seconds;
        }
    }
}
