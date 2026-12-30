using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Fusion;
using Fusion.Photon.Realtime;
using Fusion.Sockets;
using Photon.Realtime;
using UnityEngine;

/// <summary>
/// Photon Fusion(Shared 모드) 접속을 맡는 클래스.
/// 로비(방 목록 보기) → 방(Photon 세션) 만들기와 입장 → 나가기까지의 연결만 다룬다.
/// 게임 메시지를 주고받는 일은 아직 없다. (다음 단계)
///
/// 우리 구분과 Photon의 대응:
///   로비    = Photon의 세션 로비 (방 목록을 보는 곳, 세션이 아님)
///   방      = Photon 세션 하나. 대기방과 인게임이 같은 세션이다
///   방장    = Photon의 마스터 클라이언트 (처음엔 세션을 만든 사람, 나가면 들어온 순서대로 다음 사람)
/// </summary>
public class PhotonConnection : Singleton<PhotonConnection>, INetworkRunnerCallbacks
{
    // 지역은 코드에서 고정한다. (PhotonAppSettings는 저장소에 올리지 않아서 거기에 의존하지 않는다)
    public const string Region = "kr";

    // 이 값이 다른 빌드끼리는 서로의 방이 보이지 않는다. 통신 방식이 바뀌어 호환되지 않으면 올린다.
    // (옛 빌드의 방이 보이지 않게 해서, 응답 없는 옛 방에 들어가 헤매는 일을 막는다)
    // 6: v1.3.3 접속 규칙. 옛 빌드는 한 기기 로그인을 지키지 않아서 같은 방에 섞이지 않게 올렸다. (v1.3.3 작업 중에는 다시 올리지 않는다)
    // 7: v1.4.2. 고른 꾸미기를 방 사람들에게 보낸다
    public const string NetworkVersion = "7";

    // 화면(F2 창)에 보이는 코드 버전. 두 PC가 같은 파일로 빌드됐는지 확인하는 용도다. 이 파일들을 고칠 때마다 올린다.
    public const string CodeRevision = "11-3.9";

    // 한 방에 들어올 수 있는 사람(봇 제외)의 한계. NetworkProjectConfig의 Player Count와 같게 둔다.
    public const int MaxHumansLimit = 4;

    // 방 코드: 헷갈리는 글자(0, O, 1, I, L)를 뺀 31자에서 고른 무작위 8자리. (약 8천억 가지라서 겹칠 일이 사실상 없다)
    // Photon 세션 이름이 곧 방 코드다. 사람이 보는 방 이름은 방 속성(name)에 따로 둔다.
    public const int CodeLength = RoomCodeRules.CodeLength;
    private const string CodeAlphabet = RoomCodeRules.Alphabet; // 방 코드 규칙은 RoomCodeRules 한 곳에서 정한다

    public enum ConnectionState { Disconnected, JoiningLobby, InLobby, StartingSession, InSession }

    private enum StartResult { Ok, Failed, WrongRoom }

    private NetworkRunner runner;
    private List<SessionInfo> sessions = new List<SessionInfo>();
    private int lastMasterId = int.MinValue;

    // 방 열림 감시: 방장이 정한 값, 마지막으로 본 값, 다음 확인 시각, 다시 맞춘 횟수
    private bool? desiredRoomOpen;
    private bool? lastSeenRoomOpen;
    private float nextRoomOpenCheckTime;
    private int roomOpenFixCount;

    /// <summary>방장이 바뀌기 직전의 방장 번호. (바뀐 뒤 MasterChanged 때 "누가 나갔는지" 알려고)</summary>
    public int PreviousMasterId { get; private set; } = -1;
    private int rawLogged;   // 신뢰 데이터가 도착했다는 기록을 남긴 횟수 (방마다 처음 30개만)

    // 접속자 변화는 Fusion 콜백에 기대지 않고 ActivePlayers를 지켜봐서 알아낸다.
    // (Shared 모드에서는 OnPlayerJoined가 모든 사람에게 오지 않을 수 있다고 공식 문서와 샘플이 안내한다)
    private readonly HashSet<int> knownPlayers = new HashSet<int>();
    private readonly HashSet<int> nowPlayers = new HashSet<int>();
    private float nextPlayerCheckTime;

    public ConnectionState Current { get; private set; } = ConnectionState.Disconnected;

    /// <summary>Photon에 연결하지 못해 이 PC 안에서 혼자 하기로 전환된 상태. 타이틀 화면으로 돌아가면 풀려서 다시 온라인을 시도한다</summary>
    public bool OfflineMode { get; set; }

    /// <summary>
    /// 마지막으로 확인한 점검과 구버전 결과. 로비 연결 때 막혔으면 Photon에 연결하지 않았다. (로비 쪽이 이유에 맞게 혼자 하기로 안내한다)
    /// 로비에 연결할 때마다 다시 확인하고, 로비와 대기방에 있는 동안과 게임 시작 직전에도 다시 읽는다. (v1.3.2, RecheckMaintenanceAsync) 게임 안에서는 확인하지 않는다.
    /// </summary>
    public MaintenanceCheck Blocked { get; private set; } = MaintenanceCheck.Open;

    /// <summary>
    /// 마지막으로 읽은 내 경고와 제재 단계 (v1.3.3 11번, SanctionRules). 로비에 연결할 때, 로비와 대기방에서 점검을 다시 읽을 때, 방을 만들기 직전에 읽는다.
    /// 온라인 차단(4~7단계)이면 Blocked에 Banned로 남기고 점검처럼 혼자 하기로 보낸다. 방 생성 불가(0~3단계)는 방 만들기만 막는다. (PhotonLobbyBridge)
    /// 읽지 못하면 마지막 값을 그대로 쓴다.
    /// </summary>
    public SanctionState Sanction { get; private set; } = SanctionState.None;

    /// <summary>
    /// 개발용 (v1.3.3 11번): 점검 표시(on: true)를 무시하고 연결한다. F2 창에서 켠다. 에디터와 개발 빌드에서만 쓴다.
    /// 배포 직전에 서버를 닫아 둔 채(점검) 새 서버 함수를 확인하려고 둔다. 구버전과 온라인 차단은 무시하지 않는다.
    /// </summary>
    public bool IgnoreMaintenance { get; set; }

    /// <summary>개발용: 테스트 창에서 연결을 끈 뒤로는 자동으로 켜지 않는다</summary>
    public bool AutoStartDisabled { get; set; }

    /// <summary>개발용: 다음 로비 연결을 일부러 실패시킨다. 인터넷을 끊지 않고도 "연결 실패 → 혼자 하기 전환"을 확인하려는 것이다.</summary>
    public enum SimulatedFailure { None, Immediate, NoResponse }

    public SimulatedFailure Simulated { get; set; }

    /// <summary>로비에서 받은 방 목록 (로비에 있을 때만 갱신된다)</summary>
    public IReadOnlyList<SessionInfo> Sessions => sessions;

    /// <summary>방 안에서 메시지를 주고받는 쪽</summary>
    public PhotonMessenger Messenger { get; private set; }

    /// <summary>게임의 로비 화면을 Photon에 이어 주는 쪽</summary>
    public PhotonLobbyBridge LobbyBridge { get; private set; }

    /// <summary>게임 진행(주사위, 구매 등)을 Photon에 이어 주는 쪽. 로비 연결을 켜면 같이 켜진다</summary>
    public PhotonGameBridge GameBridge { get; private set; }

    /// <summary>이 PC의 사용자를 PlayFab에서 알아보는 쪽. Photon에 접속할 때 PlayFab 인증을 낸다</summary>
    public PlayFabIdentity Identity { get; private set; }

    /// <summary>내 프로필(닉네임 등)을 PlayFab에 저장하는 쪽</summary>
    public PlayFabProfile Profile { get; private set; }

    /// <summary>로그인은 한 기기에서만 (v1.3.3 접속 규칙 1). 다른 기기가 나중에 로그인하면 이 기기를 로그인 화면으로 보낸다</summary>
    public LoginDevice Device { get; private set; }

    /// <summary>내가 하던 게임 방을 계정에 기억하는 쪽 (v1.3.3 접속 규칙 2). 다른 기기에서도 이어하기가 보이고, 그 게임이 끝나기 전에는 다른 게임에 못 들어간다</summary>
    public PlayingRoom Playing { get; private set; }

    /// <summary>업적 진행도를 계정(PlayFab 플레이어 데이터)에 저장하고 불러오는 쪽 (v1.4.1 8번). 게임 결과 창이 한 판을 알린다</summary>
    public AchievementService Achievements { get; private set; }

    /// <summary>친구와 차단 목록 (v1.4.1 9번). 계정(PlayFab 플레이어 데이터)에 저장하고, 이 기기에도 남겨 둔다 (v1.4.2 3번)</summary>
    public FriendService Friends { get; private set; }

    /// <summary>풀네임이나 계정 번호로 사람을 찾고, 정확한 풀네임을 묻는 쪽 (v1.4.2 3번)</summary>
    public FriendRemote People { get; private set; }

    /// <summary>내가 고른 꾸미기 (v1.4.2 5번). 계정(PlayFab 플레이어 데이터)에 저장하고, 이 기기에도 남겨 둔다</summary>
    public CosmeticService Cosmetics { get; private set; }

    /// <summary>로비에 연결한 뒤 방 목록을 한 번이라도 받았는지. (목록에 방이 없는 것과 아직 목록을 못 받은 것을 구분한다)</summary>
    public bool SessionsReceived { get; private set; }

    /// <summary>방 안의 사람을 연결 번호와 게임 번호로 나눠 기억하는 곳. 방장 PC가 쓰고, 끊겼다 돌아온 사람을 같은 자리에 붙인다</summary>
    public PlayerRegistry Registry { get; } = new PlayerRegistry();

    /// <summary>
    /// 그 연결의 계정(PlayFab ID). Photon이 PlayFab에 확인한 값이라 위조할 수 없다. (Shared 모드에서는 누구나 읽을 수 있다)
    /// 아직 모르면 null.
    /// </summary>
    public string GetUserId(PlayerRef player)
    {
        try { return runner != null ? runner.GetPlayerUserId(player) : null; }
        catch (Exception) { return null; }
    }

    /// <summary>
    /// 연결돼 있던 중에(로비나 방 안에서) 우리가 끊지 않았는데 끊겼을 때 불린다. 알려 주는 값은 끊기기 직전의 상태다.
    /// 접속을 시도하다 실패한 경우에는 불리지 않는다. (그건 접속 함수가 실패로 돌려준다)
    /// </summary>
    public event Action<ConnectionState, ShutdownReason> ConnectionLost;

    public event Action StateChanged;
    public event Action SessionsChanged;
    public event Action PlayersChanged;
    public event Action MasterChanged;
    public event Action<string> LogAdded;

    protected override void OnAwake()
    {
        Messenger = new PhotonMessenger(this);
        LobbyBridge = new PhotonLobbyBridge(this);
        GameBridge = new PhotonGameBridge(this);
        Identity = new PlayFabIdentity(Add);
        Profile = new PlayFabProfile(Identity, Add);
        Device = new LoginDevice(Identity, Add);
        Playing = new PlayingRoom(Identity, Add);
        Achievements = new AchievementService(Identity, Add);
        Achievements.Unlocked += AchievementToast.Show; // 달성하면 토스트 (v1.4.1 8번)
        People = new FriendRemote(Identity);
        Friends = new FriendService(() => Identity.PlayFabId, new PrefsFriendStore(), People, Add); // 계정이 바뀌면 그 계정의 목록을 알아서 다시 읽는다
        Cosmetics = new CosmeticService(() => Identity.PlayFabId, new PrefsFriendStore(), new CosmeticService.PlayFabRemote(Identity), Add);
        ChatService.HideRule = message => Friends.IsBlocked(message.AccountId); // 차단한 사람의 채팅은 숨긴다 (v1.4.1 9-2)
        Friends.Changed += ChatService.RefreshHidden;
        Identity.SaveBeforeMove = async () => await Friends.SaveNowAsync() && await Achievements.SaveNowAsync() && await Cosmetics.SaveNowAsync(); // 이메일을 바꾸기 전에 아직 못 쓴 것을 쓴다

        // 다른 계정으로 바뀌면(이메일로 로그인 등) 이전 계정의 닉네임과 전적을 비우고, 이전 계정으로 맺은 Photon 연결을 끊는다.
        // 다음 접속 때 새 계정의 PlayFab 인증으로 다시 연결한다. 새 계정에는 이 기기를 다시 기록해야 해서 새 로그인으로 본다.
        Identity.AccountChanged += () =>
        {
            Profile.ResetForAccountChange();
            Device.NewLogin();
            Playing.NewLogin();
            Achievements.NewLogin(); // 이전 계정의 진행도가 남지 않게. 다음 로비 연결 때 새 계정의 값을 읽는다
            Friends.NewLogin();
            Cosmetics.NewLogin();
            Sanction = SanctionState.None; // 이전 계정의 제재가 남지 않게. 다음 로비 연결 때 새 계정의 값을 읽는다
            _ = Disconnect();
        };

        // 다른 기기가 같은 계정으로 나중에 로그인했다. 로비, 대기방, 게임 어디에 있든 연결을 끊고 로그인 화면으로 간다.
        Device.DisplacedDetected += LobbyBridge.LeaveForOtherDevice;

        // 전적은 호스트가 관리한다 (v1.3.3). 이 PC의 호스트가 게임을 끝내면 참가자 모두의 결과를 서버 함수에 보고한다.
        HostGameService.GameEnded += (state, host) => GameReport.OnHostGameEnded(state, host, Add);
    }

    // ───────────── 상태 조회 ─────────────

    /// <summary>Photon AppId가 들어 있는지 (Fusion Hub에서 입력)</summary>
    // Fusion 앱의 AppId. PlayFab에서 Photon용 토큰을 받을 때 어느 앱에 들어갈지 알려 주는 값이다
    private string AppIdFusion => PhotonAppSettings.Global.AppSettings.AppIdFusion;

    public bool HasAppId =>
        PhotonAppSettings.TryGetGlobal(out PhotonAppSettings global) && !string.IsNullOrEmpty(global.AppSettings.AppIdFusion);

    public bool IsInSession => runner != null && runner.IsRunning && Current == ConnectionState.InSession;

    /// <summary>내가 방장(마스터 클라이언트)인지</summary>
    public bool IsMaster => IsInSession && runner.IsSharedModeMasterClient;

    public PlayerRef LocalPlayerRef => runner != null ? runner.LocalPlayer : default(PlayerRef);

    public PlayerRef MasterPlayerRef => IsInSession ? runner.GetMasterClient() : default(PlayerRef);

    /// <summary>방에 접속해 있는 사람들 (봇은 Photon에 접속한 게 아니라서 들어 있지 않다)</summary>
    public IEnumerable<PlayerRef> Players => runner != null ? runner.ActivePlayers : Enumerable.Empty<PlayerRef>();

    /// <summary>Photon이 세는 지금 방의 접속자 수. 목록(Players)과 다르면 Fusion 쪽 갱신이 늦은 것이다</summary>
    public int RoomPlayerCount
    {
        get
        {
            if (!IsInSession) return 0;
            SessionInfo info = runner.SessionInfo;
            return info != null && info.IsValid ? info.PlayerCount : 0;
        }
    }

    /// <summary>지금 들어 있는 방의 코드 (8자리). 방 안에 없으면 빈 문자열</summary>
    public string RoomCode => SessionName;

    /// <summary>새 방 코드를 만든다.</summary>
    public static string NewRoomCode()
    {
        var chars = new char[CodeLength];
        for (int i = 0; i < CodeLength; i++)
            chars[i] = CodeAlphabet[UnityEngine.Random.Range(0, CodeAlphabet.Length)];
        return new string(chars);
    }

    /// <summary>사람이 입력한 코드를 정리한다. (공백과 하이픈을 빼고 대문자로)</summary>
    public static string NormalizeCode(string input)
    {
        return RoomCodeRules.Normalize(input);
    }

    /// <summary>화면에 보일 모양: ABCD-EFGH</summary>
    public static string FormatCode(string code)
    {
        return !string.IsNullOrEmpty(code) && code.Length == CodeLength ? code.Substring(0, 4) + "-" + code.Substring(4) : code;
    }

    /// <summary>번호로 접속자의 연결을 찾는다. 목록에 없으면 번호만 가진 연결을 만든다.</summary>
    public PlayerRef FindPlayerRef(int playerId)
    {
        if (runner != null)
        {
            foreach (PlayerRef player in runner.ActivePlayers)
                if (player.PlayerId == playerId) return player;
        }
        return PlayerRef.FromIndex(playerId); // FromIndex(n)의 PlayerId는 n이다 (실행해서 확인함)
    }

    /// <summary>접속자 목록(ActivePlayers)에 이 번호의 사람이 이미 올라 있는지</summary>
    public bool IsPlayerPresent(int playerId)
    {
        if (runner == null) return false;

        foreach (PlayerRef player in runner.ActivePlayers)
            if (player.PlayerId == playerId) return true;
        return false;
    }

    public string SessionName
    {
        get
        {
            if (!IsInSession) return "";
            SessionInfo info = runner.SessionInfo;
            return info != null && info.IsValid ? info.Name : "";
        }
    }

    // ───────────── 로비 ─────────────

    /// <summary>로비에 들어가 방 목록을 받기 시작한다. 이미 연결돼 있으면 끊고 새로 시작한다.</summary>
    public async Task<bool> JoinLobby()
    {
        Blocked = MaintenanceCheck.Open; // 지난번 결과가 남지 않게, 확인하기 전에는 막지 않은 것으로 둔다
        if (!CheckReady()) return false;

        if (Simulated != SimulatedFailure.None)
        {
            SetState(ConnectionState.JoiningLobby);
            Add($"[개발용] 연결 실패를 흉내 냅니다 ({(Simulated == SimulatedFailure.Immediate ? "바로 실패" : "응답 없음")})");

            if (Simulated == SimulatedFailure.NoResponse)
            {
                // 응답이 없는 상황: 연결되기를 기다리던 쪽이 포기하고 연결을 끊을 때까지 그대로 둔다 (최대 30초)
                float until = Time.unscaledTime + 30f;
                while (Current == ConnectionState.JoiningLobby && Time.unscaledTime < until) await Task.Yield();
            }

            if (Current == ConnectionState.JoiningLobby) SetState(ConnectionState.Disconnected);
            return false;
        }

        SetState(ConnectionState.JoiningLobby);
        Add($"로비 입장 시도 (지역 {Region})");

        // 점검과 구버전 (v1.3.1): PlayFab에 로그인한 뒤(CallAsync가 로그인한다), Photon에 연결하기 전에 확인한다. 막히면 연결하지 않는다
        Blocked = await CheckMaintenanceAsync();
        if (Blocked.IsBlocked)
        {
            Add(Blocked.Block == MaintenanceBlock.Outdated
                ? $"구버전이라 Photon에 연결하지 않습니다 (내 네트워크 버전 {NetworkVersion})"
                : $"서버 점검 중이라 Photon에 연결하지 않습니다 (끝나는 시각 {(Blocked.EndTime.HasValue ? Blocked.EndTime.Value.ToString("o") : "없음")})");
            await Disconnect(); // 이미 연결돼 있던 것이 있으면 정리한다 (다른 실패와 같게)
            return false;
        }

        // 경고와 제재 단계 (v1.3.3 11번): 온라인 차단(4~7단계) 중이면 점검처럼 연결하지 않는다. (방 생성 불가는 방을 만들 때 막는다)
        Blocked = await CheckSanctionAsync();
        if (Blocked.IsBlocked)
        {
            Add($"온라인 차단 중이라 Photon에 연결하지 않습니다 ({Sanction.Level}단계, 끝나는 시각 {Blocked.EndTime?.ToString("o")})");
            await Disconnect();
            return false;
        }

        // 접속 규칙 1 (v1.3.3): 로그인은 한 기기에서만. 이번 로그인에서 처음이면 이 기기를 계정에 기록하고, 이미 기록했으면 아직 이 기기인지 확인한다.
        // 다른 기기에 밀려났으면 연결하지 않는다. (로그인 화면으로 보내는 일은 Device.DisplacedDetected가 한다)
        if (!await Device.ClaimOrVerifyAsync())
        {
            Add("다른 기기에서 같은 계정으로 로그인해서 Photon에 연결하지 않습니다");
            await Disconnect();
            return false;
        }

        // 접속 규칙 2 (v1.3.3): 내가 하던 게임 방을 계정에서 읽는다. 방 목록의 "이어하기"와 다른 게임 막기가 이 값을 본다.
        // 방 목록보다 먼저 읽어야 첫 목록부터 이어하기가 보인다. 읽지 못하면 지금 값을 그대로 쓴다.
        await Playing.LoadAsync();

        // 업적 진행도(v1.4.1 8번)를 계정에서 읽는다. 읽지 못해도 접속은 계속한다. (게임 결과 창이 뜰 때 한 번 더 읽어 본다)
        await Achievements.LoadAsync();

        // 친구와 차단 목록(v1.4.2 3번)을 계정에서 읽는다. 다 읽기 전에는 이 기기에 남겨 둔 목록을 쓰므로 기다리지 않는다
        _ = Friends.LoadAsync();

        // 고른 꾸미기(v1.4.2 5번)도 같은 방식이다
        _ = Cosmetics.LoadAsync();

        // Photon은 PlayFab 인증을 요구한다. PlayFab에서 Photon용 토큰을 받아 오고, 못 받으면 연결하지 않는다.
        // (연결하지 못하면 로비 쪽이 혼자 하기로 전환한다)
        AuthenticationValues auth = await Identity.CreatePhotonAuthAsync(AppIdFusion);
        if (auth == null)
        {
            Add("PlayFab 인증을 받지 못해 Photon에 연결하지 않습니다");
            ErrorLog.Connection("PlayFab 인증 실패", Identity.LastError);
            await Disconnect();
            return false;
        }

        await ResetRunner();

        StartGameResult result;
        try
        {
            result = await runner.JoinSessionLobby(SessionLobby.Shared, null, auth, BuildAppSettings());
        }
        catch (Exception e)
        {
            Add("로비 입장 오류: " + e.Message);
            ErrorLog.Connection("로비 입장 실패", e.Message);
            await Disconnect();
            return false;
        }

        if (!result.Ok)
        {
            Add($"로비 입장 실패: {result.ShutdownReason} {result.ErrorMessage}");
            ErrorLog.Connection("로비 입장 실패", $"{result.ShutdownReason} {result.ErrorMessage}");
            await Disconnect();
            return false;
        }

        SetState(ConnectionState.InLobby);
        Add("로비 입장 완료. 방 목록을 기다립니다");
        return true;
    }

    // ───────────── 방 ─────────────

    /// <summary>
    /// 방을 만든다. 방 코드(8자리)가 곧 Photon 세션 이름이고, 사람이 보는 이름은 방 속성(name)에 넣는다.
    /// (Shared 모드는 같은 이름의 방이 있으면 새로 만들지 않고 들어가 버려서, 목록에 이미 있는 코드는 피한다)
    /// </summary>
    /// <param name="displayName">방 목록에 보일 이름. 비우면 방 코드를 쓴다</param>
    /// <param name="maxHumans">방에 들어올 수 있는 최대 사람 수 (봇 제외)</param>
    /// <param name="extraProperties">방 목록에 함께 보일 속성. Photon은 방 목록(로비)에 방을 만들 때 정한 속성 이름만 보여 주므로,
    /// 나중에 갱신할 속성(방장 이름, 인원 등)도 여기서 미리 이름을 정해 두어야 한다.</param>
    public async Task<bool> CreateRoom(string displayName, int maxHumans, Dictionary<string, SessionProperty> extraProperties = null)
    {
        maxHumans = Math.Max(1, Math.Min(maxHumans, MaxHumansLimit));

        string code = NewRoomCode();
        for (int i = 0; i < 5 && sessions.Any(session => session.Name == code); i++)
            code = NewRoomCode();

        var properties = new Dictionary<string, SessionProperty>
        {
            ["name"] = string.IsNullOrWhiteSpace(displayName) ? FormatCode(code) : displayName,
            ["state"] = "waiting",
        };
        if (extraProperties != null)
            foreach (KeyValuePair<string, SessionProperty> pair in extraProperties)
                properties[pair.Key] = pair.Value;

        return await StartSession(code, maxHumans, properties, expectExisting: false, visible: true) == StartResult.Ok;
    }

    /// <summary>방 목록에서 고른 방에 들어간다.</summary>
    public async Task<bool> JoinRoom(string sessionName)
    {
        SessionInfo found = sessions.FirstOrDefault(s => s.Name == sessionName);
        if (found == null)
        {
            Add("방 목록에 없는 방입니다: " + sessionName);
            return false;
        }
        if (!found.IsOpen || found.PlayerCount >= found.MaxPlayers)
        {
            Add("들어갈 수 없는 방입니다 (닫혔거나 가득 참)");
            return false;
        }

        return await StartSession(sessionName, null, null, expectExisting: true, visible: true) == StartResult.Ok;
    }

    /// <summary>
    /// 방 코드로 들어간다. 방 목록에 없는 방(보이지 않는 방)도 코드를 알면 들어갈 수 있다.
    /// 없는 코드면 Shared 모드가 빈 방을 새로 만들어 버리는데, 그 방은 보이지 않게 만들고 바로 나온다.
    /// </summary>
    /// <summary>마지막 JoinRoomByCode가 "그 코드의 방이 없어서" 실패했는지. (연결이 안 돼서 실패한 것과 구분한다)</summary>
    public bool LastJoinRoomMissing { get; private set; }

    public async Task<bool> JoinRoomByCode(string input)
    {
        LastJoinRoomMissing = false;
        string code = NormalizeCode(input);
        if (code.Length != CodeLength)
        {
            Add($"방 코드는 {CodeLength}자리입니다");
            return false;
        }

        SessionInfo found = sessions.FirstOrDefault(s => s.Name == code);
        if (found != null && (!found.IsOpen || found.PlayerCount >= found.MaxPlayers))
        {
            Add("들어갈 수 없는 방입니다 (닫혔거나 가득 참)");
            return false;
        }

        StartResult result = await StartSession(code, null, null, expectExisting: true, visible: found != null);
        if (result == StartResult.WrongRoom)
        {
            LastJoinRoomMissing = true;
            Add("그 코드의 방이 없습니다");
        }
        return result == StartResult.Ok;
    }

    private async Task<StartResult> StartSession(string sessionName, int? maxHumans, Dictionary<string, SessionProperty> properties, bool expectExisting, bool visible)
    {
        if (!CheckReady()) return StartResult.Failed;
        if (Current == ConnectionState.StartingSession || Current == ConnectionState.InSession)
        {
            Add("이미 방에 들어가는 중이거나 방 안에 있습니다");
            return StartResult.Failed;
        }

        if (runner == null) await ResetRunner();

        PhotonRunnerSetup.Prepare(runner, out INetworkSceneManager sceneManager, out INetworkObjectProvider objectProvider);

        SetState(ConnectionState.StartingSession);
        Add($"{(expectExisting ? "방 입장" : "방 만들기")} 시도: {FormatCode(sessionName)}");

        // 방에 들어갈 때도 PlayFab 인증을 새로 받아서 낸다. (Photon 토큰은 접속마다 새로 받는다)
        AuthenticationValues auth = await Identity.CreatePhotonAuthAsync(AppIdFusion);
        if (auth == null)
        {
            Add("PlayFab 인증을 받지 못해 방에 들어가지 못했습니다");
            ErrorLog.Connection("PlayFab 인증 실패", Identity.LastError);
            await Disconnect();
            return StartResult.Failed;
        }

        var args = new StartGameArgs
        {
            AuthValues = auth,
            GameMode = GameMode.Shared,
            SessionName = sessionName,
            PlayerCount = maxHumans,
            IsOpen = true,
            IsVisible = visible,
            SessionProperties = properties,
            CustomPhotonAppSettings = BuildAppSettings(),
            SceneManager = sceneManager,
            ObjectProvider = objectProvider,
        };

        StartGameResult result;
        try
        {
            result = await runner.StartGame(args);
        }
        catch (Exception e)
        {
            Add("방 시작 오류: " + e.Message);
            ErrorLog.Connection("방 시작 실패", e.Message);
            await Disconnect();
            return StartResult.Failed;
        }

        if (!result.Ok)
        {
            Add($"방 시작 실패: {result.ShutdownReason} {result.ErrorMessage}");
            // 닫혔거나 가득 찼거나 사라진 방은 흔히 있는 일이라 모으지 않는다
            string reason = result.ShutdownReason.ToString();
            if (reason != "GameClosed" && reason != "GameIsFull" && reason != "GameNotFound")
                ErrorLog.Connection("방 시작 실패", $"{reason} {result.ErrorMessage}");
            await Disconnect();
            return StartResult.Failed;
        }

        lastMasterId = runner.GetMasterClient().PlayerId;
        RefreshKnownPlayers(announce: false);
        SetState(ConnectionState.InSession);
        Add($"방 안에 들어왔습니다: 코드 {FormatCode(runner.SessionInfo.Name)} (나 {runner.LocalPlayer.PlayerId}번, 방장 {lastMasterId}번, 코드 버전 {CodeRevision})");

        // 들어가려던 방이 없었으면(코드가 틀렸거나 그 사이에 사라짐) 방금 새로 만들어진 방이다.
        // 그 방은 내가 방장이고 우리가 넣는 방 속성(state)이 없어서 알아볼 수 있다. 둘 다 맞을 때만 나가서, 정상 입장은 건드리지 않는다.
        if (expectExisting && IsEmptyNewRoom())
        {
            Add("들어가려던 방이 없어서 나갑니다 (코드가 틀렸거나 방이 사라짐)");
            await Disconnect();
            return StartResult.WrongRoom;
        }

        PlayersChanged?.Invoke();
        MasterChanged?.Invoke();
        return StartResult.Ok;
    }

    // 우리가 만든 방이면 항상 들어 있는 방 속성(state)이 없고, 내가 방장이면 방금 새로 만들어진 방이다
    private bool IsEmptyNewRoom()
    {
        SessionInfo info = runner.SessionInfo;
        bool hasOurProperties = info != null && info.Properties != null && info.Properties.ContainsKey("state");
        return runner.IsSharedModeMasterClient && !hasOurProperties;
    }

    /// <summary>
    /// PlayFab Title Data의 점검 표시를 읽어 온라인을 막을지 정한다. (판단은 MaintenanceRules)
    /// 읽지 못하면(키가 없음, 응답 없음) 막지 않는다. PlayFab 로그인이 안 되면 다음 단계(Photon 인증)에서 지금처럼 연결 실패가 된다.
    /// </summary>
    private async Task<MaintenanceCheck> CheckMaintenanceAsync()
    {
        // 점검 표시와 게임 안 업데이트 값(GameLive, v1.4.1 6번)을 한 번에 읽는다
        PlayFabRest.Result result = await Identity.CallAsync("/Client/GetTitleData", new { Keys = new[] { MaintenanceRules.TitleDataKey, GameLiveRules.TitleDataKey } });
        if (!result.Ok)
        {
            Add($"점검 표시를 읽지 못해 평소처럼 연결합니다 ({result.ErrorCode})");
            return MaintenanceCheck.Open;
        }

        LoadGameLive((string)result.Data?["Data"]?[GameLiveRules.TitleDataKey]);

        string json = (string)result.Data?["Data"]?[MaintenanceRules.TitleDataKey];
        MaintenanceCheck check = MaintenanceRules.Evaluate(json, MaintenanceRules.ParseNetworkVersion(NetworkVersion));

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // 개발용 점검 무시 (v1.3.3 11번). 점검만 무시하고 구버전은 그대로 막는다 (옛 빌드로 새 서버 함수를 부르지 않게)
        if (IgnoreMaintenance && check.Block == MaintenanceBlock.Maintenance)
        {
            Add("[개발용] 점검 중이지만 점검 무시가 켜져 있어 연결합니다");
            return MaintenanceCheck.Open;
        }
#endif
        return check;
    }

    /// <summary>
    /// 게임 안 업데이트로 받은 값 (공지, 봇과 순위 보정 숫자). 읽지 못했으면 마지막으로 읽은 값, 한 번도 못 읽었으면 빈 값(기본값)이다. (v1.4.1 6번)
    /// </summary>
    public GameLiveData Live { get; private set; } = GameLiveData.Empty;

    private string lastLiveJson; // 같은 값이면 다시 걸지 않는다

    // 키가 없으면 빈 값이라, Title Data에서 키를 지우면 기본값으로 돌아간다
    private void LoadGameLive(string json)
    {
        json = json ?? "";
        if (json == lastLiveJson) return;

        lastLiveJson = json;
        Live = GameLiveRules.Parse(json);
        GameLiveRules.Apply(Live);
        Add(json.Length == 0
            ? "게임 안 업데이트 값 없음 (기본값)"
            : $"게임 안 업데이트 값 적용 (공지 {Live.NoticeId}, 점수 {Live.Balance.Count}개, 봇 성향 {Live.Bot.Count}종, 음성 {(Live.VoiceOff ? "꺼짐" : "켜짐")})");
    }

    /// <summary>
    /// 내 경고와 제재 단계를 PlayFab 읽기 전용 데이터에서 다시 읽는다 (v1.3.3 11번). 온라인 차단 중이면 막힌 결과(Banned)를 돌려준다.
    /// 방을 만들기 직전에도 부른다(PhotonLobbyBridge). 단계는 판이 확정될 때 서버가 바꿔서, 로비에 들어온 뒤에 바뀌었을 수 있다.
    /// 읽지 못하면 마지막으로 읽은 값으로 판단한다. (한 번도 못 읽었으면 막지 않는다)
    /// </summary>
    public async Task<MaintenanceCheck> CheckSanctionAsync()
    {
        PlayFabRest.Result result = await Identity.CallAsync("/Client/GetUserReadOnlyData", new { Keys = new[] { SanctionRules.UserDataKey } });
        if (result.Ok)
        {
            string json = (string)result.Data?["Data"]?[SanctionRules.UserDataKey]?["Value"];
            SanctionState read = SanctionRules.Parse(json);
            if (read.Level != Sanction.Level || read.Until != Sanction.Until)
                Add(read.Level < 0 ? "경고 단계 없음" : $"경고 단계 {read.Level}, 제재 끝 {(read.Until.HasValue ? read.Until.Value.ToLocalTime().ToString("MM/dd HH:mm") : "없음")}");
            Sanction = read;
        }
        else
        {
            Add($"경고 단계를 읽지 못해 마지막 값으로 판단합니다 ({result.ErrorCode})");
        }

        return Sanction.IsOnlineBanned(DateTimeOffset.UtcNow)
            ? new MaintenanceCheck { Block = MaintenanceBlock.Banned, EndTime = Sanction.Until }
            : MaintenanceCheck.Open;
    }

    /// <summary>
    /// 로비와 대기방에 있는 동안, 그리고 방장이 게임을 시작하기 직전에 점검 표시를 다시 읽는다. (v1.3.2)
    /// 막혔으면 Blocked에도 남긴다. (혼자 하기로 바뀐 뒤 로비 헤더의 "오프라인 (점검 중)" 사유가 이 값을 본다)
    /// 읽지 못하면 로비 연결 때와 같이 막지 않은 것으로 본다.
    /// </summary>
    public async Task<MaintenanceCheck> RecheckMaintenanceAsync()
    {
        MaintenanceCheck check = await CheckMaintenanceAsync();
        if (!check.IsBlocked) check = await CheckSanctionAsync(); // 온라인 차단도 같이 본다 (v1.3.3 11번). 판이 확정되며 로비에 있는 동안 걸릴 수 있다
        if (check.IsBlocked) Blocked = check;
        return check;
    }

    /// <summary>방에서 나가 연결을 끊는다. (로비로 돌아가려면 이어서 JoinLobby를 부른다)</summary>
    public async Task Disconnect()
    {
        await ResetRunner(createNew: false);
        sessions.Clear();
        SessionsReceived = false;
        SetState(ConnectionState.Disconnected);
        SessionsChanged?.Invoke();
        PlayersChanged?.Invoke();
    }

    /// <summary>방을 닫으면 새로 들어올 수 없다. (게임이 시작되면 닫는다) 사람 수 제한과는 별개다.</summary>
    /// <param name="force">true면 지금 값이 같아 보여도 다시 설정한다. (방장이 바뀐 직후, 이전 방장의 변경이 반영됐는지 알 수 없을 때)</param>
    public bool SetRoomOpen(bool open, bool force = false)
    {
        if (!IsInSession) return false;

        SessionInfo info = runner.SessionInfo;
        if (info == null || !info.IsValid) return false;

        desiredRoomOpen = open; // 방장이 정한 값. 감시가 이 값과 실제 값이 다르면 다시 맞춘다

        if (!force && info.IsOpen == open) return true; // 바뀌는 게 없으면 로그도 남기지 않는다

        info.IsOpen = open;
        Add((open ? "방을 열었습니다" : "방을 닫았습니다 (새로 들어올 수 없음)") + $" (설정 직후 값 {info.IsOpen})");
        return true;
    }

    /// <summary>신뢰 데이터 하나를 한 사람에게 보낸다. (메시지 전송은 PhotonMessenger가 이 함수를 쓴다)</summary>
    public void SendReliable(PlayerRef target, ReliableKey key, byte[] data)
    {
        if (!IsInSession) throw new InvalidOperationException("방 안에 있지 않습니다");
        runner.SendReliableDataToPlayer(target, key, data);
    }

    /// <summary>접속 로그에 한 줄을 남긴다. (콘솔과 테스트 창에 보인다)</summary>
    public void WriteLog(string message) => Add(message);

    /// <summary>방 속성(이름, 상태 등)을 바꾼다. 방 목록에 보이는 값이다.</summary>
    public bool UpdateRoomProperties(Dictionary<string, SessionProperty> properties)
    {
        if (!IsInSession) return false;

        SessionInfo info = runner.SessionInfo;
        return info != null && info.IsValid && info.UpdateCustomProperties(properties);
    }

    // ───────────── 내부 ─────────────

    private bool CheckReady()
    {
        if (HasAppId) return true;

        Add("Photon AppId가 없습니다. Fusion Hub(Tools > Fusion > Realtime Settings)에서 AppId를 입력하세요");
        return false;
    }

    // 지역과 버전을 코드에서 정한 Photon 설정을 만든다
    private FusionAppSettings BuildAppSettings()
    {
        FusionAppSettings settings = PhotonAppSettings.Global.AppSettings.GetCopy();
        settings.UseNameServer = true;
        settings.AppVersion = NetworkVersion;
        settings.FixedRegion = Region;
        return settings;
    }

    // 이전 러너를 끝내고(있다면) 새 러너를 만든다
    private async Task ResetRunner(bool createNew = true)
    {
        if (runner != null)
        {
            NetworkRunner old = runner;
            runner = null;

            old.RemoveCallbacks(this); // 우리가 일부러 끝내는 거라 콜백으로 상태를 흔들지 않게 한다
            try { await old.Shutdown(); }
            catch (Exception e) { Add("연결 종료 중 오류: " + e.Message); }
        }

        lastMasterId = int.MinValue;
        desiredRoomOpen = null;
        lastSeenRoomOpen = null;
        roomOpenFixCount = 0;
        rawLogged = 0;
        knownPlayers.Clear();
        Messenger?.Reset();
        if (!createNew) return;

        // 러너는 루트 오브젝트여야 한다. (Fusion이 DontDestroyOnLoad를 부르는데, 다른 오브젝트의 자식이면 경고가 나고 적용되지 않는다)
        var go = new GameObject("NetworkRunner");
        DontDestroyOnLoad(go);

        runner = go.AddComponent<NetworkRunner>();
        runner.ProvideInput = false;  // 우리 게임은 Fusion 입력을 쓰지 않는다
        runner.AddCallbacks(this);
        sessions.Clear();
        SessionsReceived = false;
    }

    private void SetState(ConnectionState state)
    {
        if (Current == state) return;
        Current = state;
        StateChanged?.Invoke();
    }

    private void Add(string message)
    {
        Debug.Log("[Photon] " + message);
        LogAdded?.Invoke(message);
    }

    // 방장과 접속자가 바뀌었는지 지켜본다.
    // Photon이 방장을 바꿀 때 따로 알려 주는 콜백이 없고, 접속자 콜백도 모든 사람에게 오지 않을 수 있어서 직접 확인한다.
    // 방이 열려 있는지 1초마다 확인한다. 값이 바뀌면 로그로 남기고, 방장이 정한 값과 다르면(누가 닫았거나 반영이 안 된 경우) 다시 맞춘다.
    // (게임 중에 방이 닫혀 있으면 끊겼다 돌아오는 사람이 "Game closed"로 못 들어온다)
    private void WatchRoomOpen()
    {
        if (Time.unscaledTime < nextRoomOpenCheckTime) return;
        nextRoomOpenCheckTime = Time.unscaledTime + 1f;

        SessionInfo info = runner.SessionInfo;
        if (info == null || !info.IsValid) return;

        bool now = info.IsOpen;
        if (lastSeenRoomOpen != now)
        {
            lastSeenRoomOpen = now;
            Add($"[방 상태] 열림 {now}");
        }

        if (IsMaster && desiredRoomOpen.HasValue && now != desiredRoomOpen.Value)
        {
            roomOpenFixCount++;
            if (roomOpenFixCount <= 5) Add($"방 열림({now})이 정해 둔 값({desiredRoomOpen.Value})과 다릅니다. 다시 맞춥니다 ({roomOpenFixCount}번째)");
            info.IsOpen = desiredRoomOpen.Value;
        }
    }

    private void Update()
    {
        ErrorLog.Tick(Identity); // 모아 둔 오류 보내기 (v1.4.1 4번). 다른 처리에서 예외가 나도 보내지도록 맨 앞에 둔다

        LobbyBridge.Tick(); // 방 안이 아닐 때도 돈다 (로비 연결이 끊겨 있으면 스스로 다시 연결한다)

        // 온라인으로 있는 동안(로비, 대기방, 게임) 다른 기기가 같은 계정으로 로그인했는지 몇십 초마다 확인한다 (v1.3.3 접속 규칙 1)
        if (LobbyBridge.IsActive && !OfflineMode && Current != ConnectionState.Disconnected) Device.Tick();

        if (!IsInSession) return;

        Messenger.Tick();
        GameBridge.Tick();
        WatchRoomOpen();

        int masterId = runner.GetMasterClient().PlayerId;
        if (masterId != lastMasterId)
        {
            PreviousMasterId = lastMasterId;
            lastMasterId = masterId;
            Add($"방장이 바뀌었습니다: {masterId}번 {(runner.IsSharedModeMasterClient ? "(나)" : "")}");
            MasterChanged?.Invoke();
        }

        // 접속자 목록은 0.2초마다 확인한다
        if (Time.unscaledTime >= nextPlayerCheckTime)
        {
            nextPlayerCheckTime = Time.unscaledTime + 0.2f;
            RefreshKnownPlayers(announce: true);
        }
    }

    // 지금 접속자를 알고 있던 목록과 비교해서 바뀌었으면 알린다
    private void RefreshKnownPlayers(bool announce)
    {
        nowPlayers.Clear();
        foreach (PlayerRef player in runner.ActivePlayers)
            nowPlayers.Add(player.PlayerId);

        if (nowPlayers.SetEquals(knownPlayers)) return;

        if (announce)
        {
            foreach (int id in nowPlayers)
                if (!knownPlayers.Contains(id)) Add($"{id}번이 들어왔습니다");
            foreach (int id in knownPlayers)
            {
                if (nowPlayers.Contains(id)) continue;
                Add($"{id}번이 나갔습니다");
                Messenger.OnPlayerLeft(id); // 나간 것이 확인된 사람의 번호 기록만 지운다
            }
            Add($"현재 접속자 {nowPlayers.Count}명 (Photon 집계 {RoomPlayerCount}명)");
        }

        knownPlayers.Clear();
        knownPlayers.UnionWith(nowPlayers);
        PlayersChanged?.Invoke();
    }

    // ───────────── Fusion 콜백 ─────────────

    public void OnPlayerJoined(NetworkRunner r, PlayerRef player)
    {
        if (r != runner) return;
        Add($"[콜백] OnPlayerJoined {player.PlayerId}번"); // 이 콜백이 오는지 확인하려고 남긴 진단 로그. 접속자 변화 알림은 Update의 확인이 한다
    }

    public void OnPlayerLeft(NetworkRunner r, PlayerRef player)
    {
        if (r != runner) return;
        Add($"[콜백] OnPlayerLeft {player.PlayerId}번");
    }

    public void OnSessionListUpdated(NetworkRunner r, List<SessionInfo> sessionList)
    {
        if (r != runner) return;
        sessions = new List<SessionInfo>(sessionList);
        SessionsReceived = true;
        Add($"방 목록 갱신: {sessions.Count}개");
        SessionsChanged?.Invoke();
    }

    public void OnShutdown(NetworkRunner r, ShutdownReason reason)
    {
        if (r != runner) return; // 우리가 일부러 끝낸 이전 러너는 무시한다

        ConnectionState previous = Current;

        Add("연결이 끝났습니다: " + reason);
        runner = null;
        sessions.Clear();
        SessionsReceived = false;
        SetState(ConnectionState.Disconnected);
        SessionsChanged?.Invoke();
        PlayersChanged?.Invoke();

        // 연결이 완성된 뒤에 끊긴 경우만 "끊김"으로 알린다
        if (previous == ConnectionState.InLobby || previous == ConnectionState.InSession)
        {
            ErrorLog.Connection("연결 끊김", $"{reason} ({previous})");
            ConnectionLost?.Invoke(previous, reason);
        }
    }

    /// <summary>개발용: 예기치 않은 연결 끊김을 흉내 낸다. (우리가 끊는 게 아니라서 끊김 처리가 실제처럼 동작한다)</summary>
    public async void SimulateDrop()
    {
        if (runner == null) return;

        Add("[개발용] 예기치 않은 연결 끊김을 흉내 냅니다");
        try { await runner.Shutdown(); }
        catch (Exception e) { Add("끊김 흉내 중 오류: " + e.Message); }
    }

    public void OnDisconnectedFromServer(NetworkRunner r, NetDisconnectReason reason)
    {
        if (r != runner) return;
        Add("서버와 연결이 끊어졌습니다: " + reason);
    }

    public void OnConnectedToServer(NetworkRunner r) { }
    public void OnConnectFailed(NetworkRunner r, NetAddress remoteAddress, NetConnectFailedReason reason)
    {
        if (r != runner) return;
        Add("연결 실패: " + reason);
        ErrorLog.Connection("서버 연결 실패", reason.ToString());
    }

    public void OnConnectRequest(NetworkRunner r, NetworkRunnerCallbackArgs.ConnectRequest request, byte[] token) { }
    public void OnCustomAuthenticationResponse(NetworkRunner r, Dictionary<string, object> data) { }
    public void OnHostMigration(NetworkRunner r, HostMigrationToken hostMigrationToken) { }
    public void OnInput(NetworkRunner r, NetworkInput input) { }
    public void OnInputMissing(NetworkRunner r, PlayerRef player, NetworkInput input) { }
    public void OnObjectEnterAOI(NetworkRunner r, NetworkObject obj, PlayerRef player) { }
    public void OnObjectExitAOI(NetworkRunner r, NetworkObject obj, PlayerRef player) { }
    public void OnReliableDataProgress(NetworkRunner r, PlayerRef player, ReliableKey key, float progress) { }
    public void OnReliableDataReceived(NetworkRunner r, PlayerRef player, ReliableKey key, ReadOnlySpan<byte> data)
    {
        // 데이터가 이 PC까지 도착했는지는 아무 조건 없이 먼저 기록한다. (이 줄이 없으면 도착조차 안 한 것이다)
        if (rawLogged < 30)
        {
            rawLogged++;
            key.GetInts(out int keyChannel, out int keySeq, out int keyDomain, out int keySender);
            Add($"[도착] 신뢰 데이터 {data.Length}바이트. 콜백이 알려 준 보낸 사람 {player.PlayerId}번 / 키에 적힌 보낸 사람 {keySender}번 (현재 러너와 같음: {r == runner})");
        }

        if (r != runner) return;
        Messenger.OnReliableData(player, key, data);
    }
    public void OnSceneLoadDone(NetworkRunner r) { }
    public void OnSceneLoadStart(NetworkRunner r) { }
    // Fusion이 요구하는 콜백이라 지울 수 없는데, SimulationMessagePtr가 "없어질 예정"으로 표시돼 경고(CS0618)가 난다. 쓰지 않으므로 경고만 끈다
#pragma warning disable CS0618
    public void OnUserSimulationMessage(NetworkRunner r, SimulationMessagePtr message) { }
#pragma warning restore CS0618

    // 친구와 차단 목록을 이 기기에 남겨 두는 곳 (v1.4.1 9번). 계정에서 읽기 전과 연결이 없을 때 쓴다
    private sealed class PrefsFriendStore : FriendService.IStore
    {
        public string Load(string key) => PlayerPrefs.GetString(key, "");

        public void Save(string key, string value)
        {
            PlayerPrefs.SetString(key, value);
            PlayerPrefs.Save();
        }
    }
}