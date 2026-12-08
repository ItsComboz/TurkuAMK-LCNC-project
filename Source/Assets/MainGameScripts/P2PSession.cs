using System;
using System.Threading.Tasks;
using HorsingAround.Networking;
using UnityEngine;
using Unity.WebRTC;

/// <summary>Menu signalling facade. Gameplay takes the connection without keeping the menu alive.</summary>
[DisallowMultipleComponent]
public sealed class P2PSession : MonoBehaviour
{
    public enum PeerRole { None, Player1, Player2 }
    private WebRtcTransport transport;
    private RTCIceServer[] customIceServers;
    private string iceServersJson = "";
    public string IceServersJson => iceServersJson;
    public bool HasCustomIceServers => customIceServers != null;
    public PeerRole Role => transport?.Role ?? PeerRole.None;
    public string SessionId => transport?.SessionId;
    public string LocalSignature => transport?.LocalSignature;
    public string Status => transport?.Status ?? "Awaiting signatures.";
    public bool IsConnected => transport?.IsConnected == true;
    public bool IsBusy => transport?.IsBusy == true;
    public event Action<byte[]> Message;
    public event Action Changed;
    private WebRtcTransport EnsureTransport(bool asHost = false)
    {
        if (transport != null) return transport;
        transport = new WebRtcTransport(asHost ? customIceServers : null);
        transport.Changed += OnChanged;
        transport.Message += OnMessage;
        return transport;
    }
    public Task<string> CreateOffer() => EnsureTransport(true).CreateOffer();
    public Task<string> AcceptOffer(string signature) => EnsureTransport().AcceptOffer(signature);
    public Task AcceptAnswer(string signature) => EnsureTransport().AcceptAnswer(signature);
    public void Send(byte[] bytes) => EnsureTransport().Send(bytes);
    public void ConfigureIceServers(string json)
    {
        var servers = string.IsNullOrWhiteSpace(json) ? null : IceServerConfiguration.Parse(json);
        Disconnect();
        customIceServers = servers;
        iceServersJson = servers == null ? "" : json;
        Changed?.Invoke();
    }
    public WebRtcTransport TakeTransport()
    {
        if (!IsConnected) throw new InvalidOperationException("Both WebRTC channels must be connected first.");
        var result = transport;
        result.Changed -= OnChanged; result.Message -= OnMessage;
        transport = null;
        return result;
    }
    public void Disconnect()
    {
        if (transport == null) return;
        transport.Changed -= OnChanged; transport.Message -= OnMessage;
        transport.Dispose(); transport = null; Changed?.Invoke();
    }
    private void OnChanged() => Changed?.Invoke();
    private void OnMessage(byte[] bytes) => Message?.Invoke(bytes);
    private void Update() => transport?.Tick();
    private void OnDisable() { Disconnect(); customIceServers = null; iceServersJson = ""; }
    private void OnDestroy() => Disconnect();
}
