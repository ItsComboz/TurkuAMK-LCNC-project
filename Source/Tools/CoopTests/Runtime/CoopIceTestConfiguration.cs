using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using HorsingAround.Networking;
using Unity.WebRTC;
using UnityEngine;

// Test-only adapter, copied into isolated editor/benchmark projects.
public static class CoopIceTestConfiguration
{
    private static RTCPeerConnection hostConnection;
    private static bool forceRelay;
    public static Task<string> CreateOffer(P2PSession session)
    {
        string[] args = Environment.GetCommandLineArgs();
        int index = Array.IndexOf(args, "-coopIceServersJson");
        if (index >= 0) session.ConfigureIceServers(File.ReadAllText(args[index + 1]));
        Task<string> offer = session.CreateOffer();
        const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        var transport = (WebRtcTransport)typeof(P2PSession).GetField("transport", hidden).GetValue(session);
        hostConnection = (RTCPeerConnection)typeof(WebRtcTransport).GetField("connection", hidden).GetValue(transport);
        forceRelay = Array.IndexOf(args, "-coopForceRelay") >= 0;
        if (forceRelay)
        {
            var configuration = hostConnection.GetConfiguration();
            configuration.iceTransportPolicy = RTCIceTransportPolicy.Relay;
            if (hostConnection.SetConfiguration(ref configuration) != RTCErrorType.None)
                throw new Exception("Could not force the test connection through TURN.");
        }
        return VerifyOffer(offer, Array.IndexOf(args, "-coopRequireStun") >= 0);
    }

    private static async Task<string> VerifyOffer(Task<string> offer, bool requireStun)
    {
        string signature = await offer;
        if (requireStun)
        {
            if (!P2PInvitation.Decode(signature, "O").sdp.Contains(" typ srflx"))
                throw new Exception("Public STUN did not produce a server-reflexive candidate.");
            Debug.Log("COOP_STUN_PASS: offer includes a public STUN candidate.");
        }
        return signature;
    }

    public static IEnumerator VerifyHostPath()
    {
        if (hostConnection == null) yield break;
        var stats = hostConnection.GetStats(); yield return stats;
        if (stats.IsError) throw new Exception("ICE path statistics unavailable.");
        using (var report = stats.Value)
        {
            var pair = report.Stats.Values.OfType<RTCIceCandidatePairStats>()
                .FirstOrDefault(p => p.nominated && p.state == "succeeded");
            if (pair == null || !(report.Stats[pair.localCandidateId] is RTCIceCandidateStats candidate))
                throw new Exception("No nominated ICE path.");
            if (forceRelay && candidate.candidateType != "relay")
                throw new Exception("TURN test unexpectedly bypassed the relay.");
            Debug.Log("COOP_ICE_PATH_PASS: selected=" + candidate.candidateType + "; forcedRelay=" + forceRelay);
        }
    }
}
