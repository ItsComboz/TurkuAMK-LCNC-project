using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using Unity.WebRTC;

[DisallowMultipleComponent]
public sealed class P2PSession : MonoBehaviour
{
    private RTCPeerConnection connection;
    private RTCDataChannel channel;
    private CancellationTokenSource lifetime;
    private bool busy;
    private double connectingSince;
    private static int backgroundUsers;
    private static bool previousBackground;
    private bool keepsBackgroundActive;

    public enum PeerRole { None, Player1, Player2 }
    public PeerRole Role { get; private set; }
    public string SessionId { get; private set; }
    public string LocalSignature { get; private set; }
    public string Status { get; private set; } = "Awaiting signatures.";
    public bool IsConnected => channel != null && channel.ReadyState == RTCDataChannelState.Open;
    public bool IsBusy => busy;

    public event Action<byte[]> Message;
    public event Action Changed;

    private void NewConnection(PeerRole role, string sessionId)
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
        connection = new RTCPeerConnection();
        connection.OnDataChannel = AttachChannel;
        connection.OnConnectionStateChange = state =>
        {
            if (state == RTCPeerConnectionState.Failed)
                SetStatus("Connection failed. Check the Wi-Fi network and start a fresh agreement.");
            else if (state == RTCPeerConnectionState.Disconnected)
                SetStatus("Your peer disconnected. Check the connection before trying again.");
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
            AttachChannel(connection.CreateDataChannel("horsing-around"));
            var operation = connection.CreateOffer();
            await Wait(operation, token);
            if (operation.IsError) throw new InvalidOperationException(operation.Error.message);
            var offer = operation.Desc;
            var local = connection.SetLocalDescription(ref offer);
            await Wait(local, token);
            if (local.IsError) throw new InvalidOperationException(local.Error.message);
            await GatherCandidates(token);
            LocalSignature = P2PInvitation.Encode("O", SessionId, connection.LocalDescription.sdp);
            SetStatus("Send your signature to Player 2, then wait for their answer.");
            return LocalSignature;
        }
        finally { if (!token.IsCancellationRequested) { busy = false; Changed?.Invoke(); } }
    }

    public async Task<string> AcceptOffer(string serializedOffer)
    {
        var signature = P2PInvitation.Decode(serializedOffer, "O");
        NewConnection(PeerRole.Player2, signature.sessionId);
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
            LocalSignature = P2PInvitation.Encode("A", SessionId, connection.LocalDescription.sdp);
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

    public void Send(byte[] data)
    {
        if (!IsConnected) throw new InvalidOperationException("Your peer is not connected yet.");
        channel.Send(data);
    }

    private void AttachChannel(RTCDataChannel dataChannel)
    {
        channel = dataChannel;
        channel.OnMessage = bytes => Message?.Invoke(bytes);
        channel.OnOpen = () => { connectingSince = 0; SetStatus("Contract sealed. Player 1 and Player 2 are connected."); };
        channel.OnClose = () => SetStatus("Your peer has left the agreement.");
        if (channel.ReadyState == RTCDataChannelState.Open)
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
        double deadline = Time.realtimeSinceStartupAsDouble + 15;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            if (connection.GatheringState == RTCIceGatheringState.Complete) break;
            if (Time.realtimeSinceStartupAsDouble > deadline) throw new TimeoutException("Could not finish the signature. Check your network and try again.");
            await Task.Yield();
        }
        token.ThrowIfCancellationRequested();
        if (!connection.LocalDescription.sdp.Contains("a=candidate:"))
            throw new InvalidOperationException("No local network address was found. Connect to Wi-Fi and try again.");
    }

    private void Update()
    {
        if (connectingSince > 0 && !IsConnected && Time.realtimeSinceStartupAsDouble - connectingSince > 45)
        {
            connectingSince = 0;
            SetStatus("Still not connected. Check the Wi-Fi network, then exchange fresh signatures.");
        }
    }

    private void SetStatus(string status) { Status = status; Changed?.Invoke(); }

    public void Disconnect()
    {
        lifetime?.Cancel();
        lifetime?.Dispose();
        lifetime = null;
        if (channel != null) { channel.OnOpen = null; channel.OnClose = null; channel.OnMessage = null; channel.Dispose(); }
        if (connection != null) { connection.OnDataChannel = null; connection.OnConnectionStateChange = null; connection.Dispose(); }
        channel = null;
        connection = null;
        busy = false;
        connectingSince = 0;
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

    private void OnDisable() => Disconnect();
    private void OnDestroy() => Disconnect();
}
