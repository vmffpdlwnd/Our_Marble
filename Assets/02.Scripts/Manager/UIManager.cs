using System;
using System.Collections.Generic;
using DG.Tweening;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 게임 화면 UI 진입점. GameManager는 여기서 창과 연출을 꺼내 쓴다.
/// 창을 띄우는 함수가 (playerId, propertyId 같은) 값만 받아 필요한 데이터를 스스로 조회하고,
/// 버튼을 누르면 주석에 적힌 GameManager 함수를 호출한다.
/// 뷰 참조는 메뉴 Tools > Our Marble > Game UI 연결 로 채운다.
/// </summary>
/// <summary>제한 시간이 있는 선택창의 종류. 시간이 끝났을 때 어떤 창이었는지 알려주는 데 쓴다.</summary>
public enum SelectionKind
{
    RollDice,          // 주사위 굴리기
    PurchaseOrBuild,   // 땅 구매 / 건설
    Takeover,          // 인수
    Sell,              // 매각
    Destination,       // 세계여행 목적지
    IslandEscape,      // 무인도 탈출 방법
    HeldCard,          // 보관형 황금열쇠를 쓸지 (통행료 카드, 건설 할인권)
}

public class UIManager : MonoBehaviour
{
    public static UIManager Instance { get; private set; }

    [Header("HUD")]
    [SerializeField] private PlayerInfoView[] playerInfos = new PlayerInfoView[4];
    [SerializeField] private TopBarView topBar;
    [SerializeField] private CurrentTurnView currentTurn;
    [SerializeField] private DiceRollView diceRoll;
    [SerializeField] private DiceResultView diceResult;

    [Header("팝업")]
    [SerializeField] private PurchasePopupView purchase;
    [SerializeField] private TakeoverPopupView takeover;
    [SerializeField] private SellPopupView sell;
    [SerializeField] private IslandEscapeView islandEscape;
    [SerializeField] private CardDrawView cardDraw;
    [SerializeField] private DestinationSelectView destinationSelect;
    [SerializeField] private TileInfoView tileInfo;
    [SerializeField] private GameResultView gameResult;
    [SerializeField] private ExitConfirmView exitConfirm;
    [SerializeField] private SettingsView settings;
    [Tooltip("짧은 알림 (Canvas_Toast 프리팹). 위치 바꾸기를 당했을 때, 뉴비 자동 선택 안내에 쓴다.")]
    [SerializeField] private ToastView toast;

    [Header("데이터")]
    [Tooltip("황금열쇠 카드의 이름·설명·아이콘을 찾는 덱. CardManager가 쓰는 덱과 같은 에셋을 연결한다.")]
    [SerializeField] private CardDeckData cardDeck;
    [Tooltip("다른 플레이어가 뽑은 황금열쇠 카드를 보여주는 시간(초). 카드가 뒤집힌 뒤부터 센다.")]
    [SerializeField] private float otherCardShowSeconds = 2f;
    [Tooltip("게임이 끝난 뒤 결과를 보여 주는 시간(초). 이 시간이 지나면 확인을 누르지 않아도 방(로비)으로 돌아간다.")]
    [SerializeField] private float resultSeconds = 15f;
    [Header("선택 제한시간")]
    // 선택창의 제한시간은 시간 규칙(TimeRules)이 정한다. 호스트가 대신 진행하는 시간보다 먼저 닫힌다.
    [Tooltip("시간이 끝난 뒤 버튼을 잠그고 창을 닫기까지 기다리는 시간(초)")]
    [SerializeField] private float timeoutCloseDelay = 0.3f;
    private int maxRound = 30; // 상단바에 '라운드 N / 최대'로 보여줄 최대 라운드. 값은 GameManager가 SetMaxRound로 알려주고, 그 전까지는 이 기본값을 쓴다.

    #region 밖에서 연결하는 곳

    /// <summary>
    /// 특수 칸(PropertyData.CanBuild == false, 예: 카페)의 효과 설명을 돌려주는 함수. propertyId를 받아 문장을 돌려줍니다.
    /// 지정하지 않거나 빈 문장이면 기본 안내가 나옵니다. (설명 데이터가 PropertyData에 생기면 여기서 읽으면 됩니다.)
    /// </summary>
    public Func<int, string> PropertyEffectDescription { get; set; }

    /// <summary>
    /// 선택 제한시간이 끝나 창이 닫혔을 때 (어떤 창이었는지). UIManager는 창을 잠그고 닫기만 하고,
    /// 시간이 끝난 뒤의 처리(예: 구매하지 않기, 자동 주사위)는 구독하는 쪽(GameManager)이 정한다.
    /// </summary>
    public event Action<SelectionKind> SelectionTimedOut;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;

        CloseAllPopups(immediate: true);

        if (diceRoll != null)
        {
            // 굴리기 버튼은 기본적으로 잠겨 있고, 내 턴에 ShowRollDicePopup()을 부르면 켜진다
            diceRoll.SetInteractable(false);
            diceRoll.SetGauge(0f);
            // 무인도 표시는 갇힌 플레이어의 주사위 UI를 열 때만 켠다
            diceRoll.SetIslandTurns(0);
        }
        // 주사위 결과창이 닫히면 게이지를 비운다 (두 뷰가 이 오브젝트와 같은 수명이라 구독을 해제하지 않는다)
        if (diceResult != null && diceRoll != null) diceResult.Closed += () => diceRoll.SetGauge(0f);

        // 선택창이 열리면 제한시간을 세기 시작한다 (각 Show 함수는 손대지 않는다)
        HookSelectionTimer(diceRoll, SelectionKind.RollDice);
        HookSelectionTimer(purchase, SelectionKind.PurchaseOrBuild);
        HookSelectionTimer(takeover, SelectionKind.Takeover);
        HookSelectionTimer(sell, SelectionKind.Sell);
        HookSelectionTimer(destinationSelect, SelectionKind.Destination);
        HookSelectionTimer(islandEscape, SelectionKind.IslandEscape);

        // 상단바: 로비에서 넘어온 방 정보 표시, 설정은 설정 창 열기/닫기, 나가기는 확인 후 로비로 돌아간다
        // 파산 신청은 확인 후 호스트에 보낸다. 버튼의 상태는 매 프레임 RefreshBankruptButton이 맞춘다
        // 자리 비움은 누를 때마다 켜고 끈다. 버튼의 상태는 매 프레임 RefreshAfkButton이 맞춘다 (v1.3.2)
        if (topBar != null)
        {
            RefreshTopBarRoom();
            topBar.SetPassword(LobbyManager.CurrentRoom?.password); // 비밀번호 방이면 상단바에 보인다 (v1.3)
            topBar.SetCallbacks(settings != null ? settings.Open : (Action)null, RequestExit);
            topBar.SetBankruptButton(RequestBankruptcy);
            topBar.SetAfkButton(ToggleAfk);
        }

        AddGameGuide();
    }

    // 첫 게임의 따라 하기 안내 (v1.4.2 6번). 창이 처음 열릴 때 한 번씩 알려 준다. 순서가 저장되는 번호라 바꾸지 않고 뒤에 더한다
    private void AddGameGuide()
    {
        if (diceRoll == null) return;
        Transform roll = diceRoll.transform.Find("DiceRollPanel/RollButton");
        var guide = gameObject.AddComponent<GameGuide>();
        guide.Init(() => (settings != null && settings.IsOpen) || (exitConfirm != null && exitConfirm.IsOpen) || RulesGuidePopup.IsOpen || PlayerInfoPopup.IsOpen,
            roll != null ? roll.GetComponent<Image>() : null, roll != null ? roll.GetComponentInChildren<TMPro.TMP_Text>(true) : null);

        Func<RectTransform> dice = () => diceRoll.transform.Find("DiceRollPanel") as RectTransform;
        guide.Add("내 차례예요! 버튼을 꾹 눌렀다 떼면 주사위를 굴려요.\n더블이 나오면 한 번 더 굴려요.", () => diceRoll.IsOpen && diceRoll.CanRoll && diceRoll.IslandTurnsRemaining == 0, dice);
        guide.Add("지금은 영업정지예요.\n더블이 나오면 바로 풀려나요.", () => diceRoll.IsOpen && diceRoll.CanRoll && diceRoll.IslandTurnsRemaining > 0, dice);
        AddWindowHint(guide, purchase, "주인 없는 땅이에요. 사 두면 여기에 도착한 사람에게 통행료를 받아요.", () => !buildWindow);
        AddWindowHint(guide, purchase, "내 땅에 다시 왔어요. 건물을 지으면 통행료가 올라가요.", () => buildWindow);
        AddWindowHint(guide, takeover, "통행료를 내고도 돈이 넉넉해요. 이 땅을 인수하면 내 땅이 돼요.");
        AddWindowHint(guide, cardDraw, "황금열쇠 카드예요. 바로 쓰이는 카드도 있고, 들고 있다가 필요할 때 쓰는 카드도 있어요.", () => cardDraw.CanConfirm);
        AddWindowHint(guide, islandEscape, "탈출할 수 있는 카드가 있어요. 카드를 쓰거나, 아껴 두고 더블을 노려 보세요.");
        AddWindowHint(guide, sell, "통행료가 모자라요. 보드에서 팔 땅을 고르거나 자동 선택을 누른 다음, 매각 완료를 눌러요.", onBoard: true);
        AddWindowHint(guide, destinationSelect, "보드에서 칸을 하나 고르고, 창의 완료 버튼을 눌러요.", onBoard: true);
    }

    private static void AddWindowHint(GameGuide guide, UIView view, string text, Func<bool> when = null, bool onBoard = false)
    {
        // 창이 연결돼 있지 않아도 번호가 밀리지 않게 자리는 둔다
        guide.Add(text, () => view != null && view.IsOpen && (when == null || when()), () => view.transform.Find(view.PanelPath) as RectTransform, onBoard);
    }

    private bool buildWindow; // 땅 창을 건설로 열었는지 (구매와 건설이 같은 창을 쓴다)

    /// <summary>
    /// 상단바의 방 이름과 인원수를 맞춘다. 로비에서 들어왔으면 그 방 정보(LobbyManager.CurrentRoom)를,
    /// 재접속해서 방 정보가 없으면 서버가 게임 상태에 담아 준 방장(HostId)·최대 인원(MaxPlayers)을 쓴다.
    /// 둘 다 없으면 방 이름은 그대로 두고, 인원은 플레이어 수로 표시한다.
    /// </summary>
    private void RefreshTopBarRoom()
    {
        if (topBar == null) return;
        GameState state = State;
        var room = LobbyManager.CurrentRoom; // 로비를 거치지 않고 게임 씬만 실행하거나 재접속하면 null

        if (room != null)
        {
            var host = room.Players?.Find(p => p.playerId == room.hostId);
            topBar.SetRoom(LobbyManager.RoomTitle(room.roomName, host?.nickname));
            topBar.SetPlayerCount(room.Players != null ? room.Players.Count : 0, room.maxPlayers);
            return;
        }

        if (state == null || state.PlayerStates == null || state.PlayerStates.Count == 0) return;
        if (state.HostId.HasValue)
        {
            PlayerState host = GetPlayer(state.HostId.Value);
            topBar.SetRoom(LobbyManager.RoomTitle(state.RoomName, host?.Nickname));
        }
        int count = state.PlayerStates.Count;
        topBar.SetPlayerCount(count, state.MaxPlayers ?? count);
    }
    #endregion

    #region 화면 동기화 (재접속 · 지연)

    /// <summary>
    /// 재접속하거나 지연으로 화면이 서버 상태와 어긋났을 때, 화면(UI)만 지금 GameState에 맞춘다.
    /// GameState는 읽기만 하고 바꾸지 않으며, 서버에서 상태를 받아 오는 일도 하지 않는다.
    /// 화면과 달라진 부분만 평소 변할 때와 같은 연출로 바뀐다:
    /// 현금이 달라졌으면 숫자가 굴러가며 돈 변화 표시("입금"/"출금")가 뜨고, 등수는 뒤집히고, 파산이면 도장이 찍히고,
    /// 차례가 달라졌으면 차례 표시와 카드 강조가 바뀌고, 라운드가 달라졌으면 숫자가 튄다. 달라진 게 없으면 아무 일도 없다.
    /// 서버 상태를 받아 GameState를 갱신한 쪽(GameManager 또는 네트워크)이 그 뒤에 이 함수를 부르면 된다.
    /// </summary>
    public void RefreshUIFromGameState()
    {
        GameState state = State;
        if (state == null) return;

        for (int i = 0; i < state.PlayerStates.Count; i++)
        {
            PlayerInfoView view = GetPlayerInfo(i);
            if (view == null) continue;
            PlayerState player = state.PlayerStates[i];
            // 코인 연출 중인 사람은 연출이 도착하는 순간 돈 표시를 직접 갱신하므로 건너뛴다 (같은 변화가 두 번 뜨지 않게)
            if (transferPlayers.Contains(player.PlayerId)) continue;

            // 현재 초상화시스템이 미구현되어있기 때문에 view.SetProfile함수 안쓰고 임시로 생성한 SetName함수 씁니다. TODO: 초상화시스템, 색상시스템 도입하고나서 SetProfile쓰도록 고치기
            view.SetName(player.Nickname);
            Debug.Log($"UIManager - RefreshUIFromGameState - view.SetName({player.Nickname});");
            
            long delta = player.Money - view.CashTarget;
            view.SetMoney(player.Money, TotalAssetOf(player.PlayerId, player.Money));
            if (delta != 0) view.ShowMoneyChange(TakeMoneyReason(player.PlayerId, delta), delta);
            view.SetBankrupt(player.IsBankrupt); // 새로 파산했으면 도장 연출
        }
        UpdateRanks(); // 등수가 달라진 카드만 뒤집힌다
        RefreshHeldCards(); // 들고 있는 황금열쇠 아이콘

        // 차례: 화면에 강조된 카드와 서버의 현재 차례가 다르면 차례 표시를 바꾼다
        int turnIndex = IndexOf(state.CurrentPlayerId);
        PlayerInfoView shownTurn = turnIndex >= 0 ? GetPlayerInfo(turnIndex) : null;
        if (shownTurn != null && !shownTurn.IsTurnShown) ShowTurn(state.CurrentPlayerId);

        RefreshTopBarRoom(); // 재접속해서 들어온 경우에도 방 이름과 인원이 서버 상태에 맞게 보인다
        if (topBar != null) topBar.SetRound(DisplayRound(), maxRound, animate: true);
    }

    #endregion

    #region 나가기 · 파산 신청 · 돈 변화 구독
    /// <summary>
    /// 게임 화면에서 안드로이드의 뒤로 가기를 눌렀을 때. 앱을 바로 끄지 않고 나가기 버튼처럼 확인 창을 띄운다.
    /// 확인 창이 이미 떠 있으면(나가기, 파산 신청, 카드 사용 질문) 고르는 중이라 아무것도 하지 않는다.
    /// </summary>
    public void OnBackPressed()
    {
        if (exitConfirm != null && exitConfirm.IsOpen) return;
        RequestExit();
    }

    // 나가기 버튼: 로비로 돌아갈지 묻고, 확인하면 방과 연결을 정리한 뒤 돌아간다. (SceneFlow.LeaveGameToLobby)
    // 게임 중이고 파산하지 않았으면 이어하기로 돌아올 수 있다. 파산한 사람은 다시 들어올 수 없어서 그 점을 알린다.
    private void RequestExit()
    {
        bankruptConfirmOpen = false; // 같은 확인 창을 나가기가 쓴다

        GameState state = State;
        PlayerState me = state != null ? GetPlayer(LocalPlayerId) : null;
        bool playing = state != null && !state.IsGameOver;
        bool keepResume = playing && me != null && !me.IsBankrupt;
        bool bankrupt = playing && me != null && me.IsBankrupt;

        Action leave = () => SceneFlow.LeaveGameToLobby(keepResume);
        if (exitConfirm == null) { leave(); return; }

        if (bankrupt) exitConfirm.Show(leave, "나가면 다시 들어올 수 없어요.\n로비로 돌아갈까요?");
        else exitConfirm.Show(leave);
    }

    // 확인 창(exitConfirm)이 파산 신청을 묻는 중인지. 나가기와 같은 창을 쓰므로 구분해 둔다
    private bool bankruptConfirmOpen;

    // 파산 신청 버튼: 되돌릴 수 없으니 확인 창으로 한 번 더 묻고, 확인하면 GameManager가 호스트에 보낸다
    private void RequestBankruptcy()
    {
        if (Game == null || exitConfirm == null) return;

        bankruptConfirmOpen = true;
        exitConfirm.Show(() =>
        {
            bankruptConfirmOpen = false;
            if (Game != null) Game.DeclareBankruptcy(); // 그 사이 차례가 넘어갔으면 GameManager가 보내지 않는다
        }, "파산하면 땅과 현금을 모두 잃어요.\n남은 게임은 관전만 할 수 있어요.", "파산 신청");
    }

    // 파산 신청 버튼을 게임 상태에 맞춘다. 살아 있는 동안 보이고, 내 차례에 입력을 기다릴 때만 눌린다.
    // 누를 수 없게 되면(차례가 넘어감, 제한 시간이 지나 대신 진행됨) 열어 둔 파산 확인 창도 닫는다.
    private void RefreshBankruptButton()
    {
        if (topBar == null) return;

        GameState state = State;
        PlayerState me = state != null ? GetPlayer(LocalPlayerId) : null;
        bool visible = me != null && !me.IsBankrupt && !state.IsGameOver;
        bool canDeclare = visible && state.CurrentPlayerId == me.PlayerId && state.WaitingType != null;
        topBar.SetBankruptState(visible, canDeclare);

        if (!bankruptConfirmOpen) return;
        if (exitConfirm == null || !exitConfirm.IsOpen) bankruptConfirmOpen = false; // 취소로 닫힘
        else if (!canDeclare)
        {
            bankruptConfirmOpen = false;
            exitConfirm.Close();
        }
    }

    // 자리 비움 버튼 (v1.3.2): 누를 때마다 켜고 끈다. 켜면 내 차례를 AFK 시간(8초) 뒤 대신 진행한다
    private void ToggleAfk()
    {
        if (Game == null) return;
        bool afk = !Game.isAfk;
        Game.SetAfk(afk);
        if (Game.isAfk != afk) return; // 보내지 않았다 (파산했거나 게임이 끝남)
        RetimeSelectionTimer(afk); // 세고 있던 선택창 시간도 바로 바꾼다 (50초 → 5초)
        ShowToast(afk ? "자리 비움: 내 차례는 잠시 뒤 대신 진행해요" : "자리로 돌아왔어요");
    }

    // 자리 비움 버튼을 게임 상태에 맞춘다. 살아 있는 동안 보이고, 글자는 AFK인지(GameManager.isAfk)를 따른다.
    // AFK는 직접 고르거나 대신 진행될 때도 바뀌므로(GameManager.HandleRoutine) 매 프레임 맞춘다
    private void RefreshAfkButton()
    {
        if (topBar == null) return;

        GameState state = State;
        PlayerState me = state != null ? GetPlayer(LocalPlayerId) : null;
        bool visible = Game != null && me != null && !me.IsBankrupt && !state.IsGameOver;
        topBar.SetAfkState(visible, visible && Game.isAfk);
    }

    // 무인도 배지 (v1.3.2): 갇힌 사람의 플레이어 카드에 남은 영업정지 턴을 보여 준다.
    // 남은 턴은 무인도 도착, 탈출 실패, 탈출, 자리 바꾸기, 탈출권, 재접속 동기화로 바뀌어서 매 프레임 GameState와 맞춘다. (바뀔 때만 다시 그린다)
    private void RefreshIslandBadges()
    {
        GameState state = State;
        if (state == null || state.PlayerStates == null) return;

        for (int i = 0; i < state.PlayerStates.Count; i++)
        {
            PlayerInfoView view = GetPlayerInfo(i);
            if (view == null) continue;
            PlayerState player = state.PlayerStates[i];
            view.SetIslandTurns(player.IsBankrupt ? 0 : player.IslandTurnsRemaining);
        }
    }

    // 돈이 바뀌면 EconomyManager가 알려준다. 돈 표시와 연출은 여기서 갱신한다.
    private void OnEnable()
    {
        EconomyManager.OnMoneyChanged += HandleMoneyChanged;
        Loc.Changed += OnLanguageChanged;
    }

    private void OnDisable()
    {
        EconomyManager.OnMoneyChanged -= HandleMoneyChanged;
        Loc.Changed -= OnLanguageChanged;
    }

    // 게임 중에 언어를 바꾸면 코드가 한 번 넣고 끝나는 글(카드의 이름과 등수, 차례 표시의 이름)을 지금 언어로 다시 쓴다.
    // (프리팹과 씬의 글은 LocalizedText가, 보드 칸 이름은 BoardController가 따로 다시 쓴다)
    private void OnLanguageChanged()
    {
        GameState state = State;
        if (state == null) return;

        for (int i = 0; i < state.PlayerStates.Count; i++)
        {
            PlayerInfoView view = GetPlayerInfo(i);
            if (view == null) continue;
            view.SetName(NameOf(state.PlayerStates[i].PlayerId));
            view.RefreshRankText();
            view.RefreshTagText();
        }

        if (currentTurn != null && currentTurn.IsOpen && shownTurnIndex >= 0 && shownTurnIndex < state.PlayerStates.Count)
            currentTurn.SetName(NameOf(state.PlayerStates[shownTurnIndex].PlayerId));
    }
    #endregion

    #region 창 띄우기 (GameManager가 호출)

    // 자유여행으로 가고싶은 칸을 선택하는 창을 띄워주는 함수입니다.
    // 보드가 칸을 눌릴 때마다 CheckTileValidForTravel(고른 칸 번호들)을 부르고, 하나만 골라졌을 때 "여행지 선택 완료" 버튼이 켜집니다.
    // 완료 버튼을 누르면 GameManager로 목적지를 넘깁니다.
    public void ShowChooseDestinationPopup()
    {
        chooseDestinationMode = true;
        chooseTollDoubleMode = false;
        travelTileIndex = -1;
        if (diceRoll != null) diceRoll.SetInteractable(false); // 목적지를 고르는 동안에는 주사위를 굴릴 수 없다

        // 보드를 여행지 선택 모드로 바꾼다
        BoardManager.Instance.ChangeToSelectTravelMode();

        if (destinationSelect != null) destinationSelect.Show(CompleteDestination); // 완료 버튼은 꺼진 상태로 시작
    }

    // 통행료 2배 카드: 통행료를 2배로 받을 내 땅을 고르는 창을 띄웁니다.
    // 세계여행 목적지 고르기와 같은 화면(보드에서 칸 고르기 + 완료 버튼)을 쓰고, 내 땅을 골랐을 때만 완료 버튼이 켜집니다.
    public void ShowChooseTollDoublePopup()
    {
        chooseDestinationMode = true;
        chooseTollDoubleMode = true;
        travelTileIndex = -1;
        if (diceRoll != null) diceRoll.SetInteractable(false);

        BoardManager.Instance.ChangeToSelectTravelMode();

        if (destinationSelect != null) destinationSelect.Show(CompleteDestination, "통행료 2배", "보드에서 통행료를 2배로 받을 내 땅을 선택하세요");
    }

    // 통행료 2배 땅 고르기 중인지 (목적지 고르기 화면을 같이 쓴다)
    private bool chooseTollDoubleMode;

    // 통행료 2배로 고를 수 있는 칸인지: 내가 주인인 땅
    private bool IsMyPropertyTile(int tileIndex)
    {
        TileData tile = BoardManager.Instance != null ? BoardManager.Instance.GetTileData(tileIndex) : null;
        if (tile == null || tile.Type != TileType.PROPERTY || Game == null) return false;
        PropertyState property = Game.GetPropertyState(tile.PropertyId);
        return property != null && property.OwnerId == LocalPlayerId;
    }

    /// <summary>
    /// 보드의 칸을 누를 때마다 BoardManager가 부르는 함수입니다. tileIndexes: 지금 고른 칸 번호들.
    /// 정확히 1개일 때만 "여행지 선택 완료" 버튼을 켭니다. (칸의 종류는 따로 보지 않습니다)
    /// </summary>
    public void CheckTileValidForTravel(List<int> tileIndexes)
    {
        bool valid = tileIndexes != null && tileIndexes.Count == 1;
        if (valid && chooseTollDoubleMode) valid = IsMyPropertyTile(tileIndexes[0]); // 통행료 2배는 내 땅만
        travelTileIndex = valid ? tileIndexes[0] : -1;
        if (destinationSelect != null) destinationSelect.SetCompleteInteractable(valid);
    }

    private int travelTileIndex = -1; // CheckTileValidForTravel이 마지막으로 확인한 여행지 칸

    // "여행지 선택 완료" 버튼
    private void CompleteDestination()
    {
        if (travelTileIndex < 0) return;
        int destination = travelTileIndex;
        bool tollDouble = chooseTollDoubleMode;
        chooseDestinationMode = false;
        chooseTollDoubleMode = false;
        travelTileIndex = -1;
        if (destinationSelect != null) destinationSelect.Close();

        // 보드를 다시 둘러보기 모드로 되돌린다
        BoardManager.Instance.ChangeToInspectMode();

        // 고른 칸을 GameManager로 넘긴다 (통행료 2배면 고른 땅, 아니면 세계여행 목적지)
        if (Game == null) return;
        if (tollDouble) Game.ChooseTollDoubleTile(destination);
        else Game.ChooseDestination(destination);
    }

    /// <summary>목적지 선택 창이 떠 있고 칸을 고르기를 기다리는 중인지</summary>
    public bool IsChoosingDestination => chooseDestinationMode;

    // 주사위 굴리기 버튼이 있는 창을 띄워주는 함수입니다.
    // 굴리기 버튼을 누르면 GameManager.RollDice() 를 호출합니다.
    // 현재 차례 플레이어가 무인도에 갇혀 있으면 남은 턴도 함께 보여줍니다.
    // useIslandEscape: 무인도 탈출권을 쓰기로 골랐으면 true. 남은 영업정지 턴을 보여 주지 않고, 굴릴 때 카드를 쓰겠다고 함께 보낸다
    public void ShowRollDicePopup(bool useIslandEscape = false)
    {
        if (diceRoll == null) return;

        PlayerState player = CurrentPlayer;
        int islandTurns = player != null && !useIslandEscape ? player.IslandTurnsRemaining : 0;
        diceRoll.Show(power =>
        {
            // 버튼을 누르는 즉시 결과를 요청하고, 결과(ShowDiceResult)가 올 때까지 주사위는 구르는 상태로 둡니다.
            // 나중에는 Game.RollDice() 대신 서버 요청을 보내고, 응답을 받을 때 ShowDiceResult를 부르면 됩니다.
            if (diceResult != null) diceResult.StartRolling();
            if (Game != null) Game.RollDice(useIslandEscape);
        }, islandTurns);
    }

    // 무인도에서 내 차례가 시작될 때 무인도 탈출권을 쓸지 묻는다. (GameManager.HandleRollDicePrompt)
    // "주사위 더블"을 고르면 평소처럼 더블을 노리고, "카드 사용"을 고르면 굴릴 때 카드를 쓴다.
    // 이 창과 이어지는 굴리기 창은 제한시간 하나를 나눠 쓴다. (호스트는 차례 하나를 한 번만 기다리므로, 굴리기 창이 시간을 새로 받으면 호스트가 먼저 움직인다)
    // 시간이 지나 이 창이 닫히면 아무것도 보내지 않고, 호스트가 대신 진행한다. (대신 진행은 카드를 쓴다)
    public void ShowIslandEscapeChoice()
    {
        if (islandEscape == null) { ShowRollDicePopup(); return; }

        PlayerState player = CurrentPlayer;
        CardData card = FindHeldCard(player, CardEffectType.IslandEscape);
        if (card == null) { ShowRollDicePopup(); return; }

        int turns = Mathf.Max(1, player.IslandTurnsRemaining);
        islandEscape.ShowHeldCardChoice(turns, CardDisplay.Name(card),
            () => ContinueToRoll(false),
            () => ContinueToRoll(true));
    }

    // 플레이어가 들고 있는 이 종류의 보관형 카드. 없으면 null (카드 데이터는 덱에서 찾는다)
    private CardData FindHeldCard(PlayerState player, CardEffectType type)
    {
        if (player == null || player.HeldCardIds == null || cardDeck == null) return null;
        foreach (int id in player.HeldCardIds)
        {
            CardData card = cardDeck.FindById(id);
            if (card != null && card.effectType == type) return card;
        }
        return null;
    }

    // 무인도 탈출 창에서 고른 뒤 굴리기 창을 띄운다. 남은 제한시간을 굴리기 창이 이어받는다
    private void ContinueToRoll(bool useIslandEscape)
    {
        carryTimerRemaining = timerWindow == islandEscape ? timerRemaining : -1f;
        ShowRollDicePopup(useIslandEscape);
    }

    // 빈 땅을 사거나 사지 않는 버튼이 있는 창을 띄워주는 함수입니다.
    // 사기 버튼을 누르면 GameManager.PurchaseProperty(playerId, propertyId) 를 호출합니다.
    // 사지않기 버튼을 누르면 GameManager.DeclinePropertyPurchase(playerId, propertyId) 를 호출합니다.
    // 이 창은 빈 땅 전용입니다. (내 땅의 건설은 GameManager가 ShowBuildPopup으로 따로 부릅니다.)
    // 땅 구매 창은 '건물(땅 구매)'만 고를 수 있고, 별 카드는 구매 뒤 건설 단계라 잠겨서 보입니다.
    // isPurchasable: 구매할 수 있는지 여부입니다. GameManager가 판단해서 넘겨주세요. (UIManager는 판단하지 않습니다)
    //   false이면 건물 카드가 "금액 부족"으로 잠기고, 창이 뜰 때 아무것도 선택되지 않은 상태로 시작하며,
    //   구매 버튼은 켜지지 않습니다. (사지않기는 누를 수 있습니다)
    public void ShowPurchasePropertyPopup(long playerId, long propertyId, bool isPurchasable)
    {
        if (purchase == null) return;

        buildWindow = false;
        int id = (int)propertyId;
        PropertyData data = PropertyManager.Instance.GetData(id);
        PlayerState player = GetPlayer(playerId);
        long landPrice = PropertyManager.Instance.GetLandPrice(id); // 구매 비용은 땅값 (PropertyManager에서 조회)

        var options = new List<PurchasePopupView.Option>
        {
            new PurchasePopupView.Option
            {
                TargetLevel = BuildingLevel.Land,
                Cost = landPrice,
                Toll = data != null ? data.GetToll(BuildingLevel.Land) : 0,
                Locked = !isPurchasable,
                LockReason = isPurchasable ? null : "금액 부족",
                ShowInfoWhenNone = !isPurchasable, // 구매할 수 없어도 이용료·구매 비용은 보여준다
            }
        };

        // 특수 칸(PropertyData.CanBuild == false)은 건물(땅)만 살 수 있고 별 건설이 없어서, 별 카드 대신 효과 설명을 보여준다
        bool special = data != null && !data.CanBuild;
        if (special)
        {
            purchase.Show(TileName(id), TileImageOf(id), options, player != null ? player.Money : 0,
                level => { if (Game != null) Game.PurchaseProperty(playerId, id); },
                () => { if (Game != null) Game.DeclinePropertyPurchase(playerId, id); },
                OwnerLabel(GetProperty(id)), SpecialDescription(id));
            return;
        }

        long buildCostSum = 0; // 별 1개, 2개, 3개까지 짓는 데 드는 누적 건설비 (참고용)
        for (int i = (int)BuildingLevel.Villa; i <= (int)BuildingLevel.Hotel; i++)
        {
            var level = (BuildingLevel)i;
            if (data != null) buildCostSum += data.GetBuildCost(level);

            options.Add(new PurchasePopupView.Option
            {
                TargetLevel = level,
                Cost = buildCostSum,
                Toll = data != null ? data.GetToll(level) : 0,
                Locked = true,
                LockReason = "다음 단계",
            });
        }

        purchase.Show(TileName(id), TileImageOf(id), options, player != null ? player.Money : 0,
            level => { if (Game != null) Game.PurchaseProperty(playerId, id); },
            () => { if (Game != null) Game.DeclinePropertyPurchase(playerId, id); },
            OwnerLabel(GetProperty(id)));
    }

    // 건설하기 & 건설하지않기 버튼이 있는 창을 띄워주는 함수입니다.
    // 건설하기 버튼을 누르면 GameManager.Build(playerId, propertyId) 를 호출합니다.
    // 건설하지않기 버튼을 누르면 GameManager.DeclineBuild(playerId, propertyId) 를 호출합니다.
    // 건물 → 별 1개 → 2개 → 3개 카드가 모두 보이고, 지금 지을 수 있는 다음 단계만 고를 수 있습니다.
    // isBuildable: 건설할 수 있는지 여부입니다. GameManager가 판단해서 넘겨주세요. (UIManager는 판단하지 않습니다)
    //   false이면 다음 단계 카드가 "금액 부족"으로 잠기고, 창이 뜰 때 아무것도 선택되지 않은 상태로 시작하며,
    //   건설 버튼은 켜지지 않습니다. (건설하지않기는 누를 수 있습니다)
    public void ShowBuildPopup(long playerId, int propertyId, bool isBuildable)
    {
        if (purchase == null) return;

        buildWindow = true;
        PropertyState state = GetProperty(propertyId);
        PropertyData data = PropertyManager.Instance.GetData(propertyId);
        PlayerState player = GetPlayer(playerId);
        if (state == null || data == null) return;

        // 특수 칸(PropertyData.CanBuild == false)은 별 건설이 없어서, 구매창처럼 특수 칸 모양(배지·효과 설명)으로 보여준다.
        // 지을 수 있는 단계가 없으니 건설 버튼은 꺼져 있고 "건설하지않기"만 누를 수 있다. 정보칸에는 현재 이용료를 보여준다.
        if (!data.CanBuild)
        {
            var specialOptions = new List<PurchasePopupView.Option>
            {
                new PurchasePopupView.Option
                {
                    TargetLevel = BuildingLevel.Land,
                    Toll = ActualToll(data, state, state.BuildingLevel), // 관광지는 줄 보너스를 받지 않지만, 통행료 2배는 받는다
                    BaseToll = data.GetToll(state.BuildingLevel),
                    Locked = true,
                    LockReason = "보유 중",
                    ShowInfoWhenNone = true,
                }
            };
            purchase.Show(TileName(propertyId), TileImageOf(propertyId), specialOptions, player != null ? player.Money : 0,
                level => { if (Game != null) Game.Build(playerId, propertyId); },
                () => { if (Game != null) Game.DeclineBuild(playerId, propertyId); },
                OwnerLabel(state), SpecialDescription(propertyId));
            return;
        }

        int current = (int)state.BuildingLevel;
        var options = new List<PurchasePopupView.Option>();
        long pending = 0; // 다음 단계부터 해당 단계까지 더한 건설비

        for (int i = (int)BuildingLevel.Land; i <= (int)BuildingLevel.Hotel; i++)
        {
            var level = (BuildingLevel)i;
            var option = new PurchasePopupView.Option { TargetLevel = level, Toll = ActualToll(data, state, level), BaseToll = data.GetToll(level) };

            if (i <= current)
            {
                option.Locked = true;
                option.LockReason = "보유 중";
                option.Owned = true; // 별 단계 표시에 보유한 단계까지 채워 보여준다

                // 이미 최고 단계(호텔)라 더 지을 곳이 없어도, 정보창에는 호텔의 이용료를 보여준다. (구매 비용은 없다)
                if (level == BuildingLevel.Hotel)
                {
                    option.Cost = 0;
                    option.ShowInfoWhenNone = true;
                }
            }
            else
            {
                pending += data.GetBuildCost(level);
                option.Cost = pending;

                // 할인 없이는 모자라고 건설 할인권으로만 지을 수 있으면, 다음 단계 건설비를 할인한 금액으로 보여 준다 (ConfirmBuild가 묻지 않고 쓴다)
                if (i == current + 1 && player != null && player.Money < pending)
                {
                    CardData discount = FindHeldCard(player, CardEffectType.BuildDiscount);
                    if (discount != null) option.Cost = CardRules.DiscountedBuildCost(pending, discount.amount);
                }

                if (i > current + 1)
                {
                    option.Locked = true;
                    option.LockReason = "다음 단계";
                }
                else if (!isBuildable)
                {
                    option.Locked = true;
                    option.LockReason = "금액 부족";
                    option.ShowInfoWhenNone = true; // 지을 수 없어도 이용료·건설 비용은 보여준다
                }
            }
            options.Add(option);
        }

        purchase.Show(TileName(propertyId), TileImageOf(propertyId), options, player != null ? player.Money : 0,
            level => ConfirmBuild(playerId, propertyId),
            () => { if (Game != null) Game.DeclineBuild(playerId, propertyId); },
            OwnerLabel(state));
    }

    // 건설 창에서 건설을 눌렀을 때. 건설 할인권을 들고 있으면 쓸지 묻는다.
    // 할인 없이는 돈이 모자라면(할인해야만 지을 수 있으면) 묻지 않고 쓴다.
    private void ConfirmBuild(long playerId, int propertyId)
    {
        if (Game == null) return;

        PlayerState player = GetPlayer(playerId);
        PropertyState state = GetProperty(propertyId);
        CardData card = FindHeldCard(player, CardEffectType.BuildDiscount);
        if (card == null || state == null || exitConfirm == null)
        {
            Game.Build(playerId, propertyId);
            return;
        }

        long cost = PropertyManager.Instance.GetBuildCost(propertyId, state.BuildingLevel + 1);
        long discounted = CardRules.DiscountedBuildCost(cost, card.amount);
        if (player.Money < cost)
        {
            Game.Build(playerId, propertyId, true, true);
            return;
        }

        AskUseHeldCard("{0}을(를) 쓸까요?\n건설비 <s>{1}</s> {2}",
            new object[] { CardDisplay.Name(card), UIPalette.Money(cost), UIPalette.Money(discounted) },
            () => Game.Build(playerId, propertyId, true, true),
            () => Game.Build(playerId, propertyId, true, false));
    }

    // 남의 땅에 도착해 통행료를 내기 전에 통행료 카드를 쓸지 묻는다. (GameManager.HandleTollCardPrompt)
    // 면제권과 반값권을 둘 다 들고 있으면 면제권부터 묻고, 안 쓰면 반값권을 묻는다. (둘 다 안 쓰면 그대로 낸다)
    public void ShowTollCardChoice(long toll)
    {
        if (Game == null) return;

        PlayerState player = CurrentPlayer;
        CardData free = FindHeldCard(player, CardEffectType.TollFree);
        CardData half = FindHeldCard(player, CardEffectType.TollHalf);
        if (exitConfirm == null || (free == null && half == null))
        {
            Game.ChooseTollCard(null);
            return;
        }

        const string message = "{0}을(를) 쓸까요?\n통행료 <s>{1}</s> {2}";
        Action askHalf = () => AskUseHeldCard(message,
            new object[] { CardDisplay.Name(half), UIPalette.Money(toll), UIPalette.Money(CardRules.ApplyTollCard(toll, CardEffectType.TollHalf)) },
            () => Game.ChooseTollCard(CardEffectType.TollHalf),
            () => Game.ChooseTollCard(null));

        if (free == null) { askHalf(); return; }

        AskUseHeldCard(message,
            new object[] { CardDisplay.Name(free), UIPalette.Money(toll), UIPalette.Money(0) },
            () => Game.ChooseTollCard(CardEffectType.TollFree),
            half != null ? askHalf : () => Game.ChooseTollCard(null));
    }

    // 내 땅을 남이 인수하려 할 때 인수 방지권을 쓸지 묻는다. (GameManager.HandleTakeoverShieldPrompt, 땅 주인의 화면)
    public void ShowTakeoverShieldChoice(long acquirerId, int propertyId)
    {
        if (Game == null) return;

        CardData card = FindHeldCard(GetPlayer(LocalPlayerId), CardEffectType.TakeoverShield);
        if (exitConfirm == null || card == null)
        {
            Game.ChooseTakeoverShield(false);
            return;
        }

        AskUseHeldCard("{0}님이 {1}을(를) 인수하려고 해요.\n{2}을(를) 쓸까요?",
            new object[] { NameOf(acquirerId), TileName(propertyId), CardDisplay.Name(card) },
            () => Game.ChooseTakeoverShield(true),
            () => Game.ChooseTakeoverShield(false));
    }

    /// <summary>보관형 카드를 묻는 창이 떠 있으면 시간 종료 처리 없이 닫는다.</summary>
    public void CloseHeldCardQuestion()
    {
        if (exitConfirm == null || timerWindow != exitConfirm || timerKind != SelectionKind.HeldCard) return;
        StopSelectionTimer();
        exitConfirm.Close();
    }

    // 보관형 카드를 쓸지 묻는 창 (확인 창을 같이 쓴다). 바로 앞 창(건설 창, 앞의 카드 질문)의 남은 제한시간을 이어받는다.
    // 시간이 지나면 창이 닫히고 아무것도 보내지 않는다. 호스트가 대신 진행하고, 대신 진행은 카드를 쓴다.
    private void AskUseHeldCard(string message, object[] args, Action onUse, Action onSkip)
    {
        carryTimerRemaining = timerWindow != null ? timerRemaining : -1f;
        exitConfirm.Show(onUse, message, "카드 사용", "안 쓰기", onSkip, args);
        BeginSelectionTimer(exitConfirm, SelectionKind.HeldCard);
    }

    // 특수 칸(별 건설 없음)의 효과 설명. PropertyEffectDescription이 없거나 비어 있으면 기본 안내
    private string SpecialDescription(int propertyId)
    {
        string description = PropertyEffectDescription != null ? PropertyEffectDescription(propertyId) : null;
        return string.IsNullOrEmpty(description) ? Loc.T("특수 칸이에요. 별 건설 없이 건물만 구매할 수 있어요.") : description;
    }

    // 구매·건설 창의 타일 사진에 붙는 소유자 표시. 주인이 없으면 "빈 땅", 있으면 인수창처럼 "● 이름 님의 땅"
    private string OwnerLabel(PropertyState property)
    {
        if (property == null || !property.OwnerId.HasValue) return Loc.T("빈 땅");
        long ownerId = property.OwnerId.Value;
        return Loc.T("<color={0}>●</color> {1} 님의 땅", UIPalette.Hex(UIPalette.PlayerColor(ColorIndexOf(ownerId))), NameOf(ownerId));
    }

    // 인수하기 & 인수하지않기 버튼이 있는 창을 띄워주는 함수입니다.
    // 인수하기 버튼을 누르면 GameManager.AcquireProperty(playerId, propertyId) 를 호출합니다.
    // 인수하지않기 버튼을 누르면 GameManager.DeclineAcquireProperty(playerId, propertyId) 를 호출합니다.
    public void ShowAcquirePropertyPopup(long playerId, int propertyId)
    {
        if (takeover == null) return;

        PropertyState state = GetProperty(propertyId);
        PlayerState player = GetPlayer(playerId);
        if (state == null) return;

        long ownerId = state.OwnerId ?? 0;
        long price = PropertyManager.Instance.GetAcquireValue(state);

        // 특수 칸(별 건설 없음)은 별 단계 대신 "특수 칸" 배지와 땅 효과 설명으로 보여준다
        takeover.Show(TileName(propertyId), TileImageOf(propertyId), state.BuildingLevel,
            NameOf(ownerId), ColorIndexOf(ownerId), price, player != null ? player.Money : 0,
            () => { if (Game != null) Game.AcquireProperty(playerId, propertyId); },
            () => { if (Game != null) Game.DeclineAcquireProperty(playerId, propertyId); },
            PropertyManager.Instance.GetData(propertyId) is { CanBuild: false } ? SpecialDescription(propertyId) : null);
    }

    // 매각할 자산들을 선택할 수 있는 창을 띄워주는 함수입니다.
    // 선택 완료 버튼을 누르면 GameManager.SellProperties(payerId, receiverId, List<int> propertyIds, long requiredAmount) 를 호출합니다.
    // 팔 땅은 보드에서 고릅니다. 보드가 칸을 눌릴 때마다 CheckTilesValidForSell(고른 칸 번호들)을 불러주세요.
    // 고른 땅의 매각가 합 + 현금이 requiredAmount보다 작으면 선택 완료 버튼이 활성화되지 않습니다.
    public void ShowSellPropertiesPopup(long payerId, long receiverId, long requiredAmount)
    {
        if (sell == null) return;

        ExitSellMode();
        sellSession++;
        sellMode = true;
        sellPayerId = payerId;
        sellReceiverId = receiverId;
        sellRequired = requiredAmount; // 필요한 금액을 보관해 두었다가 CheckTilesValidForSell에서 쓴다
        selectedSellPropertyIds.Clear();

        // 보드를 매각 자산 선택 모드로 바꾼다
        BoardManager.Instance.ChangeToSelectSellMode();

        PlayerState payer = GetPlayer(payerId);

        sell.Show(requiredAmount, payer != null ? payer.Money : 0, AutoSelectSell, CompleteSell);
        sell.SetCompleteInteractable(false); // 아무것도 고르지 않은 처음에는 꺼진 상태
    }

    #endregion

    #region 보드 칸 클릭

    /// <summary>
    /// 둘러보기 모드에서 보드의 칸을 눌렀을 때 불러주세요. 땅이면 땅 정보 창을 띄웁니다.
    /// (여행지·매각 자산 선택은 보드가 CheckTileValidForTravel / CheckTilesValidForSell로 알려줍니다.)
    /// </summary>
    public void OnBoardTileClicked(int tileIndex)
    {
        TileData tile = BoardManager.Instance.GetTileData(tileIndex);
        if (tile == null || tile.Type != TileType.PROPERTY) return;
        SoundManager.Play(Sfx.TileClick);
        ShowTileInfoPopup(tile.PropertyId);
    }

    private bool chooseDestinationMode;

    #endregion

    #region 매각

    private bool sellMode;
    private int sellSession;            // 매각을 시작하거나 끝낼 때마다 늘려서, 늦게 도착한 시간 초과 처리가 이미 끝난 매각에 자동 매각을 걸지 못하게 한다
    private long sellPayerId;
    private long sellReceiverId;
    private long sellRequired;
    private readonly List<int> selectedSellPropertyIds = new(); // CheckTilesValidForSell이 마지막으로 구한, 팔 땅 번호들
    private long sellSelectedTotal; // 마지막으로 구한 선택 합계 (표시용)

    /// <summary>
    /// 보드의 칸을 누를 때마다 BoardManager가 부르는 함수입니다. tileIndexes: 지금 고른 칸 번호들.
    /// 고른 땅들의 매각가 합(PropertyManager.GetSellValue)을 구해 창의 부족한 금액을 갱신하고,
    /// 이 합 + 현금이 필요한 금액(requiredAmount)보다 작으면 "매각 완료" 버튼을 끄고 아니면 켭니다.
    /// 내 땅이 아니거나 땅이 아닌 칸은 무시합니다.
    /// </summary>
    public void CheckTilesValidForSell(List<int> tileIndexes)
    {
        if (!sellMode || sell == null) return;

        selectedSellPropertyIds.Clear();
        long total = 0;
        if (tileIndexes != null)
        {
            foreach (int tileIndex in tileIndexes)
            {
                TileData tile = BoardManager.Instance.GetTileData(tileIndex);
                if (tile == null || tile.Type != TileType.PROPERTY) continue;

                PropertyState state = GetProperty(tile.PropertyId);
                if (state == null || state.OwnerId != sellPayerId) continue;
                if (selectedSellPropertyIds.Contains(tile.PropertyId)) continue;

                selectedSellPropertyIds.Add(tile.PropertyId);
                total += PropertyManager.Instance.GetSellValue(state);
            }
        }

        sellSelectedTotal = total;
        sell.SetSelectedTotal(total); // 부족한 금액 갱신 + 현금 + 합계 >= 필요 금액이면 완료 버튼 켜짐
    }

    private const SellSelectionMode AutoSellMode = SellSelectionMode.CheapestFirst; // 자동 선택 방식: 매각가가 싼 땅부터 부족분이 찰 때까지

    // 자동 선택으로 고른 땅 번호들. 부족분(필요 금액 - 현금)을 채우는 땅을 PropertyManager의 자동 선택 규칙으로 고른다.
    private List<int> AutoChosenProperties()
    {
        if (State == null || PropertyManager.Instance == null) return new List<int>();
        PlayerState payer = GetPlayer(sellPayerId);
        long shortage = sellRequired - (payer != null ? payer.Money : 0);
        return PropertyManager.Instance.AutoChooseSellProperties(sellPayerId, shortage, State.PropertyStates, AutoSellMode);
    }

    // "자동 선택" 버튼: 부족한 금액을 채울 땅을 골라 보드에 선택 표시만 한다. 실제 매각은 "매각 완료"를 눌러야 한다.
    private void AutoSelectSell()
    {
        if (!sellMode || BoardManager.Instance == null || BoardManager.Instance.BoardController == null) return;
        BoardController board = BoardManager.Instance.BoardController;

        foreach (int index in new List<int>(board.selectedIndexes)) board.OnBoardTileClicked(index); // 지금 고른 땅을 모두 해제
        foreach (int propertyId in AutoChosenProperties())
        {
            PropertyData data = PropertyManager.Instance.GetData(propertyId);
            if (data != null) board.OnBoardTileClicked(data.BoardIndex); // 하나씩 선택으로 켠다 (합계와 완료 버튼은 CheckTilesValidForSell이 갱신)
        }
    }

    // 매각 창의 제한시간이 끝났다: 파산하지 않고, 자동 선택한 땅을 바로 판다.
    private void SellOnTimeout(int session)
    {
        if (session != sellSession) return; // 그 사이 매각이 끝났거나(서버 메시지로 창이 닫힘 등) 새로 시작됐다
        sellSession++;
        long payerId = sellPayerId;
        List<int> propertyIds = AutoChosenProperties();
        ExitSellMode();
        if (Game != null && propertyIds.Count > 0)
        {
            BoardManager.Instance.ChangeToInspectMode();
            Game.SellProperties(payerId, propertyIds, isTimeout: true); // 내가 고른 것이 아니라서 호스트와 화면 모두 AFK로 본다 (v1.3.2)
        }
    }

    // "매각 완료" 버튼
    private void CompleteSell()
    {
        sellSession++;
        long payerId = sellPayerId, receiverId = sellReceiverId, required = sellRequired;
        var propertyIds = new List<int>(selectedSellPropertyIds); // 칸 번호가 아니라 땅 번호
        ExitSellMode(); // 보드도 둘러보기 모드로 되돌린다
        if (Game != null)
        {
            BoardManager.Instance.ChangeToInspectMode();
            Game.SellProperties(payerId, propertyIds);
        }
    }

    // 매각 모드를 끝내고 보드도 둘러보기 모드로 되돌린다
    private void ExitSellMode()
    {
        // if (sellMode) BoardManager.Instance.ChangeToInspectMode(); // TODO: BoardManager 구현 후 주석 해제
        selectedSellPropertyIds.Clear();
        sellMode = false;
        sellSelectedTotal = 0;
    }

    #endregion

    #region 턴 · 주사위

    // 'OO의 턴'이라는 UI를 표시합니다. GameManager.HandleTurnChanged에서 부릅니다.
    // 차례 표시, 플레이어 카드 강조, 상단바 라운드 수를 함께 바꾸고, 내 차례가 아니면 주사위 굴리기 버튼을 잠급니다.
    public void ShowTurn(long playerId)
    {
        int index = IndexOf(playerId);
        if (index < 0) return;

        SetTurn(index, NameOf(playerId), PortraitOf(playerId));
        if (topBar != null) topBar.SetRound(DisplayRound(), maxRound);
        if (playerId != LocalPlayerId && diceRoll != null) diceRoll.SetInteractable(false);

        // 내 차례가 새로 시작될 때만 알림 소리 (화면 동기화로 같은 차례를 다시 표시할 때는 내지 않는다)
        if (playerId == LocalPlayerId && lastTurnPlayerId != playerId) SoundManager.Play(Sfx.TurnStart);
        lastTurnPlayerId = playerId;

        // 다른 사람 차례가 되면 내 제한시간은 끝난다. (내 차례를 다시 표시하는 경우, 예: 화면 동기화는 진행 중인 제한시간을 끊지 않는다)
        if (playerId != LocalPlayerId) StopSelectionTimer();
    }

    private long lastTurnPlayerId; // 마지막으로 차례를 표시한 사람 (차례 알림 소리를 한 번만 내기 위해)

    // 호스트가 내 요청을 거절했을 때 부릅니다. 결과를 기다리며 구르던 주사위를 멈춥니다.
    public void CancelDiceRolling() { if (diceResult != null) diceResult.CancelRolling(); }

    // 주사위 굴림 연출을 재생합니다. GameManager.HandleDiceRolled에서 부릅니다.
    // 굴리기 버튼을 누른 뒤라면 이미 주사위가 구르는 중이므로, 결과를 받는 즉시 멈춥니다.
    // 눈이 흔들리다 멈추고 합계가 나오며, 같은 눈이면 '더블!'이 뜹니다. 1.5초 뒤 창이 스스로 닫힙니다.
    // 내가 무인도에 갇혀 있을 때 굴렸다면, 결과가 나온 뒤 더블이면 탈출하고 아니면 남은 턴이 1 줄어듭니다.
    // onCompleted는 결과를 충분히 보여주고 창까지 닫힌 뒤 호출됩니다.
    public void ShowDiceResult(int dice1, int dice2, Action onCompleted = null)
    {
        if (diceResult == null)
        {
            onCompleted?.Invoke();
            return;
        }

        bool mine = State != null && State.CurrentPlayerId == LocalPlayerId;
        SoundManager.Play(Sfx.Dice);
        diceResult.Show(dice1, dice2, () =>
        {
            if (mine && diceRoll != null) diceRoll.ResolveIslandRoll(dice1 == dice2);
        }, onCompleted);
    }

    // 호스트가 대신 굴렸을 때 부릅니다. 굴리기 버튼이 남아 있어도 눌리지 않게 잠급니다.
    public void LockDiceRoll()
    {
        if (diceRoll != null) diceRoll.LockRoll();
    }

    // 무인도에 갇혔을 때 탈출 방법을 고르는 창을 띄워주는 함수입니다.
    // 주사위 더블 / 비용 지불 / 카드 사용 중 누른 것에 해당하는 콜백을 호출합니다.
    // (GameManager에 탈출 함수가 아직 없어서 콜백으로 받습니다. 현금이 모자라면 비용 지불, 카드가 없으면 카드 사용이 잠깁니다.)
    public void ShowIslandEscapePopup(long playerId, long escapeCost, int escapeCardCount,
                                      Action onRollDouble, Action onPay, Action onUseCard)
    {
        if (islandEscape == null) return;

        PlayerState player = GetPlayer(playerId);
        int turns = player != null ? Mathf.Max(1, player.IslandTurnsRemaining) : 1;
        islandEscape.Show(turns, escapeCost, player != null ? player.Money : 0, escapeCardCount,
            onRollDouble, onPay, onUseCard);
    }

    #endregion

    #region 플레이어 정보 · 돈

    private readonly Dictionary<long, string> nextMoneyReason = new();
    private readonly HashSet<long> transferPlayers = new();   // 이동 연출이 돈 표시를 대신 처리하는 동안
    private readonly Dictionary<long, long> bankruptShortfall = new();

    private class Profile
    {
        public string Name;
        public Sprite Portrait;
    }
    private readonly Dictionary<long, Profile> profiles = new();
    private long localPlayerId;
    private bool hasLocalPlayer;

    /// <summary>이 화면을 보는 플레이어. 지정하지 않으면 첫 번째 플레이어입니다.</summary>
    public long LocalPlayerId
    {
        get
        {
            if (hasLocalPlayer) return localPlayerId;
            GameState state = State;
            return state != null && state.PlayerStates.Count > 0 ? state.PlayerStates[0].PlayerId : 0;
        }
    }

    public void SetLocalPlayer(long playerId)
    {
        localPlayerId = playerId;
        hasLocalPlayer = true;
    }

    // 플레이어 카드 초상화 아래 표시 (v1.3): 뉴비 옵션이면 "뉴비", 봇이면 성향 이름(BotSettings). 둘 다 아니면 없음.
    // 게임 중에는 바뀌지 않는 값이라 게임을 시작할 때 한 번 정한다
    private static string PlayerTagOf(PlayerState player)
    {
        if (player.IsNewbie) return "뉴비";
        if (player.IsBot) return BotSettings.For(BotSettings.PersonalityOf(player.BotNumber)).Name;
        return null;
    }

    // 카드의 정보 버튼이나 초상화를 눌렀을 때 할 일: 플레이어 정보 창(친구, 차단, 신고)을 연다. 자기 자신과 봇은 null이라 버튼이 없다 (v1.4.2 4번)
    private Action OpenInfoActionOf(PlayerState player)
    {
        if (player.IsBot || player.PlayerId == LocalPlayer.Id) return null;

        long id = player.PlayerId;
        string nickname = player.Nickname;
        return () => PlayerInfoPopup.ShowRoomPlayer(id, string.IsNullOrEmpty(nickname) ? NameOf(id) : nickname, null, null, PortraitOf(id));
    }

    /// <summary>플레이어 이름과 초상화. 지정하지 않으면 "플레이어 N"과 기본 초상화를 씁니다.</summary>
    public void SetPlayerProfile(long playerId, string playerName, Sprite portrait = null)
    {
        profiles[playerId] = new Profile { Name = playerName, Portrait = portrait };

        int index = IndexOf(playerId);
        PlayerInfoView view = GetPlayerInfo(index);
        if (view != null) view.SetProfile(NameOf(playerId), PortraitOf(playerId), index);
    }

    // 상단바에 보여줄 최대 라운드를 지정합니다. 게임 시작 시 GameManager가 부릅니다. (최대 라운드 값은 GameManager가 관리)
    public void SetMaxRound(int value)
    {
        maxRound = value;
        if (topBar != null) topBar.SetRound(DisplayRound(), maxRound);
    }

    /// <summary>
    /// 게임을 시작할 때 한 번 부릅니다. GameState의 플레이어 수에 맞춰 카드를 채웁니다.
    /// (플레이어 이름은 그 전에 SetPlayerProfile로 넣어주세요.)
    /// </summary>
    public void InitPlayers()
    {
        GameState state = State;
        if (state == null) return;

        if (topBar != null) topBar.SetRoundVisible(true); // 게임이 시작되면 상단바에 라운드를 보인다

        bankruptShortfall.Clear();
        transferPlayers.Clear();

        int count = state.PlayerStates.Count;
        SetPlayerCount(count);
        for (int i = 0; i < count; i++)
        {
            PlayerInfoView view = GetPlayerInfo(i);
            long id = state.PlayerStates[i].PlayerId;
            if (view != null) view.SetProfile(NameOf(id), PortraitOf(id), i);
            if (view != null) view.SetTag(PlayerTagOf(state.PlayerStates[i]), state.PlayerStates[i].IsNewbie);
            if (view != null) view.SetOpenInfo(OpenInfoActionOf(state.PlayerStates[i]));
        }
        RefreshPlayerCards(animate: false);

        if (topBar != null)
        {
            RefreshTopBarRoom();
            topBar.SetRound(DisplayRound(), maxRound);
        }
    }

    /// <summary>
    /// GameState를 다시 읽어 모든 플레이어 카드(돈, 총 자산, 등수, 파산)를 통째로 맞춥니다. 돈 변화 표시는 띄우지 않습니다.
    /// 게임 시작(InitPlayers)과 파산 연출에서 쓰는 카드 전용 갱신입니다. 재접속·지연으로 어긋난 화면을 맞출 때는
    /// 달라진 부분만 연출하고 차례와 라운드까지 맞추는 RefreshUIFromGameState를 쓰세요.
    /// </summary>
    public void RefreshPlayerCards(bool animate = true)
    {
        GameState state = State;
        if (state == null) return;

        for (int i = 0; i < state.PlayerStates.Count; i++)
        {
            PlayerInfoView view = GetPlayerInfo(i);
            if (view == null) continue;
            PlayerState player = state.PlayerStates[i];
            view.SetMoney(player.Money, TotalAssetOf(player.PlayerId, player.Money), animate);
            view.SetBankrupt(player.IsBankrupt, animate);
        }
        UpdateRanks();
        RefreshHeldCards(); // 파산하면 들고 있던 카드가 사라진다
    }

    /// <summary>
    /// 모든 플레이어 칸의 보관형 황금열쇠 아이콘을 GameState(HeldCardIds)에 맞춘다. 얻은 순서대로 보인다.
    /// 아이콘은 카드 에셋의 icon이고, 덱(cardDeck)에서 id로 찾는다. 찾지 못한 카드는 건너뛴다.
    /// 아이콘을 누르면 ShowHeldCardPopup으로 카드를 크게 보여 준다.
    /// </summary>
    public void RefreshHeldCards()
    {
        GameState state = State;
        if (state == null) return;

        var cards = new List<CardData>();
        for (int i = 0; i < state.PlayerStates.Count; i++)
        {
            PlayerInfoView view = GetPlayerInfo(i);
            if (view == null) continue;

            cards.Clear();
            List<int> held = state.PlayerStates[i].HeldCardIds;
            if (held != null)
            {
                foreach (int id in held)
                {
                    CardData card = cardDeck != null ? cardDeck.FindById(id) : null;
                    if (card != null) cards.Add(card);
                }
            }
            view.SetHeldCards(cards, ShowHeldCardPopup);
        }
    }

    /// <summary>
    /// 플레이어 칸의 보관 카드 아이콘을 눌렀을 때, 카드 창으로 그 카드의 그림, 이름, 설명을 보여 준다. 효과는 없다.
    /// 황금열쇠를 뽑아 카드 창이 이미 떠 있으면 띄우지 않는다. (뽑은 카드의 확인 동작을 덮어쓰면 게임이 멈춘다)
    /// </summary>
    public void ShowHeldCardPopup(int cardId)
    {
        CardData card = cardDeck != null ? cardDeck.FindById(cardId) : null;
        if (cardDraw == null || card == null || cardDraw.IsOpen) return;

        cardDraw.Show(CardDisplay.Name(card), CardDisplay.Description(card), CardDisplay.Icon(card), true, null, viewOnly: true);
    }

    // 돈이 바뀐 것을 카드에 반영하고, 바뀐 만큼 돈 변화 표시를 띄웁니다. (EconomyManager.OnMoneyChanged)
    private void HandleMoneyChanged(long playerId, long before, long after)
    {
        if (sellMode && playerId == sellPayerId && sell != null) sell.SetCash(after, sellSelectedTotal);

        PlayerInfoView view = GetPlayerInfo(IndexOf(playerId));
        if (view == null || transferPlayers.Contains(playerId)) return;

        view.SetMoney(after, TotalAssetOf(playerId, after));
        if (after != before) view.ShowMoneyChange(TakeMoneyReason(playerId, after - before), after - before);
        UpdateRanks();
    }

    /// <summary>다음 돈 변화 표시에 붙일 사유(예: "황금열쇠"). 지정하지 않으면 "입금"/"출금"으로 표시됩니다.</summary>
    public void SetNextMoneyReason(long playerId, string reason) => nextMoneyReason[playerId] = reason;

    private string TakeMoneyReason(long playerId, long delta)
    {
        if (nextMoneyReason.TryGetValue(playerId, out string reason))
        {
            nextMoneyReason.Remove(playerId);
            return reason;
        }
        return delta > 0 ? "입금" : "출금";
    }

    // 사유를 붙여 돈 변화 표시를 띄웁니다. GameManager의 땅 구매, 건설에서 부릅니다.
    // GameState를 먼저 갱신한 뒤 부릅니다. (EconomyManager.NotifyMoneyChanged를 이미 부르는 곳은 이 함수를 따로 부르지 않습니다.)
    public void PlayMoneyChange(long playerId, long amount, string reason)
    {
        PlayerInfoView view = GetPlayerInfo(IndexOf(playerId));
        PlayerState player = GetPlayer(playerId);
        if (view == null || player == null) return;

        view.SetMoney(player.Money, TotalAssetOf(playerId, player.Money));
        if (amount != 0) view.ShowMoneyChange(reason, amount);
        UpdateRanks();
    }

    /// <summary>
    /// 화면 아래에 짧은 알림을 띄웁니다. ko는 번역표의 한국어 문장이고, 값이 있으면 자리표({0})에 채웁니다.
    /// 토스트가 연결되지 않았으면 로그만 남깁니다.
    /// </summary>
    public void ShowToast(string ko, params object[] args)
    {
        string text = Loc.T(ko, args);
        if (toast == null)
        {
            Debug.LogWarning($"[UIManager] 토스트가 연결되지 않아 알림을 띄우지 못했습니다: {text}");
            return;
        }
        toast.ShowText(text);
    }

    // 통행료 지불 연출. PlayMoneyTransfer를 통행료 문구로 부르는 단축 함수입니다.
    public void PlayTollEffect(long payerId, long receiverId, long amount)
        => PlayMoneyTransfer(payerId, receiverId, amount, "통행료", "통행료 수입");

    /// <summary>
    /// 돈이 payer에서 receiver로 넘어가는 연출입니다. 내는 사람은 바로 줄어들고, 받는 사람은 코인이 도착할 때 늘어납니다.
    /// (인수, 매각 후 통행료 지불 등에도 씁니다. GameState를 먼저 갱신한 뒤 부릅니다.)
    /// </summary>
    public void PlayMoneyTransfer(long payerId, long receiverId, long amount, string payerReason, string receiverReason)
    {
        int from = IndexOf(payerId), to = IndexOf(receiverId);
        PlayerInfoView payerView = GetPlayerInfo(from), receiverView = GetPlayerInfo(to);
        PlayerState payer = GetPlayer(payerId), receiver = GetPlayer(receiverId);
        if (payerView == null || receiverView == null || payer == null || receiver == null) return;

        // 이 연출이 끝날 때까지 두 사람의 돈 표시는 여기서만 바꾼다 (같은 변화가 두 번 뜨지 않게)
        transferPlayers.Add(payerId);
        transferPlayers.Add(receiverId);

        payerView.SetMoney(payer.Money, TotalAssetOf(payerId, payer.Money));
        payerView.ShowMoneyChange(payerReason, -amount);

        void Finish()
        {
            transferPlayers.Remove(payerId);
            transferPlayers.Remove(receiverId);
        }

        PlayCoinFlight(from, to, () =>
        {
            receiverView.SetMoney(receiver.Money, TotalAssetOf(receiverId, receiver.Money));
            receiverView.ShowMoneyChange(receiverReason, amount);
            UpdateRanks();
            Finish();
        });
        // 코인 연출이 끊겨도 돈 표시가 잠겨 있지 않게 한다
        DOVirtual.DelayedCall(3f, Finish, ignoreTimeScale: true);
    }

    private const float BankruptResultDelay = 2.5f; // 파산 연출(도장)이 보인 뒤 결과 창이 뜨기까지
    private float lastBankruptEffectAt = -100f;     // 마지막으로 파산 연출을 재생한 시각
    private bool skipResultDelay;                   // 이미 기다렸으니 결과 창을 바로 띄운다

    // 결과 창 앞의 마무리 알림 (v1.3.3 7번). 호스트가 잠수로 탈주 처리한 사람을 알려 줄 때까지 잠깐 기다리고,
    // 그런 사람이 있으면 토스트를 먼저 띄운 뒤 토스트가 사라지면 결과 창을 띄운다. (결과 창이 토스트를 가리지 않게)
    private const float SummaryWaitLimit = 3f;      // 마무리 알림을 기다리는 최대 시간. 오지 않으면 탈주 처리한 사람이 없는 것으로 본다
    private float summaryWaitStartedAt = -1f;       // 마무리 알림을 기다리기 시작한 시각 (-1: 아직 기다리지 않음)
    private bool summaryToastShown;                 // 오랜 잠수 토스트를 이미 띄웠는지

    // 파산 연출을 재생합니다. GameManager의 파산 뒤처리(AfterBankrupt)가 GameState를 갱신한 뒤 부릅니다.
    // shortfall은 못 낸 금액으로, 게임 결과 창에 마이너스 자산으로 표시됩니다. (모르면 생략)
    public void PlayBankruptEffect(long playerId, long shortfall = 0)
    {
        if (shortfall > 0) bankruptShortfall[playerId] = shortfall;
        lastBankruptEffectAt = Time.unscaledTime;
        SoundManager.Play(Sfx.Fail);

        // GameState(IsBankrupt)가 이미 갱신된 뒤 호출되므로, 전체 갱신 한 번이면 됩니다.
        // 방금 파산한 플레이어의 카드만 파산 표시가 꺼짐 → 켜짐으로 바뀌면서 도장 연출이 재생됩니다.
        // (SetBankrupt를 따로 한 번 더 부르면, 두 번째 호출이 진행 중인 도장 연출을 멈추고 최종 모습으로 바꿔 버림)
        RefreshPlayerCards();
    }

    // 총 자산 = 현금 + 가진 땅의 투자금(땅값 + 지은 건물 비용). 계산은 PropertyManager.GetTotalAsset (게임 결과와 같은 기준)
    private long TotalAssetOf(long playerId, long cash)
    {
        GameState state = State;
        if (state == null) return cash;
        return PropertyManager.Instance.GetTotalAsset(playerId, cash, state.PropertyStates);
    }

    // 총 자산 순으로 등수를 매긴다. 파산한 사람은 맨 뒤.
    private void UpdateRanks()
    {
        GameState state = State;
        if (state == null) return;

        var order = new List<int>();
        for (int i = 0; i < state.PlayerStates.Count; i++) order.Add(i);
        order.Sort((a, b) =>
        {
            PlayerState pa = state.PlayerStates[a], pb = state.PlayerStates[b];
            int result = PlayerRanking.Compare(pa, pb, state.PropertyStates); // 파산(나중 파산 우선) → 총자산 → 현금 순
            return result != 0 ? result : a.CompareTo(b);
        });

        for (int rank = 0; rank < order.Count; rank++)
        {
            PlayerInfoView view = GetPlayerInfo(order[rank]);
            if (view != null) view.SetRank(rank + 1);
        }
    }

    // 상단바에 보여줄 라운드. GameManager가 계산한 GameState.RoundNumber(살아 있는 플레이어가 모두 한 번씩 하면 1라운드)를 그대로 쓴다.
    private int DisplayRound()
    {
        GameState state = State;
        if (state == null) return 1;
        return Mathf.Max(1, state.RoundNumber);
    }

    /// <summary>플레이어 순서(0~3)의 정보 카드.</summary>
    public PlayerInfoView GetPlayerInfo(int index)
    {
        if (index < 0 || index >= playerInfos.Length) return null;
        return playerInfos[index];
    }

    /// <summary>게임 인원(1~4)에 맞춰 플레이어 정보 카드를 보이거나 숨긴다. 앞에서부터 count장만 보인다.</summary>
    public void SetPlayerCount(int count)
    {
        for (int i = 0; i < playerInfos.Length; i++)
            if (playerInfos[i] != null) playerInfos[i].gameObject.SetActive(i < count);
    }

    /// <summary>차례 표시와 카드 강조를 함께 바꾼다. (카드 번호 기준. playerId 기준은 ShowTurn)</summary>
    private int shownTurnIndex = -1; // 차례 표시에 떠 있는 플레이어 순서. 언어가 바뀌면 이 사람의 이름을 다시 쓴다

    public void SetTurn(int playerIndex, string playerName, Sprite portrait)
    {
        shownTurnIndex = playerIndex;
        for (int i = 0; i < playerInfos.Length; i++)
            if (playerInfos[i] != null) playerInfos[i].SetTurn(i == playerIndex);
        if (currentTurn != null) currentTurn.Show(playerName, portrait, playerIndex);
    }

    #endregion

    #region 땅 정보 · 카드 · 게임 결과

    // 땅 정보 창을 띄웁니다. 보드의 땅을 눌렀을 때 OnBoardTileClicked가 부릅니다.
    // 주인, 지금 단계, 단계별 통행료(현재 단계만 굵게)를 보여줍니다.
    // 통행료는 배율(관광지 줄 보너스, 통행료 2배)을 넣은 실제 금액이고, 가격표와 다른 단계는 원래 금액을 취소선으로 같이 보여 줍니다.
    public void ShowTileInfoPopup(int propertyId)
    {
        if (tileInfo == null) return;

        PropertyData data = PropertyManager.Instance.GetData(propertyId);
        PropertyState state = GetProperty(propertyId);
        if (data == null) return;

        var baseTolls = new long[4];
        var tolls = new long[4];
        for (int i = 0; i < tolls.Length; i++)
        {
            baseTolls[i] = data.GetToll((BuildingLevel)i);
            tolls[i] = ActualToll(data, state, (BuildingLevel)i);
        }

        bool owned = state != null && state.OwnerId.HasValue;
        long ownerId = owned ? state.OwnerId.Value : 0;
        tileInfo.Show(Loc.T(data.CityName), TileImageOf(propertyId), owned ? NameOf(ownerId) : null, ColorIndexOf(ownerId),
            state != null ? state.BuildingLevel : BuildingLevel.Land, tolls,
            data.CanBuild ? null : SpecialDescription(propertyId), baseTolls);
    }

    // 이 땅이 level 단계라면 받을 통행료. 주인이 있으면 배율(관광지 줄 보너스, 통행료 2배)을 넣고(PropertyRules.GetToll), 없으면 가격표 금액
    private long ActualToll(PropertyData data, PropertyState state, BuildingLevel level)
    {
        if (state == null || !state.OwnerId.HasValue) return data.GetToll(level);
        return PropertyManager.Instance.Rules.GetToll(state, State?.PropertyStates, level);
    }

    // 황금열쇠 카드를 뽑는 연출입니다. GameManager.HandleCardDrawn이 카드 효과(ExecuteCardEffect)를 실행하기 전에 부릅니다.
    // 카드가 뒤집혀 이름·설명이 나옵니다.
    // - 이 화면의 플레이어(LocalPlayerId)가 뽑은 카드: 확인을 누르면 onConfirm을 호출합니다.
    // - 다른 플레이어가 뽑은 카드, 또는 forceAutoClose: 확인 버튼 없이 otherCardShowSeconds 동안 보여준 뒤 스스로 닫히고 onConfirm을 호출합니다.
    public void ShowCardDrawPopup(long playerId, int cardId, bool forceAutoClose, Action onConfirm)
    {
        if (cardDraw == null)
        {
            onConfirm?.Invoke();
            return;
        }

        CardData card = cardDeck != null ? cardDeck.FindById(cardId) : null;
        string cardName = card != null ? CardDisplay.Name(card) : Loc.T("황금열쇠 {0}", cardId);
        string description = card != null ? CardDisplay.Description(card) : "";
        Sprite icon = card != null ? CardDisplay.Icon(card) : null;
        bool keepable = card != null && CardRules.IsHeldType(card.effectType); // 보관형이면 "보관 가능" 태그와 "보관하기" 버튼

        bool autoClose = forceAutoClose || playerId != LocalPlayerId; // 내 카드가 아니면 자동으로 닫힌다
        SoundManager.Play(Sfx.CardFlip);
        cardDraw.Show(cardName, description, icon, keepable, () =>
        {
            SetNextMoneyReason(playerId, "황금열쇠"); // 카드로 돈이 바뀌면 사유가 '황금열쇠'로 뜬다
            onConfirm?.Invoke();
        }, autoClose ? otherCardShowSeconds : 0f);
    }

    // 게임 결과 창을 띄우는 함수입니다. 게임이 끝났을 때 GameManager가 호출합니다.
    // 등수 순(파산한 사람은 맨 뒤)으로 승리/패배/파산과 최종 자산을 보여주고, 닫기를 누르면 onClose를 호출합니다. (결과 시간이 지나 자동으로 방으로 돌아갈 때는 호출되지 않습니다)
    public void ShowGameResultPopup(Action onClose = null)
    {
        GameState state = State;
        if (gameResult == null || state == null) return;

        // 게임이 끝났으니 결과 창이 뜰 때까지 서버 메시지를 더 처리하지 않는다 (말이 움직이는 등)
        state.WaitingType = null;

        // 파산 연출(도장)이 막 재생됐다면 그 연출이 보인 뒤에 결과 창을 띄운다
        float wait = lastBankruptEffectAt + BankruptResultDelay - Time.unscaledTime;
        if (!skipResultDelay && wait > 0f)
        {
            DOVirtual.DelayedCall(wait, () => { skipResultDelay = true; ShowGameResultPopup(onClose); skipResultDelay = false; }, ignoreTimeScale: true);
            return;
        }

        // 호스트의 마무리 알림(잠수로 탈주 처리한 사람)을 기다린다. 이 PC의 큐와 따로 바로 오므로 보통은 이미 와 있다
        GameSummaryBroadcast summary = GameNetwork.Instance != null ? GameNetwork.Instance.LastSummary : null;
        if (summary == null)
        {
            if (summaryWaitStartedAt < 0f) summaryWaitStartedAt = Time.unscaledTime;
            if (Time.unscaledTime - summaryWaitStartedAt < SummaryWaitLimit)
            {
                DOVirtual.DelayedCall(0.2f, () => { skipResultDelay = true; ShowGameResultPopup(onClose); skipResultDelay = false; }, ignoreTimeScale: true);
                return;
            }
            summary = new GameSummaryBroadcast(); // 오지 않았다 (방장이 막 바뀜 등): 탈주 처리한 사람이 없는 것으로 본다
        }

        // 오랜 잠수로 패배 처리된 사람이 있으면 토스트를 먼저 띄우고, 토스트가 사라진 뒤 결과 창을 띄운다
        List<long> deserted = summary.desertedPlayerIds ?? new List<long>();
        if (!summaryToastShown && deserted.Count > 0)
        {
            summaryToastShown = true;
            var names = new List<string>();
            foreach (long id in deserted) names.Add(NameOf(id));
            ShowToast("{0}님이 오랜 잠수로 패배 처리됐어요", string.Join(", ", names));
            DOVirtual.DelayedCall(ToastView.Duration, () => { skipResultDelay = true; ShowGameResultPopup(onClose); skipResultDelay = false; }, ignoreTimeScale: true);
            return;
        }

        // 더 이상 굴릴 주사위도, 진행 중인 차례도 없다
        StopSelectionTimer();
        if (diceRoll != null) { diceRoll.SetInteractable(false); diceRoll.Close(); }

        // 배경음을 줄이고 결과 소리를 낸다 (배경음은 다음 씬에서 되돌아간다)
        SoundManager.DuckBgmForResult();
        SoundManager.Play(Sfx.Win);
        if (diceResult != null) diceResult.Close();
        if (currentTurn != null) currentTurn.Close();

        // 순위: 파산 → 총자산 → 현금 순, 모두 같으면 원래 순서 (GameManager 종료 로그와 같은 기준)
        var order = new List<int>();
        for (int i = 0; i < state.PlayerStates.Count; i++) order.Add(i);
        order.Sort((x, y) =>
        {
            PlayerState px = state.PlayerStates[x], py = state.PlayerStates[y];
            int result = PlayerRanking.Compare(px, py, state.PropertyStates);
            return result != 0 ? result : x.CompareTo(y);
        });
        var ranked = new List<PlayerState>();
        foreach (int index in order) ranked.Add(state.PlayerStates[index]);

        // 승자: 파산하지 않았고 탈주(잠수 절반 이상)가 아닌 첫 사람. 1등이 탈주했으면 다음 등수가 승자다 (v1.3.3, 방장의 보고와 같은 기준)
        PlayerState winner = RankingRules.FindWinner(ranked, deserted);

        var entries = new List<GameResultView.Entry>();
        for (int i = 0; i < ranked.Count; i++)
        {
            PlayerState player = ranked[i];
            bool bankrupt = player.IsBankrupt;
            long shortfall = bankruptShortfall.TryGetValue(player.PlayerId, out long value) ? value : 0;
            entries.Add(new GameResultView.Entry
            {
                Name = NameOf(player.PlayerId),
                Portrait = PortraitOf(player.PlayerId),
                ColorIndex = ColorIndexOf(player.PlayerId),
                FinalAsset = bankrupt ? -shortfall : TotalAssetOf(player.PlayerId, player.Money),
                IsWinner = player == winner,
                IsBankrupt = bankrupt,
                OnOpenInfo = OpenInfoActionOf(player),
            });
        }

        // 전적 기록: 결과 창이 승자로 보여 주는 사람을 승리로 센다. 이 PC의 사람이 이 게임에 있었으면 한 판으로 센다.
        // 사람이 1명인 봇전은 세지 않는다 (v1.3.3. 방장의 보고도 같은 기준으로 기록하지 않는다)
        if (ranked.Exists(p => p.PlayerId == LocalPlayer.Id) && GameRecord.IsRecorded(ranked))
            GameRecord.Report(winner != null && winner.PlayerId == LocalPlayer.Id);

        // 업적 (v1.4.1 8번): 이 PC의 사람이 이 게임에 있었고 잠수로 탈주 처리되지 않았으면 한 판을 끝낸 것으로 센다. 승자이면 승리도 센다.
        // 전적과 달리 봇전도 센다. (처음 하는 사람이 혼자 해 보는 판도 첫 판이다)
        if (ranked.Exists(p => p.PlayerId == LocalPlayer.Id) && !deserted.Contains(LocalPlayer.Id))
        {
            PhotonConnection photon = PhotonConnection.Instance;
            int serial = photon.LobbyBridge.IsActive ? photon.GameBridge.GameSerial : 0; // 혼자 하기에서는 판 번호가 늘지 않아 구분하지 않는다
            photon.Achievements.ReportGame(winner != null && winner.PlayerId == LocalPlayer.Id, serial);
        }

        // 맞대조: 내 화면의 승자를 서버에 보낸다. 방장의 결과와 맞대 본 뒤에 기록된다 (v1.3.3 9번)
        GameReport.SendMyResult(state, winner);

        // 확인 버튼을 누르거나 정해진 시간이 지나면 방(로비)으로 돌아간다.
        gameResult.Show(entries, () =>
        {
            onClose?.Invoke();
            ReturnAfterResult();
        });
        if (resultCountdown != null) StopCoroutine(resultCountdown);
        resultCountdown = StartCoroutine(ResultCountdown());
    }

    private Coroutine resultCountdown;

    // 결과 창의 확인 버튼에 남은 시간을 보여 주고, 0이 되면 방으로 돌아간다
    private System.Collections.IEnumerator ResultCountdown()
    {
        for (int left = Mathf.CeilToInt(resultSeconds); left > 0; left--)
        {
            gameResult.SetCountdown(left);
            yield return new WaitForSecondsRealtime(1f);
        }
        resultCountdown = null;
        ReturnAfterResult();
    }

    // 결과 창의 확인 버튼을 눌렀거나 결과 시간이 끝났을 때: 같은 방을 유지한 채 로비 씬으로 돌아가 방 설정을 다시 연다.
    // 로비를 거치지 않고 게임 씬만 실행한 경우(방 정보 없음)에는 결과 창을 그대로 둔다.
    private void ReturnAfterResult()
    {
        if (resultCountdown != null) { StopCoroutine(resultCountdown); resultCountdown = null; }
        if (gameResult != null) gameResult.SetCountdown(0);
        if (LobbyManager.HasRoom) SceneFlow.ReturnToRoom(); // 서버 방 정보가 있을 때(재접속으로 들어온 경우 포함)
    }

    #endregion

    #region 코인 이동

    private const int CoinCount = 7;
    private const float CoinBurstSeconds = 0.14f;   // 금화에서 흩어져 나오는 시간
    private const float CoinFlightSeconds = 0.55f;  // 기본 비행 시간 (코인마다 조금씩 다름)
    private const float CoinStagger = 0.045f;
    private const int CoinLayerSortingOrder = 95;   // HUD(0~50) 위, 선택 팝업(100~) 아래
    private RectTransform coinLayer;

    /// <summary>
    /// 코인이 from 카드에서 to 카드로 날아간다. 첫 코인이 도착할 때 onArrived를 부른다. (카드 번호 기준)
    /// 돈 표시까지 함께 처리하려면 PlayMoneyTransfer를 쓴다.
    /// </summary>
    public void PlayCoinFlight(int fromIndex, int toIndex, Action onArrived = null)
    {
        var from = GetPlayerInfo(fromIndex);
        var to = GetPlayerInfo(toIndex);
        if (from == null || to == null || from.CashIcon == null || to.CashIcon == null)
        {
            onArrived?.Invoke();
            return;
        }

        var layer = GetCoinLayer(from);
        Vector2 start = layer.InverseTransformPoint(from.CashIcon.position);
        Vector2 end = layer.InverseTransformPoint(to.CashIcon.position);
        Vector2 bendDirection = BendTowardCenter(start, end);
        float distance = Vector2.Distance(start, end);
        bool arrivedOnce = false;

        // 보내는 쪽 금화가 살짝 움츠러들었다가 돌아온다
        PulseIcon(from.CashIcon, 0.82f, 0.1f);

        for (int i = 0; i < CoinCount; i++)
        {
            var rt = CreateCoin(from.CashIcon, layer);
            rt.anchoredPosition = start;
            rt.localScale = Vector3.zero;

            // 코인마다 흩어지는 방향, 휘는 정도, 비행 시간을 조금씩 다르게
            Vector2 burst = start + UnityEngine.Random.insideUnitCircle.normalized * UnityEngine.Random.Range(16f, 30f);
            Vector2 control = (burst + end) * 0.5f + bendDirection * distance * UnityEngine.Random.Range(0.18f, 0.34f);
            float flight = CoinFlightSeconds + UnityEngine.Random.Range(0f, 0.12f);
            float delay = i * CoinStagger + UnityEngine.Random.Range(0f, 0.02f);

            float t = 0f;
            DOTween.Sequence().SetUpdate(true).SetLink(rt.gameObject)
                .AppendInterval(delay)
                // 1) 금화에서 톡 튀어나와 주변으로 흩어진다
                .Append(rt.DOAnchorPos(burst, CoinBurstSeconds).SetEase(Ease.OutCubic))
                .Join(rt.DOScale(1f, CoinBurstSeconds).SetEase(Ease.OutBack))
                // 2) 화면 안쪽으로 휘는 곡선을 따라 가속했다 감속하며 날아간다
                .Append(DOTween.To(() => t, v =>
                {
                    t = v;
                    rt.anchoredPosition = Bezier(burst, control, end, v);
                    // 도착 직전에 빨려 들어가듯 작아진다
                    float s = v < 0.8f ? 1f : Mathf.Lerp(1f, 0.5f, (v - 0.8f) / 0.2f);
                    rt.localScale = new Vector3(s, s, 1f);
                }, 1f, flight).SetEase(Ease.InOutCubic))
                // 3) 도착: 받는 금화가 코인을 흡수하며 조금씩 부푼다
                .AppendCallback(() =>
                {
                    AbsorbPulse(to.CashIcon);
                    if (!arrivedOnce)
                    {
                        arrivedOnce = true;
                        onArrived?.Invoke();
                    }
                    UnityEngine.Object.Destroy(rt.gameObject);
                });
        }
    }

    private static RectTransform CreateCoin(RectTransform icon, RectTransform layer)
    {
        var coin = UnityEngine.Object.Instantiate(icon.gameObject, layer, false);
        coin.name = "Coin";
        var le = coin.GetComponent<LayoutElement>();
        if (le != null) le.ignoreLayout = true;
        foreach (var graphic in coin.GetComponentsInChildren<Graphic>()) graphic.raycastTarget = false;

        var rt = (RectTransform)coin.transform;
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = icon.rect.size;
        rt.localRotation = Quaternion.identity;
        return rt;
    }

    /// <summary>경로에 수직인 방향 중 화면 가운데 쪽. 코인이 화면 밖으로 솟지 않고 안쪽으로 휜다.</summary>
    private static Vector2 BendTowardCenter(Vector2 start, Vector2 end)
    {
        Vector2 dir = (end - start).normalized;
        var normal = new Vector2(-dir.y, dir.x);
        Vector2 mid = (start + end) * 0.5f;
        // 코인 레이어의 원점이 화면 가운데
        if (Vector2.Dot(normal, -mid) < 0f) normal = -normal;
        return normal;
    }

    private static Vector2 Bezier(Vector2 p0, Vector2 p1, Vector2 p2, float t)
    {
        float u = 1f - t;
        return u * u * p0 + 2f * u * t * p1 + t * t * p2;
    }

    // 코인이 닿을 때마다 조금씩 커졌다가 부드럽게 돌아온다 (매번 처음부터 튀지 않게 누적)
    private static void AbsorbPulse(RectTransform icon)
    {
        icon.DOKill();
        float current = icon.localScale.x;
        icon.localScale = Vector3.one * Mathf.Min(current + 0.08f, 1.35f);
        icon.DOScale(1f, 0.3f).SetEase(Ease.OutQuad).SetUpdate(true).SetLink(icon.gameObject);
    }

    private static void PulseIcon(RectTransform icon, float scale, float duration)
    {
        icon.DOKill();
        icon.localScale = Vector3.one;
        DOTween.Sequence().SetUpdate(true).SetLink(icon.gameObject)
            .Append(icon.DOScale(scale, duration).SetEase(Ease.OutQuad))
            .Append(icon.DOScale(1f, 0.28f).SetEase(Ease.OutBack));
    }

    // 플레이어 정보 캔버스 안에 코인 전용 하위 캔버스를 만든다.
    // 움직이는 동안 카드가 다시 그려지지 않게 하고, 정렬 순서를 따로 줘서 다른 HUD 위로 날아가게 한다.
    private RectTransform GetCoinLayer(PlayerInfoView anyCard)
    {
        if (coinLayer != null) return coinLayer;
        var go = new GameObject("CoinLayer", typeof(RectTransform));
        go.layer = anyCard.gameObject.layer;
        coinLayer = (RectTransform)go.transform;
        coinLayer.SetParent(anyCard.transform.parent, false);
        coinLayer.SetAsLastSibling();
        coinLayer.anchorMin = Vector2.zero;
        coinLayer.anchorMax = Vector2.one;
        coinLayer.offsetMin = coinLayer.offsetMax = Vector2.zero;
        var canvas = go.AddComponent<Canvas>();
        canvas.overrideSorting = true;
        canvas.sortingOrder = CoinLayerSortingOrder;
        return coinLayer;
    }

    #endregion

    #region 창 닫기
    /// <summary>
    /// 선택형 팝업과 일시적인 표시를 모두 닫는다. HUD(플레이어 정보, 상단바)는 그대로 둔다.
    /// immediate면 닫힘 연출 없이 바로 끈다.
    /// </summary>
    public void CloseAllPopups(bool immediate = false)
    {
        sellSession++;
        StopSelectionTimer();
        ExitSellMode();
        // 결과 창을 닫았는데 남은 시간이 지나 씬이 넘어가지 않게 한다
        if (resultCountdown != null) { StopCoroutine(resultCountdown); resultCountdown = null; }

        UIView[] popups =
        {
            diceResult, purchase, takeover, sell, islandEscape,
            cardDraw, destinationSelect, tileInfo, gameResult, exitConfirm
        };
        foreach (var popup in popups)
        {
            if (popup == null) continue;
            if (immediate) popup.CloseImmediate();
            else popup.Close();
        }
    }

    /// <summary>
    /// 지금 열려 있는 선택창(땅 구매·건설, 인수, 매각, 여행지 선택)만 닫는다. 선택 중이던 내용은 버리고, 아무것도 GameManager에 넘기지 않는다.
    /// 보드 선택 모드(여행지·매각)였다면 둘러보기 모드로 되돌린다. 주사위, 카드, 결과 창과 HUD는 그대로 둔다.
    /// immediate면 닫힘 연출 없이 바로 끈다.
    /// </summary>
    public void CloseSelectionPopups(bool immediate = false)
    {
        sellSession++;
        StopSelectionTimer();
        EndBoardSelection();

        UIView[] popups = { purchase, takeover, sell, destinationSelect };
        foreach (var popup in popups)
        {
            if (popup == null || !popup.gameObject.activeSelf) continue;
            if (immediate) popup.CloseImmediate();
            else popup.Close();
        }
    }

    // 여행지·매각 선택을 끝내고 보드를 둘러보기 모드로 되돌린다. 선택 중이 아니었다면 아무 일도 하지 않는다.
    private void EndBoardSelection()
    {
        bool boardSelecting = chooseDestinationMode || sellMode;

        chooseDestinationMode = false;
        chooseTollDoubleMode = false;
        travelTileIndex = -1;
        ExitSellMode();
        if (boardSelecting && BoardManager.Instance != null) BoardManager.Instance.ChangeToInspectMode();
    }
    #endregion

    #region 선택 제한시간

    private UIView timerWindow;        // 제한시간이 세어지고 있는 창. 없으면 null
    private TurnTimerView timerChip;   // 그 창 안에 들어 있는 시간 표시 칩. 없으면 null
    private SelectionKind timerKind;
    private float timerRemaining, timerTotal;
    private float carryTimerRemaining = -1f; // 다음 창이 이어받을 남은 시간. 없으면 0 이하
    private const float TimerTickSeconds = 5f; // 남은 시간이 이 초 이하면 째깍 소리 (제한시간 칩이 빨개지는 때와 같다)
    private int timerEpoch;            // 제한시간을 새로 시작할 때마다 늘려서, 지난 시간 종료 처리가 새로 열린 창을 닫지 않게 한다

    // 잠수 중이면(GameManager.isAfk) 짧은 제한시간, 아니면 방 설정의 제한시간보다 먼저 닫히는 시간 (시간 규칙: TimeRules)
    private float CurrentSelectSeconds => TimeRules.ScreenSeconds(State != null ? State.Config : null, Game != null && Game.isAfk);

    private void HookSelectionTimer(UIView window, SelectionKind kind)
    {
        if (window != null) window.Opened += () => BeginSelectionTimer(window, kind);
    }

    private void BeginSelectionTimer(UIView window, SelectionKind kind)
    {
        timerEpoch++;
        timerWindow = window;
        timerKind = kind;
        timerTotal = timerRemaining = CurrentSelectSeconds;
        // 바로 앞 창에서 쓰고 남은 시간을 이어받는다 (무인도 탈출 창 → 굴리기 창)
        if (carryTimerRemaining > 0f) timerRemaining = Mathf.Min(carryTimerRemaining, timerTotal);
        carryTimerRemaining = -1f;
        timerChip = window.GetComponentInChildren<TurnTimerView>(true);
        if (timerChip != null)
        {
            timerChip.Begin(timerTotal);
            timerChip.SetRemaining(timerRemaining, timerTotal);
        }
    }

    /// <summary>
    /// 자리 비움을 켜고 끌 때, 세고 있던 선택창의 제한시간을 바로 새 기준에 맞춘다. (v1.3.2, ToggleAfk)
    /// 켜면 남은 시간을 AFK 시간(5초)으로 줄인다. 이미 더 짧으면 그대로 둔다. (호스트도 누른 때부터 8초를 센다: HostGameService.HandleSetAfk)
    /// 끄면 일반 제한시간으로 처음부터 다시 센다. (호스트도 처음부터 다시 센다)
    /// GameManager.isAfk가 바뀐 뒤에 불러야 CurrentSelectSeconds가 새 기준이 된다.
    /// </summary>
    private void RetimeSelectionTimer(bool afk)
    {
        if (timerWindow == null) return;

        float seconds = CurrentSelectSeconds;
        timerTotal = seconds;
        timerRemaining = afk ? Mathf.Min(timerRemaining, seconds) : seconds;
        if (timerChip != null)
        {
            timerChip.Begin(timerTotal);
            timerChip.SetRemaining(timerRemaining, timerTotal);
        }
        if (timerRemaining > TimerTickSeconds) SoundManager.StopTimerTick(); // 다시 길어졌으면 째깍 소리를 멈춘다
    }

    /// <summary>세고 있던 제한시간을 시간 종료 처리 없이 멈추고 표시를 숨긴다.</summary>
    private void StopSelectionTimer()
    {
        SoundManager.StopTimerTick();
        timerWindow = null;
        if (timerChip != null) timerChip.Hide();
        timerChip = null;
    }

    private void Update()
    {
        RefreshBankruptButton();
        RefreshAfkButton();
        RefreshIslandBadges();

        if (timerWindow == null) return;

        // 창이 닫혔거나(선택을 마침), 주사위 버튼을 이미 눌렀으면 시간을 더 세지 않는다
        bool stillWaiting = timerWindow.IsOpen && (timerKind != SelectionKind.RollDice || diceRoll == null || diceRoll.CanRoll);
        if (!stillWaiting) { StopSelectionTimer(); return; }

        timerRemaining -= Time.unscaledDeltaTime;
        if (timerRemaining > 0f)
        {
            if (timerChip != null) timerChip.SetRemaining(timerRemaining, timerTotal);
            if (timerRemaining <= TimerTickSeconds) SoundManager.StartTimerTick(); // 막바지에는 째깍 소리 (이미 나고 있으면 그대로)
            return;
        }
        OnSelectionTimeout();
    }

    // 제한시간 종료: 모든 선택 버튼을 잠그고, 잠시 뒤 창을 닫은 다음 알린다. (주사위 굴리기 UI는 닫지 않고 잠가만 둔다)
    private void OnSelectionTimeout()
    {
        UIView window = timerWindow;
        SelectionKind kind = timerKind;
        StopSelectionTimer();
        int epoch = timerEpoch; // 그 사이 새 제한시간이 시작되면 값이 달라진다

        int sellSessionAtTimeout = sellSession; // 지연 호출이 돌 때 이 매각이 그대로인지 확인하기 위해
        window.SetInputLocked(true);
        if (kind == SelectionKind.RollDice && diceRoll != null) diceRoll.LockRoll();
        EndBoardSelection(); // 보드에서 칸을 고르는 중이었다면 더 이상 고를 수 없게 한다

        DOVirtual.DelayedCall(timeoutCloseDelay, () =>
        {
            // 그 사이에 다른 선택이 시작됐다면 그 창을 닫지 않는다
            if (epoch != timerEpoch) return;
            // 주사위 굴리기 UI는 화면에 계속 두고 비활성화만 한다. (다음 내 차례에 ShowRollDicePopup이 다시 켠다)
            if (kind != SelectionKind.RollDice) window.Close();
            if (kind == SelectionKind.Sell) SellOnTimeout(sellSessionAtTimeout); // 매각을 마치지 못하고 시간이 끝나면 자동 선택한 땅을 판다
            SelectionTimedOut?.Invoke(kind);
        }, ignoreTimeScale: true);
    }

    #endregion

    #region 조회 도우미

    // 파괴된 Unity 객체도 진짜 null로 돌려줘서 "Game != null"만 확인하면 되게 한다
    private GameManager Game => GameManager.Instance != null ? GameManager.Instance : null;
    private GameState State => Game != null ? Game.gameState : null;

    // 아래 셋은 매 프레임(Update의 버튼과 배지 맞추기)에도 불려서, 부를 때마다 람다를 새로 만드는 List.Find 대신 직접 찾는다
    private PlayerState GetPlayer(long playerId)
    {
        int index = IndexOf(playerId);
        return index >= 0 ? State.PlayerStates[index] : null;
    }

    private PlayerState CurrentPlayer => State != null ? GetPlayer(State.CurrentPlayerId) : null;

    private PropertyState GetProperty(int propertyId)
    {
        GameState state = State;
        if (state == null) return null;
        for (int i = 0; i < state.PropertyStates.Count; i++)
        {
            if (state.PropertyStates[i].PropertyId == propertyId) return state.PropertyStates[i];
        }
        return null;
    }

    // 플레이어 카드 번호(0~3). GameState.PlayerStates의 순서와 같다. 없으면 -1
    private int IndexOf(long playerId)
    {
        GameState state = State;
        if (state == null) return -1;
        for (int i = 0; i < state.PlayerStates.Count; i++)
        {
            if (state.PlayerStates[i].PlayerId == playerId) return i;
        }
        return -1;
    }

    private int ColorIndexOf(long playerId) => Mathf.Max(0, IndexOf(playerId));

    private string NameOf(long playerId)
    {
        if (profiles.TryGetValue(playerId, out Profile profile) && !string.IsNullOrEmpty(profile.Name)) return Loc.TName(profile.Name);
        PlayerState player = GetPlayer(playerId); // 지정하지 않았으면 게임 상태(서버에서 받은 닉네임)를 쓴다
        if (player != null && !string.IsNullOrEmpty(player.Nickname)) return Loc.TName(player.Nickname); // 봇 이름("봇 1")만 번역표에 있다
        int index = IndexOf(playerId);
        return index >= 0 ? Loc.T("플레이어 {0}", index + 1) : Loc.T("플레이어 {0}", playerId);
    }

    // 프로필 그림. 봇은 로봇, 사람은 꾸민 캐릭터(게임 상태, 없으면 대기방 정보)
    private Sprite PortraitOf(long playerId)
    {
        if (profiles.TryGetValue(playerId, out Profile profile) && profile.Portrait != null) return profile.Portrait;

        // 봇은 전용 로봇 초상화 (게임 상태의 bot 값, 없으면 대기방 정보의 bot 값)
        PlayerState player = GetPlayer(playerId);
        PlayerSnapshot roomPlayer = LobbyManager.CurrentRoom?.Players?.Find(p => p.playerId == playerId);
        if ((player != null && player.IsBot) || (roomPlayer != null && roomPlayer.bot))
        {
            Sprite bot = PortraitLibrary.Bot;
            if (bot != null) return bot;
        }

        // 사람은 꾸민 캐릭터 (v1.4.2 5번). 정보가 없으면 내 것은 내가 고른 모습, 다른 사람은 자리의 기본 모습
        Loadout look = player?.Loadout ?? roomPlayer?.loadout ?? (playerId == LocalPlayerId ? PhotonConnection.Instance.Cosmetics.Chosen : null);
        return CharacterPortrait.For(look, ColorIndexOf(playerId));
    }

    private readonly Dictionary<int, Sprite> tileImages = new Dictionary<int, Sprite>();

    // 땅 그림: Resources/PropertyImages/property_땅번호. 없으면 null (창이 자리표시를 보여 준다)
    private Sprite TileImageOf(int propertyId)
    {
        if (!tileImages.TryGetValue(propertyId, out Sprite sprite))
        {
            sprite = Resources.Load<Sprite>($"PropertyImages/property_{propertyId}");
            tileImages[propertyId] = sprite;
        }
        return sprite;
    }

    private static string TileName(int propertyId)
    {
        PropertyData data = PropertyManager.Instance.GetData(propertyId);
        return data != null ? Loc.T(data.CityName) : Loc.T("땅 {0}", propertyId);
    }

    #endregion
}