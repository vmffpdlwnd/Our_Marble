using System;
using System.Collections.Generic;
using UnityEngine;
#if UNITY_WEBGL && !UNITY_EDITOR
using System.Runtime.InteropServices;
#else
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
#endif

/// <summary>
/// 로비 채팅 서버와 이어지는 WebSocket 하나 (v1.4.0 3번). 글(문자열)을 보내고 받기만 하고, 무슨 글인지는 LobbyChatClient가 읽는다.
/// - Windows와 에디터: .NET의 ClientWebSocket
/// - 웹(WebGL): 브라우저의 WebSocket (Assets/Plugins/WebGL/LobbyChatSocket.jslib). Unity 웹 빌드는 ClientWebSocket을 쓸 수 없다
/// 받은 글은 쌓아 두고, 주인(LobbyChatClient)이 Update에서 TryReceive로 꺼내 간다. 그래서 받은 글은 항상 메인 스레드에서 다룬다.
/// 한 번 닫히면 다시 열지 않는다. 다시 연결할 때는 새로 만든다.
/// </summary>
public sealed class LobbyChatSocket : IDisposable
{
    public enum Status { Connecting, Open, Closed }

    /// <summary>닫힐 때 받은 코드. 서버가 정한 코드(4001 등)이거나, 그냥 끊겼으면 1006. 닫히기 전에는 0</summary>
    public int CloseCode { get; private set; }

#if UNITY_WEBGL && !UNITY_EDITOR
    [DllImport("__Internal")] private static extern int LobbyChatWS_Open(string url);
    [DllImport("__Internal")] private static extern int LobbyChatWS_State(int id);
    [DllImport("__Internal")] private static extern int LobbyChatWS_CloseCode(int id);
    [DllImport("__Internal")] private static extern void LobbyChatWS_Send(int id, string text);
    [DllImport("__Internal")] private static extern string LobbyChatWS_Next(int id);
    [DllImport("__Internal")] private static extern void LobbyChatWS_Close(int id);
    [DllImport("__Internal")] private static extern void LobbyChatWS_Free(int id);

    private int id;

    public LobbyChatSocket(string url)
    {
        id = LobbyChatWS_Open(url);
    }

    public Status Current
    {
        get
        {
            if (id <= 0) return Status.Closed;
            switch (LobbyChatWS_State(id))
            {
                case 0: return Status.Connecting;
                case 1: return Status.Open;
                default:
                    // 닫는 중(2)이면 닫힌 이유(onclose)가 아직 안 왔을 수 있다. 이유가 올 때까지는 열린 것으로 둔다
                    if (CloseCode == 0) CloseCode = LobbyChatWS_CloseCode(id);
                    return CloseCode == 0 ? Status.Open : Status.Closed;
            }
        }
    }

    public void Send(string text)
    {
        if (id > 0) LobbyChatWS_Send(id, text);
    }

    public bool TryReceive(out string text)
    {
        text = id > 0 ? LobbyChatWS_Next(id) : null;
        return text != null;
    }

    public void Dispose()
    {
        if (id <= 0) return;
        if (CloseCode == 0) CloseCode = 1000;
        LobbyChatWS_Close(id);
        LobbyChatWS_Free(id);
        id = 0;
    }
#else
    private const int ReceiveBufferSize = 4096;
    private const int MaxMessageBytes = 64 * 1024; // 서버 글은 지난 메시지 30개도 이보다 훨씬 작다. 넘으면 버린다

    private readonly ClientWebSocket socket = new ClientWebSocket();
    private readonly CancellationTokenSource cancel = new CancellationTokenSource();
    private readonly Queue<string> received = new Queue<string>();
    private readonly Queue<string> outgoing = new Queue<string>();
    private bool sending;
    private bool disposed;
    private Status status = Status.Connecting;

    public LobbyChatSocket(string url)
    {
        _ = RunAsync(url);
    }

    public Status Current => status;

    public void Send(string text)
    {
        if (status != Status.Open) return;
        // ClientWebSocket은 한 번에 하나만 보낼 수 있어서, 보내는 중이면 줄 세운다
        outgoing.Enqueue(text);
        if (!sending) _ = SendLoopAsync();
    }

    public bool TryReceive(out string text)
    {
        lock (received)
        {
            if (received.Count > 0) { text = received.Dequeue(); return true; }
        }
        text = null;
        return false;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (CloseCode == 0) CloseCode = 1000;
        status = Status.Closed;
        try
        {
            // 닫는 인사를 보내되 기다리지 않는다. 끝까지 안 오면 cancel로 끊는다
            if (socket.State == WebSocketState.Open)
                _ = socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None);
        }
        catch (Exception) { }
        cancel.CancelAfter(2000);
    }

    private async Task RunAsync(string url)
    {
        try
        {
            await socket.ConnectAsync(new Uri(url), cancel.Token);
            if (disposed) return;
            status = Status.Open;

            var buffer = new byte[ReceiveBufferSize];
            var message = new List<byte>();
            bool tooLong = false;
            while (!disposed && socket.State == WebSocketState.Open)
            {
                WebSocketReceiveResult result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), cancel.Token);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    CloseCode = result.CloseStatus.HasValue ? (int)result.CloseStatus.Value : 1005;
                    break;
                }
                if (message.Count + result.Count > MaxMessageBytes) tooLong = true;
                else for (int i = 0; i < result.Count; i++) message.Add(buffer[i]);
                if (!result.EndOfMessage) continue;

                if (result.MessageType == WebSocketMessageType.Text && !tooLong)
                {
                    string text = Encoding.UTF8.GetString(message.ToArray());
                    lock (received) received.Enqueue(text);
                }
                message.Clear();
                tooLong = false;
            }
        }
        catch (Exception e)
        {
            if (!disposed) Debug.Log("[LobbyChat] 연결이 끊겼습니다: " + e.Message);
        }
        finally
        {
            if (CloseCode == 0) CloseCode = 1006; // 닫는 인사 없이 끊겼다
            status = Status.Closed;
            try { socket.Dispose(); } catch (Exception) { }
            // cancel은 Dispose가 나중에 CancelAfter를 부를 수 있어서 지우지 않는다 (가비지 컬렉터가 거둔다)
        }
    }

    private async Task SendLoopAsync()
    {
        sending = true;
        try
        {
            while (outgoing.Count > 0 && status == Status.Open)
            {
                byte[] bytes = Encoding.UTF8.GetBytes(outgoing.Dequeue());
                await socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, cancel.Token);
            }
        }
        catch (Exception e)
        {
            if (!disposed) Debug.Log("[LobbyChat] 보내지 못했습니다: " + e.Message);
        }
        finally
        {
            outgoing.Clear();
            sending = false;
        }
    }
#endif
}