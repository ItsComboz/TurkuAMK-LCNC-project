using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

public static class CoopPerformanceBuild
{
    public static void Build()
    {
        string project = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        if (!File.Exists(Path.Combine(project, ".horsing-around-build-workspace"))) throw new Exception("Owned isolated validation project only");
        var args = Environment.GetCommandLineArgs();
        string destination = Path.GetFullPath(args[Array.IndexOf(args, "-coopTestDirectory")+1]);
        string temp = Path.GetFullPath(Path.GetTempPath());
        if (!destination.StartsWith(temp, StringComparison.OrdinalIgnoreCase) || !File.Exists(Path.Combine(destination,".coop-benchmark")))
            throw new Exception("Benchmark destination must be explicitly owned and outside the source project");
        PlayerSettings.enableFrameTimingStats = true;
        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions {
            scenes = new[] { GameFlow.MainMenuScenePath, GameFlow.FirstStageScenePath },
            locationPathName = Path.Combine(destination, "HorsingAround.exe"),
            target = BuildTarget.StandaloneWindows64, options = BuildOptions.Development });
        if (report.summary.result != BuildResult.Succeeded || report.summary.totalErrors != 0)
            throw new Exception("Benchmark build failed: " + report.summary.result + " errors="+report.summary.totalErrors);
        Debug.Log("COOP_PERF_BUILD_PASS");
    }
}
