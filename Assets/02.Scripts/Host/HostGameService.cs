using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

/// <summary>
/// 게임을 진행하는 호스트 쪽 코드. 예전에 서버가 하던 일이다. (기획서 5장 "호스트 권위 방식")
/// 클라이언트의 요청(주사위 굴리기 등)을 받아 검증하고, 결과를 모두에게 알린 뒤, 흐름을 다음 입력 단계까지 끝까지 처리한다.
///
/// 클라이언트(GameManager)도 같은 규칙으로 도착 처리, 월급, 턴 전환 등을 계산해 자기 GameState를 갱신한다.
/// 그래서 진행 순서는 GameManager의 같은 이름 함수와 맞춰 두었고, 각 함수 위에 짝이 되는 GameManager 함수를 적어 두었다.
/// 규칙을 바꿀 때는 양쪽을 함께 고친다.
///
/// 코드가 길어서 #region으로 구역을 나눴다. 위에서부터:
///   (구역 밖)  생성, 요청 받기, 검증, 알림 보내기
///   진행: 주사위, 이동, 도착, 턴 전환, 카드, 세계여행, 종료
///   땅과 경제: 구매, 건설, 인수, 매각, 통행료, 파산
///   자동 진행: 봇 차례, 제한 시간, AFK (시간은 HostAutoPlayRunner가 흘려 준다)
///   개발용 조회: 호스트와 클라이언트의 상태를 비교하는 HostStateCheck가 읽는다
/// </summary>
public class HostGameService : IHostRequestReceiver
{
    /// <summary>
    /// 이 PC의 호스트가 게임을 끝냈다 (등수를 매긴 뒤). 전적 보고(GameReport)가 듣는다. (v1.3.3)
    /// 호스트는 네트워크를 모르므로, 끝났다는 것만 알리고 누구에게 어떻게 보고할지는 듣는 쪽이 정한다.
    /// 듣는 쪽은 넘겨받은 호스트에게 잠수로 탈주 처리된 사람을 묻는다. (IsDeserted, DesertedPlayerIds)
    /// </summary>
    public static event Action<GameState, HostGameService> GameEnded;

    private const int IslandTurns = GameRules.IslandTurns; // GameManager.IslandTurns와 같아야 한다 (무인도 영업정지 턴 수)

    private readonly Action<long, GameMessageType, string> deliver;
    private readonly string roomId;
    private readonly System.Random random = new System.Random();
    private readonly GameState state;
    private readonly GameData gameData; // 규칙이 읽는 보드, 땅 가격표, 카드

    private bool started; // 첫 GAME_STATE_REQUEST를 받아 첫 차례를 시작했는지

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    /// <summary>[개발용] F1 창에서 고른 다음 주사위 두 개. 0이면 무작위. 한 번 굴리면 0으로 돌아간다. DebugKeepDice면 지울 때까지 계속 쓴다. (이 PC가 호스트일 때만)</summary>
    public static int DebugDice1, DebugDice2;
    public static bool DebugKeepDice;
#endif

    // ───────────── 이 PC의 게임 호스트 ─────────────

    private static HostGameService current;

    /// <summary>
    /// 이 PC에서 진행 중인 게임의 호스트. 게임 씬이 처음 요청을 보낼 때 로비 호스트의 방 정보로 만든다.
    /// 시작한 게임이 없으면 null.
    /// </summary>
    public static HostGameService GetOrCreate()
    {
        if (current != null && !current.state.IsGameOver) return current;

        RoomSnapshot room = LocalLobbyHost.Instance.GetPlayingRoom(LocalPlayer.Id);
        if (room == null) return current; // 게임이 끝난 뒤 늦게 온 요청은 끝난 게임이 오류로 답한다

        if (BoardManager.Instance == null || BoardManager.Instance.BoardData == null)
        {
            Debug.LogError("[HostGameService] BoardManager에 BoardData가 없어 게임을 만들 수 없습니다.");
            return null;
        }

        current = new HostGameService(room, DeliverToLocalClient);
        HostAutoPlayRunner.Create(current); // 봇 차례와 제한 시간을 돌린다
        return current;
    }

    /// <summary>
    /// 이미 진행 중인 게임 상태를 이어받아 호스트를 시작한다. 방장이 바뀔 때 새 방장이 자기가 가진 게임 상태로 호스트 역할을 이어받는 데 쓴다.
    /// 받은 상태는 복사해서 쓴다. (새 방장의 클라이언트가 가진 상태와 같은 객체를 쓰면 같은 변화가 두 번 반영된다)
    /// 호스트만 알던 값(AFK 표시, 제한 시간이 얼마나 흘렀는지)은 비어 있는 상태로 시작한다. 이어받는 방법은 Photon 연결 때 정한다.
    /// </summary>
    /// <param name="existing">이어받을 게임 상태. 입력을 기다리는 때(WaitingType이 있을 때)의 상태여야 한다</param>
    /// <param name="roomId">이어받는 방의 번호</param>
    /// <param name="hostId">새 방장의 playerId. 게임 상태에 적힌 방장도 이 값으로 바꾼다</param>
    /// <param name="broadcastCount">지금까지 클라이언트가 처리한 진행 알림 수. 개발용 상태 비교(HostStateCheck)가 이 값으로 둘을 맞춰 본다</param>
    /// <param name="deliver">알림을 보내는 쪽. 정하지 않으면 이 PC의 플레이어에게만 전달한다</param>
    public static HostGameService TakeOver(GameState existing, string roomId, long hostId, int broadcastCount, Action<long, GameMessageType, string> deliver = null)
    {
        HostGameService host = new HostGameService(existing, roomId, hostId, broadcastCount, deliver ?? DeliverToLocalClient);
        current = host;
        HostAutoPlayRunner.Create(host); // 봇 차례와 제한 시간을 돌린다
        return host;
    }

    /// <summary>
    /// 방 정보로 새 게임 호스트를 시작하고, 알림을 deliver로 내보낸다. (Photon에서 방장 PC가 쓴다)
    /// 게임 씬이 열려 보드가 있어야 하므로 CanStart가 true일 때 부른다.
    /// </summary>
    public static HostGameService StartNew(RoomSnapshot room, Action<long, GameMessageType, string> deliver)
    {
        HostGameService host = new HostGameService(room, deliver);
        current = host;
        HostAutoPlayRunner.Create(host); // 봇 차례와 제한 시간을 돌린다
        return host;
    }

    /// <summary>게임 호스트를 만들 수 있는 때인지. (게임 씬이 열려 보드 데이터가 있다)</summary>
    public static bool CanStart => BoardManager.Instance != null && BoardManager.Instance.BoardData != null;

    /// <summary>진행 중인 게임을 버린다. 타이틀로 돌아갈 때 부른다.</summary>
    public static void Reset() => current = null;

    /// <summary>이 게임에서 파산한 사람인지. 파산한 사람은 나간 뒤 다시 들어올 수 없어서, 방장이 자리를 돌려주기 전에 묻는다. (LocalLobbyHost.RejoinPlayingRoom)</summary>
    public bool IsBankrupt(long playerId)
    {
        PlayerState player = state.PlayerStates.Find(p => p.PlayerId == playerId);
        return player != null && player.IsBankrupt;
    }

    /// <summary>
    /// 이 사람을 AFK로 본다. 연결이 끊긴 사람의 차례를 제한 시간(60초)까지 기다리지 않고 AFK 시간(8초) 뒤에 자동으로 진행하려는 것이다.
    /// 그 사람이 요청을 보내면(돌아오면) 풀린다.
    /// </summary>
    public void MarkAfk(long playerId)
    {
        PlayerState player = state.PlayerStates.Find(p => p.PlayerId == playerId);
        if (player != null && !player.IsBot) afkPlayers.Add(playerId);
    }

    // ───────────── 잠수 판정 (v1.3.3 7번) ─────────────
    // 라운드 기준으로 센다. 그 사람 차례가 돈 라운드(turnRounds) 중, 차례에 한 번이라도 직접 누른 라운드(activeRounds)는 접속이고 나머지는 잠수다.
    // 나가기로 끊긴 동안도 직접 누를 수 없으니 잠수로 세진다. 남의 차례에 고르는 것(인수 방지권)은 세지 않는다.
    // 판이 끝날 때 잠수가 절반 이상(RankingRules.DesertAwayRatio)이면 탈주(패배)로 보고, 모두에게 알린다. (EndGame, SendSummary)
    // 방장이 바뀌면 새 방장은 0부터 센다. (호스트만 아는 값이라서. AFK 표시와 같다)

    private readonly Dictionary<long, HashSet<int>> turnRounds = new Dictionary<long, HashSet<int>>();   // 그 사람 차례가 돈 라운드
    private readonly Dictionary<long, HashSet<int>> activeRounds = new Dictionary<long, HashSet<int>>(); // 그 차례에 직접 누른 라운드

    /// <summary>그 사람 차례가 돈 라운드 중 잠수 라운드의 비율 (0~1). 차례가 한 번도 없었으면 0</summary>
    public float AwayRoundRatio(long playerId)
    {
        int turns = turnRounds.TryGetValue(playerId, out HashSet<int> t) ? t.Count : 0;
        if (turns == 0) return 0f;
        int active = activeRounds.TryGetValue(playerId, out HashSet<int> a) ? a.Count : 0;
        return (float)(turns - active) / turns;
    }

    /// <summary>판이 끝날 때 잠수로 탈주(패배) 처리되는 사람인지. 봇과 이미 파산한 사람은 아니다</summary>
    public bool IsDeserted(PlayerState player)
    {
        return player != null && !player.IsBot && !player.IsBankrupt && AwayRoundRatio(player.PlayerId) >= RankingRules.DesertAwayRatio;
    }

    /// <summary>잠수로 탈주 처리되는 사람들의 번호</summary>
    public List<long> DesertedPlayerIds()
    {
        return state.PlayerStates.Where(IsDeserted).Select(p => p.PlayerId).ToList();
    }

    // 파산 신청(탈주)한 사람. 통행료를 못 내서 파산한 것(IsBankrupt)과 구별한다 (v1.3.3 11번)
    private readonly HashSet<long> declaredBankruptcy = new HashSet<long>();

    /// <summary>
    /// 이 호스트가 받은 파산 신청(탈주)인지. 전적 보고가 경고 단계의 "끝까지 한 판"에서 뺄 때 쓴다. (GameReport)
    /// 방장이 바뀌면 새 방장은 그 전의 파산 신청을 모른다(잠수 라운드처럼 새로 센다). 그때는 끝까지 한 판으로 세져서 단계가 내려가는 쪽으로만 틀린다.
    /// </summary>
    public bool DeclaredBankruptcy(long playerId) => declaredBankruptcy.Contains(playerId);

    // 사람이 직접 고른 입력으로 세는 요청. 화면이 대신 보낸 요청(DRAW_CARD, 시간이 끝난 매각)과 상태 요청, 자리 비움은 세지 않는다
    private static readonly HashSet<string> DecisionRequests = new HashSet<string>
    {
        "ROLL_DICE", "PURCHASE_PROPERTY", "BUILD", "ACQUIRE_PROPERTY", "SELL_PROPERTIES", "CHOOSE_DESTINATION",
        "CHOOSE_TOLL_DOUBLE", "CHOOSE_TOLL_CARD", "CHOOSE_TAKEOVER_SHIELD", "DECLARE_BANKRUPTCY",
    };

    // 자기 차례에 직접 누른 입력이면 이 라운드를 접속 라운드로 센다
    private void NoteManualInput(long senderId, string type, JObject root)
    {
        if (!DecisionRequests.Contains(type) || IsScreenAutoRequest(type, root)) return;
        if (state == null || state.IsGameOver || senderId != state.CurrentPlayerId) return;

        NoteTurn(senderId);
        AddRound(activeRounds, senderId);
    }

    // 이 사람 차례가 이 라운드에 돌았다 (Tick이 차례인 사람의 입력을 기다릴 때마다 부른다)
    private void NoteTurn(long playerId)
    {
        PlayerState player = GetPlayer(playerId);
        if (player == null || player.IsBot) return;
        AddRound(turnRounds, playerId);
    }

    private void AddRound(Dictionary<long, HashSet<int>> rounds, long playerId)
    {
        if (!rounds.TryGetValue(playerId, out HashSet<int> set)) rounds[playerId] = set = new HashSet<int>();
        set.Add(state.RoundNumber);
    }

    // 게임이 끝난 뒤 모두에게 마무리 알림을 보낸다. 결과 창이 승자와 "오랜 잠수로 패배" 토스트를 정한다.
    // 진행 알림이 아니라서 Broadcast(보낸 수를 센다)를 쓰지 않는다. (SendState와 같다)
    private void SendSummary(List<long> deserted)
    {
        string json = JsonConvert.SerializeObject(new GameSummaryBroadcast { desertedPlayerIds = deserted });
        foreach (PlayerState player in state.PlayerStates.Where(p => !p.IsBot).ToList())
            deliver(player.PlayerId, GameMessageType.GAME_SUMMARY, json);
    }

    /// <summary>
    /// 게임에 있는 모든 사람에게 지금의 게임 상태를 보낸다. 방장을 이어받은 직후, 모든 화면을 새 방장의 상태에 다시 맞추는 데 쓴다.
    /// (이전 방장이 나가는 순간 보낸 알림을 화면마다 다르게 받았을 수 있어서)
    /// </summary>
    public void SyncAllHumans()
    {
        foreach (PlayerState player in state.PlayerStates.Where(p => !p.IsBot).ToList())
            SendState(player.PlayerId);
    }

    // 에디터에서 도메인 리로드 없이 플레이를 다시 시작해도 이전 플레이의 게임이 남지 않게 한다
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        current = null;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // 도메인 리로드 없이 플레이를 다시 시작해도 지난 플레이의 개발용 지정이 남지 않게 한다
        DebugDice1 = DebugDice2 = 0;
        DebugKeepDice = false;
#endif
    }

    // 이 PC에서 플레이하는 사람에게만 전달한다. (봇은 받을 필요가 없다)
    // 서버가 답하던 때처럼 한 프레임 뒤에 전달한다. 게임 씬이 열리는 순간에 바로 전달하면, 씬의 오브젝트들이 Start를 마치기 전에
    // 게임 상태(GAME_STATE_SYNC)가 적용돼 버린다. 같은 프레임에 보낸 순서는 그대로 지켜진다.
    private static void DeliverToLocalClient(long playerId, GameMessageType type, string json)
    {
        if (playerId != LocalPlayer.Id) return;

        GameNetwork network = GameNetwork.Instance;
        network.StartCoroutine(DeliverNextFrame(network, type, json));
    }

    private static IEnumerator DeliverNextFrame(GameNetwork network, GameMessageType type, string json)
    {
        yield return null;
        if (network != null) network.ReceiveGameMessage(type, json);
    }

    // ───────────── 게임 만들기 ─────────────

    /// <param name="room">게임을 시작한 방. 참가자(사람과 봇)와 설정을 여기서 읽는다</param>
    /// <param name="deliver">알림을 받는 사람에게 보낸다. (playerId, 알림 종류, 알림 JSON)</param>
    public HostGameService(RoomSnapshot room, Action<long, GameMessageType, string> deliver)
    {
        this.deliver = deliver;
        gameData = GameDataFactory.FromScene();
        roomId = room.roomId;

        GameConfig config = room.config ?? new GameConfig();

        List<PlayerState> players = room.Players
            .Select(p => new PlayerState(p.playerId)
            {
                Nickname = p.nickname,
                Money = config.startMoney,
                IsBot = p.bot,
                IsNewbie = p.newbie && !p.bot, // 뉴비 옵션 (v1.3)
                BotNumber = p.bot ? random.Next(BotSettings.BotNumberRange) : (int?)null, // 봇 성향 (v1.3)
                PortraitId = p.portraitId,
                Loadout = p.loadout, // 고른 꾸미기 (v1.4.2 5번)
            })
        .ToList();
        // 선턴을 무작위로 정한다. 턴 순서는 이 목록의 순서다.
        for (int i = players.Count - 1; i > 0; i--)
        {
            int j = random.Next(i + 1);
            (players[i], players[j]) = (players[j], players[i]);
        } 

        // 이 보드에 있는 땅마다 주인 없는 땅 상태를 만든다
        List<PropertyState> properties = BoardManager.Instance.BoardData.Tiles
            .Where(t => t.Type == TileType.PROPERTY)
            .Select(t => new PropertyState(t.PropertyId))
            .ToList();

        // TurnNumber 1은 "아직 게임이 시작되지 않은 최초 상태"라는 표시다. (GameManager.SyncGameState가 이 값을 보고 StartGame을 부른다)
        state = new GameState
        {
            TurnNumber = 1,
            RoundNumber = 1,
            CurrentPlayerId = players[0].PlayerId,
            WelfareFund = 0,
            WaitingType = null,
            IsDouble = false,
            ConsecutiveDoubleCount = 0,
            IsGameOver = false,
            PlayerOrder = players.Select(p => p.PlayerId).ToList(),
            PlayerStates = players,
            PropertyStates = properties,
            Config = config,
            HostId = room.hostId,
            MaxPlayers = room.maxPlayers,
            RoomName = room.roomName,
            GameKey = Guid.NewGuid().ToString("N"), // 판 번호 (전적 보고가 같은 판을 두 번 세지 않게)
        };

        Debug.Log($"[HostGameService] 게임 생성: 방 {roomId}, {players.Count}명, 땅 {properties.Count}개, 시작 자금 {config.startMoney}");

        // 봇 성향 (v1.3): 성향은 화면에 보이지 않으므로, 숫자와 성향을 시작할 때 한 번 남긴다. (게임 중에는 F1 개발용 창)
        foreach (PlayerState bot in players.Where(p => p.IsBot))
            Debug.Log($"[Bot] {bot.Nickname}: 숫자 {bot.BotNumber} → {BotSettings.For(BotSettings.PersonalityOf(bot.BotNumber)).Name}");
    }

    // 이미 진행 중인 게임 상태로 호스트를 만든다. (TakeOver가 부른다)
    private HostGameService(GameState existing, string roomId, long hostId, int broadcastCount, Action<long, GameMessageType, string> deliver)
    {
        this.deliver = deliver;
        this.roomId = roomId;
        gameData = GameDataFactory.FromScene();

        // 게임 상태를 주고받을 때와 같은 방식으로 복사한다
        state = JsonConvert.DeserializeObject<GameState>(JsonConvert.SerializeObject(existing));
        state.HostId = hostId;

        started = true;                 // 첫 차례는 이미 시작된 게임이다
        actionSerial = broadcastCount;  // 클라이언트가 처리한 알림 수에 맞춘다

        Debug.Log($"[HostGameService] 게임 이어받기: 방 {roomId}, {state.PlayerStates.Count}명, {state.TurnNumber}번째 턴, 대기 단계 {state.WaitingType}");
    }

    // ───────────── 요청 받기 ─────────────

    public void OnRequest(long senderId, string json)
    {
        string type;
        JObject root;
        try
        {
            root = JObject.Parse(json);
            type = (string)root["type"];
        }
        catch (Exception e)
        {
            Debug.LogError($"[HostGameService] 요청을 읽지 못했습니다: {json}\n{e.Message}");
            SendError(senderId, "BAD_REQUEST", "요청을 처리하지 못했어요");
            return;
        }

        Debug.Log($"[HostGameService] 요청 수신: {type} (보낸 사람 {senderId})");

        // 요청을 보내면 AFK가 풀린다. (재접속의 GAME_STATE_REQUEST도 같다)
        // 화면이 사람 대신 보낸 요청은 사람이 돌아왔다는 뜻이 아니라서 풀지 않는다. (IsScreenAutoRequest)
        // SET_AFK는 자리 비움을 직접 켜고 끄는 요청이라 여기서 풀지 않고 HandleSetAfk가 정한다. (v1.3.2)
        if (type != "SET_AFK" && !IsScreenAutoRequest(type, root)) afkPlayers.Remove(senderId);

        // 자기 차례에 직접 고른 입력이면 이 라운드를 접속 라운드로 센다 (v1.3.3 7번)
        NoteManualInput(senderId, type, root);

        switch (type)
        {
            case "GAME_STATE_REQUEST": HandleGameStateRequest(senderId); break;
            case "ROLL_DICE": HandleRollDice(senderId, JsonConvert.DeserializeObject<RollDiceRequest>(json).useIslandEscape); break;
            case "PURCHASE_PROPERTY": HandlePurchaseProperty(senderId, JsonConvert.DeserializeObject<PropertyDecisionRequest>(json)); break;
            case "BUILD": HandleBuild(senderId, JsonConvert.DeserializeObject<PropertyDecisionRequest>(json)); break;
            case "ACQUIRE_PROPERTY": HandleAcquireProperty(senderId, JsonConvert.DeserializeObject<PropertyDecisionRequest>(json)); break;
            case "SELL_PROPERTIES": HandleSellProperties(senderId, JsonConvert.DeserializeObject<SellPropertiesRequest>(json)); break;
            case "DRAW_CARD": HandleDrawCard(senderId); break;
            case "CHOOSE_DESTINATION": HandleChooseDestination(senderId, JsonConvert.DeserializeObject<ChooseDestinationRequest>(json)); break;
            case "CHOOSE_TOLL_DOUBLE": HandleChooseTollDouble(senderId, JsonConvert.DeserializeObject<ChooseTollDoubleRequest>(json)); break;
            case "CHOOSE_TOLL_CARD": HandleChooseTollCard(senderId, JsonConvert.DeserializeObject<ChooseTollCardRequest>(json)); break;
            case "CHOOSE_TAKEOVER_SHIELD": HandleChooseTakeoverShield(senderId, JsonConvert.DeserializeObject<ChooseTakeoverShieldRequest>(json)); break;
            case "DECLARE_BANKRUPTCY": HandleDeclareBankruptcy(senderId); break;
            case "SET_AFK": HandleSetAfk(senderId, JsonConvert.DeserializeObject<SetAfkRequest>(json)); break;

            default:
                Debug.LogWarning($"[HostGameService] 알 수 없는 요청입니다: {type}");
                SendError(senderId, "UNKNOWN_REQUEST", "요청을 처리하지 못했어요");
                break;
        }
    }

    /// <summary>
    /// 사람이 누르지 않았는데 화면이 보낸 요청인지. 이런 요청으로 AFK를 풀면, 이어지는 선택이 AFK 시간(8초)이 아니라
    /// 일반 제한 시간으로 처리된다. (v1.3.2)
    /// DRAW_CARD: 황금열쇠 칸에 도착하면 화면이 바로 보낸다. (GameManager.DrawCard)
    /// SELL_PROPERTIES의 isTimeout: 매각 창 시간이 끝나 화면이 자동으로 고른 땅을 보냈다. (UIManager.SellOnTimeout, AFK 표시는 HandleSellProperties)
    /// </summary>
    private static bool IsScreenAutoRequest(string type, JObject root)
    {
        if (type == "DRAW_CARD") return true;
        if (type == "SELL_PROPERTIES") return (bool?)root["isTimeout"] == true; // v1.3.1 화면은 이 값을 보내지 않아 false다
        return false;
    }

    // ───────────── 요청 처리 ─────────────

    // 게임 씬이 열리면 모든 클라이언트가 보낸다. (재접속도 같다)
    private void HandleGameStateRequest(long senderId)
    {
        SendState(senderId);

        // 최초 요청이면 상태를 보낸 뒤에 첫 차례를 시작한다.
        // (보낸 상태는 TurnNumber 1이라서 받은 쪽이 StartGame을 부르고, 호스트도 같은 시점에 첫 차례를 시작해 둘이 같은 상태가 된다)
        // 첫 차례 시작은 알림으로 보내지 않고 받은 쪽이 스스로 하므로, 호스트가 시작을 미루면 상태를 먼저 받은 쪽만 앞서 가서 어긋난다.
        // 늦게 요청한 사람은 그때의 현재 상태를 받아 따라잡는다. (재접속과 같은 경로)
        if (!started)
        {
            started = true;
            Debug.Log("[HostGameService] 게임 시작");
            StartTurn(state.PlayerOrder[0]);
        }
    }

    // ───────────── 검증 (기획서 5장 "검증 순서") ─────────────
    
    // 1. 진행 중인 게임이 있는가  2. (땅 번호가 있다면) 존재하는 땅인가  3. 요청자의 차례인가  4. 파산하지 않았는가  5. 요청이 현재 단계에 맞는가
    // (7번은 ValidateOnProperty, 8번은 각 요청 처리에서 하고, 6번 제한 시간은 자동 진행 작업에서 넣는다)
    // expectedPhase가 null이면 단계는 가리지 않고, 입력을 기다리는 중이기만 하면 된다. (파산 신청)
    private bool Validate(long senderId, GameMessageType? expectedPhase, out PlayerState player, int? propertyId = null, IEnumerable<int> propertyIds = null)
    {
        player = GetPlayer(senderId);

        if (state.IsGameOver) { SendError(senderId, "GAME_OVER", "이미 끝난 게임이에요"); return false; }
        if (propertyId.HasValue && GetProperty(propertyId.Value) == null) { SendError(senderId, "NO_SUCH_PROPERTY", "존재하지 않는 땅이에요"); return false; }
        if (propertyIds != null && propertyIds.Any(id => GetProperty(id) == null)) { SendError(senderId, "NO_SUCH_PROPERTY", "존재하지 않는 땅이에요"); return false; }
        if (player == null) { SendError(senderId, "NOT_IN_GAME", "이 게임의 참가자가 아니에요"); return false; }
        if (state.CurrentPlayerId != senderId) { SendError(senderId, "NOT_YOUR_TURN", "내 차례가 아니에요"); return false; }
        if (player.IsBankrupt) { SendError(senderId, "BANKRUPT", "파산해서 요청할 수 없어요"); return false; }
        bool phaseMatches = expectedPhase.HasValue ? state.WaitingType == expectedPhase : state.WaitingType != null;
        if (!phaseMatches)
        {
            SendError(senderId, "INVALID_PHASE", "지금은 보낼 수 없는 요청이에요");
            return false;
        }

        return true;
    }

    // 7. (구매·건설·인수) 요청자의 말이 그 땅 위에 있는가
    private bool ValidateOnProperty(long senderId, PlayerState player, int propertyId)
    {
        TileData tile = BoardManager.Instance.GetTileData(player.Position);
        if (tile == null || tile.Type != TileType.PROPERTY || tile.PropertyId != propertyId)
        {
            SendError(senderId, "NOT_ON_PROPERTY", "그 땅 위에 있지 않아요");
            return false;
        }
        return true;
    }

    // Tick이 매 프레임 부르므로, 부를 때마다 람다를 새로 만드는 List.Find 대신 직접 찾는다
    private PlayerState GetPlayer(long playerId)
    {
        for (int i = 0; i < state.PlayerStates.Count; i++)
        {
            if (state.PlayerStates[i].PlayerId == playerId) return state.PlayerStates[i];
        }
        return null;
    }

    private PropertyState GetProperty(int propertyId)
    {
        for (int i = 0; i < state.PropertyStates.Count; i++)
        {
            if (state.PropertyStates[i].PropertyId == propertyId) return state.PropertyStates[i];
        }
        return null;
    }

    // ───────────── 알림 보내기 ─────────────

    // 게임에 참가한 사람 모두에게 (봇 제외, 파산한 사람도 지켜볼 수 있게 포함)
    private void Broadcast(GameMessageType type, object message)
    {
        actionSerial++; // 요청이 처리됐다. 기다린 시간을 새로 세게 한다
        string json = JsonConvert.SerializeObject(message);
        foreach (PlayerState player in state.PlayerStates.Where(p => !p.IsBot).ToList())
            deliver(player.PlayerId, type, json);
    }

    // GAME_STATE_SYNC: 지금의 게임 상태 전체를 한 사람에게 보낸다
    private void SendState(long playerId)
    {
        deliver(playerId, GameMessageType.GAME_STATE_SYNC, JsonConvert.SerializeObject(new { gameState = state }));
    }

    // 검증에 실패하면 상태는 바뀌지 않고 요청한 사람에게만 오류를 보낸다
    private void SendError(long playerId, string code, string message)
    {
        Debug.LogWarning($"[HostGameService] 요청 거절 {code}: {message} (보낸 사람 {playerId})");
        deliver(playerId, GameMessageType.GAME_ERROR,
            JsonConvert.SerializeObject(new GameErrorResponse { type = "GAME_ERROR", code = code, message = message }));
    }

    #region 진행: 주사위, 이동, 도착, 턴 전환, 카드, 세계여행, 종료
    // ───────────── 요청 처리 ─────────────

    // useIslandEscape: 굴리기 전에 무인도 탈출권을 쓴다. 쓸 수 없는 상태면(카드가 없거나 영업정지가 아님) 쓰지 않고 그냥 굴린다
    private void HandleRollDice(long senderId, bool useIslandEscape = false)
    {
        if (!Validate(senderId, GameMessageType.DICE_ROLLED, out PlayerState player)) return;

        bool usedIslandEscape = useIslandEscape && CardRules.UseIslandEscape(gameData, player);
        if (usedIslandEscape) Debug.Log($"[HostGameService] 무인도 탈출권 사용: {player.Nickname}");

        int dice1, dice2;
        // 순위 보정(v1.3): 1등이면 두 번 굴려 나쁜 결과를, 꼴찌면 좋은 결과를 쓴다. 고른 주사위만 알림으로 보내므로 클라이언트는 평소처럼 받는다
        // 뉴비 옵션(v1.3): 굴릴 때마다 더블이 25%로 나온다. 1등이면 1등 패널티가 먼저라 평소 주사위로 굴린다
        RankBalance balance = BalanceRules.GetRankBalance(state, gameData.Properties);
        bool newbieDice = player.IsNewbie && !balance.IsLeader(player.PlayerId);
        Func<(int, int)> rollPair = () => BalanceRules.RollPair(random, newbieDice);
        if (newbieDice) Debug.Log($"[HostGameService] 뉴비 주사위: {player.Nickname} 더블 {BalanceRules.NewbieDoubleChance:P0}");

        // 두 후보와 고른 이유를 같이 남긴다 (v1.3.2, BalanceRollLog)
        if (balance.IsLeader(player.PlayerId))
        {
            RollChoice choice = BalanceRules.RollForLeader(state, gameData, player, balance, rollPair);
            dice1 = choice.Picked.Dice1;
            dice2 = choice.Picked.Dice2;
            Debug.Log($"[HostGameService] {BalanceRollLog.Describe("1등 패널티", state, gameData, player, choice, true)}");
        }
        else if (balance.IsLast(player.PlayerId))
        {
            RollChoice choice = BalanceRules.RollForLast(state, gameData, player, balance, rollPair);
            dice1 = choice.Picked.Dice1;
            dice2 = choice.Picked.Dice2;
            Debug.Log($"[HostGameService] {BalanceRollLog.Describe("꼴찌 보너스", state, gameData, player, choice, false)}");
        }
        else
        {
            (dice1, dice2) = rollPair();
        }
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // F1 창에서 주사위를 정해 두었으면 그 눈으로 굴린다. (봇이 굴려도 적용된다)
        if (DebugDice1 >= 1 && DebugDice1 <= 6 && DebugDice2 >= 1 && DebugDice2 <= 6)
        {
            dice1 = DebugDice1;
            dice2 = DebugDice2;
            if (!DebugKeepDice) DebugDice1 = DebugDice2 = 0;
        }
#endif
        Debug.Log($"[HostGameService] 주사위: {player.Nickname} {dice1}+{dice2}{(dice1 == dice2 ? " (더블)" : "")}");

        // 요청 하나가 흐름을 다음 입력 단계까지 끝까지 처리한다. 그 사이에는 입력을 받지 않는다.
        state.WaitingType = null;
        Broadcast(GameMessageType.DICE_ROLLED, new DiceRolledBroadcast { playerId = senderId, dice1 = dice1, dice2 = dice2, usedIslandEscape = usedIslandEscape });

        ApplyDiceResult(player, dice1, dice2);
    }

    // GameManager.HandleCardDrawn
    // 황금열쇠 칸에 도착해 카드 단계(CARD_DRAWN)에 있을 때, 카드를 뽑는다. 카드는 매번 전체 중 무작위이고, 순위 보정이 켜져 있으면 1등과 꼴찌의 가중치가 다르다.
    private void HandleDrawCard(long senderId)
    {
        if (!Validate(senderId, GameMessageType.CARD_DRAWN, out PlayerState player)) return;

        // 뽑을 카드가 없으면 턴이 멈추지 않도록 알림 없이 턴을 종료한다. (원본 서버와 같다)
        IReadOnlyList<int> cardIds = gameData.CardIds;
        CardData card = null;
        int cardId = 0;
        if (cardIds != null && cardIds.Count > 0)
        {
            // 순위 보정(v1.3): 1등은 점수가 낮은 카드가, 꼴찌는 높은 카드가 잘 나오고 꼴찌에게는 무인도 카드가 나오지 않는다 (v1.3.2 점수제)
            RankBalance balance = BalanceRules.GetRankBalance(state, gameData.Properties);
            cardId = BalanceRules.PickCardId(state, gameData, balance, player, random.Next);
            card = gameData.FindCard(cardId);
        }

        if (card == null)
        {
            Debug.LogWarning("[HostGameService] 뽑을 카드가 없어 턴을 종료합니다.");
            state.WaitingType = null;
            ProcessEndTurn();
            return;
        }
        
        // 위치 바꾸기는 호스트가 상대를 골라 알림에 싣는다. 모두가 같은 상대와 바꾸도록 클라이언트는 따로 고르지 않는다
        long targetPlayerId = card.effectType == CardEffectType.SwapPosition ? CardRules.PickSwapTarget(state, player, random) : 0;

        state.WaitingType = null;
        Broadcast(GameMessageType.CARD_DRAWN, new CardDrawnBroadcast { playerId = senderId, cardId = cardId, targetPlayerId = targetPlayerId });
        Debug.Log($"[HostGameService] 황금열쇠: {player.Nickname} '{card.cardName}' ({card.effectType})");

        ExecuteCardEffect(player, card, targetPlayerId);
    }

    // GameManager.HandleTollDoubleChosen
    // 통행료 2배 카드로 땅 고르기 단계(TOLL_DOUBLE_CHOSEN)에 있을 때, 고른 땅을 받는다. 내 땅이어야 한다.
    private void HandleChooseTollDouble(long senderId, ChooseTollDoubleRequest request)
    {
        if (!Validate(senderId, GameMessageType.TOLL_DOUBLE_CHOSEN, out PlayerState player, request.propertyId)) return;
        if (!CardRules.CanChooseTollDouble(state, player, request.propertyId)) { SendError(senderId, "INVALID_PROPERTY", "내 땅만 고를 수 있어요"); return; }

        state.WaitingType = null;
        Broadcast(GameMessageType.TOLL_DOUBLE_CHOSEN, new TollDoubleChosenBroadcast { playerId = senderId, propertyId = request.propertyId });
        CardRules.ApplyTollDouble(state, player, request.propertyId);
        Debug.Log($"[HostGameService] 통행료 2배: {player.Nickname} {request.propertyId}번 땅");

        ProcessEndTurn();
    }

    // GameManager.HandleDestinationChosen
    // 세계여행 칸에서 차례를 시작해 목적지 단계(DESTINATION_CHOSEN)에 있을 때, 목적지를 받는다.
    private void HandleChooseDestination(long senderId, ChooseDestinationRequest request)
    {
        if (!Validate(senderId, GameMessageType.DESTINATION_CHOSEN, out PlayerState player)) return;

        // 8. 기능별 검증: 보드 안의 칸이어야 하고, 세계여행 칸 자체는 목적지로 고를 수 없다
        int to = request.destinationPosition;
        DestinationError destinationError = ArrivalRules.CheckDestination(gameData, to);
        if (destinationError == DestinationError.Invalid) { SendError(senderId, "INVALID_DESTINATION", "갈 수 없는 칸이에요"); return; }
        if (destinationError == DestinationError.WorldTravelTile) { SendError(senderId, "INVALID_DESTINATION", "세계여행 칸은 목적지로 고를 수 없어요"); return; }

        state.WaitingType = null;
        Broadcast(GameMessageType.DESTINATION_CHOSEN, new DestinationChosenBroadcast { playerId = senderId, destinationPosition = to });

        int from = player.Position;
        Debug.Log($"[HostGameService] 세계여행: {player.Nickname} {from}번 → {to}번 칸");

        MovePlayer(player, to, to < from); // 출발 지점을 지나면 월급
    }

    // ───────────── 게임 진행 (GameManager와 같은 순서) ─────────────

    // GameManager.HandleTurnChanged
    // 새 차례를 시작한다. 차례와 대기 단계는 규칙(GameRules.StartTurn)이 정하고, 여기서는 게임이 끝나는 경우를 처리한다.
    private void StartTurn(long playerId)
    {
        switch (GameRules.StartTurn(state, gameData, playerId))
        {
            case TurnStartResult.AlreadyOver:
                return;

            case TurnStartResult.LastPlayerLeft:
                EndGame("남은 플레이어가 1명입니다.");
                return;

            case TurnStartResult.RoundLimit:
                EndGame($"최대 라운드({state.Config.maxRound}라운드)에 도달했습니다.");
                return;
        }

        PlayerState player = GetPlayer(playerId);
        Debug.Log($"[HostGameService] ===== {state.RoundNumber}/{state.Config.maxRound}라운드 ({state.TurnNumber}번째 턴): {player.Nickname} 차례 =====");
    }

    // GameManager.ContinueAfterDiceResult
    // 더블 횟수, 무인도 남은 턴 같은 상태 변경과 이동 방법은 규칙(GameRules.ApplyDice)이 정하고, 여기서는 그 결과대로 이어서 진행한다.
    private void ApplyDiceResult(PlayerState player, int dice1, int dice2)
    {
        DiceOutcome outcome = GameRules.ApplyDice(state, gameData, player, dice1, dice2);

        switch (outcome.Kind)
        {
            case DiceMoveKind.IslandStay:
                Debug.Log($"[HostGameService] 무인도 탈출 실패: {player.Nickname} (남은 {outcome.IslandTurnsRemaining}턴)");
                StartTurn(GetNextPlayerId());
                return;

            case DiceMoveKind.DirectToIsland:
                if (outcome.EscapedIsland) Debug.Log($"[HostGameService] 무인도 탈출: {player.Nickname}");
                Debug.Log($"[HostGameService] 3연속 더블: {player.Nickname} 무인도로 이동");
                MovePlayerDirectly(player, outcome.To);
                return;

            default:
                if (outcome.EscapedIsland) Debug.Log($"[HostGameService] 무인도 탈출: {player.Nickname}");
                MovePlayer(player, outcome.To, outcome.ReceivesSalary);
                return;
        }
    }

    // GameManager.HandlePlayerMoved
    private void MovePlayer(PlayerState player, int to, bool shouldReceiveSalary)
    {
        long salary = GameRules.MoveTo(state, gameData, player, to, shouldReceiveSalary);

        if (shouldReceiveSalary)
            Debug.Log($"[HostGameService] 월급: {player.Nickname} +{salary} (현금 {player.Money})");

        ProcessArrival(player, to);
    }

    // GameManager.MovePlayerDirectly (월급 없는 순간이동)
    private void MovePlayerDirectly(PlayerState player, int to)
    {
        GameRules.MoveTo(state, gameData, player, to, false);
        ProcessArrival(player, to);
    }

    // GameManager.ProcessArrival
    // 도착한 칸에 따라 처리한다. 칸 종류별 처리와 다음에 기다릴 입력(WaitingType)은 규칙(ArrivalRules)이 정하고, 여기서는 그 결과대로 이어서 진행한다.
    private void ProcessArrival(PlayerState player, int position)
    {
        TileArrival arrival = ArrivalRules.ArriveAtTile(state, gameData, player, position);

        if (arrival.Kind == TileArrivalKind.MissingTile)
        {
            Debug.LogError($"[HostGameService] 도착한 칸 {position}의 데이터가 없습니다.");
            ProcessEndTurn();
            return;
        }

        Debug.Log($"[HostGameService] 도착: {player.Nickname} → {position}번 칸 ({arrival.Tile.Type}, 현금 {arrival.MoneyBefore})");

        switch (arrival.Kind)
        {
            case TileArrivalKind.EndTurn:
                ProcessEndTurn();
                break;

            case TileArrivalKind.NextTurn:
                StartTurn(GetNextPlayerId()); // 강제로 턴을 넘긴다. 도착 후에는 더블이어도 턴을 넘긴다
                break;

            case TileArrivalKind.Welfare:
                if (arrival.Amount > 0)
                    Debug.Log($"[HostGameService] 적립금: {player.Nickname} +{arrival.Amount}");
                ProcessEndTurn();
                break;

            case TileArrivalKind.Donation:
                Debug.Log($"[HostGameService] 세무조사: {player.Nickname} {arrival.Amount} 납부 (적립금 {state.WelfareFund})");
                ProcessEndTurn();
                break;

            case TileArrivalKind.WaitCard:
                break; // 카드 뽑기 요청을 기다린다

            case TileArrivalKind.Property:
                ProcessPropertyArrival(player, arrival.Tile.PropertyId);
                break;
        }
    }

    // GameManager.ProcessEndTurn
    private void ProcessEndTurn()
    {
        if (GameRules.EndTurn(state) == EndTurnResult.NextTurn)
            StartTurn(GetNextPlayerId());
    }


    // ───────────── 황금열쇠 효과 ─────────────

    // GameManager.ExecuteCardEffect
    // 뽑은 카드의 효과 반영은 규칙(CardRules)이 하고, 여기서는 로그를 남기고 그 결과대로 이어서 진행한다. (턴 종료 또는 도착 칸 처리까지)
    private void ExecuteCardEffect(PlayerState player, CardData card, long targetPlayerId)
    {
        CardOutcome outcome = CardRules.ApplyCard(state, gameData, player, card, targetPlayerId);

        if (outcome.IsPenalty)
            Debug.Log($"[HostGameService] 카드 벌금: {player.Nickname} {card.amount} 중 {outcome.PenaltyPaid} 납부 (현금 {player.Money})");

        if (card.effectType == CardEffectType.CollectFromAll || card.effectType == CardEffectType.PayToAll)
            Debug.Log($"[HostGameService] 카드 {card.effectType}: {player.Nickname} 합계 {outcome.Transferred} (현금 {player.Money})");

        if (outcome.Held != HeldCardResult.None)
            Debug.Log($"[HostGameService] 보관형 {card.effectType}: {player.Nickname} {(outcome.Held == HeldCardResult.Kept ? "들기" : "같은 종류가 있어 버림")} (들고 있는 카드 {player.HeldCardIds.Count}장)");

        switch (outcome.Problem)
        {
            case CardProblem.NoBoard:
                Debug.LogError("[HostGameService] MoveBy 카드 실패: 보드 데이터 없음");
                break;

            case CardProblem.NoIslandTile:
                Debug.LogError("[HostGameService] 무인도 카드 실패: 무인도 칸 없음");
                break;

            case CardProblem.NoTargetTile:
                Debug.LogError($"[HostGameService] 이동 카드 실패: 보드에 {card.targetTileType} 칸 없음");
                break;

            case CardProblem.NoSwapTarget:
                Debug.Log("[HostGameService] 위치 바꾸기: 바꿀 상대가 없어 효과 없이 턴을 끝냅니다.");
                break;

            case CardProblem.NoOwnedProperty:
                Debug.Log("[HostGameService] 통행료 2배: 고를 땅이 없어 효과 없이 턴을 끝냅니다.");
                break;

            case CardProblem.UnknownEffect:
                Debug.LogError($"[HostGameService] 처리하지 않은 CardEffectType: {card.effectType}");
                break;
        }

        switch (outcome.Kind)
        {
            case CardOutcomeKind.Move:
                MovePlayer(player, outcome.To, outcome.ReceivesSalary);
                break;

            case CardOutcomeKind.MoveDirectly:
                MovePlayerDirectly(player, outcome.To);
                break;

            case CardOutcomeKind.ChooseProperty: // 땅 고르기 요청(CHOOSE_TOLL_DOUBLE)을 기다린다. 봇과 AFK는 AutoAct가 대신 고른다
                Debug.Log($"[HostGameService] 통행료 2배: {player.Nickname}의 땅 고르기를 기다립니다.");
                break;

            case CardOutcomeKind.Swap: // 위치만 바꿨으니 도착 처리 없이 턴을 끝낸다
                Debug.Log($"[HostGameService] 위치 바꾸기: {player.Nickname} → {outcome.To}, 상대 {outcome.SwapTargetId} → {outcome.TargetTo}");
                ProcessEndTurn();
                break;

            default:
                ProcessEndTurn(); // 턴이 멈추지 않도록 종료
                break;
        }
    }

    // ───────────── 게임 종료와 순서 계산 ─────────────

    // GameManager.IsGameOver
    private bool IsGameOver()
    {
        return GameRules.IsGameOver(state);
    }

    // GameManager.EndGame
    // 상태를 끝으로 바꾸고 등수를 주는 일은 규칙(GameRules.EndGame)이 하고, 여기서는 방을 대기 상태로 되돌린다.
    private void EndGame(string reason)
    {
        if (!GameRules.EndGame(state, gameData)) return;

        Debug.Log($"[HostGameService] 게임 종료: {reason}");

        // 잠수로 탈주(패배) 처리되는 사람을 정해 모두에게 알린다. 결과 창과 전적 보고가 같은 목록을 쓴다 (v1.3.3 7번)
        List<long> deserted = DesertedPlayerIds();
        foreach (long id in deserted)
            Debug.Log($"[HostGameService] 오랜 잠수로 탈주 처리: {GetPlayer(id).Nickname} (잠수 라운드 {AwayRoundRatio(id):P0})");
        SendSummary(deserted);

        GameEnded?.Invoke(state, this);

        // 방을 대기 상태로 되돌린다. 방 모두에게 가는 ROOM_UPDATED는 로비로 돌아갈 때까지 큐에 남아 있다가 처리된다.
        LocalLobbyHost.Instance.FinishGame(roomId);
    }

    // GameManager.GetNextPlayerId (파산한 플레이어는 건너뛴다)
    private long GetNextPlayerId()
    {
        return GameRules.GetNextPlayerId(state);
    }

    // GameManager.FindIslandTileIndex
    private int FindIslandTileIndex()
    {
        return GameRules.FindIslandTileIndex(gameData);
    }
    #endregion

    #region 땅과 경제: 구매, 건설, 인수, 매각, 통행료, 파산
    // 요청 검증(차례, 단계, 말 위치), 알림, 로그, 다음 단계로 이어가는 일은 여기서 하고,
    // 거래가 가능한지 확인하고 상태를 바꾸는 규칙은 TradeRules가 맡는다.

    // ───────────── 요청 처리 ─────────────

    // GameManager.HandlePropertyPurchased
    // 빈 땅에 도착해 구매 단계(PROPERTY_PURCHASED)에 있을 때, 구매 또는 거절을 받는다.
    private void HandlePurchaseProperty(long senderId, PropertyDecisionRequest request)
    {
        if (!Validate(senderId, GameMessageType.PROPERTY_PURCHASED, out PlayerState player, request.propertyId)) return;
        if (!ValidateOnProperty(senderId, player, request.propertyId)) return;

        PropertyState property = GetProperty(request.propertyId);

        // 8. 기능별 검증. 거절은 확인할 것이 없다. (살 돈이 없는 사람은 거절만 보낼 수 있다)
        if (RejectTrade(senderId, TradeRules.CheckPurchase(gameData, player, property, request.isAccept))) return;

        state.WaitingType = null;
        Broadcast(GameMessageType.PROPERTY_PURCHASED,
            new PropertyPurchasedBroadcast { playerId = senderId, propertyId = request.propertyId, isAccept = request.isAccept });

        if (request.isAccept)
        {
            long price = TradeRules.Purchase(gameData, player, property);
            Debug.Log($"[HostGameService] 구매: {player.Nickname} {request.propertyId}번 땅 (-{price}, 현금 {player.Money})");
        }
        else
        {
            Debug.Log($"[HostGameService] 구매 안 함: {player.Nickname} {request.propertyId}번 땅");
        }

        ProcessEndTurn();
    }

    // GameManager.HandleBuilt
    // 내 땅에 도착해 건설 단계(BUILT)에 있을 때, 건설 또는 거절을 받는다.
    private void HandleBuild(long senderId, PropertyDecisionRequest request)
    {
        if (!Validate(senderId, GameMessageType.BUILT, out PlayerState player, request.propertyId)) return;
        if (!ValidateOnProperty(senderId, player, request.propertyId)) return;

        PropertyState property = GetProperty(request.propertyId);

        // 8. 기능별 검증. 거절은 확인할 것이 없다. (건설할 수 없는 땅에서도 거절은 보낼 수 있다)
        // 건설 할인권은 들고 있을 때만 쓴다 (없으면 할인 없이 확인하고 짓는다)
        bool useDiscount = request.isAccept && request.useBuildDiscount && CardRules.BuildDiscountPercent(gameData, player) > 0;
        if (RejectTrade(senderId, TradeRules.CheckBuild(gameData, player, property, request.isAccept, useDiscount))) return;

        state.WaitingType = null;
        Broadcast(GameMessageType.BUILT,
            new BuiltBroadcast { playerId = senderId, propertyId = request.propertyId, isAccept = request.isAccept, usedBuildDiscount = useDiscount });

        if (request.isAccept)
        {
            long cost = TradeRules.Build(gameData, player, property, useDiscount);
            if (useDiscount) Debug.Log($"[HostGameService] 건설 할인권 사용: {player.Nickname}");
            Debug.Log($"[HostGameService] 건설: {player.Nickname} {request.propertyId}번 땅 → {property.BuildingLevel} (-{cost}, 현금 {player.Money})");
        }
        else
        {
            Debug.Log($"[HostGameService] 건설 안 함: {player.Nickname} {request.propertyId}번 땅");
        }

        ProcessEndTurn();
    }

    // GameManager.HandlePropertyAcquired
    // 남의 땅에 통행료를 내고 인수 단계(PROPERTY_ACQUIRED)에 있을 때, 인수 또는 거절을 받는다.
    private void HandleAcquireProperty(long senderId, PropertyDecisionRequest request)
    {
        if (!Validate(senderId, GameMessageType.PROPERTY_ACQUIRED, out PlayerState player, request.propertyId)) return;
        if (!ValidateOnProperty(senderId, player, request.propertyId)) return;

        PropertyState property = GetProperty(request.propertyId);

        // 8. 기능별 검증. 거절은 확인할 것이 없다.
        if (RejectTrade(senderId, TradeRules.CheckAcquire(state, gameData, player, property, request.isAccept))) return;

        state.WaitingType = null;
        Broadcast(GameMessageType.PROPERTY_ACQUIRED,
            new PropertyAcquiredBroadcast { playerId = senderId, propertyId = request.propertyId, isAccept = request.isAccept });

        if (request.isAccept)
        {
            PlayerState owner = GetPlayer(property.OwnerId.Value);

            // 땅 주인이 인수 방지권을 들고 있으면 인수하기 전에 주인에게 쓸지 묻는다 (받은 쪽도 같은 규칙으로 이 단계에 들어간다)
            if (CardRules.HasTakeoverShield(gameData, owner))
            {
                state.WaitingType = GameMessageType.TAKEOVER_SHIELD_CHOSEN;
                Debug.Log($"[HostGameService] 인수 시도: {player.Nickname} {request.propertyId}번 땅, 주인 {owner.Nickname}이 인수 방지권을 쓸지 기다립니다.");
                return;
            }

            Acquire(player, owner, property);
        }
        else
        {
            Debug.Log($"[HostGameService] 인수 안 함: {player.Nickname} {request.propertyId}번 땅");
        }

        ProcessEndTurn();
    }

    private void Acquire(PlayerState acquirer, PlayerState owner, PropertyState property)
    {
        long amount = TradeRules.Acquire(gameData, acquirer, owner, property);
        Debug.Log($"[HostGameService] 인수: {acquirer.Nickname} {property.PropertyId}번 땅 ← {owner.Nickname} (-{amount}, 현금 {acquirer.Money})");
    }

    // GameManager.HandleTakeoverShieldChosen
    // 인수 방지권 단계(TAKEOVER_SHIELD_CHOSEN)에서 땅 주인의 선택을 받는다. 차례인 사람이 아니라 땅 주인만 보낼 수 있다.
    // 쓰면 인수가 막혀 턴이 끝나고(인수하려던 사람은 통행료만 낸 상태), 안 쓰면 그대로 인수한다.
    private void HandleChooseTakeoverShield(long senderId, ChooseTakeoverShieldRequest request)
    {
        if (!ValidateTakeoverShield(senderId, out PlayerState owner, out PlayerState acquirer, out PropertyState property)) return;

        bool used = request.use && CardRules.UseTakeoverShield(gameData, owner);

        state.WaitingType = null;
        Broadcast(GameMessageType.TAKEOVER_SHIELD_CHOSEN, new TakeoverShieldChosenBroadcast { playerId = senderId, used = used });

        if (used) Debug.Log($"[HostGameService] 인수 방지권 사용: {owner.Nickname}이 {acquirer.Nickname}의 인수를 막았습니다.");
        else Acquire(acquirer, owner, property);

        ProcessEndTurn();
    }

    // 인수 방지권 단계의 요청 확인. 차례인 사람(인수하려는 사람)이 서 있는 땅의 주인만 보낼 수 있다
    private bool ValidateTakeoverShield(long senderId, out PlayerState owner, out PlayerState acquirer, out PropertyState property)
    {
        owner = GetPlayer(senderId);
        acquirer = GetPlayer(state.CurrentPlayerId);
        property = WaitingShieldProperty();

        if (state.IsGameOver) { SendError(senderId, "GAME_OVER", "이미 끝난 게임이에요"); return false; }
        if (owner == null) { SendError(senderId, "NOT_IN_GAME", "이 게임의 참가자가 아니에요"); return false; }
        if (state.WaitingType != GameMessageType.TAKEOVER_SHIELD_CHOSEN) { SendError(senderId, "INVALID_PHASE", "지금은 보낼 수 없는 요청이에요"); return false; }
        if (acquirer == null || property == null || property.OwnerId != senderId) { SendError(senderId, "NOT_OWNER", "내 땅이 아니에요"); return false; }
        return true;
    }

    // 인수 방지권 단계에서 인수하려는 땅 (차례인 사람이 서 있는 땅). 없으면 null
    private PropertyState WaitingShieldProperty()
    {
        PlayerState acquirer = GetPlayer(state.CurrentPlayerId);
        TileData tile = acquirer != null ? BoardManager.Instance.GetTileData(acquirer.Position) : null;
        return tile != null && tile.Type == TileType.PROPERTY ? GetProperty(tile.PropertyId) : null;
    }

    // GameManager.HandlePropertiesSold
    // 통행료를 낼 현금이 모자라 매각 단계(PROPERTIES_SOLD)에 있을 때, 팔 땅 목록을 받는다.
    // 판 돈으로 통행료를 낸 뒤에는 인수를 선택할 수 없고 턴이 끝난다.
    private void HandleSellProperties(long senderId, SellPropertiesRequest request)
    {
        List<int> propertyIds = request.propertyIds ?? new List<int>();

        if (!Validate(senderId, GameMessageType.PROPERTIES_SOLD, out PlayerState player, propertyIds: propertyIds)) return;

        // 매각 창 시간이 끝나 화면이 대신 보낸 매각이면, 호스트가 대신 진행했을 때(AutoAct)와 같이 AFK로 표시한다
        if (request.isTimeout && !player.IsBot && afkPlayers.Add(senderId))
            Debug.Log($"[HostGameService] 매각 창 시간 초과: {player.Nickname} AFK로 표시합니다.");

        // 7, 8. 통행료를 낼 땅 위에 있어야 하고, 팔 땅 목록이 올바르고, 판 돈을 합쳐 통행료를 낼 수 있어야 한다
        SellPlan plan = TradeRules.CheckSell(state, gameData, player, propertyIds);
        if (RejectTrade(senderId, plan.Error)) return;

        state.WaitingType = null;
        Broadcast(GameMessageType.PROPERTIES_SOLD, new PropertiesSoldBroadcast { playerId = senderId, propertyIds = propertyIds });

        TradeRules.Sell(state, player, plan, propertyIds);
        Debug.Log($"[HostGameService] 매각: {player.Nickname} 땅 {propertyIds.Count}개 (+{plan.TotalAmount}), 통행료 {plan.Toll} 납부 (현금 {player.Money})");

        ProcessEndTurn();
    }

    // 규칙이 알려 준 거래 거절 이유를 요청한 사람에게 보낸다. 거절 이유가 있으면 true.
    private bool RejectTrade(long senderId, TradeError error)
    {
        switch (error)
        {
            case TradeError.None: return false;
            case TradeError.AlreadyOwned: SendError(senderId, "ALREADY_OWNED", "이미 주인이 있는 땅이에요"); return true;
            case TradeError.NotEnoughMoney: SendError(senderId, "NOT_ENOUGH_MONEY", "현금이 부족해요"); return true;
            case TradeError.NotOwner: SendError(senderId, "NOT_OWNER", "내 땅이 아니에요"); return true;
            case TradeError.CannotBuild: SendError(senderId, "CANNOT_BUILD", "건설할 수 없는 땅이에요"); return true;
            case TradeError.MaxLevel: SendError(senderId, "MAX_LEVEL", "이미 최고 단계예요"); return true;
            case TradeError.NotOthersProperty: SendError(senderId, "NOT_OTHERS_PROPERTY", "다른 사람의 땅이 아니에요"); return true;
            case TradeError.NotOnProperty: SendError(senderId, "NOT_ON_PROPERTY", "통행료를 낼 땅 위에 있지 않아요"); return true;
            case TradeError.DuplicateProperty: SendError(senderId, "DUPLICATE_PROPERTY", "같은 땅이 두 번 들어 있어요"); return true;
            case TradeError.SellNotOwner: SendError(senderId, "NOT_OWNER", "내 땅이 아닌 땅이 들어 있어요"); return true;
            case TradeError.SellNotEnough: SendError(senderId, "NOT_ENOUGH_MONEY", "판 돈을 합쳐도 통행료가 모자라요"); return true;
            default: SendError(senderId, "BAD_REQUEST", "요청을 처리하지 못했어요"); return true;
        }
    }

    // ───────────── 도착, 통행료, 파산 ─────────────

    // GameManager.ProcessArrival의 PROPERTY 부분
    // 땅에 도착했을 때 어떤 입력을 기다릴지는 규칙(TradeRules.ArriveAtProperty)이 정하고, 여기서는 그 결과대로 이어서 진행한다.
    private void ProcessPropertyArrival(PlayerState player, int propertyId)
    {
        PropertyArrival arrival = TradeRules.ArriveAtProperty(state, gameData, player, propertyId);

        switch (arrival.Kind)
        {
            case PropertyArrivalKind.MissingData:
                Debug.LogError($"[HostGameService] 땅 데이터 없음: propertyId {propertyId}");
                ProcessEndTurn();
                return;

            case PropertyArrivalKind.Purchase:
            case PropertyArrivalKind.Build:
                return; // 구매 또는 건설 요청을 기다린다
        }

        ProcessTollArrival(player, propertyId, arrival);
    }

    // GameManager.HandleTollCardChosen
    // 남의 땅에서 통행료 카드 단계(TOLL_CARD_CHOSEN)에 있을 때, 쓸 카드(또는 안 씀)를 받고 통행료를 낸다.
    // 쓸 수 없는 카드를 보내면(들고 있지 않음) 쓰지 않은 것으로 보고 그대로 낸다. (턴이 멈추지 않게)
    private void HandleChooseTollCard(long senderId, ChooseTollCardRequest request)
    {
        if (!Validate(senderId, GameMessageType.TOLL_CARD_CHOSEN, out PlayerState player)) return;

        TileData tile = BoardManager.Instance.GetTileData(player.Position);
        PropertyState landed = tile != null && tile.Type == TileType.PROPERTY ? GetProperty(tile.PropertyId) : null;
        if (landed == null || !landed.OwnerId.HasValue || landed.OwnerId.Value == senderId)
        {
            SendError(senderId, "NOT_ON_PROPERTY", "통행료를 낼 땅 위에 있지 않아요");
            return;
        }

        bool used = CardRules.UseTollCard(gameData, player, request.card);
        if (used) Debug.Log($"[HostGameService] 통행료 카드 사용: {player.Nickname} {request.card}");

        state.WaitingType = null;
        Broadcast(GameMessageType.TOLL_CARD_CHOSEN, new TollCardChosenBroadcast { playerId = senderId, card = used ? request.card : null });

        ProcessTollArrival(player, landed.PropertyId, TradeRules.PayTollOnArrival(state, gameData, player, landed.PropertyId));
    }

    // 남의 땅에 도착한 뒤(또는 통행료 카드를 고른 뒤) 규칙이 알려 준 결과대로 이어서 진행한다
    private void ProcessTollArrival(PlayerState player, int propertyId, PropertyArrival arrival)
    {
        Debug.Log($"[HostGameService] 남의 땅: {propertyId}번 (주인 {arrival.Owner.Nickname}, 통행료 {arrival.Toll})");

        switch (arrival.Kind)
        {
            case PropertyArrivalKind.ChooseTollCard:
                break; // 통행료 카드를 쓸지 고르기를 기다린다

            case PropertyArrivalKind.TollPaidAcquire:
                Debug.Log($"[HostGameService] 통행료: {player.Nickname} → {arrival.Owner.Nickname} {arrival.Toll}");
                break; // 인수 요청을 기다린다

            case PropertyArrivalKind.TollPaidEnd:
                Debug.Log($"[HostGameService] 통행료: {player.Nickname} → {arrival.Owner.Nickname} {arrival.Toll}");
                ProcessEndTurn();
                break;

            case PropertyArrivalKind.Sell:
                // 현금이 모자라지만 땅을 팔면 낼 수 있다. 팔 땅을 고르는 단계로 들어간다.
                Debug.Log($"[HostGameService] 현금 부족: {player.Nickname} 땅을 팔아서 통행료를 내야 합니다.");
                break;

            case PropertyArrivalKind.Bankrupt:
                // 전부 팔아도 모자라면 파산한다. 더블이어도 다음 플레이어로 넘어간다.
                Debug.Log($"[HostGameService] 현금과 땅을 모두 팔아도 통행료를 낼 수 없습니다: {player.Nickname} 파산");
                Bankrupt(player, arrival.Owner);
                StartTurn(GetNextPlayerId());
                break;
        }
    }

    // GameManager.HandleBankruptcy
    // 재산을 넘기고 파산 처리하는 일은 규칙(TradeRules.Bankrupt)이 하고, 여기서는 로그와 게임 종료를 처리한다.
    private void Bankrupt(PlayerState payer, PlayerState receiver)
    {
        BankruptResult result = TradeRules.Bankrupt(state, gameData, payer, receiver);
        if (result == BankruptResult.AlreadyBankrupt) return;

        Debug.Log($"[HostGameService] 파산: {payer.Nickname} (최종 {payer.FinalRank}위)");

        if (result == BankruptResult.LastPlayerLeft)
            EndGame("남은 플레이어가 1명입니다.");
    }

    // GameManager.HandleBankruptcyDeclared
    // 내 차례에 입력을 기다리는 동안(단계는 가리지 않는다) 스스로 파산한다. 재산은 은행으로 간다. (TradeRules.DeclareBankruptcy)
    // 파산한 사람은 관전만 하고, 더블이어도 다음 플레이어로 넘어간다. (통행료 파산과 같다)
    private void HandleDeclareBankruptcy(long senderId)
    {
        if (!Validate(senderId, null, out PlayerState player)) return;

        state.WaitingType = null;
        Broadcast(GameMessageType.BANKRUPTCY_DECLARED, new BankruptcyDeclaredBroadcast { playerId = senderId });

        BankruptResult result = TradeRules.DeclareBankruptcy(state, gameData, player);
        if (result != BankruptResult.AlreadyBankrupt) declaredBankruptcy.Add(player.PlayerId);
        Debug.Log($"[HostGameService] 파산 신청: {player.Nickname} (최종 {player.FinalRank}위)");

        if (result == BankruptResult.LastPlayerLeft)
            EndGame("남은 플레이어가 1명입니다.");

        StartTurn(GetNextPlayerId()); // 게임이 끝났으면 아무것도 하지 않는다
    }

    // GameManager.SetAfk (v1.3.2)
    // 상단바의 자리 비움 버튼. 자리는 남의 차례에도 비울 수 있으므로 차례와 단계를 가리지 않고 받는다. (Validate를 쓰지 않는다)
    // 켜면 바로 AFK로 표시해, 지금 이 사람의 입력을 기다리는 중이면 누른 때부터 AFK 시간(8초) 뒤 대신 진행한다.
    // 끄면 지금 기다리는 중인 입력을 일반 제한 시간으로 처음부터 다시 센다. (화면의 선택창도 같이 처음부터 센다: UIManager.RetimeSelectionTimer)
    // 알림은 보내지 않는다. AFK는 호스트와 그 사람의 화면(GameManager.isAfk)만 아는 값이다.
    private void HandleSetAfk(long senderId, SetAfkRequest request)
    {
        PlayerState player = GetPlayer(senderId);
        if (state.IsGameOver || player == null || player.IsBot || player.IsBankrupt) return;

        if (!request.afk)
        {
            if (!afkPlayers.Remove(senderId)) return;
            if (WaitingForId() == senderId) waited = 0f;
            Debug.Log($"[HostGameService] 자리 비움 해제: {player.Nickname}");
            return;
        }

        float leftBefore = WaitLimit(player) - waited; // 켜기 전에 남아 있던 시간
        if (!afkPlayers.Add(senderId)) return;

        // 기다린 시간을 AFK 기준으로 다시 맞춘다. 남은 시간이 8초보다 짧았으면 그대로 두어 누른다고 늦어지지 않게 한다
        if (WaitingForId() == senderId)
        {
            float limit = WaitLimit(player);
            waited = limit - Mathf.Min(limit, leftBefore);
        }
        Debug.Log($"[HostGameService] 자리 비움: {player.Nickname} AFK로 표시합니다.");
    }
    #endregion

    #region 자동 진행: 봇 차례, 제한 시간, AFK
    // 시간은 HostAutoPlayRunner가 매 프레임 Tick으로 흘려 준다. (기획서 7장)
    //
    // 대신 진행(제한 시간 초과, AFK)과 봇은 같은 전략이 판단하고, 사람과 같은 처리 함수(Handle...)를 호출한다. (원본 서버와 같다)
    // 거절도 같은 경로로 호출해야 턴이 멈추지 않는다.

    // 기다리는 시간(봇, AFK, 사람의 제한 시간)은 시간 규칙(TimeRules)이 정한다.
    // 화면의 선택창은 이보다 먼저 닫혀야 한다. 호스트가 먼저 움직이면 화면과 겹쳐 입력이 거절된다.

    private readonly HashSet<long> afkPlayers = new HashSet<long>(); // 제한 시간을 넘긴 사람. 요청을 보내거나 재접속하면 풀린다
    // 봇 전략. 성향과 너프 여부마다 하나씩 처음 필요할 때 만든다 (StrategyFor)
    private readonly Dictionary<(BotPersonality personality, bool nerfed), IBotStrategy> botStrategies = new Dictionary<(BotPersonality, bool), IBotStrategy>();

    // 지금 입력 단계를 얼마나 기다렸는지. 아래 세 값 중 하나라도 바뀌면 새 입력 단계로 보고 0부터 다시 센다.
    private float waited;
    private int waitTurn = -1;
    private int waitAction = -1;
    private GameMessageType? waitPhase;

    // 요청이 처리되어 알림이 나갈 때마다 올라간다. (더블처럼 같은 사람이 같은 단계를 다시 맡아도 새로 세기 위한 표시)
    private int actionSerial;

    /// <summary>이 호스트가 아직 진행 중인가. 끝났거나 다른 게임으로 바뀌었으면 false</summary>
    public bool IsRunning => current == this && !state.IsGameOver;

    // 봇 전략은 처음 필요할 때 만든다. (보드와 땅 가격표가 있는 게임 씬에서 만들어야 한다)
    // 판단할 때마다 고른다: 봇은 숫자의 성향(BotSettings.PersonalityOf)을 쓰고,
    // 살아 있는 사람 중 가장 높은 사람보다 앞서면 그 성향의 약한 판단(BotSettings.Nerfed)을 쓴다.
    // AFK인 사람도 전략으로 대신 진행하지만, 사람이므로 기본형이고 너프하지 않는다
    private IBotStrategy StrategyFor(PlayerState actor)
    {
        BotPersonality personality = actor.IsBot ? BotSettings.PersonalityOf(actor.BotNumber) : BotPersonality.Balanced;
        bool nerfed = actor.IsBot && BalanceRules.IsBotAheadOfHumans(state, gameData.Properties, actor.PlayerId);

        if (!botStrategies.TryGetValue((personality, nerfed), out IBotStrategy strategy))
        {
            BotSettings settings = BotSettings.For(personality); // 너프는 항상 원래 성향 값에서 한 번만 만든다
            if (nerfed) settings = settings.Nerfed();
            strategy = CreateStrategy(settings);
            botStrategies[(personality, nerfed)] = strategy;
        }
        return strategy;
    }

    private IBotStrategy CreateStrategy(BotSettings settings)
    {
        return new BasicBotStrategy(
            BoardManager.Instance.BoardData.Tiles,
            property => PropertyManager.Instance.GetToll(property, state.PropertyStates), // 관광지 줄 보너스까지 넣은 통행료
            PropertyManager.Instance.GetData,
            settings,
            state.Config.maxRound,
            message => Debug.Log($"[Bot] {message}"),
            s => RankingRules.Rank(s.PlayerStates, s.PropertyStates, gameData.Properties)); // 공격형의 목표 찾기
    }

    // ───────────── 시간 ─────────────

    public void Tick(float deltaTime)
    {
        if (!started || state.IsGameOver || state.WaitingType == null) return;

        PlayerState actor = GetPlayer(WaitingForId());
        if (actor == null || actor.IsBankrupt) return;
        if (actor.PlayerId == state.CurrentPlayerId) NoteTurn(actor.PlayerId); // 잠수 판정: 이 사람 차례가 이 라운드에 돌았다 (v1.3.3 7번)

        // 새 입력 단계가 시작되면 기다린 시간을 0부터 센다
        if (waitTurn != state.TurnNumber || waitAction != actionSerial || waitPhase != state.WaitingType)
        {
            waitTurn = state.TurnNumber;
            waitAction = actionSerial;
            waitPhase = state.WaitingType;
            waited = 0f;
        }

        waited += deltaTime;
        if (waited < WaitLimit(actor)) return;

        AutoAct(actor);
    }

    // 지금 누구의 입력을 기다리는지. (Tick, HandleSetAfk)
    // 인수 방지권 단계에서는 차례인 사람이 아니라 땅 주인의 입력을 기다린다 (봇이거나 AFK이면 주인 기준으로 대신 진행)
    private long WaitingForId()
    {
        long waitingFor = state.CurrentPlayerId;
        if (state.WaitingType == GameMessageType.TAKEOVER_SHIELD_CHOSEN)
        {
            PropertyState shieldProperty = WaitingShieldProperty();
            if (shieldProperty != null && shieldProperty.OwnerId.HasValue) waitingFor = shieldProperty.OwnerId.Value;
        }
        return waitingFor;
    }

    // 이 차례를 몇 초 기다렸다가 대신 진행할지. 사람의 제한 시간이 0 이하면 제한이 없다.
    private float WaitLimit(PlayerState actor)
    {
        // 뉴비 제한(v1.3): 매각과 세계여행 목적지는 뉴비 대신 호스트가 고르므로 봇처럼 기다린다
        bool autoLikeBot = actor.IsBot || BalanceRules.IsNewbieAutoPhase(actor, state.WaitingType);
        return TimeRules.HostWaitSeconds(state.Config, autoLikeBot, afkPlayers.Contains(actor.PlayerId));
    }

    // ───────────── 대신 진행 ─────────────

    // 봇이거나 제한 시간을 넘긴 차례를 대신 진행한다.
    private void AutoAct(PlayerState actor)
    {
        long id = actor.PlayerId;
        bool isBot = actor.IsBot;

        // 뉴비 제한 단계(매각, 세계여행 목적지)는 원래 호스트가 고르는 단계라 AFK로 표시하지 않는다
        if (!isBot && !BalanceRules.IsNewbieAutoPhase(actor, state.WaitingType) && afkPlayers.Add(id))
            Debug.Log($"[HostGameService] 제한 시간 초과: {actor.Nickname} AFK로 표시하고 대신 진행합니다.");

        // 대신 진행이 검증에 걸려 알림 없이 끝나더라도 매 프레임 되풀이하지 않게, 다시 처음부터 기다린다
        waited = 0f;

        TileData tile = BoardManager.Instance.GetTileData(actor.Position);
        int propertyId = tile != null ? tile.PropertyId : 0;

        switch (state.WaitingType)
        {
            case GameMessageType.DICE_ROLLED: // 봇과 AFK는 무인도 탈출권을 들고 있으면 항상 쓴다
                HandleRollDice(id, CardRules.CanUseIslandEscape(gameData, actor));
                break;

            case GameMessageType.DESTINATION_CHOSEN:
                HandleChooseDestination(id, new ChooseDestinationRequest { type = "CHOOSE_DESTINATION", destinationPosition = ChooseDestination(actor) });
                break;

            case GameMessageType.TOLL_DOUBLE_CHOSEN: // 통행료가 가장 비싼 내 땅을 고른다 (공격형은 목표의 길목에 있는 내 땅을 먼저)
            {
                int tollDoubleProperty = StrategyFor(actor).ChooseTollDoubleProperty(state, id);
                if (tollDoubleProperty == 0) tollDoubleProperty = CardRules.PickTollDoubleProperty(state, gameData, id);
                HandleChooseTollDouble(id, new ChooseTollDoubleRequest { type = "CHOOSE_TOLL_DOUBLE", propertyId = tollDoubleProperty });
                break;
            }

            // 구매, 건설, 인수는 봇과 제한 시간을 넘긴 사람 모두 같은 전략이 판단한다
            case GameMessageType.PROPERTY_PURCHASED:
                HandlePurchaseProperty(id, Decision("PURCHASE_PROPERTY", propertyId, WantsToPurchase(actor, propertyId)));
                break;

            case GameMessageType.BUILT: // 건설 할인권을 들고 있으면 항상 쓴다
            {
                PropertyDecisionRequest build = Decision("BUILD", propertyId, WantsToBuild(actor, propertyId));
                build.useBuildDiscount = CardRules.BuildDiscountPercent(gameData, actor) > 0;
                HandleBuild(id, build);
                break;
            }

            case GameMessageType.TAKEOVER_SHIELD_CHOSEN: // 땅 주인(봇, AFK)은 인수 방지권을 항상 쓴다
                HandleChooseTakeoverShield(id, new ChooseTakeoverShieldRequest { type = "CHOOSE_TAKEOVER_SHIELD", use = true });
                break;

            case GameMessageType.TOLL_CARD_CHOSEN: // 면제권을 먼저, 없으면 반값권을 쓴다
                HandleChooseTollCard(id, new ChooseTollCardRequest { type = "CHOOSE_TOLL_CARD", card = CardRules.PickTollCard(gameData, actor) });
                break;

            case GameMessageType.PROPERTY_ACQUIRED:
                HandleAcquireProperty(id, Decision("ACQUIRE_PROPERTY", propertyId, WantsToAcquire(actor, propertyId)));
                break;

            case GameMessageType.PROPERTIES_SOLD:
                HandleSellProperties(id, new SellPropertiesRequest { type = "SELL_PROPERTIES", propertyIds = ChooseSellProperties(actor) });
                break;

            case GameMessageType.CARD_DRAWN:
                HandleDrawCard(id);
                break;
        }
    }

    private static PropertyDecisionRequest Decision(string type, int propertyId, bool isAccept)
    {
        return new PropertyDecisionRequest { type = type, propertyId = propertyId, isAccept = isAccept };
    }

    // ───────────── 봇의 판단 ─────────────
    // 현금이 모자라 요청이 거절되어 턴이 멈추는 일이 없도록, 전략에 묻기 전에 현금과 조건을 먼저 확인한다.

    private bool WantsToPurchase(PlayerState actor, int propertyId)
    {
        PropertyState property = GetProperty(propertyId);
        if (property == null || property.OwnerId != null) return false;

        long price = PropertyManager.Instance.GetLandPrice(propertyId);
        return actor.Money >= price && StrategyFor(actor).ShouldPurchase(state, actor.PlayerId, propertyId, price);
    }

    private bool WantsToBuild(PlayerState actor, int propertyId)
    {
        PropertyState property = GetProperty(propertyId);
        PropertyData data = PropertyManager.Instance.GetData(propertyId);
        if (property == null || data == null || !data.CanBuild) return false;
        if (property.OwnerId != actor.PlayerId || property.BuildingLevel >= BuildingLevel.Hotel) return false;

        long cost = PropertyManager.Instance.GetBuildCost(propertyId, property.BuildingLevel + 1);
        cost = CardRules.DiscountedBuildCost(cost, CardRules.BuildDiscountPercent(gameData, actor)); // 할인권이 있으면 할인한 금액으로 판단한다
        return actor.Money >= cost && StrategyFor(actor).ShouldBuild(state, actor.PlayerId, propertyId, cost);
    }

    private bool WantsToAcquire(PlayerState actor, int propertyId)
    {
        PropertyState property = GetProperty(propertyId);
        if (property == null || !property.OwnerId.HasValue || property.OwnerId.Value == actor.PlayerId) return false;

        long price = PropertyManager.Instance.GetAcquireValue(property);
        return actor.Money >= price && StrategyFor(actor).ShouldAcquire(state, actor.PlayerId, propertyId, price);
    }

    // 통행료를 낼 땅 목록. 봇과 제한 시간을 넘긴 사람 모두 전략이 고른다.
    private List<int> ChooseSellProperties(PlayerState actor)
    {
        TileData tile = BoardManager.Instance.GetTileData(actor.Position);
        PropertyState landed = tile != null && tile.Type == TileType.PROPERTY ? GetProperty(tile.PropertyId) : null;
        if (landed == null) return new List<int>();

        long toll = PropertyManager.Instance.GetToll(landed, state.PropertyStates);
        return StrategyFor(actor).ChooseSellProperties(state, actor.PlayerId, toll, PropertyManager.Instance.GetSellValue);
    }

    // 세계여행 목적지. 전략이 고른 곳이 갈 수 없는 칸이면 갈 수 있는 첫 칸으로 간다.
    private int ChooseDestination(PlayerState actor)
    {
        int destination = StrategyFor(actor).ChooseTravelDestination(state, actor.PlayerId);
        if (IsValidDestination(destination)) return destination;

        int tileCount = BoardManager.Instance.TileCount;
        for (int i = 0; i < tileCount; i++)
        {
            if (i != actor.Position && IsValidDestination(i)) return i;
        }
        return destination;
    }

    // 보드 안의 칸이고 세계여행 칸 자체가 아니면 목적지로 고를 수 있다
    private bool IsValidDestination(int position)
    {
        return ArrivalRules.CheckDestination(gameData, position) == DestinationError.None;
    }
    #endregion

    #region 개발용 조회
    // 읽기만 하고 상태를 바꾸지 않는다.

    /// <summary>이 PC에서 진행 중인 게임 호스트. 없으면 null. (다른 PC가 호스트인 참가자라면 null)</summary>
    public static HostGameService Current => current;

    /// <summary>호스트가 가진 게임 상태</summary>
    public GameState DebugState => state;

    /// <summary>호스트가 지금까지 참가자들에게 보낸 진행 알림(주사위, 구매, 건설 등)의 수</summary>
    public int BroadcastCountForDebug => actionSerial;
    #endregion
}