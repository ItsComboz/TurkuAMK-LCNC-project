using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HorsingAround.Networking;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.SceneManagement;

// Included only in isolated benchmark players. Never copied into the real Assets folder.
public sealed class CoopPerformancePlayer : MonoBehaviour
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
        public string scenario, peer, cpu, gpu, unity, context = "Two standalone WebRTC players on one computer, forced camera/UI rendering; explicit GPU mode and resolution reported separately, live AI, fixed seed 481516; milliseconds unless bytes specified";
        public int enemies, frames, hitTimeouts, replicaBrainViolations, bossAirborneFrames, bossEngagedFrames; public double duration;
        public Distribution frameMs, mainThreadMs, sendStateMs, applyStateMs, hideStageMs, hitHandlerMs, gcBytes, hitRoundTripMs, gpuMs, drawCalls; public int width, height, targetFrameRate, gpuBacklogFrames; public string gpuMode; public Distribution renderReadbackMs; public MarkerReport[] markers;
    }
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap() {
        var args = Environment.GetCommandLineArgs();
        if (Array.IndexOf(args, "-coopBenchmarkHost") < 0 && Array.IndexOf(args, "-coopBenchmarkGuest") < 0) return;
        new GameObject("Isolated native co-op benchmark").AddComponent<CoopPerformancePlayer>();
    }
    [Serializable] public sealed class MarkerReport { public string name; public Distribution ms; }
    private sealed class Probe { public string name; public ProfilerRecorder recorder; public List<double> values = new(32768); }
    private readonly List<Probe> probes = new();
    private readonly List<double> frames = new(), cpu = new(), send = new(), apply = new(), hide = new(), hits = new(), gc = new(), rtt = new();
    private readonly List<double> gpu = new(), draws = new(), render = new();
    private RenderTexture renderTarget;
    private bool asyncGpu; private int pendingReadbacks, gpuBacklog;
    private Action<UnityEngine.Rendering.AsyncGPUReadbackRequest> onReadback;
    private readonly UnityEngine.Profiling.CustomSampler renderSampler = UnityEngine.Profiling.CustomSampler.Create("Coop.BenchmarkRender");
    private readonly FrameTiming[] timing = new FrameTiming[1];
    private ProfilerRecorder drawRecorder;
    private ProfilerRecorder mainRecorder, sendRecorder, applyRecorder, hideRecorder, hitRecorder, gcRecorder;
    private bool bossStress; private Vector3 bossHome; private int airborneFrames, engagedFrames; private SlabMihailMovement bossMovement;
    private NetworkManager manager; private NetworkEntity target; private bool host, sampling, warming; private string directory, own;
    private double lastFrame, pendingAt, nextHit; private float previousHealth; private int timeouts;
    private string PathFor(string name) => Path.Combine(directory, name + ".txt");
    private void Write(string name, string text = "ready") { File.WriteAllText(PathFor(name)+".tmp", text); File.Move(PathFor(name)+".tmp", PathFor(name)); }
    private IEnumerator Until(Func<bool> done, string detail, float timeout = 120) {
        double end = Time.realtimeSinceStartupAsDouble + timeout;
        while (!done() && Time.realtimeSinceStartupAsDouble < end) yield return null;
        if (!done()) { Debug.LogError("COOP_PERF_FAIL: " + detail); Application.Quit(1); throw new Exception(detail); }
    }
    private IEnumerator Start()
    {
        DontDestroyOnLoad(gameObject); host = Array.IndexOf(Environment.GetCommandLineArgs(), "-coopBenchmarkHost") >= 0; own = host ? "host" : "guest";
        var args = Environment.GetCommandLineArgs(); directory = args[Array.IndexOf(args, "-coopTestDirectory")+1];
        asyncGpu = Array.IndexOf(args, "-coopBenchmarkAsyncGpu") >= 0; onReadback = CompletedReadback;
        Application.runInBackground = true; Application.targetFrameRate = Array.IndexOf(args, "-coopBenchmark60") >= 0 ? 60 : -1; QualitySettings.maxQueuedFrames = 1; QualitySettings.vSyncCount = 0; AudioListener.volume = 0;
        yield return SceneManager.LoadSceneAsync(GameFlow.MainMenuScenePath);
        var peer = FindAnyObjectByType<P2PSession>();
        if (host) {
            var offer = CoopIceTestConfiguration.CreateOffer(peer); while (!offer.IsCompleted) yield return null; Write("offer", offer.GetAwaiter().GetResult());
            yield return Until(() => File.Exists(PathFor("answer")), "answer");
            var answer = peer.AcceptAnswer(File.ReadAllText(PathFor("answer"))); while (!answer.IsCompleted) yield return null; answer.GetAwaiter().GetResult();
        } else {
            yield return Until(() => File.Exists(PathFor("offer")), "offer");
            var answer = peer.AcceptOffer(File.ReadAllText(PathFor("offer"))); while (!answer.IsCompleted) yield return null; Write("answer", answer.GetAwaiter().GetResult());
        }
        yield return Until(() => NetworkManager.Instance && NetworkManager.Instance.IsPeerValidated, "connection"); manager = NetworkManager.Instance;
        if (host) yield return CoopIceTestConfiguration.VerifyHostPath();
        yield return Until(() => !SceneTransition.IsTransitioning && manager.Lobby.CanReady, "lobby settled");
        Write(own + "-connected"); yield return Until(() => File.Exists(PathFor(host ? "guest-connected" : "host-connected")), "connected");
        if (host) typeof(NetworkManager).GetMethod("StartStage", BindingFlags.NonPublic|BindingFlags.Instance).Invoke(manager, new object[] {
            new NetworkStageStart { Seed = 481516, Scene = GameFlow.FirstStageScenePath, ContentHash = manager.Catalog.ContentHash }, true });
        yield return Until(() => manager.IsRunning, "running");
        target = manager.Entities.Values.Where(e => e && e.GetComponent<TrowelManiacHealth>()).OrderBy(e => e.NetworkId).First();
        if (host) target.GetComponent<TrowelManiacHealth>().ApplyNetworkHealth(10000, 10000);
        yield return new WaitForSecondsRealtime(6);
        drawRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Draw Calls Count", 1);
        mainRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread", 1);
        sendRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Scripts, "Coop.SendOwned", 1);
        applyRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Scripts, "Coop.ApplyBatch", 1);
        hideRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Scripts, "Coop.HideStage", 1);
        hitRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Scripts, "Coop.ApplyHit", 1);
        gcRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame", 1);
        var handles = new List<Unity.Profiling.LowLevel.Unsafe.ProfilerRecorderHandle>();
        Unity.Profiling.LowLevel.Unsafe.ProfilerRecorderHandle.GetAvailable(handles);
        foreach (var handle in handles) {
            var info = Unity.Profiling.LowLevel.Unsafe.ProfilerRecorderHandle.GetDescription(handle);
            string n = info.Name;
            if (info.UnitType != Unity.Profiling.ProfilerMarkerDataUnit.TimeNanoseconds) continue;
            if (n.Contains("Wait") || n.Contains("GC.") || n.Contains("Garbage") || n.Contains("Physics2D") || n.Contains("Behaviour") || n.Contains("Present") || n.Contains("WebRTC"))
                probes.Add(new Probe { name=n, recorder=ProfilerRecorder.StartNew(info.Category,n,1,ProfilerRecorderOptions.Default | ProfilerRecorderOptions.StartImmediately | ProfilerRecorderOptions.CollectOnlyOnCurrentThread) });
        }
        yield return Measure("both-playing");
        Write(own+"-first"); yield return Until(() => File.Exists(PathFor(host ? "guest-first" : "host-first")), "first sample");
        if (host) manager.Lobby.ReturnToLobby();
        yield return Until(() => manager.Lobby.State.IsPresent(NetworkPeer.Player1) && (!host || !SceneTransition.IsTransitioning && FindAnyObjectByType<MainMenuBackground>()), "host lobby");
        yield return new WaitForSecondsRealtime(5);
        yield return Measure("host-in-lobby");
        if (Array.IndexOf(args, "-coopBenchmarkBoss") >= 0) {
            target = manager.Entities.Values.First(e => e && e.State.Boss);
            bossHome = target.transform.position; bossMovement=target.GetComponent<SlabMihailMovement>(); bossStress=true;
            yield return new WaitForSecondsRealtime(2);
            yield return Measure("boss-pursuit-host-lobby");
        }
        Write(own+"-done"); yield return Until(() => File.Exists(PathFor(host ? "guest-done" : "host-done")), "finished");
        foreach(var probe in probes) probe.recorder.Dispose();
        drawRecorder.Dispose(); mainRecorder.Dispose(); sendRecorder.Dispose(); applyRecorder.Dispose(); hideRecorder.Dispose(); hitRecorder.Dispose(); gcRecorder.Dispose();
        Debug.Log("COOP_PERF_PASS: live enemy simulation, both-playing and host-lobby frame and P2 damage round trips measured."); Application.Quit(0);
    }
    private IEnumerator Measure(string scenario)
    {
        foreach(var probe in probes) probe.values.Clear();
        render.Clear(); gpu.Clear(); draws.Clear(); airborneFrames=engagedFrames=0;
        frames.Clear(); cpu.Clear(); send.Clear(); apply.Clear(); hide.Clear(); hits.Clear(); gc.Clear(); rtt.Clear(); timeouts = 0;
        gpuBacklog=0; pendingAt = 0; nextHit = 0;
        PrepareRender();
        // Hidden windows need actual offscreen draws to warm shaders and UI geometry.
        // Merely waiting does not render this workload, unlike a visible stage intro.
        warming = true; yield return new WaitForSecondsRealtime(1); warming = false;
        render.Clear(); gpuBacklog = 0;
        double start = Time.realtimeSinceStartupAsDouble; lastFrame = start; sampling = true;
        yield return new WaitForSecondsRealtime(25);
        sampling = false;
        var report = new Report { scenario = scenario, peer = own, cpu = SystemInfo.processorType, gpu = SystemInfo.graphicsDeviceName, unity = Application.unityVersion,
            replicaBrainViolations=ReplicaBrains(), bossAirborneFrames=airborneFrames, bossEngagedFrames=engagedFrames,
            enemies = manager.Entities.Values.Count(e => e && e.Target.Kind == NetworkTargetKind.Enemy), frames = frames.Count, duration = Time.realtimeSinceStartupAsDouble-start,
            frameMs = Distribution.Of(frames), mainThreadMs = Distribution.Of(cpu), sendStateMs = Distribution.Of(send), applyStateMs = Distribution.Of(apply),
            hideStageMs = Distribution.Of(hide), hitHandlerMs = Distribution.Of(hits), gcBytes = Distribution.Of(gc), hitRoundTripMs = Distribution.Of(rtt), hitTimeouts = timeouts, gpuMs = Distribution.Of(gpu), drawCalls = Distribution.Of(draws), width = Screen.width, height = Screen.height, gpuBacklogFrames=gpuBacklog, gpuMode=asyncGpu ? "asynchronous readback, max 2 in flight" : "synchronous 1px GPU readback per frame (stress)", renderReadbackMs = Distribution.Of(render), targetFrameRate = Application.targetFrameRate, markers = probes.Select(p => new MarkerReport { name=p.name, ms=Distribution.Of(p.values) }).ToArray() };
        File.WriteAllText(Path.Combine(directory, own+"-"+scenario+".json"), JsonUtility.ToJson(report, true));
        Debug.Log("COOP_PERF_SAMPLE " + own + " " + scenario + " frames="+frames.Count+" p99="+report.frameMs.p99+" hitP99="+report.hitRoundTripMs.p99);
    }
    private static double ReadMs(ref ProfilerRecorder recorder) {
        double value = recorder.Valid && recorder.Count > 0 ? recorder.LastValue/1e6 : 0;
        recorder.Reset(); recorder.Start(); return value;
    }
    private int ReplicaBrains() {
        int count=0;
        foreach(var entity in manager.Entities.Values)
            if(entity && !entity.IsOwner && entity.Target.Kind==NetworkTargetKind.Enemy)
                foreach(var b in entity.GetComponents<MonoBehaviour>())
                    if(b.enabled && (b is TrowelManiacMovement || b is TrowelManiacAttack || b is PourGuyMovement || b is PourGuyAttack
                        || b is NailGunnerMovement || b is NailGunnerAttack || b is SlabMihailMovement || b is SlabMihailAttack
                        || b is EnemyNavigationAgent || b is Stage1EnemyWorkPost || b is EnemyPushResistance)) count++;
        if(count>0) Debug.LogError("COOP_PERF_FAIL: replica simulations="+count);
        return count;
    }
    private void PrepareRender()
    {
        if (!renderTarget) renderTarget = new RenderTexture(Screen.width,Screen.height,24);
        var camera = Camera.main;
        foreach (var canvas in FindObjectsByType<Canvas>())
            if (canvas.enabled && canvas.isRootCanvas && canvas.renderMode == RenderMode.ScreenSpaceOverlay)
            { canvas.renderMode = RenderMode.ScreenSpaceCamera; canvas.worldCamera = camera; canvas.planeDistance = 1; }
    }
    private void LateUpdate()
    {
        if ((!sampling && !warming) || !renderTarget || !Camera.main) return;
        if (asyncGpu && pendingReadbacks >= 2) { gpuBacklog++; return; }
        var camera = Camera.main; var old = camera.targetTexture;
        double start = Time.realtimeSinceStartupAsDouble;
        renderSampler.Begin();
        camera.targetTexture = renderTarget; Canvas.ForceUpdateCanvases(); camera.Render();
        bool failed = false;
        if(asyncGpu) { pendingReadbacks++; UnityEngine.Rendering.AsyncGPUReadback.Request(renderTarget,0,0,1,0,1,0,1,onReadback); }
        else { var readback=UnityEngine.Rendering.AsyncGPUReadback.Request(renderTarget,0,0,1,0,1,0,1); readback.WaitForCompletion(); failed=readback.hasError; }
        camera.targetTexture = old;
        renderSampler.End();
        if (failed) { Debug.LogError("COOP_PERF_FAIL: GPU readback"); Application.Quit(1); }
        render.Add((Time.realtimeSinceStartupAsDouble-start)*1000);
    }
    private void CompletedReadback(UnityEngine.Rendering.AsyncGPUReadbackRequest readback) {
        pendingReadbacks--;
        if(readback.hasError) { Debug.LogError("COOP_PERF_FAIL: async GPU readback"); Application.Quit(1); }
    }
    private void Update()
    {
        if (manager && manager.LocalPlayer && manager.LocalPlayer.gameObject.activeInHierarchy)
            manager.LocalPlayer.GetComponent<PlayerHealthFunctionality>().ApplyNetworkHealth(1000,1000);
        if (!sampling) return;
        foreach(var probe in probes) probe.values.Add(ReadMs(ref probe.recorder));
        double now = Time.realtimeSinceStartupAsDouble; frames.Add((now-lastFrame)*1000); lastFrame = now;
        FrameTimingManager.CaptureFrameTimings();
        if (FrameTimingManager.GetLatestTimings(1, timing) > 0 && timing[0].gpuFrameTime > 0) gpu.Add(timing[0].gpuFrameTime);
        draws.Add(drawRecorder.LastValue);
        // Main Thread spans this Update itself: resetting an open parent scope
        // discards its measurement. Short, completed gameplay scopes can reset.
        cpu.Add(mainRecorder.LastValue/1e6); send.Add(ReadMs(ref sendRecorder)); apply.Add(ReadMs(ref applyRecorder)); hide.Add(ReadMs(ref hideRecorder)); hits.Add(ReadMs(ref hitRecorder)); gc.Add(gcRecorder.LastValue);
        if (bossStress) {
            if (host && bossMovement && bossMovement.IsAirborne) airborneFrames++;
            if (target.State.Engaged) engagedFrames++;
            if (!host) {
                Vector3 p = bossHome + new Vector3(-6,Mathf.Sin((float)now*.6f)*4,0);
                manager.LocalPlayer.transform.position=p;
                manager.LocalPlayer.GetComponent<Rigidbody2D>().position=p;
            }
            return;
        }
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
