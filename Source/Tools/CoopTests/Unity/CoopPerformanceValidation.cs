using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HorsingAround.Networking;
using Unity.Profiling;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// Test-only: copied into an owned validation project's Assets/Editor, never shipped.
[InitializeOnLoad]
public static class CoopPerformanceValidation
{
    static CoopPerformanceValidation()
    {
        EditorApplication.playModeStateChanged += s => {
            if (s == PlayModeStateChange.EnteredPlayMode && SessionState.GetBool("CoopPerf", false))
            { SessionState.SetBool("CoopPerf", false); new GameObject("Co-op performance sample").AddComponent<CoopPerformanceRunner>(); }
        };
    }
    public static void Host() => Begin(true);
    public static void Guest() => Begin(false);
    private static void Begin(bool host)
    {
        if (!Application.dataPath.Contains("LCNC-MergeVerification-")) throw new Exception("Isolated validation only");
        SessionState.SetBool("CoopPerfHost", host); SessionState.SetBool("CoopPerf", true);
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        EditorSceneManager.playModeStartScene = null; EditorApplication.EnterPlaymode();
    }
}
public sealed class CoopPerformanceRunner : MonoBehaviour
{
    [Serializable] public sealed class Distribution
    {
        public int count; public double p50, p90, p99, max, mean;
        public static Distribution Of(List<double> values) {
            if (values.Count == 0) return new Distribution();
            var sorted = values.OrderBy(x => x).ToArray();
            return new Distribution { count = sorted.Length, p50 = sorted[(int)((sorted.Length-1)*.5)], p90 = sorted[(int)((sorted.Length-1)*.9)],
                p99 = sorted[(int)((sorted.Length-1)*.99)], max = sorted.Last(), mean = sorted.Average() };
        }
    }
    [Serializable] public sealed class Report
    {
        public string scenario, peer, cpu, gpu, unity, context = "Two native WebRTC Unity editor processes, live AI, fixed seed 481516; milliseconds unless bytes specified";
        public int enemies, frames, hitTimeouts; public double duration;
        public Distribution frameMs, mainThreadMs, sendStateMs, applyStateMs, hideStageMs, hitHandlerMs, gcBytes, hitRoundTripMs;
    }
    private readonly List<double> frames = new(), cpu = new(), send = new(), apply = new(), hide = new(), hits = new(), gc = new(), rtt = new();
    private ProfilerRecorder mainRecorder, sendRecorder, applyRecorder, hideRecorder, hitRecorder, gcRecorder;
    private NetworkManager manager; private NetworkEntity target; private bool host, sampling; private string directory, own;
    private double lastFrame, pendingAt, nextHit; private float previousHealth; private int timeouts;
    private string PathFor(string name) => Path.Combine(directory, name + ".txt");
    private void Write(string name, string text = "ready") { File.WriteAllText(PathFor(name)+".tmp", text); File.Move(PathFor(name)+".tmp", PathFor(name)); }
    private IEnumerator Until(Func<bool> done, string detail, float timeout = 120) {
        double end = Time.realtimeSinceStartupAsDouble + timeout;
        while (!done() && Time.realtimeSinceStartupAsDouble < end) yield return null;
        if (!done()) { Debug.LogError("COOP_PERF_FAIL: " + detail); EditorApplication.Exit(1); throw new Exception(detail); }
    }
    private IEnumerator Start()
    {
        DontDestroyOnLoad(gameObject); host = SessionState.GetBool("CoopPerfHost", false); own = host ? "host" : "guest";
        var args = Environment.GetCommandLineArgs(); directory = args[Array.IndexOf(args, "-coopTestDirectory")+1];
        Application.runInBackground = true; Application.targetFrameRate = -1; QualitySettings.vSyncCount = 0; AudioListener.volume = 0;
        yield return SceneManager.LoadSceneAsync(GameFlow.MainMenuScenePath);
        var peer = FindAnyObjectByType<P2PSession>();
        if (host) {
            var offer = peer.CreateOffer(); while (!offer.IsCompleted) yield return null; Write("offer", offer.GetAwaiter().GetResult());
            yield return Until(() => File.Exists(PathFor("answer")), "answer");
            var answer = peer.AcceptAnswer(File.ReadAllText(PathFor("answer"))); while (!answer.IsCompleted) yield return null; answer.GetAwaiter().GetResult();
        } else {
            yield return Until(() => File.Exists(PathFor("offer")), "offer");
            var answer = peer.AcceptOffer(File.ReadAllText(PathFor("offer"))); while (!answer.IsCompleted) yield return null; Write("answer", answer.GetAwaiter().GetResult());
        }
        yield return Until(() => NetworkManager.Instance && NetworkManager.Instance.IsPeerValidated, "connection"); manager = NetworkManager.Instance;
        yield return Until(() => !SceneTransition.IsTransitioning && manager.Lobby.CanReady, "lobby settled");
        Write(own + "-connected"); yield return Until(() => File.Exists(PathFor(host ? "guest-connected" : "host-connected")), "connected");
        if (host) typeof(NetworkManager).GetMethod("StartStage", BindingFlags.NonPublic|BindingFlags.Instance).Invoke(manager, new object[] {
            new NetworkStageStart { Seed = 481516, Scene = GameFlow.FirstStageScenePath, ContentHash = manager.Catalog.ContentHash }, true });
        yield return Until(() => manager.IsRunning, "running");
        target = manager.Entities.Values.Where(e => e && e.GetComponent<TrowelManiacHealth>()).OrderBy(e => e.NetworkId).First();
        if (host) target.GetComponent<TrowelManiacHealth>().ApplyNetworkHealth(10000, 10000);
        yield return new WaitForSecondsRealtime(6);
        mainRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread", 1);
        sendRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Scripts, "Coop.SendOwned", 1);
        applyRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Scripts, "Coop.ApplyBatch", 1);
        hideRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Scripts, "Coop.HideStage", 1);
        hitRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Scripts, "Coop.ApplyHit", 1);
        gcRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame", 1);
        yield return Measure("both-playing");
        Write(own+"-first"); yield return Until(() => File.Exists(PathFor(host ? "guest-first" : "host-first")), "first sample");
        if (host) manager.Lobby.ReturnToLobby();
        yield return Until(() => manager.Lobby.State.IsPresent(NetworkPeer.Player1) && (!host || !SceneTransition.IsTransitioning && FindAnyObjectByType<MainMenuBackground>()), "host lobby");
        yield return new WaitForSecondsRealtime(5);
        yield return Measure("host-in-lobby");
        Write(own+"-done"); yield return Until(() => File.Exists(PathFor(host ? "guest-done" : "host-done")), "finished");
        mainRecorder.Dispose(); sendRecorder.Dispose(); applyRecorder.Dispose(); hideRecorder.Dispose(); hitRecorder.Dispose(); gcRecorder.Dispose();
        Debug.Log("COOP_PERF_PASS: live enemy simulation, both-playing and host-lobby frame and P2 damage round trips measured."); EditorApplication.Exit(0);
    }
    private IEnumerator Measure(string scenario)
    {
        frames.Clear(); cpu.Clear(); send.Clear(); apply.Clear(); hide.Clear(); hits.Clear(); gc.Clear(); rtt.Clear(); timeouts = 0;
        pendingAt = 0; nextHit = 0; double start = Time.realtimeSinceStartupAsDouble; lastFrame = start; sampling = true;
        yield return new WaitForSecondsRealtime(25);
        sampling = false;
        var report = new Report { scenario = scenario, peer = own, cpu = SystemInfo.processorType, gpu = SystemInfo.graphicsDeviceName, unity = Application.unityVersion,
            enemies = manager.Entities.Values.Count(e => e && e.Target.Kind == NetworkTargetKind.Enemy), frames = frames.Count, duration = Time.realtimeSinceStartupAsDouble-start,
            frameMs = Distribution.Of(frames), mainThreadMs = Distribution.Of(cpu), sendStateMs = Distribution.Of(send), applyStateMs = Distribution.Of(apply),
            hideStageMs = Distribution.Of(hide), hitHandlerMs = Distribution.Of(hits), gcBytes = Distribution.Of(gc), hitRoundTripMs = Distribution.Of(rtt), hitTimeouts = timeouts };
        File.WriteAllText(Path.Combine(directory, own+"-"+scenario+".json"), JsonUtility.ToJson(report, true));
        Debug.Log("COOP_PERF_SAMPLE " + own + " " + scenario + " frames="+frames.Count+" p99="+report.frameMs.p99+" hitP99="+report.hitRoundTripMs.p99);
    }
    private void Update()
    {
        if (manager && manager.LocalPlayer && manager.LocalPlayer.gameObject.activeInHierarchy)
            manager.LocalPlayer.GetComponent<PlayerHealthFunctionality>().ApplyNetworkHealth(100000,100000);
        if (!sampling) return;
        double now = Time.realtimeSinceStartupAsDouble; frames.Add((now-lastFrame)*1000); lastFrame = now;
        cpu.Add(mainRecorder.LastValue/1e6); send.Add(sendRecorder.LastValue/1e6); apply.Add(applyRecorder.LastValue/1e6); hide.Add(hideRecorder.LastValue/1e6); hits.Add(hitRecorder.LastValue/1e6); gc.Add(gcRecorder.LastValue);
        if (host || !target || !target.State.Alive) return;
        if (pendingAt > 0) {
            if (target.State.Health < previousHealth) { rtt.Add((now-pendingAt)*1000); pendingAt = 0; nextHit = now + .25; }
            else if (now-pendingAt > 3) { timeouts++; pendingAt=0; nextHit=now+.25; }
        } else if (now >= nextHit) {
            // Same damage entry point as the melee overlap, without disabling any AI.
            manager.LocalPlayer.transform.position = target.transform.position + Vector3.down*2;
            if (manager.LocalPlayer.TryGetComponent<Rigidbody2D>(out var body)) body.position = manager.LocalPlayer.transform.position;
            previousHealth = target.State.Health; pendingAt = now;
            target.GetComponent<TrowelManiacHealth>().TakeItemDamage(1, manager.LocalPlayer.transform.position, false);
        }
    }
}
