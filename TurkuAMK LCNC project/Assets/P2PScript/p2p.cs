using System;
using System.Collections;
using System.Threading.Tasks;
using UnityEngine;
using Unity.WebRTC;

public class P2P : MonoBehaviour
{
    private RTCPeerConnection connection;
<<<<<<< HEAD
    private RTCDataChannel channel;

    public event Action<byte[]> Message;
=======
>>>>>>> 1563aac1371d6a83dd3bef084f2a0bf305e6d20c

    void Start()
    {
        connection = new RTCPeerConnection();
<<<<<<< HEAD

        connection.OnDataChannel = dataChannel =>
        {
            channel = dataChannel;
            channel.OnMessage = bytes => Message?.Invoke(bytes);
        };
    }

    public async Task<string> CreateOffer()
    {
        channel = connection.CreateDataChannel("data");
        channel.OnMessage = bytes => Message?.Invoke(bytes);

        var operation = connection.CreateOffer();
        await Wait(operation);

        if (operation.IsError)
            throw new Exception(operation.Error.message);

        var offer = operation.Desc;

        var setLocalOperation = connection.SetLocalDescription(ref offer);
        await Wait(setLocalOperation);

        if (setLocalOperation.IsError)
            throw new Exception(setLocalOperation.Error.message);

        return JsonUtility.ToJson(offer);
=======
    }

    void OnDestroy()
    {
        connection?.Close();
        connection?.Dispose();
>>>>>>> 1563aac1371d6a83dd3bef084f2a0bf305e6d20c
    }

    public async Task<string> AcceptOffer(string serializedOffer)
    {
        var offer = JsonUtility.FromJson<RTCSessionDescription>(serializedOffer);

        var setRemoteOperation = connection.SetRemoteDescription(ref offer);
        await Wait(setRemoteOperation);

        if (setRemoteOperation.IsError)
            throw new Exception(setRemoteOperation.Error.message);

        var operation = connection.CreateAnswer();
        await Wait(operation);

        if (operation.IsError)
            throw new Exception(operation.Error.message);

        var answer = operation.Desc;

        var setLocalOperation = connection.SetLocalDescription(ref answer);
        await Wait(setLocalOperation);

        if (setLocalOperation.IsError)
            throw new Exception(setLocalOperation.Error.message);

        return JsonUtility.ToJson(answer);
    }

    public async Task AcceptAnswer(string serializedAnswer)
    {
        var answer = JsonUtility.FromJson<RTCSessionDescription>(serializedAnswer);

        var operation = connection.SetRemoteDescription(ref answer);
        await Wait(operation);

        if (operation.IsError)
            throw new Exception(operation.Error.message);
    }

    public void AddIceCandidate(string serializedCandidate)
    {
        var init = JsonUtility.FromJson<RTCIceCandidateInit>(serializedCandidate);
        connection.AddIceCandidate(new RTCIceCandidate(init));
    }

    public void Send(byte[] data)
    {
        channel?.Send(data);
    }

    private Task Wait(CustomYieldInstruction operation)
    {
        var completion = new TaskCompletionSource<bool>();
        StartCoroutine(WaitCoroutine(operation, completion));
        return completion.Task;
    }

    private IEnumerator WaitCoroutine(
        CustomYieldInstruction operation,
        TaskCompletionSource<bool> completion)
    {
        yield return operation;
        completion.SetResult(true);
    }

    void OnDestroy()
    {
        channel?.Close();
        channel?.Dispose();

        connection?.Close();
        connection?.Dispose();
    }
}