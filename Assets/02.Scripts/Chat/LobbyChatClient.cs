using System;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

/// <summary>
/// 로비 전체 채팅을 로비 채팅 서버(server/lobby-chat)에 잇는다 (v1.4.0 3번).
/// LobbyManager가 로비 씬에서 붙인다. 로비 씬에 있는 동안만 연결하고, 로비 씬을 나가면(게임 씬) 끊는다.
///
/// 하는 일
/// - 온라인일 때만 연결한다. 혼자 하기, 점검, 구버전, 온라인 차단, 서버 주소가 비어 있으면 연결하지 않고 로비 채팅만 끈다. 게임은 그대로 된다.
/// - 연결되면 PlayFab 세션 티켓으로 계정을 확인시킨다(auth). 닉네임은 서버가 PlayFab에서 받은 값을 쓴다.
/// - ChatService.Lobby에 보내는 함수를 달고, 서버에서 받은 글(history, chat)을 ChatService.Lobby로 넘긴다.
/// - 끊기면 잠시 뒤 다시 연결한다(2초부터 두 배씩, 최대 30초). 같은 계정이 다른 곳에서 접속했거나(4001) 온라인 차단(4004)이면 로비에 다시 들어올 때까지 연결하지 않는다.
///
/// 주고받는 글의 형식은 server/lobby-chat/README.md
/// </summary>
public class LobbyChatClient : MonoBehaviour
{
    /// <summary>
    /// 로비 채팅 서버 주소. 배포한 workers.dev 주소의 앞을 wss://로 바꾸고 /lobby를 붙인 값이다. (2026-12-12 첫 배포)
    /// 비우면 로비 채팅을 쓰지 않는다. 개발할 때는 실행 인자 -lobbyChatUrl ws://127.0.0.1:8787/lobby 로 내 PC 서버에 붙일 수 있다.
    /// </summary>
    public const string ServerUrl = "wss://our-marble-lobby-chat.azzu305.workers.dev/lobby";

    public enum State
    {
        Off,          // 연결하지 않는다 (혼자 하기, 점검, 주소 없음, 로비 밖)
        Connecting,   // 연결하거나 계정을 확인하는 중, 또는 끊겨서 다시 연결을 기다리는 중
        Online,       // 계정 확인까지 끝나 보내고 받을 수 있다
        Stopped,      // 다른 곳에서 같은 계정으로 접속했거나 온라인 차단. 로비에 다시 들어올 때까지 연결하지 않는다
    }

    private const float FirstRetryDelay = 2f;
    private const float MaxRetryDelay = 30f;
    private const float ConnectTimeout = 10f;   // 이 안에 계정 확인(ready)까지 안 끝나면 끊고 다시 한다
    private const float CheckInterval = 1f;     // 온라인인지 다시 보는 간격

    public State Current { get; private set; } = State.Off;

    /// <summary>Current가 바뀌었다. (로비 채팅 화면이 입력 칸을 켜고 끈다)</summary>
    public event Action StateChanged;

    /// <summary>
    /// 서버가 글을 받지 않았다. code: "rate"(너무 빠름), "muted"(도배로 막힘), "auth"(계정 확인 전), "offline"(연결돼 있지 않음).
    /// waitMs는 다시 보낼 수 있을 때까지 남은 시간(모르면 0). (로비 채팅 화면이 알린다)
    /// </summary>
    public event Action<string, int> SendRejected;

    /// <summary>로비 채팅 서버가 확인한 내 계정 번호(PlayFab ID). 확인 전에는 null</summary>
    public string MyAccountId { get; private set; }

    private LobbyChatSocket socket;
    private bool authSent;
    private string pendingTicket;   // 소켓이 열리면 auth로 보낼 세션 티켓
    private bool connecting;        // 세션 티켓을 받는 중 (소켓을 만들기 전)
    private float socketStartedAt;
    private float retryDelay = FirstRetryDelay;
    private float nextAttemptAt;
    private float nextCheckAt;
    private int attempt;            // 연결 시도 번호. 끊은 뒤 늦게 끝난 시도를 버리려고 쓴다
    private PlayFabIdentity watchedIdentity;

    private static string Url
    {
        get
        {
            string fromArgs = ReadUrlArgument();
            return string.IsNullOrEmpty(fromArgs) ? ServerUrl : fromArgs;
        }
    }

    private void OnEnable()
    {
        ChatService.Lobby.SendRequested = SendChat;
        if (Current == State.Stopped) SetState(State.Off); // 로비에 다시 들어왔으면 다시 시도한다
        retryDelay = FirstRetryDelay;
        nextAttemptAt = 0f;
        nextCheckAt = 0f;
    }

    private void OnDisable()
    {
        if (ChatService.Lobby.SendRequested == (Action<ChatMessage>)SendChat) ChatService.Lobby.SendRequested = null;
        Disconnect(State.Off);
        WatchIdentity(null);
    }

    private void OnDestroy() => Disconnect(State.Off);

    private void Update()
    {
        PumpSocket();

        if (Time.unscaledTime < nextCheckAt) return;
        nextCheckAt = Time.unscaledTime + CheckInterval;

        if (Current == State.Stopped) return;

        if (!CanConnect())
        {
            if (socket != null || connecting || Current != State.Off) Disconnect(State.Off);
            return;
        }

        // 연결했는데 계정 확인이 너무 오래 걸리면 끊고 다시 한다
        if (socket != null && Current != State.Online && Time.unscaledTime - socketStartedAt > ConnectTimeout)
        {
            Debug.Log("[LobbyChat] 연결이 늦어 다시 시도합니다");
            DropAndRetry();
            return;
        }

        if (socket == null && !connecting && Time.unscaledTime >= nextAttemptAt) BeginConnect();
    }

    // ───────────── 연결 ─────────────

    /// <summary>온라인 로비에 있는지. 아니면 로비 채팅을 끈다</summary>
    private static bool CanConnect()
    {
        if (string.IsNullOrEmpty(Url)) return false;
        PhotonConnection photon = PhotonConnection.Instance;
        if (photon == null || photon.OfflineMode || photon.Blocked.IsBlocked) return false;
        if (photon.LobbyBridge == null || !photon.LobbyBridge.IsActive) return false;
        return photon.Identity != null;
    }

    private async void BeginConnect()
    {
        int myAttempt = ++attempt;
        connecting = true;
        SetState(State.Connecting);

        PlayFabIdentity identity = PhotonConnection.Instance.Identity;
        WatchIdentity(identity);
        string ticket = await identity.GetSessionTicketAsync();

        // 기다리는 동안 끊었거나 로비를 나갔으면 버린다
        if (this == null || myAttempt != attempt || !enabled) return;
        connecting = false;

        if (string.IsNullOrEmpty(ticket))
        {
            Debug.Log("[LobbyChat] PlayFab 로그인이 안 돼 있어 나중에 다시 시도합니다");
            ScheduleRetry();
            return;
        }

        pendingTicket = ticket;
        authSent = false;
        socketStartedAt = Time.unscaledTime;
        try
        {
            socket = new LobbyChatSocket(Url);
        }
        catch (Exception e)
        {
            Debug.Log("[LobbyChat] 연결하지 못했습니다: " + e.Message);
            socket = null;
            ScheduleRetry();
        }
    }

    // 쌓인 글을 꺼내 읽고, 열렸으면 계정을 확인시키고, 닫혔으면 이유를 본다
    private void PumpSocket()
    {
        if (socket == null) return;

        LobbyChatSocket.Status status = socket.Current;
        if (status == LobbyChatSocket.Status.Open && !authSent)
        {
            authSent = true;
            Send(new JObject { ["t"] = "auth", ["ticket"] = pendingTicket });
            pendingTicket = null;
        }

        while (socket != null && socket.TryReceive(out string text)) Handle(text);

        if (socket != null && status == LobbyChatSocket.Status.Closed) HandleClosed(socket.CloseCode);
    }

    private void HandleClosed(int code)
    {
        Debug.Log($"[LobbyChat] 연결이 닫혔습니다 ({code})");
        switch (code)
        {
            case 4001: // 같은 계정이 다른 곳(다른 기기나 브라우저 탭)에서 로비 채팅에 들어왔다
            case 4004: // 온라인 차단
                Disconnect(State.Stopped);
                break;
            default:   // 그냥 끊겼거나, 계정 확인 실패(4003, 티켓이 오래됐을 수 있다), 시간 초과(4008)
                DropAndRetry();
                break;
        }
    }

    private void DropAndRetry()
    {
        CloseSocket();
        ScheduleRetry();
    }

    private void ScheduleRetry()
    {
        nextAttemptAt = Time.unscaledTime + retryDelay;
        retryDelay = Mathf.Min(retryDelay * 2f, MaxRetryDelay);
        SetState(State.Connecting);
    }

    private void Disconnect(State next)
    {
        attempt++; // 기다리던 연결 시도를 버린다
        connecting = false;
        pendingTicket = null;
        CloseSocket();
        SetState(next);
    }

    private void CloseSocket()
    {
        if (socket != null)
        {
            socket.Dispose();
            socket = null;
        }
        authSent = false;
        MyAccountId = null;
        if (Current == State.Online) SetState(State.Connecting);
    }

    private void SetState(State next)
    {
        if (Current == next) return;
        Current = next;
        StateChanged?.Invoke();
    }

    // 다른 계정으로 바뀌면(이메일로 로그인, 다른 사용자로 시작) 새 계정으로 다시 연결한다
    private void WatchIdentity(PlayFabIdentity identity)
    {
        if (watchedIdentity == identity) return;
        if (watchedIdentity != null) watchedIdentity.AccountChanged -= HandleAccountChanged;
        watchedIdentity = identity;
        if (watchedIdentity != null) watchedIdentity.AccountChanged += HandleAccountChanged;
    }

    private void HandleAccountChanged()
    {
        Debug.Log("[LobbyChat] 계정이 바뀌어 다시 연결합니다");
        ChatService.Lobby.Clear();
        Disconnect(State.Off);
        retryDelay = FirstRetryDelay;
        nextAttemptAt = 0f;
    }

    /// <summary>
    /// 지금 연결을 끊고 바로 다시 연결한다. 닉네임을 바꿨을 때 부른다(서버는 연결할 때 받은 닉네임을 쓴다).
    /// </summary>
    public void Reconnect()
    {
        if (Current == State.Stopped) return;
        Disconnect(State.Off);
        retryDelay = FirstRetryDelay;
        nextAttemptAt = 0f;
        nextCheckAt = 0f;
    }

    // ───────────── 보내고 받기 ─────────────

    // ChatService.Lobby.Send가 부른다. 서버가 돌려보낸 글(mine)로 내 글이 화면에 나오므로 여기서는 보내기만 한다
    private void SendChat(ChatMessage message)
    {
        if (Current != State.Online || socket == null)
        {
            SendRejected?.Invoke("offline", 0);
            return;
        }
        Send(new JObject { ["t"] = "chat", ["text"] = message.Text });
    }

    private void Send(JObject message)
    {
        socket?.Send(message.ToString(Formatting.None));
    }

    private void Handle(string text)
    {
        JObject message;
        try { message = JObject.Parse(text); }
        catch (Exception) { return; }

        switch ((string)message["t"])
        {
            case "ready":
                MyAccountId = (string)message["pid"];
                retryDelay = FirstRetryDelay;
                SetState(State.Online);
                break;

            case "history":
                // 다시 연결했을 때 같은 글이 두 번 보이지 않게, 지난 메시지는 서버가 준 것으로 새로 채운다
                ChatService.Lobby.Clear();
                if (message["items"] is JArray items)
                    foreach (JToken item in items) ChatService.Lobby.Receive(ToChatMessage(item));
                break;

            case "chat":
                ChatService.Lobby.Receive(ToChatMessage(message));
                break;

            case "error":
                SendRejected?.Invoke((string)message["code"] ?? "", (int?)message["wait"] ?? 0);
                break;
        }
    }

    private static ChatMessage ToChatMessage(JToken item)
    {
        long time = (long?)item["time"] ?? 0;
        return new ChatMessage
        {
            Sender = (string)item["name"] ?? "",
            ColorIndex = -1, // 로비 채팅은 플레이어 색이 없다
            Text = (string)item["text"] ?? "",
            IsLocal = (bool?)item["mine"] ?? false,
            Time = time > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(time).LocalDateTime : DateTime.Now,
            AccountId = (string)item["pid"],
        };
    }

    // 개발용: 실행 인자 -lobbyChatUrl <주소>
    private static string ReadUrlArgument()
    {
        try
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (string.Equals(args[i], "-lobbyChatUrl", StringComparison.OrdinalIgnoreCase)) return args[i + 1];
        }
        catch (Exception) { }
        return null;
    }
}