#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Collections.Generic;
using Fusion;
using UnityEngine;

/// <summary>
/// [임시] Photon 접속 확인용 테스트 창. 에디터와 개발 빌드(Development Build)에서만 만들어지고, F2로 열고 닫는다.
/// 로비 화면을 건드리지 않고 연결(로비 입장, 방 만들기, 방 목록, 입장, 방장 확인, 나가기)이 되는지 보려고 둔 것이다.
/// 일반 빌드에는 들어가지 않는다.
/// </summary>
public class PhotonDebugPanel : MonoBehaviour
{
    private const int MaxLogLines = 40;

    private bool visible;
    private Rect windowRect = new Rect(12, 12, 480, 10);
    private string roomName = "테스트방";
    private string maxHumansText = "4";
    private string codeInput = "";
    private int testCount;                 // 보낸 테스트 요청 수
    private int seqExpected, seqOk, seqBad; // 순서 테스트: 다음에 올 번호, 맞게 온 수, 어긋난 수
    // 이메일 계정 시험 입력
    private string accountEmail = "";
    private string accountPassword = "";
    private string accountMessage = "";
    private bool accountBusy;
    private Vector2 listScroll;
    private Vector2 logScroll;
    private readonly List<string> logs = new List<string>();

    // 첫 씬이 뜬 뒤 한 번만 스스로 만든다. 씬에 따로 붙일 필요가 없다.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Create()
    {
        var go = new GameObject("PhotonDebugPanel");
        DontDestroyOnLoad(go);
        go.AddComponent<PhotonDebugPanel>();
    }

    private void Start()
    {
        PhotonConnection conn = PhotonConnection.Instance;
        conn.LogAdded += AddLog;
        conn.Messenger.RequestReceived += OnTestRequest;
        conn.Messenger.NotifyReceived += OnTestNotify;
    }

    private void OnDestroy()
    {
        // Instance(getter)는 없으면 새로 만들어 버리므로, 정리할 때는 건드리지 않는다
    }

    private void AddLog(string message)
    {
        logs.Add($"{Time.frameCount} {message}");
        if (logs.Count > MaxLogLines) logs.RemoveAt(0);
        logScroll.y = float.MaxValue;
    }

    private void OnGUI()
    {
        Event e = Event.current;
        if (e.type == EventType.KeyDown && e.keyCode == KeyCode.F2) { visible = !visible; e.Use(); }
        if (!visible) return;

        // 1080p 기준으로 글자 크기를 맞춘다
        float s = Mathf.Max(1f, Screen.height / 1080f * 1.25f);
        GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(s, s, 1f));

        windowRect.height = 10; // 내용에 맞춰 늘어난다
        windowRect = GUILayout.Window(98232, windowRect, DrawWindow, "Photon 테스트 (F2 닫기)");
    }

    private void DrawWindow(int id)
    {
        PhotonConnection conn = PhotonConnection.Instance;

        GUILayout.Label($"AppId: {(conn.HasAppId ? "있음" : "없음 (Fusion Hub에서 입력)")}   지역: {PhotonConnection.Region}   네트워크 버전: {PhotonConnection.NetworkVersion}   코드: {PhotonConnection.CodeRevision}");
        GUILayout.Label($"상태: {conn.Current}");

        // 게임의 로비 화면을 Photon에 이어 쓰는 스위치. 로비 화면에 들어가기 전에 켠다. 켠 동안은 아래 버튼 대신 게임 로비 화면으로 조작한다.
        GUILayout.BeginHorizontal();
        string mode = conn.LobbyBridge.IsActive ? "켜짐 (게임 로비 화면으로 조작)"
            : conn.OfflineMode ? "꺼짐 (연결하지 못해 혼자 하기로 전환됨. 타이틀로 돌아가면 다시 시도)"
            : conn.AutoStartDisabled ? "꺼짐 (개발용으로 끔)" : "꺼짐";
        GUILayout.Label($"게임 로비 연결: {mode}");
        if (GUILayout.Button(conn.LobbyBridge.IsActive ? "끄기" : "켜기", GUILayout.Width(80)))
        {
            if (conn.LobbyBridge.IsActive)
            {
                conn.AutoStartDisabled = true; // 일부러 끈 것이라 로비 화면이 뜰 때 다시 자동으로 켜지 않는다
                _ = conn.LobbyBridge.Disable();
            }
            else
            {
                conn.AutoStartDisabled = false;
                conn.OfflineMode = false;
                conn.LobbyBridge.Enable();
            }
        }
        GUILayout.EndHorizontal();

        // PlayFab 로그인 상태와 사용자 바꾸기. 같은 PC에서 빌드를 여러 개 띄우면 같은 사용자가 되므로, 실행 때 -userSlot 2 처럼 번호를 주거나 아래 버튼을 쓴다.
        PlayFabIdentity identity = conn.Identity;
        string playFabState = identity.IsLoggedIn
            ? $"로그인됨 (ID {identity.PlayFabId}{(identity.NewlyCreated ? ", 새 계정" : "")}, 표시 이름 {conn.Profile.DisplayName ?? "저장 전"})"
            : string.IsNullOrEmpty(identity.LastError) ? "로그인 전" : "실패: " + identity.LastError;
        GUILayout.Label($"PlayFab: {playFabState}");
        GUILayout.BeginHorizontal();
        GUILayout.Label($"사용자 값 {identity.CustomId.Substring(0, System.Math.Min(10, identity.CustomId.Length))}...", GUILayout.Width(190));
        if (GUILayout.Button("다른 사용자로 시작"))
        {
            identity.ResetIdentity();
            _ = conn.Disconnect(); // 다음 접속부터 새 계정으로 인증한다
        }
        GUILayout.EndHorizontal();

        // 이메일 계정 시험: 지금 계정에 이메일 붙이기 / 이메일로 로그인 / 비밀번호 재설정 메일
        GUILayout.Label($"계정: {(identity.HasEmail ? "이메일 연결됨 (" + identity.Email + ")" : "익명 (이메일 없음)")}");
        GUILayout.BeginHorizontal();
        GUILayout.Label("이메일", GUILayout.Width(60));
        accountEmail = GUILayout.TextField(accountEmail);
        GUILayout.Label("비밀번호", GUILayout.Width(70));
        accountPassword = GUILayout.PasswordField(accountPassword, '*');
        GUILayout.EndHorizontal();
        GUILayout.BeginHorizontal();
        GUI.enabled = !accountBusy;
        if (GUILayout.Button("이메일 붙이기(가입)")) RunAccount(() => identity.RegisterEmailAsync(accountEmail, accountPassword));
        if (GUILayout.Button("이메일로 로그인")) RunAccount(() => identity.LoginWithEmailAsync(accountEmail, accountPassword));
        if (GUILayout.Button("비밀번호 재설정 메일")) RunAccount(() => identity.RequestPasswordResetAsync(accountEmail));
        if (GUILayout.Button("계정 확인")) RunAccount(async () => (await identity.RefreshAccountInfoAsync()) ? AccountResult.Success("확인했습니다") : AccountResult.Fail("ERROR", "확인하지 못했습니다"));
        GUI.enabled = true;
        GUILayout.EndHorizontal();
        if (!string.IsNullOrEmpty(accountMessage)) GUILayout.Label(accountMessage);

        // 인터넷을 끊지 않고 "연결 실패 → 혼자 하기 전환"을 확인하는 방법:
        // 흉내를 고르고 → 아래 "연결 끊기"를 누른 뒤 → 로비 화면의 새로고침을 누른다.
        GUILayout.BeginHorizontal();
        GUILayout.Label("연결 실패 흉내", GUILayout.Width(110));
        foreach (PhotonConnection.SimulatedFailure kind in System.Enum.GetValues(typeof(PhotonConnection.SimulatedFailure)))
        {
            string label = kind == PhotonConnection.SimulatedFailure.None ? "끔" : kind == PhotonConnection.SimulatedFailure.Immediate ? "바로 실패" : "응답 없음";
            if (GUILayout.Button((conn.Simulated == kind ? "● " : "") + label)) conn.Simulated = kind;
        }
        GUILayout.EndHorizontal();

        // 점검 무시 (v1.3.3 11번): 배포 직전에 서버를 닫아 둔 채(점검 on) 새 서버 함수를 확인할 때 켠다. 켜거나 끈 뒤 "로비 다시 입장"을 누른다.
        // 점검만 무시하고 구버전과 온라인 차단은 그대로 막는다. 끄려면 다시 누른다 (앱을 다시 켜면 꺼진다)
        GUILayout.BeginHorizontal();
        GUILayout.Label("점검", GUILayout.Width(110));
        if (GUILayout.Button(conn.IgnoreMaintenance ? "● 점검 무시 (켜짐)" : "점검 무시 (꺼짐)")) conn.IgnoreMaintenance = !conn.IgnoreMaintenance;
        GUILayout.Label($"지금: {conn.Blocked.Block}", GUILayout.Width(150));
        GUILayout.EndHorizontal();

        // 경고와 제재 단계 (v1.3.3 11번): 마지막으로 읽은 값. 운영자가 Game Manager에서 고친 뒤 "다시 읽기"로 확인한다
        GUILayout.BeginHorizontal();
        SanctionState sanction = conn.Sanction;
        System.DateTimeOffset now = System.DateTimeOffset.UtcNow;
        string ban = sanction.IsOnlineBanned(now) ? "온라인 차단" : sanction.IsRoomBanned(now) ? "방 생성 불가" : "제재 없음";
        GUILayout.Label(sanction.Level < 0 ? "경고 단계 없음" : $"경고 {sanction.Level}단계, {ban} (남은 {sanction.Remaining(now):d\\.hh\\:mm\\:ss})");
        if (GUILayout.Button("다시 읽기", GUILayout.Width(80))) _ = conn.CheckSanctionAsync();
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        GUI.enabled = conn.Current == PhotonConnection.ConnectionState.Disconnected || conn.Current == PhotonConnection.ConnectionState.InLobby;
        if (GUILayout.Button(conn.Current == PhotonConnection.ConnectionState.InLobby ? "로비 다시 입장" : "로비 입장"))
            _ = conn.JoinLobby();
        GUI.enabled = conn.Current != PhotonConnection.ConnectionState.Disconnected;
        if (GUILayout.Button("연결 끊기"))
            _ = conn.Disconnect();
        if (GUILayout.Button("끊김 흉내")) // 우리가 끊는 것이 아니라 갑자기 끊긴 것처럼 처리한다
            conn.SimulateDrop();
        GUI.enabled = true;
        GUILayout.EndHorizontal();

        if (conn.Current == PhotonConnection.ConnectionState.InLobby) DrawLobby(conn);
        if (conn.Current == PhotonConnection.ConnectionState.InSession) DrawSession(conn);

        GUILayout.Space(6);
        GUILayout.Label("로그");
        logScroll = GUILayout.BeginScrollView(logScroll, GUILayout.Height(150));
        foreach (string line in logs) GUILayout.Label(line);
        GUILayout.EndScrollView();

        GUI.DragWindow();
    }

    // 로비: 방 만들기와 방 목록
    private void DrawLobby(PhotonConnection conn)
    {
        GUILayout.Space(6);
        GUILayout.Label("방 만들기");
        GUILayout.BeginHorizontal();
        GUILayout.Label("이름", GUILayout.Width(40));
        roomName = GUILayout.TextField(roomName);
        GUILayout.Label("최대 사람", GUILayout.Width(70));
        maxHumansText = GUILayout.TextField(maxHumansText, GUILayout.Width(40));
        if (GUILayout.Button("만들기", GUILayout.Width(80)))
        {
            int.TryParse(maxHumansText, out int maxHumans);
            _ = conn.CreateRoom(roomName, maxHumans);
        }
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        GUILayout.Label("코드", GUILayout.Width(40));
        codeInput = GUILayout.TextField(codeInput);
        if (GUILayout.Button("코드로 입장", GUILayout.Width(110)))
            _ = conn.JoinRoomByCode(codeInput);
        GUILayout.EndHorizontal();

        GUILayout.Space(6);
        GUILayout.Label($"방 목록 ({conn.Sessions.Count}개)");
        listScroll = GUILayout.BeginScrollView(listScroll, GUILayout.Height(120));
        foreach (SessionInfo info in conn.Sessions)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label($"{DisplayName(info)}  코드 {PhotonConnection.FormatCode(info.Name)}   게임 인원 {PhotonLobbyBridge.DescribeCapacity(info)} (Photon 최대 {info.MaxPlayers})   {(info.IsOpen ? "열림" : "닫힘")}   [{info.Region}]");

            GUI.enabled = info.IsOpen && info.PlayerCount < info.MaxPlayers;
            if (GUILayout.Button("입장", GUILayout.Width(70)))
                _ = conn.JoinRoom(info.Name);
            GUI.enabled = true;
            GUILayout.EndHorizontal();
        }
        GUILayout.EndScrollView();
    }

    // 방 안: 접속자, 방장, 방 열기와 닫기, 나가기
    private void DrawSession(PhotonConnection conn)
    {
        GUILayout.Space(6);
        GUILayout.Label($"방 코드: {PhotonConnection.FormatCode(conn.RoomCode)}   나: {conn.LocalPlayerRef.PlayerId}번   {(conn.IsMaster ? "내가 방장" : "방장 아님")}");

        GUILayout.Label($"접속자 (봇은 Photon 접속자가 아니라서 여기에 없음)   목록 {System.Linq.Enumerable.Count(conn.Players)}명 / Photon 집계 {conn.RoomPlayerCount}명");
        foreach (PlayerRef player in conn.Players)
        {
            string me = player == conn.LocalPlayerRef ? " (나)" : "";
            string master = player == conn.MasterPlayerRef ? " (방장)" : "";
            GUILayout.Label($"   {player.PlayerId}번{me}{master}");
        }

        GUILayout.BeginHorizontal();
        GUI.enabled = conn.IsMaster;
        if (GUILayout.Button("방 닫기 (새로 못 들어옴)")) conn.SetRoomOpen(false);
        if (GUILayout.Button("방 열기")) conn.SetRoomOpen(true);
        GUI.enabled = true;
        if (GUILayout.Button("방 나가기 (로비로)")) LeaveToLobby(conn);
        GUILayout.EndHorizontal();

        DrawMessageTest(conn);
    }

    // ───────────── 메시지 테스트 ─────────────

    private void DrawMessageTest(PhotonConnection conn)
    {
        PhotonMessenger messenger = conn.Messenger;

        GUILayout.Space(6);
        GUILayout.Label($"메시지 테스트   보냄 {messenger.SentCount} / 받음 {messenger.ReceivedCount} / 순서 어긋나 도착 {messenger.ReorderedCount} / 중복 {messenger.DuplicateCount}");

        GUILayout.BeginHorizontal();
        if (GUILayout.Button("요청 보내기 (→방장)"))
        {
            testCount++;
            messenger.SendRequest(PhotonMessenger.DomainTest, $"{{\"test\":\"hello\",\"from\":{conn.LocalPlayerRef.PlayerId},\"n\":{testCount}}}");
        }

        GUI.enabled = conn.IsMaster;
        if (GUILayout.Button("방송 (방장만)"))
            messenger.BroadcastNotify(PhotonMessenger.DomainTest, "TEST_BROADCAST", $"{{\"n\":{++testCount}}}");
        if (GUILayout.Button("큰 메시지 20KB (방장만)"))
            messenger.BroadcastNotify(PhotonMessenger.DomainTest, "TEST_BIG", new string('A', 20000));
        if (GUILayout.Button("순서 테스트 50개 (방장만)"))
        {
            for (int i = 0; i < 50; i++)
                messenger.BroadcastNotify(PhotonMessenger.DomainTest, "TEST_SEQ", $"{{\"n\":{i}}}");
        }
        GUI.enabled = true;
        GUILayout.EndHorizontal();
    }

    // 방장이 받은 테스트 요청: 보낸 사람에게 알림으로 답해서 방장 → 참가자 방향도 확인한다
    private void OnTestRequest(PlayerRef sender, int domain, string json)
    {
        if (domain != PhotonMessenger.DomainTest) return;

        AddLog($"[테스트] 요청 받음 (보낸 사람 {sender.PlayerId}번): {Cut(json)}");
        PhotonConnection.Instance.Messenger.SendNotify(sender, PhotonMessenger.DomainTest, "TEST_ACK", json);
    }

    private void OnTestNotify(PlayerRef sender, int domain, string typeName, string json)
    {
        if (domain != PhotonMessenger.DomainTest) return;

        if (typeName == "TEST_SEQ")
        {
            // {"n":숫자}에서 숫자를 읽어, 0부터 하나씩 늘어나는지 본다
            int n = -1;
            int colon = json.IndexOf(':');
            if (colon >= 0) int.TryParse(json.Substring(colon + 1).TrimEnd('}'), out n);

            if (n == 0) { seqExpected = 0; seqOk = 0; seqBad = 0; }
            if (n == seqExpected) seqOk++; else seqBad++;
            seqExpected = n + 1;

            if (n == 49)
                AddLog($"[테스트] 순서 테스트 끝: 맞게 온 것 {seqOk}개, 어긋난 것 {seqBad}개 (재정렬한 도착 {PhotonConnection.Instance.Messenger.ReorderedCount}번)");
            return;
        }

        AddLog($"[테스트] 알림 받음 (보낸 사람 {sender.PlayerId}번) {typeName}, {json.Length}자: {Cut(json)}");
    }

    private static string Cut(string text) => text.Length <= 60 ? text : text.Substring(0, 60) + "...";

    private async void LeaveToLobby(PhotonConnection conn)
    {
        await conn.Disconnect();
        await conn.JoinLobby();
    }

    // 방 목록에 보일 이름: 만들 때 넣은 name 속성, 없으면 방 번호
    // 계정 요청을 하나씩 돌리고 결과 문장을 보여 준다. 입력한 비밀번호는 요청이 끝나면 지운다.
    private async void RunAccount(System.Func<System.Threading.Tasks.Task<AccountResult>> action)
    {
        accountBusy = true;
        accountMessage = "처리 중...";
        try
        {
            AccountResult result = await action();
            accountMessage = (result.Ok ? "성공" : "실패") + (string.IsNullOrEmpty(result.Message) ? "" : ": " + result.Message);
        }
        catch (System.Exception e)
        {
            accountMessage = "오류: " + e.Message;
        }
        finally
        {
            accountPassword = "";
            accountBusy = false;
        }
    }

    private static string DisplayName(SessionInfo info)
    {
        if (info.Properties != null && info.Properties.TryGetValue("name", out SessionProperty property) && property.IsString)
            return (string)property;
        return info.Name;
    }
}
#endif