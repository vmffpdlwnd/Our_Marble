using System;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 로비 전체 채팅을 로비 채팅 서버(server/lobby-chat)에 잇는다 (v1.4.0 3번).
/// 씬이 바뀌어도 남는다. 로그인을 마치고 온라인인 동안(로비, 대기실, 인게임) 연결을 유지해서, 로비 인원과 온라인 인원을 알 수 있다.
///
/// 하는 일
/// - 온라인일 때만 연결한다. 로그인 화면, 혼자 하기, 점검, 구버전, 온라인 차단, 서버 주소가 비어 있으면 연결하지 않고 로비 채팅만 끈다. 게임은 그대로 된다.
/// - 연결되면 PlayFab 세션 티켓으로 계정을 확인시킨다(auth). 닉네임은 서버가 PlayFab에서 받은 값을 쓴다.
/// - 지금 로비에 있는지(로비 씬이고 방 안이 아님)를 서버에 알린다(where). 서버는 로비에 있는 사람에게만 채팅을 보낸다.
///   그래서 대기실과 인게임에 있던 동안 올라온 글은 받지 않고, 로비로 돌아오면 나갈 때의 대화가 그대로 보인다.
/// - 채팅은 서버에 저장되지 않고 이 게임의 메모리(ChatService.Lobby)에만 있다. 로그인할 때(로그인 화면에 올 때, 계정이 바뀔 때)만 비운다.
///   서버 연결이 잠깐 끊겼다 다시 붙는 것은 지우지 않는다.
/// - 서버가 알려 주는 로비 인원과 온라인 인원(count)을 LobbyCount, OnlineCount로 둔다. (로비의 "서버 연결됨" 옆에 보인다)
/// - 끊기면 잠시 뒤 다시 연결한다(2초부터 두 배씩, 최대 30초). 같은 계정이 다른 곳에서 접속했거나(4001) 온라인 차단(4004)이면 다시 로그인할 때까지 연결하지 않는다.
///
/// 주고받는 글의 형식은 server/lobby-chat/README.md
/// </summary>
public class LobbyChatClient : Singleton<LobbyChatClient>
{
    /// <summary>
    /// 로비 채팅 서버 주소. 배포한 workers.dev 주소의 앞을 wss://로 바꾸고 /lobby를 붙인 값이다. (2026-12-12 첫 배포)
    /// 비우면 로비 채팅을 쓰지 않는다. 개발할 때는 실행 인자 -lobbyChatUrl ws://127.0.0.1:8787/lobby 로 내 PC 서버에 붙일 수 있다.
    /// </summary>
    public const string ServerUrl = "wss://our-marble-lobby-chat.azzu305.workers.dev/lobby";

    public enum State
    {
        Off,          // 연결하지 않는다 (로그인 화면, 혼자 하기, 점검, 주소 없음)
        Connecting,   // 연결하거나 계정을 확인하는 중, 또는 끊겨서 다시 연결을 기다리는 중
        Online,       // 계정 확인까지 끝나 보내고 받을 수 있다
        Stopped,      // 다른 곳에서 같은 계정으로 접속했거나 온라인 차단. 다시 로그인할 때까지 연결하지 않는다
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

    /// <summary>지금 로비에 있는 사람 수. 모르면(연결 전) -1</summary>
    public int LobbyCount { get; private set; } = -1;

    /// <summary>지금 온라인인 사람 수 (로비, 대기실, 인게임 모두). 모르면(연결 전) -1</summary>
    public int OnlineCount { get; private set; } = -1;

    /// <summary>LobbyCount나 OnlineCount가 바뀌었다. (로비의 연결 표시가 다시 그린다)</summary>
    public event Action CountChanged;

    /// <summary>지금 로비에 있는지. 로비 씬이고 방(대기실) 안이 아닐 때. 이때만 로비 채팅을 주고받는다</summary>
    public static bool InLobby => SceneManager.GetActiveScene().path == SceneFlow.LobbyScenePath && !LobbyManager.HasRoom;

    private LobbyChatSocket socket;
    private bool authSent;
    private string pendingTicket;   // 소켓이 열리면 auth로 보낼 세션 티켓
    private bool connecting;        // 세션 티켓을 받는 중 (소켓을 만들기 전)
    private float socketStartedAt;
    private float retryDelay = FirstRetryDelay;
    private float nextAttemptAt;
    private float nextCheckAt;
    private int attempt;            // 연결 시도 번호. 끊은 뒤 늦게 끝난 시도를 버리려고 쓴다
    private bool sentInLobby;       // 서버에 마지막으로 알린 "로비에 있음"
    private PlayFabIdentity watchedIdentity;

    /// <summary>지금 쓰는 서버 주소. 음성의 중계 정보(VoiceIce)도 이 서버에서 받는다</summary>
    public static string Url
    {
        get
        {
            string fromArgs = ReadUrlArgument();
            return string.IsNullOrEmpty(fromArgs) ? ServerUrl : fromArgs;
        }
    }

    protected override void OnAwake()
    {
        ChatService.Lobby.SendRequested = SendChat;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    protected override void OnDestroy()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        if (ChatService.Lobby.SendRequested == (Action<ChatMessage>)SendChat) ChatService.Lobby.SendRequested = null;
        Disconnect(State.Off);
        WatchIdentity(null);
        base.OnDestroy();
    }

    // 로그인 화면에 오면 다시 로그인하는 것이다. 지난 대화를 비우고, 멈춰 있었으면(다른 곳 접속, 차단) 다음 로그인 때 다시 시도한다
    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (scene.path != SceneFlow.LoginScenePath) return;
        ChatService.Lobby.Clear();
        Disconnect(State.Off);
        retryDelay = FirstRetryDelay;
        nextAttemptAt = 0f;
    }

    private void Update()
    {
        PumpSocket();
        SyncWhere();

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

    /// <summary>로그인을 마치고 온라인인지. 아니면 로비 채팅을 끈다</summary>
    private static bool CanConnect()
    {
        if (string.IsNullOrEmpty(Url)) return false;
        if (SceneManager.GetActiveScene().path == SceneFlow.LoginScenePath) return false;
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
            sentInLobby = InLobby;
            Send(new JObject { ["t"] = "auth", ["ticket"] = pendingTicket, ["lobby"] = sentInLobby });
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
        SetCounts(-1, -1);
        if (Current == State.Online) SetState(State.Connecting);
    }

    private void SetCounts(int lobby, int online)
    {
        if (LobbyCount == lobby && OnlineCount == online) return;
        LobbyCount = lobby;
        OnlineCount = online;
        CountChanged?.Invoke();
    }

    // 로비에 들어오거나 나갔으면(대기실, 인게임) 서버에 알린다. 서버는 로비에 있는 사람에게만 채팅을 보낸다
    private void SyncWhere()
    {
        if (Current != State.Online || socket == null) return;
        bool inLobby = InLobby;
        if (inLobby == sentInLobby) return;
        sentInLobby = inLobby;
        Send(new JObject { ["t"] = "where", ["lobby"] = inLobby });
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
        if (Current != State.Online || socket == null || !InLobby)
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

            case "count":
                SetCounts((int?)message["lobby"] ?? -1, (int?)message["online"] ?? -1);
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