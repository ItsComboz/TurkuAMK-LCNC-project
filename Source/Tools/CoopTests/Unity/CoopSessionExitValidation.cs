using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using HorsingAround.Networking;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

[InitializeOnLoad]
public static class CoopSessionExitValidation
{
    static CoopSessionExitValidation() { EditorApplication.playModeStateChanged += Changed; }
    public static void Host() => Run(true);
    public static void Guest() => Run(false);
    static void Run(bool host)
    {
        if (!Application.dataPath.Contains("LCNC-MergeVerification-")) throw new Exception("Owned clone only");
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        EditorSceneManager.playModeStartScene = null;
        SessionState.SetBool("ExitReview", true); SessionState.SetBool("ExitHost", host);
        EditorApplication.EnterPlaymode();
    }
    static void Changed(PlayModeStateChange state)
    {
        if (state != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool("ExitReview", false)) return;
        SessionState.SetBool("ExitReview", false);
        new GameObject("Session exit regression").AddComponent<CoopSessionExitRunner>();
    }
}
public sealed class CoopSessionExitRunner : MonoBehaviour
{
    public static void VerifyPrevalidationHeartbeat()
    {
        var root = new GameObject("Prevalidation control regression"); root.SetActive(false);
        var value = root.AddComponent<NetworkManager>();
        var transport = new WebRtcTransport();
        typeof(WebRtcTransport).GetProperty("SessionId").SetValue(transport, "prevalidation-review");
        typeof(NetworkManager).GetProperty("LocalPeer").SetValue(value, NetworkPeer.Player1);
        typeof(NetworkManager).GetField("transport", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(value, transport);
        value.Replicas.Begin(transport.SessionId, 0, NetworkPeer.Player2);
        var heartbeat = new NetworkMessage { Session = transport.SessionId, Stage = 0, Sender = NetworkPeer.Player2,
            Sequence = 2, Event = NetworkEventKind.SessionHeartbeat, Target = new NetworkTarget(NetworkTargetKind.Session) };
        typeof(NetworkManager).GetMethod("Receive", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(value, new object[] { heartbeat, true });
        bool acceptsHello = value.Replicas.AcceptEnvelope(new NetworkMessage { Session = transport.SessionId, Stage = 0,
            Sender = NetworkPeer.Player2, Sequence = 1, Event = NetworkEventKind.HelloAccepted,
            Target = new NetworkTarget(NetworkTargetKind.Session) }, true);
        value.StopSession();
        Check(acceptsHello, "A pre-validation heartbeat cannot invalidate the queued HelloAccepted");
    }
    bool host;
    string directory, scenario;
    NetworkManager manager;
    string Own => host ? "host" : "guest";
    string Other => host ? "guest" : "host";
    MainMenuBackground Menu => FindFirstObjectByType<MainMenuBackground>();
    string PathFor(string name) => Path.Combine(directory, scenario + "-" + name + ".txt");
    void Write(string name, string value = "ready") => File.WriteAllText(PathFor(name), value);
    static void Check(bool success, string detail)
    {
        if (!success) throw new Exception(detail);
        Debug.Log("COOP_EXIT_CHECK: " + detail);
    }
    IEnumerator Until(Func<bool> done, string detail, float seconds = 60)
    {
        double end = Time.realtimeSinceStartupAsDouble + seconds;
        while (!done() && Time.realtimeSinceStartupAsDouble < end) yield return null;
        Check(done(), detail);
    }
    IEnumerator Barrier(string name)
    {
        Write(Own + "-" + name);
        yield return Until(() => File.Exists(PathFor(Other + "-" + name)), "Barrier " + scenario + "/" + name);
    }
    void Click(string name)
    {
        var button = Menu.GetComponentsInChildren<Button>().Single(b => b.name == name);
        Check(button.IsInteractable() && EventSystem.current && EventSystem.current.enabled, "Button usable: " + name);
        var pointer = new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left };
        ExecuteEvents.Execute(button.gameObject, pointer, ExecuteEvents.pointerClickHandler);
    }
    IEnumerator Start()
    {
        DontDestroyOnLoad(gameObject); AudioListener.volume = 0;
        VerifyPrevalidationHeartbeat();
        host = SessionState.GetBool("ExitHost", false);
        var args = Environment.GetCommandLineArgs(); directory = args[Array.IndexOf(args, "-coopTestDirectory") + 1];
        var stack = new Stack<IEnumerator>(); stack.Push(Test());
        while (stack.Count > 0)
        {
            object step;
            try
            {
                var test = stack.Peek();
                if (!test.MoveNext()) { (stack.Pop() as IDisposable)?.Dispose(); continue; }
                step = test.Current;
                if (step is IEnumerator nested) { stack.Push(nested); continue; }
            }
            catch (Exception error) { Debug.LogError("COOP_EXIT_FAIL: " + scenario + " " + error); EditorApplication.Exit(1); yield break; }
            yield return step;
        }
        Debug.Log("COOP_EXIT_PASS: host/guest/simultaneous lobby leave, stage epoch skew, lost ACK timeout, silent open transport and host departure during guest return");
        EditorApplication.Exit(0);
    }
    IEnumerator Connect()
    {
        yield return SceneManager.LoadSceneAsync(GameFlow.MainMenuScenePath);
        yield return new WaitForSecondsRealtime(1.7f);
        var peer = FindFirstObjectByType<P2PSession>();
        if (host)
        {
            var offer = peer.CreateOffer(); while (!offer.IsCompleted) yield return null;
            Write("offer", offer.GetAwaiter().GetResult());
            yield return Until(() => File.Exists(PathFor("answer")), "Answer received");
            var accept = peer.AcceptAnswer(File.ReadAllText(PathFor("answer"))); while (!accept.IsCompleted) yield return null;
            accept.GetAwaiter().GetResult();
        }
        else
        {
            yield return Until(() => File.Exists(PathFor("offer")), "Offer received");
            var answer = peer.AcceptOffer(File.ReadAllText(PathFor("offer"))); while (!answer.IsCompleted) yield return null;
            Write("answer", answer.GetAwaiter().GetResult());
        }
        yield return Until(() => NetworkManager.Instance && NetworkManager.Instance.IsPeerValidated
            && Menu && Menu.IsLobbyVisible && !SceneTransition.IsTransitioning, "Real connected lobby");
        manager = NetworkManager.Instance;
        yield return Until(() => manager.Lobby.CanReady && Menu.GetComponentsInChildren<Button>()
            .Any(b => b.name == "Ready Up Button" && b.IsInteractable()), "Lobby presence and button presentation are ready");
        yield return Barrier("connected");
    }
    IEnumerator Test()
    {
        foreach (string value in new[] { "HostLobby", "GuestLobby", "Simultaneous", "EpochSkew", "NoAck", "SilentTransport", "DuringReturn" })
        {
            scenario = value;
            yield return Connect();
            if (value == "EpochSkew" && host)
                typeof(NetworkManager).GetProperty("Stage").SetValue(manager, 1u);
            if (value == "DuringReturn")
            {
                Click("Ready Up Button");
                yield return Until(() => manager && manager.IsRunning && manager.LocalPlayer, "Both entered the stage");
                manager.LocalPlayer.GetComponent<PlayerHealthFunctionality>().ApplyNetworkHealth(100000, 100000);
                yield return new WaitForSecondsRealtime(.8f);
                if (host) manager.Lobby.ReturnToLobby();
                yield return Until(() => manager.Lobby.State.IsPresent(NetworkPeer.Player1)
                    && (!host || Menu && Menu.IsLobbyVisible && !SceneTransition.IsTransitioning), "Host back, guest still playing");
                yield return Barrier("host-in-lobby");
                if (!host)
                {
                    manager.Lobby.ReturnToLobby();
                    Check(SceneTransition.IsTransitioning, "Guest started an additive return transition");
                    Write("guest-returning");
                }
                else yield return Until(() => File.Exists(PathFor("guest-returning")), "Guest transition began");
            }
            if (value == "NoAck" && !host || value == "SilentTransport" && host)
            {
                // Leave SCTP open, but stop the application's processing and heartbeat.
                manager.enabled = false; manager.GetComponent<NetworkReplicationTick>().enabled = false;
            }
            if (value != "DuringReturn") yield return Barrier("leaving");
            double started = Time.realtimeSinceStartupAsDouble;
            bool initiator = value == "GuestLobby" ? !host : host;
            if (value == "Simultaneous") initiator = true;
            if (value == "SilentTransport") initiator = false;
            if (initiator)
            {
                if (value == "DuringReturn") manager.Lobby.Leave();
                else Click("Leave Lobby Button");
                Check(!manager || manager.IsLeaving && !manager.Lobby.CanReady, "Leaving prevents another Ready Up");
            }
            if (value == "NoAck")
            {
                if (!host)
                {
                    yield return new WaitForSecondsRealtime(.1f);
                    var transport = (WebRtcTransport)typeof(NetworkManager).GetField("transport", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(manager);
                    transport.TrySend(Encoding.UTF8.GetBytes(JsonUtility.ToJson(new NetworkMessage {
                        Session = transport.SessionId, Sender = manager.LocalPeer, Stage = manager.Stage,
                        Sequence = 99999, Event = NetworkEventKind.LeaveAccepted, Target = new NetworkTarget(NetworkTargetKind.Session),
                        Payload = JsonUtility.ToJson(new NetworkSessionSignal { LeaveSequence = 99999 }) })), true);
                }
                else
                {
                    yield return new WaitForSecondsRealtime(.4f);
                    Check(NetworkManager.Instance && manager.IsLeaving, "Unrelated ACK cannot terminate the leave handshake");
                }
            }
            if (value == "SilentTransport" && host)
            {
                yield return Until(() => File.Exists(PathFor("guest-recovered")), "Silent peer recovered via heartbeat", 12);
                manager.StopSession();
            }
            float timeout = value == "SilentTransport" ? 12 : value == "DuringReturn" ? 6 : 4;
            yield return Until(() => !NetworkManager.Instance && Menu && !Menu.IsLobbyVisible && !SceneTransition.IsTransitioning,
                "Both return to main menu: " + value, timeout);
            if (value == "SilentTransport" && !host) Write("guest-recovered");
            if (value == "NoAck" && host) Check(Time.realtimeSinceStartupAsDouble - started >= 1.8, "Missing ACK uses bounded timeout");
            yield return Until(() => !SceneManager.GetSceneByPath(GameFlow.FirstStageScenePath).isLoaded, "No hidden orphaned stage", 5);
            Check(Time.timeScale == 1 && EventSystem.current && EventSystem.current.enabled, "Unpaused, interactive main menu");
            Check(!Menu.GetComponentsInChildren<Image>().Any(i => i.name.StartsWith("Lobby P")), "No stale co-op horses or indicators");
            yield return Until(() => Menu.GetComponentsInChildren<Button>().Any(b => b.name == "Co-op Button" && b.IsInteractable()),
                "Fresh menu entrance finishes before clicking", 4);
            Click("Co-op Button");
            yield return Until(() => Menu.IsP2PVisible && !SceneTransition.IsTransitioning, "Menu reacts after session exit", 4);
            Click("Return Button");
            yield return Until(() => !Menu.IsP2PVisible && !SceneTransition.IsTransitioning, "Setup return works after session exit", 4);
            Debug.Log("COOP_EXIT_TIME: " + value + " " + Own + " " + (Time.realtimeSinceStartupAsDouble - started).ToString("F3"));
            yield return Barrier("done");
            Write(host ? "offer" : "answer", "");
        }
    }
}
