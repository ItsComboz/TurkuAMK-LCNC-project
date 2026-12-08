using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using HorsingAround.Networking;
using TMPro;
using Unity.WebRTC;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.EventSystems;

[InitializeOnLoad]
public static class P2PTurnValidation
{
    static P2PTurnValidation()
    {
        EditorApplication.playModeStateChanged += state => {
            if (state != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool("TurnReview", false)) return;
            SessionState.SetBool("TurnReview", false); new GameObject("TURN and paper review").AddComponent<P2PTurnRunner>();
        };
    }
    public static void Run()
    {
        if (!Application.dataPath.Contains("LCNC-MergeVerification-")) throw new Exception("Owned clone only");
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single); EditorSceneManager.playModeStartScene = null;
        SessionState.SetBool("TurnReview", true); EditorApplication.EnterPlaymode();
    }
}
public sealed class P2PTurnRunner : MonoBehaviour
{
    const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    const string OriginalRequirement = "Make sure both devices are connected to the same Wi-Fi / local area network.";
    WebRtcTransport a, b;
    string fixture, output;
    int checks;
    static T Field<T>(object instance, string name) => (T)instance.GetType().GetField(name, Hidden).GetValue(instance);
    static RTCPeerConnection Peer(WebRtcTransport transport) => Field<RTCPeerConnection>(transport, "connection");
    void Check(bool success, string detail)
    { if (!success) throw new Exception(detail); checks++; Debug.Log("TURN_CHECK: " + detail); }
    IEnumerator Until(Func<bool> done, string detail, float seconds = 40)
    {
        double end = Time.realtimeSinceStartupAsDouble + seconds;
        while (!done() && Time.realtimeSinceStartupAsDouble < end) yield return null;
        Check(done(), detail);
    }
    IEnumerator Start()
    {
        DontDestroyOnLoad(gameObject); AudioListener.volume = 0;
        string[] args = Environment.GetCommandLineArgs();
        fixture = File.ReadAllText(args[Array.IndexOf(args, "-turnFixture") + 1]);
        output = args[Array.IndexOf(args, "-turnOutput") + 1]; Directory.CreateDirectory(output);
        var stack = new Stack<IEnumerator>(); stack.Push(Test());
        while (stack.Count > 0)
        {
            object step;
            try
            {
                var test = stack.Peek(); if (!test.MoveNext()) { stack.Pop(); continue; }
                step = test.Current; if (step is IEnumerator nested) { stack.Push(nested); continue; }
            }
            catch (Exception e) { Debug.LogError("TURN_REVIEW_FAIL: " + e); a?.Dispose(); b?.Dispose(); EditorApplication.Exit(1); yield break; }
            yield return step;
        }
        Debug.Log("TURN_REVIEW_PASS: " + checks + " checks"); EditorApplication.Exit(0);
    }
    IEnumerator Test()
    {
        if (Array.IndexOf(Environment.GetCommandLineArgs(), "-testProviderOnly") >= 0) { yield return ProviderUrls(); yield break; }
        Parser();
        yield return Paper();
        if (Array.IndexOf(Environment.GetCommandLineArgs(), "-testPublicStun") >= 0) yield return Stun();
        yield return ProviderUrls();
        yield return Relay("udp");
        yield return Relay("tcp");
        yield return Relay("udp", true);
        yield return RejectedCredentials();
    }
    void Parser()
    {
        string discovery = IceServerConfiguration.AddOfferDiscovery("v=0\r\n", new[] { new RTCIceServer { urls = new[] { "turn:relay.example.test:3478?transport=udp", "turn:relay.example.test:3478?transport=tcp" }, username = "secret-user", credential = "secret-password" } });
        Check(!discovery.Contains("secret-user") && !discovery.Contains("secret-password"), "Public discovery metadata excludes TURN credentials");
        var addresses = IceServerConfiguration.ReadOfferDiscovery(ref discovery);
        Check(discovery == "v=0\r\n" && addresses.Length == 1 && addresses[0].urls.SequenceEqual(new[] { "stun:relay.example.test:3478" }), "Peer discovery is deduplicated and removed before native SDP parsing");
        foreach (string invalidDiscovery in new[] { "a=x-ha-stun:turn:relay.example.test:3478\r\n", "a=x-ha-stun:https://example.test\r\n", string.Concat(Enumerable.Repeat("a=x-ha-stun:stun:example.test:3478\r\n", 65)) })
        {
            string value = invalidDiscovery; bool rejected = false;
            try { IceServerConfiguration.ReadOfferDiscovery(ref value); } catch (FormatException) { rejected = true; }
            Check(rejected, "Untrusted discovery metadata is bounded and STUN-only");
        }
        string server = "{\"urls\":[\"turn:relay.example.test:3478?transport=udp\",\"turns:relay.example.test:443?transport=tcp\"],\"username\":\"user\",\"credential\":\"local-test-secret\"}";
        foreach (string json in new[] { "[" + server + "]", "{\"iceServers\":[" + server + "]}", "{\"iceServers\":" + server + "}", server })
        {
            var parsed = IceServerConfiguration.Parse(json);
            Check(parsed.Length == 1 && parsed[0].urls.Length == 2 && parsed[0].username == "user" && parsed[0].credential == "local-test-secret", "Standard provider JSON shape and credentials preserved");
        }
        Check(IceServerConfiguration.Parse("[{\"urls\":\"stun:stun.example.test:3478\"}]")[0].urls.Length == 1, "String URLs supported");
        Check(IceServerConfiguration.Parse("[{\"urls\":\"turn:[::1]:3478\",\"username\":\"u\",\"credential\":\"p\"}]").Length == 1, "Bracketed IPv6 TURN URL supported");
        foreach (string invalid in new[] { "", "[]", "{}", "null", "not JSON", "[", "[{\"urls\":null}]", "[{\"urls\":[]}]", "[{\"urls\":4}]", "[{\"urls\":\"https://example.test\"}]", "[{\"urls\":\"turn:relay.example.test:3478\"}]", server.Replace("local-test-secret", ""), server.Replace("?transport=udp", "?transport=invalid"), server.Replace("3478", "99999"), server.Replace("turn:relay", "turn://relay"), "[" + server + "] {}", new string('x', 32769) })
        {
            bool rejected = false;
            try { IceServerConfiguration.Parse(invalid); } catch (FormatException error) { rejected = true; Check(!error.Message.Contains("local-test-secret"), "Validation error omits credentials"); }
            Check(rejected, "Malformed ICE server JSON rejected");
        }
    }
    IEnumerator Paper()
    {
        yield return SceneManager.LoadSceneAsync(GameFlow.MainMenuScenePath);
        yield return null; yield return new WaitForSecondsRealtime(1);
        var dialog = FindAnyObjectByType<P2PContractDialog>(); var session = dialog.GetComponent<P2PSession>();
        dialog.GetComponent<MainMenuBackground>().SetP2PVisible(true);
        dialog.OpenOffer();
        yield return Until(() => dialog.IsOpen && Field<CanvasGroup>(dialog, "paperOpacity") && Field<CanvasGroup>(dialog, "paperOpacity").interactable && !session.IsBusy, "Offer paper opens and signs without default servers");
        var instructions = Field<TextMeshProUGUI>(dialog, "requirementsText"); var button = Field<Button>(dialog, "turnButton");
        Check(instructions.text == OriginalRequirement && instructions.fontSize == 24 && instructions.rectTransform.anchoredPosition == new Vector2(90, -457)
            && instructions.rectTransform.sizeDelta == new Vector2(600, 66), "Original network instruction unchanged");
        var rect = (RectTransform)button.transform;
        Check(rect.anchoredPosition.x > 90 && rect.anchoredPosition.x + rect.sizeDelta.x <= 690 && rect.anchoredPosition.y > -539, "ICE button continues the instruction inside the original section");
        Check(!button.GetComponentInChildren<TextMeshProUGUI>().isTextTruncated, "ICE button caption fits");
        var hover = button.GetComponent<MainMenuButtonHover>();
        hover.OnPointerEnter(new PointerEventData(EventSystem.current)); hover.AdvanceHover(1);
        Check(Mathf.Abs(Field<RectTransform>(hover, "visual").localScale.x - 1.02f) < .001f, "Only the new ICE button has a subtle 2% hover scale");
        hover.OnPointerExit(new PointerEventData(EventSystem.current)); hover.AdvanceHover(1);
        Check(Mathf.Abs(Field<float>(Field<Button>(dialog, "copyButton").GetComponent<MainMenuButtonHover>(), "hoverScale") - 1.06f) < .001f, "Existing buttons retain their hover scale");
        Check(Field<TMP_InputField>(dialog, "localField").GetComponent<RectTransform>().anchoredPosition == new Vector2(90, -601), "Offer signature stays in its original position");
        yield return Capture("offer.png", dialog);
        string offer = session.LocalSignature;
        dialog.OpenTurnServers(); yield return Until(() => dialog.IsTurnInputOpen && Field<CanvasGroup>(dialog, "turnOpacity").interactable, "ICE input fades in");
        Check(!Field<CanvasGroup>(dialog, "paperOpacity").interactable, "Overlay blocks the offer underneath");
        Check(dialog.TurnServersField.GetComponent<RectTransform>().rect.height >= 500, "JSON input uses the taller layout");
        Check(Mathf.Abs(Field<RectTransform>(dialog, "turnPaper").localScale.x / Field<RectTransform>(dialog, "paper").localScale.x - .9f) < .001f, "ICE paper is slightly smaller than the agreement");
        Check(Field<RectTransform>(dialog, "turnPaper").Find("Apply ICE servers button"), "Apply action has a simple ICE servers caption");
        Check(!Field<RectTransform>(dialog, "turnPaper").Find("TURN privacy"), "No privacy text in the paste window");
        Check(!Field<RectTransform>(dialog, "turnPaper").Find("Remove ICE servers button") && !Field<RectTransform>(dialog, "turnPaper").Find("Cancel button"), "ICE input has no redundant footer buttons");
        GUIUtility.systemCopyBuffer = "[\n  {\n    \"urls\": [\"turn:relay.example.test:3478\"],\n    \"username\": \"player-one\",\n    \"credential\": \"temporary-password\"\n  }\n]";
        dialog.PasteTurnServers(); yield return Capture("ice-input.png", dialog);
        dialog.TurnServersField.text = "invalid JSON"; dialog.ApplyTurnServers();
        Check(dialog.IsTurnInputOpen && session.LocalSignature == offer && !session.HasCustomIceServers, "Invalid JSON preserves the current offer");
        Check(!string.IsNullOrEmpty(Field<TextMeshProUGUI>(dialog, "turnError").text), "Input displays a validation error");
        Field<RectTransform>(dialog, "turnPaper").Find("X button").GetComponent<Button>().onClick.Invoke();
        yield return Until(() => !dialog.IsTurnInputOpen, "X closes only the overlay");
        Check(dialog.IsOpen && session.LocalSignature == offer, "Closing the overlay preserves the offer");
        dialog.OpenTurnServers(); yield return Until(() => dialog.TurnServersField, "ICE editor reopens");
        dialog.TurnServersField.text = fixture; dialog.ApplyTurnServers();
        yield return Until(() => !dialog.IsTurnInputOpen && !session.IsBusy && session.LocalSignature != offer && !string.IsNullOrEmpty(session.LocalSignature), "Apply creates a new TURN offer");
        var decoded = P2PInvitation.Decode(session.LocalSignature, "O");
        Check(decoded.sdp.Contains(" typ relay") && !decoded.sdp.Contains("local-fixture-password") && !decoded.sdp.Contains("ha-local-test"), "Relay candidate published without TURN credentials");
        Check(session.HasCustomIceServers, "ICE settings retained in this session");
        dialog.OpenTurnServers(); yield return Until(() => dialog.TurnServersField, "Configured input reopens");
        Check(dialog.TurnServersField.text == fixture, "Current settings remain editable");
        Check(!Field<RectTransform>(dialog, "turnPaper").Find("Remove ICE servers button") && !Field<RectTransform>(dialog, "turnPaper").Find("Cancel button"), "Configured ICE input also has no footer buttons");
        string relayOffer = session.LocalSignature;
        Field<RectTransform>(dialog, "turnPaper").Find("X button").GetComponent<Button>().onClick.Invoke();
        yield return Until(() => !dialog.IsTurnInputOpen && !session.IsBusy && !string.IsNullOrEmpty(session.LocalSignature), "X restores local networking and its signature");
        Check(!session.HasCustomIceServers && !session.IceServersJson.Any(), "Clear removes credentials");
        Check(session.LocalSignature != relayOffer && !P2PInvitation.Decode(session.LocalSignature, "O").sdp.Contains(" typ relay"), "X replaces the relay signature with a local offer");
        var native = Field<WebRtcTransport>(session, "transport");
        Check((Peer(native).GetConfiguration().iceServers ?? Array.Empty<RTCIceServer>()).Length == 0, "Default configuration contains no ICE servers");
        dialog.Close(); yield return Until(() => !dialog.IsOpen, "Offer closes");
        dialog.OpenAccept(); yield return Until(() => dialog.IsOpen && Field<CanvasGroup>(dialog, "paperOpacity") && Field<CanvasGroup>(dialog, "paperOpacity").interactable, "Accept paper opens");
        instructions = Field<TextMeshProUGUI>(dialog, "requirementsText");
        Check(instructions.text == OriginalRequirement && instructions.fontSize == 24 && instructions.rectTransform.anchoredPosition == new Vector2(90, -457)
            && instructions.rectTransform.sizeDelta == new Vector2(600, 66), "Accept paper instruction and layout unchanged");
        Check(!Field<Button>(dialog, "turnButton"), "Accept paper has no added button");
        dialog.OpenTurnServers(); Check(!dialog.IsTurnInputOpen, "ICE input is offer-only");
        yield return Capture("accept-unchanged.png", dialog);
        dialog.Close(); yield return Until(() => !dialog.IsOpen, "Accept closes"); session.Disconnect();
    }
    IEnumerator Capture(string name, P2PContractDialog dialog)
    {
        yield return null;
        Canvas.ForceUpdateCanvases();
        dialog.SendMessage("LateUpdate", SendMessageOptions.DontRequireReceiver);
        CoopVisualCapture.Save(output, name, 1920, 1080);
        if (name == "ice-input.png")
        {
            // Let the overlay canvas rebuild after the first camera-space draw.
            yield return null;
            CoopVisualCapture.Save(output, "ice-input-720.png", 1280, 720);
        }
        yield return null;
    }
    IEnumerator Stun()
    {
        a = new WebRtcTransport(new[] { new RTCIceServer { urls = new[] { "stun:stun.cloudflare.com:3478", "stun:stun.cloudflare.com:443" } } });
        b = new WebRtcTransport();
        var offer = a.CreateOffer(); yield return Until(() => offer.IsCompleted, "Public STUN offer completes");
        string signature = offer.GetAwaiter().GetResult();
        Check(P2PInvitation.Decode(signature, "O").sdp.Contains(" typ srflx"), "Public Cloudflare STUN produces a server-reflexive candidate");
        var answer = b.AcceptOffer(signature); yield return Until(() => answer.IsCompleted, "Unconfigured peer answers the STUN offer");
        string replySdp = P2PInvitation.Decode(answer.GetAwaiter().GetResult(), "A").sdp;
        var peerDiscovery = Peer(b).GetConfiguration().iceServers ?? Array.Empty<RTCIceServer>();
        Check(peerDiscovery.SelectMany(server => server.urls).SequenceEqual(new[] { "stun:stun.cloudflare.com:3478", "stun:stun.cloudflare.com:443" }), "Answering peer uses the offer's public STUN discovery without manual configuration");
        Debug.Log("TURN_STUN_ANSWER: reflexive=" + replySdp.Contains(" typ srflx") + "; state=" + Peer(b).ConnectionState + "; gathering=" + Peer(b).GatheringState);
        var accepted = a.AcceptAnswer(answer.GetAwaiter().GetResult()); yield return Until(() => accepted.IsCompleted, "STUN answer accepted"); accepted.GetAwaiter().GetResult();
        yield return Until(() => a.IsConnected && b.IsConnected, "Both channels connect with one-sided public STUN");
        int eventsA = 0, eventsB = 0, statesA = 0, statesB = 0;
        a.Message += _ => eventsA++; b.Message += _ => eventsB++; a.StateMessage += _ => statesA++; b.StateMessage += _ => statesB++;
        for (int i = 0; i < 32; i++) { a.TrySend(new byte[] { 1, (byte)i }, true); b.TrySend(new byte[] { 2, (byte)i }, true); a.TrySend(new byte[] { 3, (byte)i }, false); b.TrySend(new byte[] { 4, (byte)i }, false); }
        yield return Until(() => eventsA == 32 && eventsB == 32 && statesA > 0 && statesB > 0, "Both event and state lanes travel both ways after public STUN discovery");
        a.Dispose(); b.Dispose(); a = b = null;
    }
    IEnumerator ProviderUrls()
    {
        var servers = IceServerConfiguration.Parse(fixture);
        servers[0].urls = servers[0].urls.Concat(new[] { "turns:127.0.0.1:443?transport=udp", "turns:127.0.0.1:443?transport=tcp", "turn:127.0.0.1:80?transport=tcp" }).ToArray();
        a = new WebRtcTransport(servers);
        var offer = a.CreateOffer(); yield return Until(() => offer.IsCompleted, "Provider-style UDP, TCP and secure TURN URL list is accepted by native WebRTC");
        string signature = offer.GetAwaiter().GetResult();
        Check(P2PInvitation.Decode(signature, "O").sdp.Contains(" typ relay"), "Provider URL list retains a working relay candidate");
        b = new WebRtcTransport();
        var answer = b.AcceptOffer(signature); yield return Until(() => answer.IsCompleted, "Provider-style discovery URLs are accepted by the answering peer");
        answer.GetAwaiter().GetResult();
        Check(!IceServerConfiguration.HasTurn(Peer(b).GetConfiguration().iceServers), "Secure TURN alternatives do not share relay credentials with the peer");
        a.Dispose(); b.Dispose(); a = b = null;
    }
    IEnumerator RejectedCredentials()
    {
        var servers = IceServerConfiguration.Parse(fixture); servers[0].credential += "-invalid";
        a = new WebRtcTransport(servers);
        var offer = a.CreateOffer(); yield return Until(() => offer.IsCompleted, "Invalid TURN credentials finish within the gathering deadline", 22);
        Check(offer.IsFaulted && offer.Exception.GetBaseException() is FormatException, "Invalid TURN credentials produce an actionable configuration error");
        Check(!a.IsBusy && string.IsNullOrEmpty(a.LocalSignature), "Failed relay signing leaves no stale signature or permanent busy state");
        a.Dispose(); a = null;
    }
    IEnumerator Relay(string protocol, bool translatedAnswer = false)
    {
        var servers = IceServerConfiguration.Parse(fixture);
        servers[0].urls = servers[0].urls.Where(url => url.EndsWith("transport=" + protocol, StringComparison.Ordinal)).ToArray();
        Check(servers[0].urls.Length == 1, "Local relay fixture has requested transport");
        a = new WebRtcTransport(servers); b = new WebRtcTransport();
        Task<string> offer = a.CreateOffer();
        var peer = Peer(a); var configuration = peer.GetConfiguration(); configuration.iceTransportPolicy = RTCIceTransportPolicy.Relay;
        Check(peer.SetConfiguration(ref configuration) == RTCErrorType.None, "Test host forces relay-only candidates");
        yield return Until(() => offer.IsCompleted, "Relay offer completes"); string offerText = offer.GetAwaiter().GetResult();
        string sdp = P2PInvitation.Decode(offerText, "O").sdp;
        Check(sdp.Contains(" typ relay") && !sdp.Contains(" typ host") && !sdp.Contains("local-fixture-password"), "Offer uses relay candidates and omits credentials");
        var answer = b.AcceptOffer(offerText); yield return Until(() => answer.IsCompleted, "Unconfigured peer answers");
        string answerText = answer.GetAwaiter().GetResult();
        var discoveryServers = Peer(b).GetConfiguration().iceServers ?? Array.Empty<RTCIceServer>();
        Check(discoveryServers.Length > 0 && discoveryServers.All(server => string.IsNullOrEmpty(server.username) && string.IsNullOrEmpty(server.credential))
            && !IceServerConfiguration.HasTurn(discoveryServers) && !P2PInvitation.Decode(answerText, "A").sdp.Contains(" typ relay"), "Only the offer creator allocates TURN; the peer automatically receives credential-free STUN discovery");
        if (translatedAnswer)
        {
            // Same-machine STUN prunes a reflexive address identical to its host
            // address. Model the NAT answer explicitly: unusable private host
            // plus the reachable reflexive address observed at the relay.
            var decoded = P2PInvitation.Decode(answerText, "A");
            string translated = System.Text.RegularExpressions.Regex.Replace(decoded.sdp,
                @"(a=candidate:\S+ \d+ \S+ \d+ )(\S+)( \d+ typ )host([^\r\n]*)",
                match => match.Groups[1].Value + "192.0.2.11" + match.Groups[3].Value + "host" + match.Groups[4].Value + "\r\n"
                    + match.Groups[1].Value + match.Groups[2].Value + match.Groups[3].Value + "srflx raddr 192.0.2.11 rport 9");
            Check(translated != decoded.sdp && translated.Contains(" typ srflx"), "NAT model advertises distinct private and reflexive candidate addresses");
            answerText = P2PInvitation.Encode("A", decoded.sessionId, translated);
        }
        var accepted = a.AcceptAnswer(answerText); yield return Until(() => accepted.IsCompleted, "Relay answer accepted"); accepted.GetAwaiter().GetResult();
        yield return Until(() => a.IsConnected && b.IsConnected, "Both channels connect over one-sided TURN: " + protocol);
        int eventsA = 0, eventsB = 0, statesA = 0, statesB = 0;
        a.Message += _ => eventsA++; b.Message += _ => eventsB++; a.StateMessage += _ => statesA++; b.StateMessage += _ => statesB++;
        for (int i = 0; i < 32; i++) { a.TrySend(new byte[] { 1, (byte)i }, true); b.TrySend(new byte[] { 2, (byte)i }, true); a.TrySend(new byte[] { 3, (byte)i }, false); b.TrySend(new byte[] { 4, (byte)i }, false); }
        yield return Until(() => eventsA == 32 && eventsB == 32 && statesA > 0 && statesB > 0, "Both event and state lanes travel both ways via TURN: " + protocol);
        var stats = peer.GetStats(); yield return stats;
        Check(!stats.IsError, "Native relay statistics available");
        using (var report = stats.Value)
        {
            var selected = report.Stats.Values.OfType<RTCIceCandidatePairStats>().FirstOrDefault(pair => pair.nominated && pair.state == "succeeded");
            Check(selected != null && report.Stats[selected.localCandidateId] is RTCIceCandidateStats candidate && candidate.candidateType == "relay", "Selected native ICE path is actually relayed: " + protocol);
        }
        a.Dispose(); b.Dispose(); a = b = null;
    }
}
