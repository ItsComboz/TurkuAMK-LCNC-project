using System;
using System.Collections;
using System.Threading.Tasks;
using System.Linq;
using System.Reflection;
using System.Threading;
using HorsingAround.Networking;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

[InitializeOnLoad]
public static class CoopTransportValidation
{
    static CoopTransportValidation() { EditorApplication.playModeStateChanged += s => { if (s == PlayModeStateChange.EnteredPlayMode && SessionState.GetBool("CoopTransportTest",false)) { SessionState.SetBool("CoopTransportTest",false); new GameObject("Native WebRTC pair test").AddComponent<CoopTransportRunner>(); } }; }
    public static void Run()
    {
        if (!Application.dataPath.Contains("LCNC-MergeVerification-")) throw new Exception("Owned validation clone only");
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single); EditorSceneManager.playModeStartScene=null;
        SessionState.SetBool("CoopTransportTest",true); EditorApplication.EnterPlaymode();
    }
}
public sealed class CoopTransportRunner : MonoBehaviour
{
    WebRtcTransport a,b;
    readonly System.Collections.Generic.Dictionary<string,double> publicTimes = new();
    static void Check(bool success,string detail) { if (!success) throw new Exception(detail); Debug.Log("COOP_TRANSPORT_CHECK: "+detail); }
    IEnumerator Start()
    {
        var stack = new System.Collections.Generic.Stack<IEnumerator>(); stack.Push(Test());
        while(stack.Count > 0) {
            object item;
            try {
                var test = stack.Peek(); if(!test.MoveNext()) { stack.Pop(); continue; }
                item=test.Current; if(item is IEnumerator nested) { stack.Push(nested); continue; }
            } catch(Exception e) { Debug.LogError("COOP_TRANSPORT_FAIL: "+e); a?.Dispose(); b?.Dispose(); EditorApplication.Exit(1); yield break; }
            yield return item;
        }
        Debug.Log("COOP_TRANSPORT_PASS: native SDP/ICE pair, both DataChannels, reliable events and lossy state lanes, session identity, teardown."); EditorApplication.Exit(0);
    }
    IEnumerator Test()
    {
        P2PInvitationValidation.CheckCodec();
        a=new WebRtcTransport(); b=new WebRtcTransport();
        double started=Time.realtimeSinceStartupAsDouble;
        Task<string> offer=a.CreateOffer(); ObserveCandidates(a,"offer",started);
        while(!offer.IsCompleted)yield return null; Check(!offer.IsFaulted,"Offer completes");
        Debug.Log($"SIGNATURE_TIMING: offer seconds={Time.realtimeSinceStartupAsDouble-started:F3}");
        P2PInvitationValidation.CheckNative(offer.GetAwaiter().GetResult(), "O");
        CheckPublicReady("offer",offer.GetAwaiter().GetResult(),"O");
        CheckIceServers(a);
        started=Time.realtimeSinceStartupAsDouble;
        Task<string> answer=b.AcceptOffer(offer.GetAwaiter().GetResult()); ObserveCandidates(b,"answer",started);
        while(!answer.IsCompleted)yield return null; Check(!answer.IsFaulted,"Answer completes");
        Debug.Log($"SIGNATURE_TIMING: answer seconds={Time.realtimeSinceStartupAsDouble-started:F3}");
        P2PInvitationValidation.CheckNative(answer.GetAwaiter().GetResult(), "A");
        CheckPublicReady("answer",answer.GetAwaiter().GetResult(),"A");
        CheckIceServers(b);
        Task accepted=a.AcceptAnswer(answer.GetAwaiter().GetResult()); while(!accepted.IsCompleted)yield return null; accepted.GetAwaiter().GetResult();
        float until=Time.realtimeSinceStartup+30; while((!a.IsConnected||!b.IsConnected)&&Time.realtimeSinceStartup<until) { a.Tick(); b.Tick(); yield return null; }
        Check(a.IsConnected&&b.IsConnected,"Both native peers and both channels open"); Check(a.SessionId==b.SessionId,"Same invitation session");
        int eventsA=0,eventsB=0,statesA=0,statesB=0;
        a.Message+=v=>eventsA++; b.Message+=v=>eventsB++; a.StateMessage+=v=>statesA++; b.StateMessage+=v=>statesB++;
        for(int i=0;i<64;i++) { Check(a.TrySend(new byte[]{1,2,(byte)i},true),"Send event A"); Check(b.TrySend(new byte[]{3,4,(byte)i},true),"Send event B"); a.TrySend(new byte[]{5,(byte)i},false); b.TrySend(new byte[]{6,(byte)i},false); }
        until=Time.realtimeSinceStartup+10; while((eventsA<64||eventsB<64||statesA<1||statesB<1)&&Time.realtimeSinceStartup<until)yield return null;
        Check(eventsA==64&&eventsB==64,"Reliable events delivered exactly once both ways"); Check(statesA>0&&statesB>0,"Unordered state travels both ways");
        a.Dispose(); b.Dispose(); Check(!a.IsConnected&&!b.IsConnected,"Teardown closes both channels");
        yield return LegacySignatures();
        yield return LanFallback();
    }
    void ObserveCandidates(WebRtcTransport transport,string label,double started)
    {
        var peer=(Unity.WebRTC.RTCPeerConnection)typeof(WebRtcTransport).GetField("connection",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(transport);
        peer.OnIceCandidate+=candidate=>{if(candidate!=null){if(candidate.Type==Unity.WebRTC.RTCIceCandidateType.Srflx)publicTimes[label]=Time.realtimeSinceStartupAsDouble;Debug.Log($"SIGNATURE_CANDIDATE: {label} type={candidate.Type} seconds={Time.realtimeSinceStartupAsDouble-started:F3}");}};
    }
    void CheckPublicReady(string label,string signature,string kind)
    {
        if(!publicTimes.TryGetValue(label,out double found))return;
        Check(Time.realtimeSinceStartupAsDouble-found<3,"Signature finishes promptly after public candidate: "+label);
        Check(P2PInvitation.Decode(signature,kind).sdp.Contains(" typ srflx"),"Published signature retains STUN candidate: "+label);
    }
    IEnumerator LegacySignatures()
    {
        a=new WebRtcTransport();b=new WebRtcTransport();
        var offer=a.CreateOffer();while(!offer.IsCompleted)yield return null;
        var signature=P2PInvitation.Decode(offer.GetAwaiter().GetResult(),"O");
        string legacy=P2PInvitation.Encode("O",signature.sessionId,signature.sdp,false);
        var answer=b.AcceptOffer(legacy);while(!answer.IsCompleted)yield return null;
        string reply=answer.GetAwaiter().GetResult();
        Check(reply.StartsWith("HA1.A.")&&P2PInvitation.Decode(reply,"A").version==1,"Legacy offer gets a legacy-compatible answer");
        var accepted=a.AcceptAnswer(reply);while(!accepted.IsCompleted)yield return null;accepted.GetAwaiter().GetResult();
        float until=Time.realtimeSinceStartup+30;while((!a.IsConnected||!b.IsConnected)&&Time.realtimeSinceStartup<until)yield return null;
        Check(a.IsConnected&&b.IsConnected,"Legacy signatures still establish both channels");
        a.Dispose();b.Dispose();
    }
    IEnumerator LanFallback()
    {
        a = new WebRtcTransport();
        const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(WebRtcTransport).GetMethod("NewConnection", hidden).Invoke(a, new object[] { P2PSession.PeerRole.Player1, Guid.NewGuid().ToString("N"), null });
        var peer=(Unity.WebRTC.RTCPeerConnection)typeof(WebRtcTransport).GetField("connection", hidden).GetValue(a);
        var configuration=peer.GetConfiguration();
        configuration.iceServers=new[]{new Unity.WebRTC.RTCIceServer{urls=new[]{"stun:192.0.2.1:3478"}}};
        Check(peer.SetConfiguration(ref configuration)==Unity.WebRTC.RTCErrorType.None,"Set unreachable STUN test endpoint");
        var lane=peer.CreateDataChannel("lan-fallback");
        var offer=peer.CreateOffer(); yield return offer; Check(!offer.IsError,"Fallback offer created");
        var description=offer.Desc; var local=peer.SetLocalDescription(ref description); yield return local; Check(!local.IsError,"Fallback local description set");
        var gathering=(Task)typeof(WebRtcTransport).GetMethod("GatherCandidates", hidden).Invoke(a,new object[]{CancellationToken.None});
        yield return new WaitForSecondsRealtime(.8f);
        Check(!gathering.IsCompleted || peer.GatheringState==Unity.WebRTC.RTCIceGatheringState.Complete,"Host-only candidates don't skip pending STUN");
        while(!gathering.IsCompleted)yield return null;
        gathering.GetAwaiter().GetResult();
        Check(peer.LocalDescription.sdp.Contains("a=candidate:"),"Blocked public STUN still preserves LAN candidates");
        lane.Dispose(); a.Dispose();
    }
    static void CheckIceServers(WebRtcTransport transport)
    {
        var peer=(Unity.WebRTC.RTCPeerConnection)typeof(WebRtcTransport).GetField("connection",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(transport);
        var urls=peer.GetConfiguration().iceServers.SelectMany(server=>server.urls).ToArray();
        Check(urls.Length==0,"Native peer has no default ICE servers");
    }
}
