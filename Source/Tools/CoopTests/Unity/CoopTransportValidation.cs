using System;
using System.Collections;
using System.Threading.Tasks;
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
    static void Check(bool success,string detail) { if (!success) throw new Exception(detail); Debug.Log("COOP_TRANSPORT_CHECK: "+detail); }
    IEnumerator Start()
    {
        var work=Test();
        while(true) { object item; try { if(!work.MoveNext())break; item=work.Current; } catch(Exception e) { Debug.LogError("COOP_TRANSPORT_FAIL: "+e); a?.Dispose(); b?.Dispose(); EditorApplication.Exit(1); yield break; } yield return item; }
        Debug.Log("COOP_TRANSPORT_PASS: native SDP/ICE pair, both DataChannels, reliable events and lossy state lanes, session identity, teardown."); EditorApplication.Exit(0);
    }
    IEnumerator Test()
    {
        a=new WebRtcTransport(); b=new WebRtcTransport();
        Task<string> offer=a.CreateOffer(); while(!offer.IsCompleted)yield return null; Check(!offer.IsFaulted,"Offer completes");
        Task<string> answer=b.AcceptOffer(offer.GetAwaiter().GetResult()); while(!answer.IsCompleted)yield return null; Check(!answer.IsFaulted,"Answer completes");
        Task accepted=a.AcceptAnswer(answer.GetAwaiter().GetResult()); while(!accepted.IsCompleted)yield return null; accepted.GetAwaiter().GetResult();
        float until=Time.realtimeSinceStartup+30; while((!a.IsConnected||!b.IsConnected)&&Time.realtimeSinceStartup<until) { a.Tick(); b.Tick(); yield return null; }
        Check(a.IsConnected&&b.IsConnected,"Both native peers and both channels open"); Check(a.SessionId==b.SessionId,"Same invitation session");
        int eventsA=0,eventsB=0,statesA=0,statesB=0;
        a.Message+=v=>eventsA++; b.Message+=v=>eventsB++; a.StateMessage+=v=>statesA++; b.StateMessage+=v=>statesB++;
        for(int i=0;i<64;i++) { Check(a.TrySend(new byte[]{1,2,(byte)i},true),"Send event A"); Check(b.TrySend(new byte[]{3,4,(byte)i},true),"Send event B"); a.TrySend(new byte[]{5,(byte)i},false); b.TrySend(new byte[]{6,(byte)i},false); }
        until=Time.realtimeSinceStartup+10; while((eventsA<64||eventsB<64||statesA<1||statesB<1)&&Time.realtimeSinceStartup<until)yield return null;
        Check(eventsA==64&&eventsB==64,"Reliable events delivered exactly once both ways"); Check(statesA>0&&statesB>0,"Unordered state travels both ways");
        a.Dispose(); b.Dispose(); Check(!a.IsConnected&&!b.IsConnected,"Teardown closes both channels");
    }
}
