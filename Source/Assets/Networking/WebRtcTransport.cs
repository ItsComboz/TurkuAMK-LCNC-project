using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using Unity.WebRTC;
using PeerRole = P2PSession.PeerRole;

namespace HorsingAround.Networking
{
public sealed class WebRtcTransport : IDisposable
{
    private RTCPeerConnection connection;
    private RTCDataChannel channel, stateChannel;
    public const string EventsLabel = "ha.events.v1", StateLabel = "ha.state.v1";
    private const ulong MaximumBufferedBytes = 262144;
    private const double MinimumGatherSeconds = .5, CandidateQuietSeconds = .35, CandidateTimeoutSeconds = 15;
    private CancellationTokenSource lifetime;
    private bool busy;
    private double connectingSince;
    private double disconnectedSince;
    private bool closedRaised;
    private static int backgroundUsers;
    private static bool previousBackground;
    private bool keepsBackgroundActive;
    private double lastCandidateAt;
    private bool hasPublicCandidate;
    private bool hasRelayCandidate;
    private readonly RTCIceServer[] configuredIceServers;
    private readonly bool requiresRelayCandidate;

    public WebRtcTransport(RTCIceServer[] iceServers = null)
    {
        if (iceServers == null || iceServers.Length == 0) return;
        configuredIceServers = new RTCIceServer[iceServers.Length];
        for (int i = 0; i < iceServers.Length; i++)
        {
            configuredIceServers[i] = iceServers[i];
            configuredIceServers[i].urls = (string[])iceServers[i].urls.Clone();
        }
        requiresRelayCandidate = IceServerConfiguration.HasTurn(configuredIceServers);
    }


    public PeerRole Role { get; private set; }
    public string SessionId { get; private set; }
    public string LocalSignature { get; private set; }
    public string Status { get; private set; } = "Awaiting signatures.";
    public bool IsConnected => channel != null && channel.ReadyState == RTCDataChannelState.Open && stateChannel != null && stateChannel.ReadyState == RTCDataChannelState.Open;
    public bool IsBusy => busy;
    internal ulong ReliableBufferedAmount => channel != null ? channel.BufferedAmount : 0;

    public event Action<byte[]> Message;
    public event Action<byte[]> StateMessage;
    public event Action Closed;
    public event Action Changed;

    private void NewConnection(PeerRole role, string sessionId, RTCIceServer[] peerDiscovery = null)
    {
        Disconnect();
        if (backgroundUsers++ == 0)
        {
            previousBackground = Application.runInBackground;
            Application.runInBackground = true;
        }
        keepsBackgroundActive = true;
        Role = role;
        SessionId = sessionId;
        lifetime = new CancellationTokenSource();
        closedRaised = false;
        var configuration = new RTCConfiguration
        {
            iceServers = configuredIceServers ?? peerDiscovery ?? Array.Empty<RTCIceServer>()
        };
        connection = new RTCPeerConnection(ref configuration);
        var current = connection;
        connection.OnIceCandidate = candidate =>
        {
            if (connection != current || candidate == null) return;
            lastCandidateAt = Time.realtimeSinceStartupAsDouble;
            if (candidate.Type == RTCIceCandidateType.Srflx || candidate.Type == RTCIceCandidateType.Relay)
                hasPublicCandidate = true;
            if (candidate.Type == RTCIceCandidateType.Relay) hasRelayCandidate = true;
        };
        connection.OnDataChannel = incoming => { if (connection == current) AttachChannel(incoming); else incoming.Dispose(); };
        connection.OnConnectionStateChange = state =>
        {
            if (connection != current) return;
            if (state == RTCPeerConnectionState.Failed)
                RaiseClosed("Connection failed. Check the Wi-Fi network and start a fresh agreement.");
            else if (state == RTCPeerConnectionState.Disconnected)
            {
                disconnectedSince = Time.realtimeSinceStartupAsDouble;
                SetStatus("Your peer disconnected. Waiting briefly for the connection to recover...");
            }
            else if (state == RTCPeerConnectionState.Connected) disconnectedSince = 0;
            else if (state == RTCPeerConnectionState.Closed) RaiseClosed("Your peer has left the agreement.");
        };
    }

    public async Task<string> CreateOffer()
    {
        NewConnection(PeerRole.Player1, Guid.NewGuid().ToString("N"));
        busy = true;
        SetStatus("Preparing Player 1's signature...");
        var token = lifetime.Token;
        try
        {
            AttachChannel(connection.CreateDataChannel(EventsLabel, new RTCDataChannelInit { ordered = true, protocol = "horsingaround.coop.v1" }));
            AttachChannel(connection.CreateDataChannel(StateLabel, new RTCDataChannelInit { ordered = false, maxRetransmits = 0, protocol = "horsingaround.coop.v1" }));
            var operation = connection.CreateOffer();
            await Wait(operation, token);
            if (operation.IsError) throw new InvalidOperationException(operation.Error.message);
            var offer = operation.Desc;
            var local = connection.SetLocalDescription(ref offer);
            await Wait(local, token);
            if (local.IsError) throw new InvalidOperationException(local.Error.message);
            await GatherCandidates(token);
            LocalSignature = P2PInvitation.Encode("O", SessionId, IceServerConfiguration.AddOfferDiscovery(connection.LocalDescription.sdp, configuredIceServers));
            SetStatus("Send your signature to Player 2, then wait for their answer.");
            return LocalSignature;
        }
        finally { if (!token.IsCancellationRequested) { busy = false; Changed?.Invoke(); } }
    }

    public async Task<string> AcceptOffer(string serializedOffer)
    {
        var signature = P2PInvitation.Decode(serializedOffer, "O");
        var discovery = IceServerConfiguration.ReadOfferDiscovery(ref signature.sdp);
        NewConnection(PeerRole.Player2, signature.sessionId, discovery);
        busy = true;
        SetStatus("Adding Player 2's countersignature...");
        var token = lifetime.Token;
        try
        {
            var offer = new RTCSessionDescription { type = RTCSdpType.Offer, sdp = signature.sdp };
            var remote = connection.SetRemoteDescription(ref offer);
            await Wait(remote, token);
            if (remote.IsError) throw new InvalidOperationException(remote.Error.message);
            var operation = connection.CreateAnswer();
            await Wait(operation, token);
            if (operation.IsError) throw new InvalidOperationException(operation.Error.message);
            var answer = operation.Desc;
            var local = connection.SetLocalDescription(ref answer);
            await Wait(local, token);
            if (local.IsError) throw new InvalidOperationException(local.Error.message);
            await GatherCandidates(token);
            LocalSignature = P2PInvitation.Encode("A", SessionId, connection.LocalDescription.sdp, signature.version >= 2);
            SetStatus("Send your answer to Player 1 so they can seal the agreement.");
            return LocalSignature;
        }
        finally { if (!token.IsCancellationRequested) { busy = false; Changed?.Invoke(); } }
    }

    public async Task AcceptAnswer(string serializedAnswer)
    {
        var signature = P2PInvitation.Decode(serializedAnswer, "A");
        if (connection == null || Role != PeerRole.Player1 || signature.sessionId != SessionId)
            throw new FormatException("This answer belongs to a different agreement. Ask Player 2 to answer your current offer.");
        if (connection.SignalingState != RTCSignalingState.HaveLocalOffer)
            throw new InvalidOperationException("This agreement already has an answer. Start a fresh one to reconnect.");
        var token = lifetime.Token;
        busy = true;
        try
        {
            var answer = new RTCSessionDescription { type = RTCSdpType.Answer, sdp = signature.sdp };
            var operation = connection.SetRemoteDescription(ref answer);
            await Wait(operation, token);
            if (operation.IsError) throw new InvalidOperationException(operation.Error.message);
            connectingSince = Time.realtimeSinceStartupAsDouble;
            SetStatus("Both signatures received. Connecting the two players...");
        }
        finally { if (!token.IsCancellationRequested) { busy = false; Changed?.Invoke(); } }
    }

    public bool TrySend(byte[] data, bool reliable)
    {
        var selected = reliable ? channel : stateChannel;
        if (!IsConnected || data == null || data.Length == 0 || data.Length > 12288 || selected.BufferedAmount > MaximumBufferedBytes) return false;
        selected.Send(data);
        return true;
    }

    public void Send(byte[] data)
    {
        if (!TrySend(data, true)) throw new InvalidOperationException("Peer is disconnected or its event channel is busy.");
    }

    private void AttachChannel(RTCDataChannel dataChannel)
    {
        bool reliable = dataChannel.Label == EventsLabel;
        if ((!reliable && dataChannel.Label != StateLabel) || (reliable ? channel != null : stateChannel != null))
        { dataChannel.Dispose(); return; }
        if (reliable) channel = dataChannel; else stateChannel = dataChannel;
        dataChannel.OnMessage = bytes => { if (reliable) Message?.Invoke(bytes); else StateMessage?.Invoke(bytes); };
        dataChannel.OnOpen = ChannelsOpened;
        dataChannel.OnClose = () => RaiseClosed("Your peer has left the agreement.");
        ChannelsOpened();
    }

    private void ChannelsOpened()
    {
        if (!IsConnected) return;
        connectingSince = 0;
        SetStatus("Contract sealed. Player 1 and Player 2 are connected.");
    }

    private static async Task Wait(CustomYieldInstruction operation, CancellationToken token)
    {
        double deadline = Time.realtimeSinceStartupAsDouble + 15;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            if (!operation.keepWaiting) break;
            if (Time.realtimeSinceStartupAsDouble > deadline) throw new TimeoutException("The connection took too long. Try a fresh agreement.");
            await Task.Yield();
        }
        token.ThrowIfCancellationRequested();
    }

    private async Task GatherCandidates(CancellationToken token)
    {
        double started = Time.realtimeSinceStartupAsDouble;
        double deadline = started + CandidateTimeoutSeconds;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            if (connection.GatheringState == RTCIceGatheringState.Complete) break;
            // A working STUN address plus a short quiet period is enough for
            // the copy/paste SDP. Don't wait for unused interfaces to time out.
            // Host-only results still wait for STUN, preserving Internet paths.
            double now = Time.realtimeSinceStartupAsDouble;
            bool usable = requiresRelayCandidate ? hasRelayCandidate : hasPublicCandidate;
            if (usable && now - started >= MinimumGatherSeconds && now - lastCandidateAt >= CandidateQuietSeconds) break;
            // Public STUN can be blocked while a direct LAN path still works.
            // Keep the gathered host candidates instead of rejecting that path.
            if (Time.realtimeSinceStartupAsDouble > deadline)
            {
                if (connection.LocalDescription.sdp.Contains("a=candidate:")) break;
                throw new TimeoutException("Could not finish the signature. Check your network and try again.");
            }
            await Task.Yield();
        }
        token.ThrowIfCancellationRequested();
        if (requiresRelayCandidate && !connection.LocalDescription.sdp.Contains(" typ relay"))
            throw new FormatException("TURN could not provide a relay. Check the URLs and refresh expired credentials, then try again.");
        if (!connection.LocalDescription.sdp.Contains("a=candidate:"))
            throw new InvalidOperationException("No local network address was found. Connect to Wi-Fi and try again.");
    }

    public void Tick()
    {
        if (disconnectedSince > 0 && Time.realtimeSinceStartupAsDouble - disconnectedSince > 10)
        { disconnectedSince = 0; RaiseClosed("Your peer disconnected."); return; }
        if (connectingSince > 0 && !IsConnected && Time.realtimeSinceStartupAsDouble - connectingSince > 45)
        {
            connectingSince = 0;
            SetStatus("Still not connected. Check the Wi-Fi network, then exchange fresh signatures.");
        }
    }

    private void SetStatus(string status) { Status = status; Changed?.Invoke(); }
    private void RaiseClosed(string reason)
    {
        if (closedRaised) return;
        closedRaised = true; SetStatus(reason); Closed?.Invoke();
    }

    public void Disconnect()
    {
        lifetime?.Cancel();
        lifetime?.Dispose();
        lifetime = null;
        if (channel != null) { channel.OnOpen = null; channel.OnClose = null; channel.OnMessage = null; channel.Dispose(); }
        if (connection != null) { connection.OnIceCandidate = null; connection.OnDataChannel = null; connection.OnConnectionStateChange = null; connection.Dispose(); }
        if (stateChannel != null) { stateChannel.OnOpen = null; stateChannel.OnClose = null; stateChannel.OnMessage = null; stateChannel.Dispose(); }
        stateChannel = null;
        channel = null;
        connection = null;
        busy = false;
        connectingSince = 0;
        disconnectedSince = 0;
        lastCandidateAt = double.NegativeInfinity;
        hasPublicCandidate = false;
        hasRelayCandidate = false;
        Role = PeerRole.None;
        SessionId = LocalSignature = null;
        Status = "Awaiting signatures.";
        if (keepsBackgroundActive)
        {
            keepsBackgroundActive = false;
            if (--backgroundUsers == 0) Application.runInBackground = previousBackground;
        }
        Changed?.Invoke();
    }

    public void Dispose() => Disconnect();
}

}
