using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static UIPalette;

/// <summary>
/// 로비 씬 매니저. 서버(LobbyNetwork)가 보내 주는 RoomSummary / RoomSnapshot으로 화면을 그린다.
/// - 방 목록: RoomSummary 목록 (OnRoomList)
/// - 방 안(방 설정 화면): RoomSnapshot (OnRoomEntered + OnRoomUpdated)
/// 클라이언트는 요청만 보내고, 화면은 서버 응답이 올 때만 바꾼다.
/// 방장이 시작하면(OnGameStarted) 게임 씬으로 넘어가고, 게임이 끝나면 같은 방으로 돌아와 방 설정을 다시 연다. (씬 이동은 SceneFlow가 맡는다)
/// UI_LobbyScene의 "UI" 루트를 찾아 이름으로 연결한다.
/// </summary>
public class LobbyManager : MonoBehaviour
{
    #region 상수

    // mapId → 맵 이름. 서버의 mapId와 같은 순서여야 한다
    private static readonly string[] Maps = { "클래식 월드", "도시 탐험", "프랜차이즈 거리" };

    // 지금 고를 수 있는 맵 (Maps와 같은 순서). 아직 만들지 않은 맵은 false로 두면 어느 화면에서도 선택되지 않는다.
    private static readonly bool[] MapAvailable = { false, true, true };

    private static int FirstAvailableMap()
    {
        for (int i = 0; i < MapAvailable.Length; i++) if (MapAvailable[i]) return i;
        return 0;
    }

    // from에서 step(+1/-1) 방향으로 고를 수 있는 다음 맵. 고를 수 있는 맵이 하나뿐이면 그 맵.
    private static int NextAvailableMap(int from, int step)
    {
        for (int k = 1; k <= Maps.Length; k++)
        {
            int i = ((from + step * k) % Maps.Length + Maps.Length) % Maps.Length;
            if (MapAvailable[i]) return i;
        }
        return from;
    }

    private static int AvailableMapCount()
    {
        int n = 0;
        foreach (bool a in MapAvailable) if (a) n++;
        return n;
    }

    private static readonly Color RowStroke = new Color32(220, 225, 236, 255);
    private static readonly Color SoloRowBg = new Color32(240, 250, 245, 255);
    private static readonly Color SoloRowStroke = new Color32(196, 232, 214, 255);
    private static readonly Color SoloRowStrokeOn = new Color32(92, 201, 154, 255);
    private static readonly Color DotEmpty = new Color32(226, 229, 238, 255);

    [Header("연결")]
    [SerializeField] private Transform uiRoot;

    [Tooltip("선택한 방 행의 두꺼운 테두리 (UI_RoundedStroke_Thick).")]
    [SerializeField] private Sprite selectedStrokeSprite;

    [Tooltip("맵 초상화. mapId 순서(클래식 월드, 도시 탐험, 프랜차이즈 거리).")]
    [SerializeField] private Sprite[] mapSprites = new Sprite[3];

    [Header("서버")]
    [Tooltip("요청을 보낸 뒤 이 시간(초) 안에 응답이 없으면 로딩을 닫고 알린다.")]
    [SerializeField] private float requestTimeout = 10f;
    [Tooltip("방 목록 새로고침 버튼을 누른 뒤 다시 누를 수 있기까지 기다리는 시간(초).")]
    [SerializeField] private float refreshCooldown = 10f;

    private static LobbyNetwork Net => LobbyNetwork.Instance;

    private static long MyPlayerId => LocalPlayer.Id;
    #endregion

    #region 상태

    private enum ConnectionState { Connected, Reconnecting, Disconnected, Offline }
    private ConnectionState connection = ConnectionState.Connected;

    // 응답을 기다리는 요청. 기다리는 동안 다른 요청과 입력을 막는다
    private enum Pending { None, RoomList, Enter, Leave, Start, Config }
    private Pending pending;
    private Coroutine timeoutRoutine;
    private bool refreshToast; // 사용자가 새로고침을 눌러 받은 목록이면 토스트를 띄운다

    // 새로고침 쿨타임: 이 시각이 지나야 다시 누를 수 있다. 기다리는 동안 버튼에 남은 시간을 보여 준다
    private float refreshReadyAt;
    private int shownCooldown = -1; // 버튼에 지금 보이는 남은 초 (0이면 평소 글자)
    private TMP_Text refreshLabel;
    private bool Busy => pending != Pending.None;
    // 서버에 연결됐거나, 서버 없이 이 PC 안의 호스트로 혼자 하는 중(오프라인)이면 요청을 보낼 수 있다
    private bool IsUsable => connection == ConnectionState.Connected || connection == ConnectionState.Offline;
    private bool CanRequest => !Busy && IsUsable;

    /// <summary>로비 전체 채팅 연결 (v1.4.0). 씬이 바뀌어도 남는 LobbyChatClient. 로비 채팅 화면과 연결 표시(인원)가 본다</summary>
    public LobbyChatClient LobbyChat { get; private set; }

    private readonly List<RoomSummary> rooms = new List<RoomSummary>();
    private readonly Dictionary<string, RowView> rows = new Dictionary<string, RowView>();
    private string selectedId;
    private RoomSummary Selected => selectedId == null ? null : rooms.FirstOrDefault(r => r.roomId == selectedId);

    // OnRoomEntered를 받았고 아직 OnRoomLeft를 받지 않았다
    private bool inRoom;
    // 스냅샷을 방 설정 화면에 적용하는 중이면 true. 그 사이 화면이 쏘는 이벤트를 서버로 다시 보내지 않는다
    private bool applyingSnapshot;
    #endregion

    #region 방 정보 (방 설정과 게임 씬이 함께 읽는다)

    /// <summary>지금 들어가 있는 방의 최신 스냅샷. 로비를 거치지 않고 게임 씬만 실행하면 null.</summary>
    public static RoomSnapshot CurrentRoom { get; private set; }

    /// <summary>
    /// GAME_STARTED로 들어간 방의 id. 재접속으로 게임에 바로 들어가면 방 스냅샷(CurrentRoom)이 없으므로,
    /// 게임이 끝나 돌아왔을 때 이 id로 "방 안에 있다"는 것을 알고 서버의 ROOM_UPDATED를 받아 대기방을 연다.
    /// </summary>
    private static string PlayingRoomId;

    /// <summary>방 안에 있는지. 방 정보(CurrentRoom)를 받았거나, 재접속으로 게임에 바로 들어와 방 번호만 아는 경우도 true.</summary>
    public static bool HasRoom => CurrentRoom != null || PlayingRoomId != null;

    // 게임을 마치고 돌아왔는데 방 스냅샷이 없을 때(재접속 후 게임), 서버의 ROOM_UPDATED를 기다리는 최대 시간(초)
    private const float RoomSnapshotWaitSeconds = 5f;

    // 에디터에서 도메인 리로드 없이 플레이를 다시 시작해도 이전 플레이의 방 정보가 남지 않게 한다
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        CurrentRoom = null;
        PlayingRoomId = null;
    }
    #endregion

    #region UI 참조

    private class RowView
    {
        public GameObject Go;
        public Button Row, Join;
        public GameObject Lock;
        public Image Bg, Stroke, Thumb, ThumbStroke, StatusChip, JoinImage;
        public TMP_Text Number, Name, Info, StatusText, Count, JoinLabel;
        public Image[] Dots;
    }

    private class SlotView
    {
        public GameObject Go;
        public Image Bg, Stroke, Portrait, Ring;
        public GameObject Host;
        public TMP_Text Nick;
    }

    // 상단바 / 방 목록 위 버튼
    private Button settingsButton, exitButton, refreshButton;

    // 방 설정 화면
    private ExitConfirmView exitConfirm;
    private RoomSetupView roomSetup;

    // 방 목록
    private Toggle joinableOnlyToggle;
    private TMP_Text joinableOnlyLabel;
    private RectTransform rowContent;
    private GameObject rowTemplate;
    private Sprite normalStrokeSprite;

    // 오른쪽 열
    private GameObject profileCard, playerListCard, detailCard;
    private TMP_Text nicknameText, marbleText;
    private TMP_Text recordText; // 전적 칸 (ProfileCard/RecordCard/RecordText). 씬에 없으면 null이고 건너뛴다
    private Button profilePortraitButton;
    private Image profilePortraitImage;
    private CosmeticService cosmetics; // 고른 꾸미기가 바뀌면 프로필 그림을 다시 그리려고 구독한 곳
    private Button quickStartButton, createRoomButton;
    private Button joinByCodeButton;      // 코드로 입장 (SidePanel/JoinByCodeButton). 씬에 없으면 건너뛴다
    private JoinByCodePopup joinByCode;   // 방 코드를 넣는 창 (Canvas_Password를 방 코드 입력 창으로 쓴다)
    private GameObject detailLockChip;
    private TMP_Text detailTitle, detailStatusText, detailMap, detailCount;
    private Image detailStatusChip;
    private Button detailClose, detailJoin;
    private Image detailJoinImage;
    private TMP_Text detailJoinLabel;
    private GameObject detailProgress;
    private readonly SlotView[] slots = new SlotView[4];

    // 방 만들기 팝업
    private PopupView createPopup;
    private TMP_InputField createNameInput;   // 방 이름 입력칸 (Canvas_CreateRoom/.../NameSection/NameInput). 씬에 없으면 이름 칸을 숨긴다
    private TMP_InputField createPasswordInput; // 방 비밀번호 입력칸 (v1.3, …/PasswordSection/PasswordInput). 씬에 없으면 비밀번호 칸을 숨긴다

    // 방 만들기 창을 방 정보 수정 창으로도 쓴다 (v1.3). 수정할 때는 맵, 최대 인원 칸을 숨기고 비밀번호 칸을 이름 칸 아래로 올린다
    private const int CreatePopupSortingOrder = 110; // 대기방(100) 위, 설정창(125) 아래
    private const float RoomEditWindowHeight = 480f;
    private static readonly Vector2 RoomEditPasswordPosition = new Vector2(40f, -244f); // 이름 칸 바로 아래 (맵 칸 자리)
    private bool createEditMode;
    private bool createLayoutSaved;
    private Vector2 createWindowSize;
    private Vector2 createPasswordPosition;
    private TMP_Text createTitleText;
    private TMP_Text createConfirmLabel;
    private TMP_Text mapNameText;
    private Image mapPreviewImage;
    private Button prevMapButton, nextMapButton, createCancel, createConfirm, createClose;
    private Toggle[] maxToggles;
    private int mapIndex;

    // 설정 팝업
    private SettingsView settingsView;

    // 연결 상태 / 빈 화면 / 토스트 / 로딩
    private Image connectionDot;
    private TMP_Text connectionText;
    private CanvasGroup listGroup, sideGroup;
    private GameObject emptyState;
    private ToastView toast;
    private LoadingView loading;
    #endregion

    #region 초기화

    private void Reset()
    {
        var ui = GameObject.Find("UI");
        if (ui != null) uiRoot = ui.transform;
    }

    private void Awake()
    {
        if (uiRoot == null) Reset();
        if (uiRoot == null) { Debug.LogError("[Lobby] 'UI' 루트를 찾을 수 없습니다.", this); enabled = false; return; }

        // 로비 전체 채팅. 로그인을 마친 뒤 온라인인 동안 연결을 유지한다
        LobbyChat = LobbyChatClient.Instance; // 씬이 바뀌어도 남는다 (대기실과 인게임에서도 온라인 인원을 세려고 연결을 유지한다)

        // 게임을 마치고 같은 방으로 돌아온 경우만 방을 유지한다
        if (!SceneFlow.IsReturningToRoom)
        {
            CurrentRoom = null;
            PlayingRoomId = null;
            ChatService.Room.Clear(); // 지난 방의 채팅이 다음 방에 남지 않게 한다
        }
        // 재접속으로 게임에 들어갔다 돌아온 경우 CurrentRoom은 없지만 PlayingRoomId는 있다. 이때도 방 안으로 본다.
        inRoom = CurrentRoom != null || PlayingRoomId != null;
        
        Debug.Log($"inRoom = {inRoom}");
        
        Bind();
        WireEvents();
        BindLobbyChat();
        RefreshProfile();
        ShowProfile(false);
        
        if (inRoom)
            SetConnectionTrue();
        else if (LocalPlayer.IsSet)
            SetConnection(ConnectionState.Connected, false); // 게임에서 나가기로 돌아온 경우: 이미 닉네임이 정해져 있고 CONNECTED가 다시 오지 않는다
        else
            SetConnection(ConnectionState.Disconnected, false);
        
        SyncAll();
    }

    private void Start()
    {
        SendNewbieOption(); // 저장된 뉴비 옵션을 호스트에 알려 둔다 (방에 들어갈 때 쓴다)
        // 게임이 끝나 같은 방으로 돌아왔다면 방 설정을 다시 띄운다 (준비 해제 등은 서버가 스냅샷으로 알려 준다)
        bool returning = SceneFlow.ConsumeReopenRoomSetup();
        if (returning && CurrentRoom != null)
        {
            OpenRoomSetup(CurrentRoom);
            RequestRoomList(false); // 방 설정 뒤의 목록은 조용히 받아 둔다
        }
        else if (returning && inRoom)
        {
            // 재접속 후 게임을 마치고 돌아왔다: 방 스냅샷이 없으므로 서버가 보내는 ROOM_UPDATED로 대기방을 연다 (HandleRoomUpdated)
            RequestRoomList(false);
            StartCoroutine(WaitRoomSnapshotRoutine());
        }
        else
        {
            RequestRoomList(true);
        }
    }

    // ROOM_UPDATED가 끝내 오지 않으면(방이 사라졌거나 서버에서 내보낸 경우) 방 밖 상태로 되돌린다
    private IEnumerator WaitRoomSnapshotRoutine()
    {
        yield return new WaitForSecondsRealtime(RoomSnapshotWaitSeconds);
        if (CurrentRoom != null) yield break;

        Debug.LogWarning($"[Lobby] 방({PlayingRoomId}) 정보를 받지 못해 로비 목록으로 돌아갑니다.");
        inRoom = false;
        PlayingRoomId = null;
        ShowToast("방 정보를 불러오지 못했어요");
        RequestRoomList(false);
        SyncAll();
    }
    
    // 로비 전체 채팅 창 (v1.4.0). Canvas_Lobby/LobbyChat이 없으면 창 없이 연결만 한다
    private void BindLobbyChat()
    {
        var root = uiRoot.Find("Canvas_Lobby/LobbyChat");
        if (root == null) { Debug.LogWarning("[Lobby] Canvas_Lobby/LobbyChat이 없어 로비 채팅 창을 띄우지 않습니다.", this); return; }

        // 게임 씬의 InGameChat을 복사해 오면 인게임 채팅 컴포넌트가 딸려 올 수 있다. 그대로 두면 방 채팅을 같이 그리므로 뗀다
        var copied = root.GetComponent<InGameChatView>();
        if (copied != null) Destroy(copied);

        var view = root.GetComponent<LobbyChatView>();
        if (view == null) view = root.gameObject.AddComponent<LobbyChatView>();
        view.Init(LobbyChat, toast);
    }

    private void OnEnable()
    {
        if (Net == null) { Debug.LogError("[Lobby] LobbyNetwork.Instance가 없습니다.", this); return; }
        Loc.Changed += OnLanguageChanged;
        if (LobbyChat != null) LobbyChat.CountChanged += UpdateConnectionText; // 로비 인원과 온라인 인원
        Net.OnRoomEntered += HandleRoomEntered;
        Net.OnRoomLeft += HandleRoomLeft;
        Net.OnRoomList += HandleRoomList;
        Net.OnRoomUpdated += HandleRoomUpdated;
        Net.OnGameStarted += HandleGameStarted;
        Net.OnLobbyError += HandleLobbyError;
        RoomChatBridge.Attach(); // 방 채팅은 씬이 바뀌어도 남는 LobbyNetwork에 잇는다 (게임 씬에서도 쓴다)
        
        Net.OnConnected += HandleConnected;
        cosmetics = PhotonConnection.Instance.Cosmetics;
        cosmetics.Changed += HandlePortraitChanged;
        SettingsView.NewbieChanged += SendNewbieOption;
    }

    private void OnDisable()
    {
        Loc.Changed -= OnLanguageChanged;
        if (LobbyChat != null) LobbyChat.CountChanged -= UpdateConnectionText;
        if (cosmetics != null) cosmetics.Changed -= HandlePortraitChanged;
        if (Net == null) return;
        Net.OnRoomEntered -= HandleRoomEntered;
        Net.OnRoomLeft -= HandleRoomLeft;
        Net.OnRoomList -= HandleRoomList;
        Net.OnRoomUpdated -= HandleRoomUpdated;
        Net.OnGameStarted -= HandleGameStarted;
        Net.OnLobbyError -= HandleLobbyError;
        
        Net.OnConnected -= HandleConnected;
        SettingsView.NewbieChanged -= SendNewbieOption;
    }

    private static T Get<T>(Transform root, string path) where T : Component
    {
        var t = root.Find(path);
        if (t == null) { Debug.LogWarning($"[Lobby] '{root.name}/{path}' 없음"); return null; }
        var c = t.GetComponent<T>();
        if (c == null) Debug.LogWarning($"[Lobby] '{root.name}/{path}'에 {typeof(T).Name} 없음");
        return c;
    }

    private static void Hide(Transform root, string path)
    {
        var t = root.Find(path);
        if (t != null) t.gameObject.SetActive(false);
    }

    private void Bind()
    {
        var lobby = uiRoot.Find("Canvas_Lobby");

        settingsButton = Get<Button>(lobby, "Header/Buttons/SettingsButton");
        exitButton = Get<Button>(lobby, "Header/Buttons/ExitButton");
        refreshButton = Get<Button>(lobby, "RoomListPanel/RefreshButton");
        connectionDot = Get<Image>(lobby, "Header/Brand/ConnectionChip/Dot");
        connectionText = Get<TMP_Text>(lobby, "Header/Brand/ConnectionChip/ConnectionText");
        BindUpdateNotice();
        listGroup = UIFx.EnsureGroup(lobby.Find("RoomListPanel").gameObject);
        sideGroup = UIFx.EnsureGroup(lobby.Find("SidePanel").gameObject);
        emptyState = lobby.Find("RoomListPanel/EmptyState").gameObject;

        toast = uiRoot.Find("Canvas_Toast").GetComponent<ToastView>();
        loading = uiRoot.Find("Canvas_Loading").GetComponent<LoadingView>();

        settingsView = uiRoot.Find("Canvas_Settings").GetComponent<SettingsView>();
        var exitCanvas = uiRoot.Find("Canvas_ExitConfirm");
        if (exitCanvas != null) exitConfirm = exitCanvas.GetComponent<ExitConfirmView>();
        var roomSetupCanvas = uiRoot.Find("Canvas_RoomSetup");
        if (roomSetupCanvas != null) roomSetup = roomSetupCanvas.GetComponent<RoomSetupView>();

        var list = lobby.Find("RoomListPanel");
        joinableOnlyToggle = Get<Toggle>(list, "JoinableOnlyToggle");
        joinableOnlyLabel = Get<TMP_Text>(list, "JoinableOnlyToggle/Label");
        rowContent = (RectTransform)list.Find("RoomScroll/Viewport/Content");

        // 첫 행을 복제용 틀로 쓰고 나머지 샘플 행은 치운다
        rowTemplate = rowContent.Find("RoomRow_1").gameObject;
        foreach (Transform child in rowContent.Cast<Transform>().ToList())
        {
            if (child.gameObject == rowTemplate) continue;
            child.SetParent(null);
            Destroy(child.gameObject);
        }
        rowTemplate.SetActive(false);
        normalStrokeSprite = rowTemplate.transform.Find("Stroke").GetComponent<Image>().sprite;

        var side = lobby.Find("SidePanel");
        profileCard = side.Find("ProfileCard").gameObject;
        nicknameText = Get<TMP_Text>(side, "ProfileCard/NicknameText");
        marbleText = Get<TMP_Text>(side, "ProfileCard/MarbleChip/AmountText");
        Transform recordTransform = side.Find("ProfileCard/RecordCard/RecordText");
        recordText = recordTransform != null ? recordTransform.GetComponent<TMP_Text>() : null;
        profilePortraitButton = Get<Button>(side, "ProfileCard/Portrait");
        profilePortraitImage = Get<Image>(side, "ProfileCard/Portrait/PortraitMask/PortraitImage");
        // 접속자 목록은 서버가 아직 보내 주지 않아서 숨긴다
        playerListCard = side.Find("PlayerListCard").gameObject;
        quickStartButton = Get<Button>(side, "QuickStartButton");
        createRoomButton = Get<Button>(side, "CreateRoomButton");
        Transform joinByCodeTransform = side.Find("JoinByCodeButton");
        joinByCodeButton = joinByCodeTransform != null ? joinByCodeTransform.GetComponent<Button>() : null;

        // 방 상세 카드
        detailCard = side.Find("RoomDetailCard").gameObject;
        var d = detailCard.transform;
        detailTitle = Get<TMP_Text>(d, "TitleText");
        detailClose = Get<Button>(d, "CloseButton");
        detailLockChip = d.Find("ChipRow/LockChip").gameObject;
        detailStatusChip = Get<Image>(d, "ChipRow/StatusChip");
        detailStatusText = Get<TMP_Text>(d, "ChipRow/StatusChip/Text");
        detailMap = Get<TMP_Text>(d, "MapInfo/ValueText");
        detailCount = Get<TMP_Text>(d, "PlayerCountText");
        detailProgress = d.Find("GameProgress").gameObject;
        detailJoin = Get<Button>(d, "JoinButton");
        detailJoinImage = detailJoin.GetComponent<Image>();
        detailJoinLabel = Get<TMP_Text>(d, "JoinButton/Label");
        for (int i = 0; i < slots.Length; i++)
        {
            var s = d.Find($"PlayerSlots/PlayerSlot_{i + 1}");
            slots[i] = new SlotView
            {
                Go = s.gameObject,
                Bg = s.GetComponent<Image>(),
                Stroke = Get<Image>(s, "Stroke"),
                Portrait = Get<Image>(s, "Portrait/PortraitMask/PortraitImage"),
                Ring = Get<Image>(s, "Portrait/Ring"),
                Host = s.Find("Portrait/HostBadge").gameObject,
                Nick = Get<TMP_Text>(s, "NicknameText"),
            };
        }

        // 방 만들기 팝업: 맵, 최대 인원, 방 이름, 비밀번호(v1.3, 숫자 4자리, 선택)를 받는다
        // 코드로 입장: 씬에 있는 비밀번호 입력 창을 방 코드 입력 창으로 쓴다. 글자와 입력칸 설정은 코드가 바꾼다.
        // 비밀번호 방에 들어갈 때도 같은 창을 비밀번호 모드로 연다. (그래서 코드로 입장 버튼이 없어도 만든다)
        Transform codeCanvas = uiRoot.Find("Canvas_Password");
        PopupView codePopup = codeCanvas != null ? codeCanvas.GetComponent<PopupView>() : null;
        if (codePopup != null) joinByCode = new JoinByCodePopup(codePopup, JoinByCode, ShowToast);

        createPopup = uiRoot.Find("Canvas_CreateRoom").GetComponent<PopupView>();
        var cw = createPopup.Window;
        Transform nameInputTransform = cw.Find("NameSection/NameInput");
        createNameInput = nameInputTransform != null ? nameInputTransform.GetComponent<TMP_InputField>() : null;
        if (createNameInput != null)
        {
            createNameInput.contentType = TMP_InputField.ContentType.Standard;
            createNameInput.lineType = TMP_InputField.LineType.SingleLine;
            createNameInput.characterLimit = RoomNames.MaxLength;
            WebIMEInput.Attach(createNameInput);
        }
        else Hide(cw, "NameSection"); // 입력칸이 없으면 이름 칸 전체를 숨긴다
        Transform passwordInputTransform = cw.Find("PasswordSection/PasswordInput");
        createPasswordInput = passwordInputTransform != null ? passwordInputTransform.GetComponent<TMP_InputField>() : null;
        if (createPasswordInput != null)
        {
            createPasswordInput.contentType = TMP_InputField.ContentType.IntegerNumber; // 방장은 자기가 정하는 값이라 가리지 않는다
            createPasswordInput.lineType = TMP_InputField.LineType.SingleLine;
            createPasswordInput.characterValidation = TMP_InputField.CharacterValidation.Digit;
            createPasswordInput.characterLimit = RoomPasswords.Length;
        }
        else Hide(cw, "PasswordSection");
        mapNameText = Get<TMP_Text>(cw, "MapSection/MapNameText");
        mapPreviewImage = Get<Image>(cw, "MapSection/MapPreview/MapImage");
        prevMapButton = Get<Button>(cw, "MapSection/PrevMapButton");
        nextMapButton = Get<Button>(cw, "MapSection/NextMapButton");
        maxToggles = cw.Find("MaxPlayersSection/MaxPlayersToggle").GetComponentsInChildren<Toggle>(true);
        createCancel = Get<Button>(cw, "CancelButton");
        createConfirm = Get<Button>(cw, "CreateButton");
        createClose = Get<Button>(cw, "CloseButton");
        Transform createTitleTransform = cw.Find("TitleText");
        createTitleText = createTitleTransform != null ? createTitleTransform.GetComponent<TMP_Text>() : null;
        createConfirmLabel = createConfirm != null ? createConfirm.GetComponentInChildren<TMP_Text>(true) : null;
        Canvas createCanvas = createPopup.GetComponent<Canvas>();
        if (createCanvas != null) createCanvas.sortingOrder = Mathf.Max(createCanvas.sortingOrder, CreatePopupSortingOrder); // 대기방에서 열어도 위에 보이게
    }

    private void WireEvents()
    {
        // 상단바
        settingsButton.onClick.AddListener(settingsView.Open);
        exitButton.onClick.AddListener(ExitToLogin);
        refreshButton.onClick.AddListener(OnRefreshClicked);
        refreshLabel = refreshButton.GetComponentInChildren<TMP_Text>();
        if (refreshLabel != null)
        {
            // "새로고침 (10초)"가 버튼 안에 한 줄로 들어가도록 글자가 길어지면 줄여서 보인다
            refreshLabel.enableAutoSizing = true;
            refreshLabel.fontSizeMax = refreshLabel.fontSize;
            refreshLabel.fontSizeMin = 14;
            refreshLabel.textWrappingMode = TextWrappingModes.NoWrap;
        }

        // 필터
        joinableOnlyToggle.onValueChanged.AddListener(isOn =>
        {
            UpdateJoinableToggleVisual(isOn);
            SyncRows();
        });
        UpdateJoinableToggleVisual(joinableOnlyToggle.isOn);

        // 오른쪽 열
        quickStartButton.onClick.AddListener(QuickStart);
        createRoomButton.onClick.AddListener(OpenCreatePopup);
        if (joinByCodeButton != null) joinByCodeButton.onClick.AddListener(OpenJoinByCode);
        if (profilePortraitButton != null) profilePortraitButton.onClick.AddListener(OpenMyInfo); // 내 정보 창 (v1.4.1 9번)
        detailClose.onClick.AddListener(Deselect);
        detailJoin.onClick.AddListener(() => { if (selectedId != null) TryJoin(selectedId); });

        // 방 만들기
        prevMapButton.onClick.AddListener(() => ChangeMap(-1));
        nextMapButton.onClick.AddListener(() => ChangeMap(1));
        createCancel.onClick.AddListener(createPopup.Close);
        createClose.onClick.AddListener(createPopup.Close);
        createConfirm.onClick.AddListener(ConfirmCreate);
    }

    private void Update()
    {
        // 서버 메시지는 매 프레임 처리한다 (Escape 처리보다 먼저)
        if (Net != null) Net.TryDequeueMessage();

        UpdateRefreshButton();
        PollConnection();
        PollUpdateNotice();
        PollEmailNotice();
        PollGuide();
        PollNotice();
        PollRecord();
        PollResultHold();

        // Esc 키와 안드로이드의 뒤로 가기. 앞에서 AndroidBack이 이미 창을 닫았으면 Pressed가 false다
        if (!AndroidBack.Pressed || Busy) return;
        if (GuideOverlay.IsOpen) return; // 따라 하기 안내 중에는 안내하는 버튼으로만 닫는다 (v1.4.2 6번)
        if (settingsView.IsOpen) return; // 설정 창은 닫기 버튼으로만 닫는다
        if (roomSetup != null && roomSetup.IsOpen) { AndroidBack.Use(); return; } // 방 안에서는 X 버튼으로만 나간다 (뒤로 가기로 앱이 꺼지지도 않게)
        if (joinByCode != null && joinByCode.IsOpen) joinByCode.Close();
        else if (PlayerInfoPopup.IsOpen) PlayerInfoPopup.Hide(); // 플레이어 정보 창 (v1.4.1 9번)
        else if (MyInfoPopup.IsOpen) MyInfoPopup.Hide(); // 내 정보 창 (v1.4.1 9번)
        else if (createPopup.IsOpen) createPopup.Close();
        else if (selectedId != null) Deselect();
        else return; // 닫을 것이 없으면 안드로이드에서는 AndroidBack이 앱 종료를 묻는다
        AndroidBack.Use();
    }
    #endregion

    #region 서버 요청
    // TODO: LobbyNetwork의 실제 메서드 이름/인자에 맞춘다

    // 새로고침 버튼. 서버 요청이 실제로 나가는 경우에만 쿨타임을 시작한다 (요청 중이거나 연결이 없으면 아무 일도 없다)
    private void OnRefreshClicked()
    {
        if (!CanRequest || Time.unscaledTime < refreshReadyAt) return;
        refreshReadyAt = Time.unscaledTime + refreshCooldown;
        RequestRoomList(true);
        UpdateRefreshButton();
    }

    // 결과 확인 대기 중이면 방장의 시작 버튼에 남은 시간을 보여 준다. 초가 바뀔 때만 다시 그린다 (v1.3.3 8번)
    private int shownHoldSeconds = -1;
    private void PollResultHold()
    {
        if (roomSetup == null || !roomSetup.IsOpen || CurrentRoom == null) { shownHoldSeconds = -1; return; }

        int left = CurrentRoom.ResultHoldSecondsLeft();
        if (left == shownHoldSeconds) return;
        shownHoldSeconds = left;
        roomSetup.SetStartLock(left);
    }

    // 쿨타임 동안 버튼을 누를 수 없게 하고 남은 초를 보여 준다. 끝나면 평소 모습으로 돌아온다. (초가 바뀔 때만 글자를 바꾼다)
    private void UpdateRefreshButton()
    {
        if (refreshButton == null) return;
        int remaining = Mathf.Max(0, Mathf.CeilToInt(refreshReadyAt - Time.unscaledTime));
        if (remaining == shownCooldown) return;
        shownCooldown = remaining;

        refreshButton.interactable = remaining == 0;
        if (refreshLabel == null) return;
        refreshLabel.text = remaining > 0 ? Loc.T("새로고침 ({0}초)", remaining) : Loc.T("새로고침");
        var color = refreshLabel.color;
        color.a = remaining > 0 ? 0.55f : 1f;
        refreshLabel.color = color;
    }

    private void RequestRoomList(bool userTriggered)
    {
        if (Net == null || !IsUsable) return;
        if (userTriggered)
        {
            if (Busy) return;
            BeginRequest(Pending.RoomList, ""); // 문구 없이 점만
        }
        refreshToast = userTriggered;
        Net.SendRoomListRequest();
    }

    // password: 방 목록에서 비밀번호 방에 들어갈 때 입력한 값, byCode: 방 코드로 들어갈 때 (v1.3)
    private void RequestJoin(string roomId, string password = null, bool byCode = false)
    {
        if (!CanRequest || string.IsNullOrEmpty(roomId)) return;
        Debug.Log($"[Lobby] 입장 요청: {roomId}{(byCode ? " (코드)" : password != null ? " (비밀번호)" : "")}");
        BeginRequest(Pending.Enter);
        Net.SendEnterRoomRequest(roomId, password, byCode);
    }

    private void RequestCreate(int mapId, int maxPlayers, string roomName = null, string password = null)
    {
        if (!CanRequest) return;
        Debug.Log($"[Lobby] 방 생성 요청: 맵 {mapId}, {maxPlayers}명{(password != null ? ", 비밀번호 있음" : "")}");
        Debug.Log("[Lobby] A");
        BeginRequest(Pending.Enter);
        Debug.Log("[Lobby] B");
        Net.SendCreateRoomRequest(roomName, password);

        GameConfig config = new GameConfig();
        config.mapId = mapId;
        Net.SendRoomConfigRequest(config,  maxPlayers, 0);
    }

    private void RequestLeave()
    {
        if (Busy || CurrentRoom == null) return;
        BeginRequest(Pending.Leave);
        Net.SendLeaveRoomRequest();
    }

    private void RequestStartGame()
    {
        if (!CanRequest || CurrentRoom == null || !IsHost(CurrentRoom)) return;
        BeginRequest(Pending.Start);
        Net.SendStartGameRequest();
    }
    
    // 방장이 방 설정 화면에서 "설정 적용"을 눌렀을 때 바뀐 설정을 서버에 보낸다.
    // 서버가 받아들이면 새 설정이 담긴 ROOM_UPDATED가 오고(HandleRoomUpdated), 거절하면 LOBBY_ERROR가 온다.
    private void RequestRoomConfig(GameConfig config, int maxPlayers, int botCount)
    {
        var room = CurrentRoom;
        if (!CanRequest || room == null || !IsHost(room) || config == null) return;

        // 값이 서버가 받을 수 있는 범위인지 먼저 확인한다
        int humans = room.Players != null ? room.Players.Count(p => !p.bot) : 1; // 지금 들어와 있는 사람 수 (봇은 목록에 있어도 사람으로 세지 않는다)
        if (maxPlayers < 2 || maxPlayers > 4 || maxPlayers < humans)
        {
            ShowToast(maxPlayers < humans ? "지금 들어와 있는 인원보다 적게는 줄일 수 없어요" : "최대 인원은 2~4명이에요");
            return;
        }
        if (botCount < 0 || humans + botCount > maxPlayers)
        {
            ShowToast("사람과 봇을 합쳐 최대 인원을 넘을 수 없어요");
            return;
        }
        if (config.startMoney <= 0 || config.salaryAmount < 0 || config.maxRound <= 0)
        {
            ShowToast("게임 설정 값이 올바르지 않아요");
            return;
        }

        Debug.Log($"[Lobby] 방 설정 요청: 맵 {config.mapId}, 최대 {maxPlayers}명, 봇 {botCount}명, 시작 자금 {config.startMoney}, 라운드 {config.maxRound}, 월급 {config.salaryAmount}");
        BeginRequest(Pending.Config);
        Net.SendRoomConfigRequest(config, maxPlayers, botCount);
    }

    private void BeginRequest(Pending kind, string loadingMessage = null)
    {
        pending = kind;
        ShowLoading(true, loadingMessage);
        if (timeoutRoutine != null) StopCoroutine(timeoutRoutine);
        timeoutRoutine = StartCoroutine(TimeoutRoutine());
    }

    private void EndRequest()
    {
        if (timeoutRoutine != null) { StopCoroutine(timeoutRoutine); timeoutRoutine = null; }
        if (pending == Pending.None) return;
        pending = Pending.None;
        ShowLoading(false);
    }

    private IEnumerator TimeoutRoutine()
    {
        yield return new WaitForSecondsRealtime(requestTimeout);
        timeoutRoutine = null;
        if (pending == Pending.None) yield break;
        EndRequest();
        ShowToast("서버 응답이 없어요. 잠시 후 다시 시도해 주세요");
    }
    #endregion

    #region 서버 응답

    public void HandleConnected(string localNickname)
    {
        SetConnectionTrue();
        RefreshNickname(localNickname);
        SendNewbieOption(); // 다시 연결되면 호스트가 바뀌었을 수 있어서 다시 알린다
    }

    public void HandleRoomList(List<RoomSummary> roomSummaries)
    {
        rooms.Clear();
        if (roomSummaries != null) rooms.AddRange(roomSummaries.Where(r => r != null));

        if (pending == Pending.RoomList) EndRequest();
        SyncAll();
        if (refreshToast) ShowToast("방 목록을 새로 불러왔어요");
        refreshToast = false;
    }

    // 입장(또는 방 만들기)이 받아들여졌다. 방 정보는 OnRoomUpdated로 온다 (순서가 바뀌어 와도 둘 다 받으면 연다)
    public void HandleRoomEntered()
    {
        inRoom = true;
        TryOpenRoomSetup();
    }

    public void HandleRoomUpdated(RoomSnapshot snapshot)
    {
        if (snapshot == null) return;

        // 입장 중도, 방 안도 아니면 받을 이유가 없다
        if (!inRoom && pending != Pending.Enter) return;
        // 방 안에 있는데 다른 방의 스냅샷이면 무시한다
        if (inRoom && CurrentRoom != null && CurrentRoom.roomId != snapshot.roomId) return;
        // 재접속 후 게임에서 돌아와 스냅샷을 기다리는 중인데 다른 방의 스냅샷이면 무시한다
        if (inRoom && CurrentRoom == null && PlayingRoomId != null && PlayingRoomId != snapshot.roomId) return;

        CurrentRoom = snapshot;
        PlayingRoomId = null; // 이제 CurrentRoom이 방 정보를 가진다

        // 내가 보낸 설정 요청에 대한 응답이다: 로딩을 닫고, 방장의 초안도 서버가 적용한 값으로 맞춘다
        if (pending == Pending.Config)
        {
            EndRequest();
            if (roomSetup != null && roomSetup.IsOpen)
            {
                ApplyRoomSnapshot(snapshot, keepDraft: false);
                ShowToast("설정을 적용했어요");
                return;
            }
        }

        if (roomSetup != null && roomSetup.IsOpen) ApplyRoomSnapshot(snapshot);
        else TryOpenRoomSetup();
    }

    public void HandleRoomLeft()
    {
        bool requested = pending == Pending.Leave;
        EndRequest();
        inRoom = false;
        CurrentRoom = null;
        ChatService.Room.Clear(); // 나간 방의 채팅은 지운다
        PlayingRoomId = null;
        if (roomSetup != null && roomSetup.IsOpen) roomSetup.Close();
        if (!requested) ShowToast("방에서 나왔어요");
        RequestRoomList(false);
        SyncAll();
    }

    public void HandleGameStarted(string roomId, int mapId)
    {
        //if (CurrentRoom == null || CurrentRoom.roomId != roomId) return;

        // 재접속으로 바로 게임에 들어가는 경우 CurrentRoom이 없으므로, 게임이 끝나 돌아올 방을 id로 기억해 둔다
        PlayingRoomId = roomId;

        // 씬이 넘어갈 때까지 로딩을 띄워 둔다 (방장이 아닌 사람도)
        if (timeoutRoutine != null) { StopCoroutine(timeoutRoutine); timeoutRoutine = null; }
        pending = Pending.Start;
        ShowLoading(true);

        Debug.Log($"[Lobby] 게임 씬으로 이동 (방 {roomId}, 맵 {mapId})");
        if (!SceneFlow.ToGame(mapId))
        {
            EndRequest();
            ShowToast("게임 화면을 불러오지 못했어요");
        }
    }

    public void HandleLobbyError(string code, string message)
    {
        Debug.LogWarning($"[Lobby] 서버 오류 {code}: {message}");
        bool wasEntering = pending == Pending.Enter;
        EndRequest();
        ShowToast(string.IsNullOrEmpty(message) ? "요청을 처리하지 못했어요" : message);

        // 입장 실패면 방이 사라졌거나 찼을 수 있으니 목록을 다시 받는다
        if (wasEntering) RequestRoomList(false);
    }
    #endregion
    
    #region 연결 상태

    // TODO: LobbyNetwork의 연결 상태 이벤트에 연결한다
    private void SetConnection(ConnectionState state, bool notify)
    {
        var previous = connection;
        connection = state;

        bool online = state == ConnectionState.Connected || state == ConnectionState.Offline; // 오프라인(혼자 하기)은 이 PC 안의 호스트로 동작한다
        connectionDot.color = state == ConnectionState.Connected ? new Color32(140, 220, 184, 255)
            : state == ConnectionState.Reconnecting ? UIPalette.Gold : UIPalette.Red;
        UpdateConnectionText();
        if (state == ConnectionState.Connected) everConnected = true;

        // 연결이 없으면 방 목록과 오른쪽 버튼을 흐리게 하고 누를 수 없게 한다
        listGroup.interactable = online;
        sideGroup.interactable = online;
        listGroup.alpha = online ? 1f : 0.55f;
        sideGroup.alpha = online ? 1f : 0.55f;
        if (!online)
        {
            EndRequest();
            createPopup.Close();
            if (joinByCode != null && joinByCode.IsOpen) joinByCode.Close();
        }

        if (!notify) return;
        if (state == ConnectionState.Disconnected) ShowToast("서버와 연결이 끊겼어요");
        else if (state == ConnectionState.Connected && previous != ConnectionState.Connected)
        {
            ShowToast("서버에 다시 연결됐어요");
            RequestRoomList(false);
        }
    }
    
    // 연결 상태 글자. 상태가 바뀔 때, 언어가 바뀔 때, 로비 인원과 온라인 인원이 바뀔 때 다시 그린다
    private void UpdateConnectionText()
    {
        string text = Loc.T(connection == ConnectionState.Connected ? "서버 연결됨"
            : connection == ConnectionState.Reconnecting ? (everConnected ? "재연결 중..." : "연결 중...")
            : connection == ConnectionState.Offline ? OfflineText() : "연결 끊김");

        // 로비 채팅 서버가 알려 준 인원 (v1.4.0). 연결돼 있고 인원을 받았을 때만 붙인다
        if (connection == ConnectionState.Connected && LobbyChat != null && LobbyChat.LobbyCount >= 0 && LobbyChat.OnlineCount >= 0)
            text += "  ·  " + Loc.T("로비 {0} / 온라인 {1}", LobbyChat.LobbyCount, LobbyChat.OnlineCount);

        connectionText.text = text;
    }

    // 오프라인 표시에 사유를 붙인다. 점검과 구버전, 온라인 차단은 연결 실패와 다르게 보인다 (v1.3.1, v1.3.3)
    private static string OfflineText()
    {
        switch (LobbyConnectionStatus.OfflineReason)
        {
            case MaintenanceBlock.Maintenance: return "오프라인 (점검 중)";
            case MaintenanceBlock.Outdated: return "오프라인 (업데이트 필요)";
            case MaintenanceBlock.Banned: return "오프라인 (온라인 제한)"; // 경고와 제재 단계의 온라인 차단 (v1.3.3 11번)
            default: return "오프라인 (혼자 하기)";
        }
    }

    // ───────────── 구버전 안내 창 (v1.4.0) ─────────────

    private static bool updateNoticeShown; // 켜 둔 동안 한 번만 스스로 띄운다. 로비에 돌아올 때마다 뜨지 않게 static

    // 닫은 뒤에도 다시 볼 수 있게, 연결 표시를 누르면 안내 창을 연다
    private void BindUpdateNotice()
    {
        if (connectionText == null) return;
        var chip = connectionText.transform.parent.gameObject;
        var button = chip.GetComponent<Button>();
        if (button == null) button = chip.AddComponent<Button>();
        button.transition = Selectable.Transition.None;
        var background = chip.GetComponent<Graphic>();
        if (background != null) background.raycastTarget = true; // 씬에서는 꺼져 있어서, 켜야 눌린다
        button.onClick.AddListener(() => { if (IsOutdated()) ShowUpdateNotice(); });
    }

    private static bool IsOutdated() =>
        PhotonConnection.Instance != null && PhotonConnection.Instance.Blocked.Block == MaintenanceBlock.Outdated;

    // 구버전은 로비에 연결할 때뿐 아니라 로비와 대기방에서 다시 읽을 때도 알 수 있어서 매 프레임 본다
    private void PollUpdateNotice()
    {
        if (updateNoticeShown || connectionText == null || !IsOutdated()) return;
        updateNoticeShown = true;
        ShowUpdateNotice();
    }

    private void ShowUpdateNotice() =>
        UpdatePopup.Show(refreshButton != null ? refreshButton.image : null, connectionText);

    // ───────────── 공지 띠 (v1.4.1 6번) ─────────────

    // 게임 안 업데이트(GameLive)로 받은 공지를 로비 목록 화면 위에 띠로 보여 준다. 방 안과 다른 창이 열려 있을 때는 숨긴다
    private void PollNotice()
    {
        bool allowed = connectionText != null && !inRoom && !settingsView.IsOpen;
        NoticeBanner.Poll(allowed, refreshButton != null ? refreshButton.image : null, connectionText);
    }

    // ───────────── 이메일 연결 안내 (v1.4.1) ─────────────

    private static bool emailNoticeShown; // 켜 둔 동안 한 번만 띄운다

    // 에디터에서 도메인 리로드 없이 플레이를 다시 시작해도 다시 확인할 수 있게 한다
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetEmailNotice() => emailNoticeShown = false;

    // 이메일과 전적을 서버에서 받는 때가 정해져 있지 않아서 매 프레임 본다.
    // 로비 목록에서 다른 창 없이 온라인일 때만 띄운다 (대기방에서 띄우면 가입하러 가다가 방을 나가게 된다)
    private void PollEmailNotice()
    {
        if (emailNoticeShown || connectionText == null || connection != ConnectionState.Connected || inRoom || Busy) return;
        if (settingsView.IsOpen || createPopup.IsOpen) return;
        if (roomSetup != null && roomSetup.IsOpen) return;
        if (joinByCode != null && joinByCode.IsOpen) return;
        if (MyInfoPopup.IsOpen || PlayerInfoPopup.IsOpen || RulesGuidePopup.IsOpen || GuideOverlay.IsOpen) return; // 다른 창이 열려 있으면 기다린다 (v1.4.1 9번)

        PhotonConnection photon = PhotonConnection.Instance;
        if (photon == null) return;
        PlayFabIdentity identity = photon.Identity;
        PlayFabProfile profile = photon.Profile;
        if (!EmailNoticeRules.ShouldShow(identity.AccountInfoLoaded, identity.HasEmail, profile.RecordLoaded, profile.Games)) return;

        emailNoticeShown = true;
        EmailNoticeRules.MarkShown();
        EmailNoticePopup.Show(refreshButton != null ? refreshButton.image : null, connectionText, GoToEmailSignup);
    }

    // ───────────── 따라 하기 안내 (v1.4.2 6번) ─────────────

    // 새로 시작한 사람이 처음 로비에 들어오면 한 번 안내한다. 규칙 안내 창의 "따라 하며 배우기"를 눌러도 나온다. (GuideProgress)
    // 로비 목록에서 다른 창 없이 쓸 수 있을 때만 시작한다 (대기방이나 다른 창 위에 겹치지 않게)
    private void PollGuide()
    {
        if (!GuideProgress.LobbyPending || GuideOverlay.IsOpen) return;
        if (!IsUsable || inRoom || Busy) return;
        if (settingsView.IsOpen || createPopup.IsOpen) return;
        if (roomSetup == null || roomSetup.IsOpen) return;
        if (joinByCode != null && joinByCode.IsOpen) return;
        if (MyInfoPopup.IsOpen || PlayerInfoPopup.IsOpen || RulesGuidePopup.IsOpen) return;

        GuideProgress.LobbyStarted();
        GuideOverlay.Run(LobbyGuideSteps(), "건너뛰기", null, refreshButton != null ? refreshButton.image : null, nicknameText);
    }

    // 로비를 둘러보고, 방을 만들어 봇과 첫 판을 시작하는 데까지. 게임 화면의 안내는 GameGuide가 이어서 한다
    private List<GuideStep> LobbyGuideSteps()
    {
        var steps = new List<GuideStep> { GuideStep.Say("우리의 주사위 여행에 온 걸 환영해요!\n처음이니까 잠깐 같이 둘러볼까요?") };
        if (profilePortraitButton != null)
        {
            steps.Add(GuideStep.Press("여기가 내 프로필이에요. 눌러 보세요.", () => (RectTransform)profilePortraitButton.transform, () => MyInfoPopup.IsOpen));
            steps.Add(GuideStep.Press("꾸미기를 누르면 내 캐릭터를 바꿀 수 있어요.", () => MyInfoPopup.CosmeticTabButton, () => MyInfoPopup.CosmeticTabOpen));
            steps.Add(GuideStep.Try("마음에 드는 모습을 골라 보세요. 다 골랐으면 다음을 눌러요.", () => MyInfoPopup.CosmeticArea));
            steps.Add(GuideStep.Press("닫기를 눌러 로비로 돌아가요.", () => MyInfoPopup.CloseButton, () => !MyInfoPopup.IsOpen));
        }
        steps.Add(GuideStep.Say("여기는 설정이에요. 자세한 규칙은 설정의 규칙 안내에서 언제든 볼 수 있어요.", () => (RectTransform)settingsButton.transform));
        steps.Add(GuideStep.Say("다른 사람이 만든 방은 여기에 나와요. 방을 골라 들어가면 같이 할 수 있어요.", () => (RectTransform)listGroup.transform));
        steps.Add(GuideStep.Press("첫 판은 방을 만들어서 봇과 해 봐요. 방 만들기를 눌러 주세요.", () => (RectTransform)createRoomButton.transform, () => createPopup.IsOpen));

        // 방이 만들어질 때까지는 아무것도 보이지 않고 기다린다
        GuideStep make = GuideStep.Press("맵과 인원을 고를 수 있어요. 그대로 두고 아래의 방 만들기를 눌러도 돼요.", () => createPopup.Window as RectTransform, () => roomSetup.IsOpen);
        make.WaitSeconds = 15f;
        steps.Add(make);

        steps.Add(GuideStep.Press("봇을 넣어 볼까요? 오른쪽 화살표를 눌러 주세요.", () => roomSetup.BotAddButton, () => roomSetup.DraftBots > 0));
        steps.Add(GuideStep.Press("바꾼 설정은 적용을 눌러야 방에 들어가요.", () => roomSetup.ApplyButton, () => !roomSetup.HasUnapplied));
        steps.Add(GuideStep.Press("땅을 사서 통행료를 받고, 끝까지 살아남거나 총자산이 가장 많으면 이겨요.\n이제 시작을 눌러 볼까요?", () => roomSetup.StartButton, () => !roomSetup.IsOpen));
        return steps;
    }

    // 가입 카드는 타이틀 화면에만 있다
    private void GoToEmailSignup()
    {
        if (!SceneFlow.ToEmailSignup()) ShowToast("로그인 화면이 아직 없어요");
    }

    // 설정창에서 언어를 바꿨을 때: 코드가 직접 만든 글자를 다시 그린다. (씬에 적힌 글자는 LocalizedText가 알아서 바꾼다)
    private void OnLanguageChanged()
    {
        UpdateConnectionText();
        shownCooldown = -1;
        UpdateRefreshButton();
        SyncRows();
        RefreshDetail();
        RefreshRecord();
    }

    private void SetConnectionTrue()
    {
        SetConnection(ConnectionState.Connected, true);
    }

    // Photon 연결 상태를 화면의 연결 표시에 반영한다. 0.25초마다 확인해서 달라졌을 때만 바꾼다.
    // 처음 연결될 때는 "다시 연결됐어요" 안내를 띄우지 않고, 연결된 적이 있다가 끊겼다 돌아온 경우에만 띄운다.
    private float nextConnectionPollAt;
    private bool everConnected;

    private void PollConnection()
    {
        if (Time.unscaledTime < nextConnectionPollAt) return;
        nextConnectionPollAt = Time.unscaledTime + 0.25f;

        if (!LocalPlayer.IsSet) return; // 닉네임 없이 시작한 경우는 처음 정한 상태(연결 끊김)를 그대로 둔다

        ConnectionState next;
        switch (LobbyConnectionStatus.Current)
        {
            case LobbyLink.Online: next = ConnectionState.Connected; break;
            case LobbyLink.Connecting: next = ConnectionState.Reconnecting; break;
            default: next = ConnectionState.Offline; break;
        }

        if (next == connection) return;
        SetConnection(next, everConnected);
    }
    #endregion

    #region 토스트 / 로딩

    private void ShowToast(string message) => toast.Show(message);

    private void ShowLoading(bool show, string message = null) => loading.Show(show, message);
    #endregion

    #region 공통 도우미

    private static bool IsFull(RoomSummary room) => room.playerCount >= room.maxPlayers;

    // 맵을 가리키는 값(한국어 이름). 대기방과 방 설정 요청이 이 값으로 맵을 찾으므로 번역하지 않는다. 화면에 보여 줄 때는 MapName을 쓴다
    private static string MapKey(int mapId) => mapId >= 0 && mapId < Maps.Length ? Maps[mapId] : $"맵 {mapId}";

    private static string MapName(int mapId) => mapId >= 0 && mapId < Maps.Length ? Loc.T(Maps[mapId]) : Loc.T("맵 {0}", mapId);

    private Sprite MapSprite(int mapId) =>
        mapSprites != null && mapId >= 0 && mapId < mapSprites.Length ? mapSprites[mapId] : null;

    // 서버 데이터에 방 이름이 없어서 방장 닉네임으로 만든다
    public static string RoomTitle(string hostNickname) =>
        string.IsNullOrEmpty(hostNickname) ? Loc.T("이름 없는 방") : Loc.T("{0}의 방", hostNickname);

    // 방에 저장된 이름이 있으면 그것을 쓴다. 방장이 바뀌어도 이름은 그대로다. 이름이 없는 옛 방만 방장 닉네임으로 대신 만든다.
    public static string RoomTitle(string roomName, string hostNickname)
    {
        string room = StripResumeTag(roomName, out bool resume);
        string host = StripResumeTag(hostNickname, out _);
        string name = RoomNames.Resolve(room, host);

        // 기본 이름("철수의 방")은 방 정보에 한국어로 저장돼 있어서, 지금 언어에 맞게 다시 만들어 보여 준다. 사람이 정한 이름은 그대로 둔다.
        if (name == RoomNames.Default(host)) name = RoomTitle(host);
        return resume ? Loc.T("[이어하기]") + " " + name : name;
    }

    // PhotonLobbyBridge가 내가 하던 게임(이어할 수 있는 방)의 방 이름과 방장 이름 앞에 붙이는 꼬리표
    private const string ResumeTag = "[이어하기] ";

    private static string StripResumeTag(string text, out bool resume)
    {
        resume = text != null && text.StartsWith(ResumeTag);
        return resume ? text.Substring(ResumeTag.Length) : text;
    }

    // 방장 이름. 이어할 수 있는 방이면 앞에 지금 언어의 꼬리표를 붙인다
    private static string HostLabel(string hostNickname)
    {
        string name = StripResumeTag(hostNickname, out bool resume);
        return resume ? Loc.T("[이어하기]") + " " + name : name;
    }

    private static bool IsHost(RoomSnapshot room) => room.hostId == MyPlayerId;

    /// <summary>못 들어가는 이유. 들어갈 수 있으면 null.</summary>
    private static string JoinBlockedMessage(RoomSummary room) => IsFull(room) ? "방이 가득 찼어요" : null;
    #endregion

    #region 나가기

    private void ExitToLogin()
    {
        if (Busy) return;
        
        if (exitConfirm != null)
        {
            exitConfirm.Show(LoadLoginScene, "로그인 화면으로 돌아갈까요?");
        }
        else
        {
            LoadLoginScene();
        }
    }
    
    private void LoadLoginScene()
    {
        if (Busy) return;
        if (SceneFlow.ToLogin()) return;
        ShowToast("로그인 화면이 아직 없어요");
    }
    #endregion

    #region 방 입장

    /// <summary>목록·상세에서 입장. 가득 찬 방은 미리 막고, 나머지 검증은 서버가 한다.</summary>
    private void TryJoin(string roomId)
    {
        if (!CanRequest) return;
        var room = rooms.FirstOrDefault(r => r.roomId == roomId);
        if (room == null) { ShowToast("방이 사라졌어요"); SyncAll(); return; }
        string blocked = JoinBlockedMessage(room);
        if (blocked != null) { ShowToast(blocked); return; }

        // 비밀번호 방은 비밀번호를 물은 뒤에 들어간다. 맞는지는 방장의 호스트가 확인한다 (v1.3)
        if (room.locked && joinByCode != null)
        {
            joinByCode.OpenPassword(password => RequestJoin(roomId, password));
            return;
        }
        RequestJoin(roomId);
    }

    // 대기방의 방 코드 칩을 눌렀을 때: 코드를 복사하고 알려 준다. 복사하지 못하면 코드를 보여 주기만 한다. (웹은 브라우저가 막으면 복사가 안 될 수 있다)
    private void CopyRoomCode(string code)
    {
        if (ClipboardCopy.Copy(code)) ShowToast("방 코드를 복사했어요");
        else ShowToast(Loc.T("방 코드 {0} (이 환경에서는 복사가 안 될 수 있어요)", code));
    }

    // 코드로 입장: 방 코드를 넣는 창을 연다
    private void OpenJoinByCode()
    {
        if (joinByCode == null || !CanRequest || inRoom) return;
        if (connection == ConnectionState.Offline)
        {
            ShowToast("혼자 하기에서는 방 코드로 입장할 수 없어요");
            return;
        }
        joinByCode.Open();
    }

    // 창에서 올바른 코드를 넣고 입장을 눌렀을 때. 방 목록에서 고른 방에 들어가는 것과 같은 요청을 보낸다.
    private void JoinByCode(string code) => RequestJoin(code, byCode: true); // 방 코드는 초대장이라 비밀번호를 묻지 않는다

    private void QuickStart()
    {
        var target = rooms
            .Where(r => !IsFull(r) && !r.locked) // 빠른 시작은 비밀번호 방에 들어가지 않는다
            .OrderByDescending(r => r.playerCount)
            .FirstOrDefault();
        if (target != null) { RequestJoin(target.roomId); return; }

        Debug.Log("[Lobby] 들어갈 방이 없어 새 방을 만듭니다.");
        RequestCreate(FirstAvailableMap(), 4); // 빠른 시작으로 만드는 방도 고를 수 있는 맵으로
    }
    #endregion

    #region 방 설정 (방 안, 게임 시작 전)

    private void TryOpenRoomSetup()
    {
        if (!inRoom || CurrentRoom == null) return;
        if (roomSetup != null && roomSetup.IsOpen) { ApplyRoomSnapshot(CurrentRoom); return; }
        if (pending == Pending.Enter) EndRequest();
        Debug.Log($"[Lobby] 방 입장: {CurrentRoom.roomId}, 방장 {IsHost(CurrentRoom)}");
        OpenRoomSetup(CurrentRoom);
    }

    private void OpenRoomSetup(RoomSnapshot room)
    {
        if (roomSetup == null) { Debug.LogError("[Lobby] Canvas_RoomSetup이 로비 씬에 없습니다."); return; }

        ApplyRoomSnapshot(room, keepDraft: false); // 방을 처음 열 때는 방장의 초안도 서버 값에서 시작한다
        roomSetup.SetSettingsButton(settingsButton, settingsView.Open); // 대기방에서도 설정창(뉴비 옵션)을 연다 (v1.3)
        roomSetup.SetRoomInfoButton(OpenRoomEdit); // 방장이 방 이름과 비밀번호를 바꾼다 (v1.3)

        roomSetup.SettingsApplied -= OnSettingsApplied;
        roomSetup.SettingsApplied += OnSettingsApplied;
        roomSetup.ReadyToggled -= OnLocalReadyToggled;
        roomSetup.ReadyToggled += OnLocalReadyToggled;
        roomSetup.LeaveRequested -= OnLeaveRequested;
        roomSetup.LeaveRequested += OnLeaveRequested;

        roomSetup.Show(RequestStartGame);
    }

    /// <summary>
    /// 스냅샷을 방 설정 화면에 그대로 반영한다. 방 안에서 받는 모든 OnRoomUpdated가 여기로 온다.
    /// keepDraft: 방장이 바꾸던 설정(적용 전)을 그대로 둘지. 방을 처음 열 때와 설정 적용 응답을 받았을 때만 false다.
    /// </summary>
    private void ApplyRoomSnapshot(RoomSnapshot room, bool keepDraft = true)
    {
        var players = room.Players ?? new List<PlayerSnapshot>();
        int local = players.FindIndex(p => p.playerId == MyPlayerId);
        bool isHost = IsHost(room);
        var host = players.FirstOrDefault(p => p.playerId == room.hostId);

        applyingSnapshot = true;
        try
        {
            roomSetup.SetRoomInfo(RoomTitle(room.roomName, host?.nickname), room.password); // 방 안의 사람은 비밀번호를 본다 (다른 사람을 부를 때 알려 주려고)
            roomSetup.SetRoomCode(RoomCodeRules.IsCode(room.roomId) ? RoomCodeRules.Format(room.roomId) : null, CopyRoomCode); // 혼자 하기의 방은 코드가 없어 칩을 숨긴다
            roomSetup.SetMapChoices(Maps, mapSprites, MapAvailable);
            roomSetup.SetLocalPlayer(Mathf.Max(0, local));
            roomSetup.SetHost(isHost);

            for (int i = 0; i < 4; i++)
            {
                if (i >= players.Count) { roomSetup.SetSlot(i, new RoomSetupView.Slot { IsEmpty = true }); continue; }
                var p = players[i];
                bool pHost = p.playerId == room.hostId;
                roomSetup.SetSlot(i, new RoomSetupView.Slot
                {
                    IsEmpty = false,
                    Name = p.nickname,
                    ColorIndex = i, // 서버 데이터에 색이 없어서 자리 순서로 정한다
                    // 꾸민 캐릭터 (v1.4.2 5번). 방 정보에 없으면 내 것은 내가 고른 모습, 다른 사람은 자리의 기본 모습
                    Portrait = p.bot ? PortraitLibrary.Bot // 봇은 전용 로봇 초상화
                             : CharacterPortrait.For(p.loadout ?? (i == local ? PhotonConnection.Instance.Cosmetics.Chosen : null), i),
                    IsHost = pHost,
                    IsBot = p.bot,
                    IsReady = pHost || p.ready || p.bot, // 봇은 항상 준비된 상태
                    // 초상화나 이름을 누르면 플레이어 정보. 신고도 그 창에서 한다 (v1.4.1 9번)
                    OnOpenInfo = p.bot || p.playerId == MyPlayerId ? (Action)null
                        : () => PlayerInfoPopup.ShowRoomPlayer(p.playerId, p.nickname, refreshButton != null ? refreshButton.image : null, nicknameText),
                });
            }

            // 서버에 적용된 설정. 자리를 채운 뒤에 넣어야 사람 수를 기준으로 맞춰진다.
            var config = room.config;
            roomSetup.SetSettings(new RoomSetupView.Settings
            {
                Map = MapKey(room.mapId),
                MaxPlayers = room.maxPlayers,
                StartMoney = config != null && config.startMoney > 0 ? config.startMoney : 500000,
                MaxRound = config != null && config.maxRound > 0 ? config.maxRound : 30,
                Salary = config != null && config.salaryAmount > 0 ? config.salaryAmount : 100000,
                // 서버는 봇 수를 따로 주지 않고 players 목록에 봇을 넣어 보낸다. 목록의 봇을 세어 쓴다. (안 그러면 적용 뒤 0명으로 돌아간다)
                BotCount = Mathf.Max(room.botCount, players.Count(p => p.bot)),
            }, keepDraft);
            roomSetup.SetReady(isHost || (local >= 0 && players[local].ready));
        }
        finally
        {
            applyingSnapshot = false;
        }
    }

    // 방장이 "설정 적용"을 눌렀을 때. 방장이 바꾼 맵, 인원, 시작 자금, 최대 라운드, 월급, 봇 수 전체가 한 번에 넘어온다.
    // 화면은 서버가 새 스냅샷을 보내면 적용된 값으로 바뀐다 (HandleRoomUpdated).
    private void OnSettingsApplied(RoomSetupView.Settings settings)
    {
        var room = CurrentRoom;
        if (applyingSnapshot || room == null || !IsHost(room)) return;

        // 서버가 가진 나머지 설정(세금, 무인도 턴, 제한 시간)은 지금 값을 그대로 보낸다
        var current = room.config;
        var config = new GameConfig
        {
            startMoney = settings.StartMoney,
            salaryAmount = settings.Salary,
            taxAmount = current != null ? current.taxAmount : 0,
            maxRound = settings.MaxRound,
            islandTurns = current != null ? current.islandTurns : 0,
            mapId = Mathf.Max(0, Array.IndexOf(Maps, settings.Map)),
            limitTimeSeconds = current != null ? current.limitTimeSeconds : 0,
        };
        RequestRoomConfig(config, settings.MaxPlayers, settings.BotCount);
    }

    private void OnLocalReadyToggled(bool ready)
    {
        if (applyingSnapshot || CurrentRoom == null) return;
        Net.SendSetReadyRequest(ready);
    }

    // X 버튼: 방에서 나갈지 묻고, 확인하면 나가기 요청을 보낸다. 화면은 OnRoomLeft를 받으면 닫는다
    private void OnLeaveRequested()
    {
        if (Busy) return;
        if (exitConfirm != null) exitConfirm.Show(RequestLeave, "방에서 나갈까요?");
        else RequestLeave();
    }
    #endregion

    #region 선택 / 오른쪽 열 전환

    private void Select(string roomId)
    {
        bool wasShowingDetail = detailCard.activeSelf;
        selectedId = roomId;
        RefreshDetail();
        UpdateRowHighlights();
        ShowDetail(!wasShowingDetail);
    }

    private void Deselect()
    {
        if (selectedId == null) return;
        selectedId = null;
        UpdateRowHighlights();
        ShowProfile(true);
    }

    private void ShowDetail(bool animate)
    {
        profileCard.SetActive(false);
        playerListCard.SetActive(false);
        detailCard.SetActive(true);
        if (animate) Fade(detailCard);
    }

    private void ShowProfile(bool animate)
    {
        detailCard.SetActive(false);
        profileCard.SetActive(true);
        playerListCard.SetActive(false); // 접속자 목록 데이터가 생기면 다시 켠다
        if (animate) Fade(profileCard);
    }

    private static void Fade(GameObject go)
    {
        var group = UIFx.EnsureGroup(go);
        group.DOKill();
        group.alpha = 0f;
        group.DOFade(1f, 0.2f).SetUpdate(true).SetLink(go);
    }
    #endregion

    #region 방 목록

    private void SyncAll()
    {
        // 보고 있던 방이 사라졌으면 내 정보로 돌아간다
        if (selectedId != null && Selected == null) selectedId = null;
        if (selectedId == null && detailCard.activeSelf) ShowProfile(true);
        SyncRows();
        if (selectedId != null) RefreshDetail();
    }

    private void UpdateJoinableToggleVisual(bool isOn)
    {
        joinableOnlyToggle.targetGraphic.color = isOn ? ReadyBg : Neutral;
        joinableOnlyLabel.color = isOn ? ReadyText : UIPalette.Ink;
    }

    private bool IsListed(RoomSummary room) => !joinableOnlyToggle.isOn || !IsFull(room);

    private void SyncRows()
    {
        var visible = rooms.Where(IsListed).ToList();
        var visibleIds = new HashSet<string>(visible.Select(r => r.roomId));

        foreach (var goneId in rows.Keys.Where(id => !visibleIds.Contains(id)).ToList())
        {
            rows[goneId].Go.SetActive(false); // Destroy는 프레임 끝에 처리되므로 먼저 숨긴다
            Destroy(rows[goneId].Go);
            rows.Remove(goneId);
        }

        for (int i = 0; i < visible.Count; i++)
        {
            var room = visible[i];
            if (!rows.TryGetValue(room.roomId, out var row))
            {
                row = CreateRow(room.roomId);
                rows[room.roomId] = row;
            }
            row.Go.transform.SetSiblingIndex(i + 1); // 0번은 복제용 틀
            UpdateRow(row, room, i);
        }

        emptyState.SetActive(visible.Count == 0);
        UpdateRowHighlights();
    }

    private RowView CreateRow(string roomId)
    {
        var go = Instantiate(rowTemplate, rowContent);
        go.name = $"RoomRow_{roomId}";
        go.SetActive(true);
        var t = go.transform;

        var row = new RowView
        {
            Go = go,
            Row = go.GetComponent<Button>(),
            Bg = go.GetComponent<Image>(),
            Stroke = Get<Image>(t, "Stroke"),
            Thumb = Get<Image>(t, "Thumb"),
            ThumbStroke = Get<Image>(t, "Thumb/Stroke"),
            Lock = t.Find("Thumb/LockBadge").gameObject,
            Number = Get<TMP_Text>(t, "Thumb/NumberText"),
            Name = Get<TMP_Text>(t, "NameText"),
            Info = Get<TMP_Text>(t, "InfoText"),
            Count = Get<TMP_Text>(t, "PlayerCountText"),
            StatusChip = Get<Image>(t, "StatusChip"),
            StatusText = Get<TMP_Text>(t, "StatusChip/Text"),
            Join = Get<Button>(t, "JoinButton"),
            JoinImage = Get<Image>(t, "JoinButton"),
            JoinLabel = Get<TMP_Text>(t, "JoinButton/Label"),
            Dots = new Image[4],
        };
        for (int i = 0; i < 4; i++) row.Dots[i] = Get<Image>(t, $"PlayerDots/Dot_{i + 1}");

        row.Row.onClick.RemoveAllListeners();
        row.Row.onClick.AddListener(() => Select(roomId));
        row.Join.onClick.RemoveAllListeners();
        row.Join.onClick.AddListener(() => TryJoin(roomId));
        return row;
    }

    private void UpdateRow(RowView row, RoomSummary room, int index)
    {
        row.Bg.color = SoloRowBg;
        row.Thumb.color = Color.white;
        row.ThumbStroke.color = RowStroke;
        row.Lock.SetActive(room.locked);           // 비밀번호 방 (v1.3)
        row.Number.text = (index + 1).ToString("00");
        row.Name.text = RoomTitle(room.roomName, room.hostNickname);
        row.Info.text = Loc.T("{0} · 방장 {1}", MapName(room.mapId), HostLabel(room.hostNickname));

        row.Count.text = $"{room.playerCount} / {room.maxPlayers}";
        for (int i = 0; i < row.Dots.Length; i++)
        {
            row.Dots[i].gameObject.SetActive(i < room.maxPlayers);
            row.Dots[i].color = i < room.playerCount ? UIPalette.PlayerColor(i) : DotEmpty;
        }

        bool full = IsFull(room);
        ApplyStatus(full, row.StatusChip, row.StatusText);

        bool canJoin = !full;
        row.Join.interactable = canJoin;
        row.JoinImage.color = canJoin ? Mint : Neutral;
        row.JoinLabel.text = Loc.T(canJoin ? "참가" : "입장 불가");
        row.JoinLabel.fontSize = canJoin ? 24 : 18;
        row.JoinLabel.color = canJoin ? Color.white : UIPalette.InkSub;
    }

    private static void ApplyStatus(bool full, Image chip, TMP_Text text)
    {
        chip.color = full ? RedBg : ReadyBg;
        text.text = Loc.T(full ? "가득 참" : "대기 중");
        text.color = full ? RedText : ReadyText;
    }

    private void UpdateRowHighlights()
    {
        foreach (var pair in rows)
        {
            bool on = pair.Key == selectedId;
            var stroke = pair.Value.Stroke;
            stroke.color = on ? SoloRowStrokeOn : SoloRowStroke;
            if (selectedStrokeSprite != null && normalStrokeSprite != null)
                stroke.sprite = on ? selectedStrokeSprite : normalStrokeSprite;
        }
    }
    #endregion

    #region 방 상세

    private void RefreshDetail()
    {
        var room = Selected;
        if (room == null) return;

        detailTitle.text = RoomTitle(room.roomName, room.hostNickname);
        detailLockChip.SetActive(false);
        bool full = IsFull(room);
        ApplyStatus(full, detailStatusChip, detailStatusText);
        detailMap.text = MapName(room.mapId);
        detailCount.text = $"{room.playerCount} / {room.maxPlayers}";

        // 참가자 명단이 있으면 자리마다 닉네임을 보여 준다. 명단이 없는 옛 방은 방장 이름과 인원 수만 보여 준다
        for (int i = 0; i < slots.Length; i++)
        {
            var s = slots[i];
            s.Go.SetActive(i < room.maxPlayers);
            if (i >= room.maxPlayers) continue;
            if (i >= room.playerCount) { SetEmptySlot(s); continue; }

            Color color = UIPalette.PlayerColor(i);
            s.Bg.color = UIPalette.PlayerLightColor(i);
            s.Stroke.color = color;
            s.Ring.color = color;
            s.Portrait.color = color;
            s.Host.SetActive(i == 0);
            s.Nick.text = MemberLabel(room, i);
            s.Nick.color = UIPalette.Ink;
        }

        detailProgress.SetActive(false); // 목록에는 대기 중인 방 정보만 온다

        bool canJoin = !full;
        detailJoin.interactable = canJoin;
        detailJoinImage.color = canJoin ? Mint : Neutral;
        detailJoinLabel.text = Loc.T(canJoin ? "참가하기" : "입장 불가");
        detailJoinLabel.color = canJoin ? Color.white : UIPalette.InkSub;
    }

    // 방 상세의 자리에 보여 줄 이름. 명단이 있으면 그 자리의 닉네임(봇도 이름 그대로), 없으면 예전처럼 방장 이름과 "참가자"
    private static string MemberLabel(RoomSummary room, int index)
    {
        if (room.memberNicknames != null && index < room.memberNicknames.Count && !string.IsNullOrEmpty(room.memberNicknames[index]))
            return Loc.TName(room.memberNicknames[index]); // 봇 이름("봇 1")만 번역표에 있고, 사람의 닉네임은 그대로 나온다

        return index == 0 ? HostLabel(room.hostNickname) : Loc.T("참가자");
    }

    private static void SetEmptySlot(SlotView s)
    {
        s.Bg.color = Neutral;
        s.Stroke.color = Neutral;
        s.Ring.color = Neutral;
        s.Portrait.color = Neutral;
        s.Host.SetActive(false);
        s.Nick.text = Loc.T("빈 자리");
        s.Nick.color = UIPalette.InkSub;
    }
    #endregion

    #region 방 만들기

    private void OpenCreatePopup()
    {
        SetCreateEditMode(false);
        mapIndex = FirstAvailableMap();
        ShowMap();
        for (int i = 0; i < maxToggles.Length; i++) maxToggles[i].SetIsOnWithoutNotify(i == maxToggles.Length - 1);
        if (createNameInput != null)
        {
            createNameInput.SetTextWithoutNotify("");
            if (createNameInput.placeholder is TMP_Text namePlaceholder) namePlaceholder.text = RoomTitle(null, LocalPlayer.Nickname); // 비우면 이 이름이 된다
        }
        if (createPasswordInput != null) createPasswordInput.SetTextWithoutNotify("");
        createPopup.Open();
    }

    private void ChangeMap(int step)
    {
        mapIndex = NextAvailableMap(mapIndex, step); // 아직 없는 맵은 건너뛴다
        ShowMap();
    }

    private void ShowMap()
    {
        mapNameText.text = MapName(mapIndex);
        if (mapPreviewImage != null) mapPreviewImage.sprite = MapSprite(mapIndex);
        // 고를 수 있는 맵이 하나뿐이면 화살표를 눌러도 바뀌는 게 없으므로 잠가 둔다
        bool canChange = AvailableMapCount() > 1;
        if (prevMapButton != null) prevMapButton.interactable = canChange;
        if (nextMapButton != null) nextMapButton.interactable = canChange;
    }

    private void ConfirmCreate()
    {
        int max = 2 + Mathf.Max(0, Array.FindIndex(maxToggles, t => t.isOn)); // 최대 인원 토글은 2명부터
        string roomName = RoomNames.Sanitize(createNameInput != null ? createNameInput.text : null); // 비우면 null이고, 만든 사람의 이름이 된다

        // 비밀번호는 비우거나 숫자 4자리. 그 밖이면 만들지 않고 알린다 (v1.3)
        string passwordText = createPasswordInput != null ? createPasswordInput.text : null;
        if (!RoomPasswords.IsValidOrEmpty(passwordText))
        {
            if (createPopup.Window != null) UIFx.Shake(createPopup.Window);
            ShowToast("비밀번호는 숫자 4자리로 정해 주세요");
            return;
        }

        // 방 정보 수정 창으로 열었으면 방을 만들지 않고 방장의 호스트에 바꾼 값을 보낸다. 대기방은 ROOM_UPDATED로 갱신된다
        if (createEditMode)
        {
            if (CanRequest && CurrentRoom != null) Net.SendSetRoomInfoRequest(roomName, RoomPasswords.Sanitize(passwordText));
            createPopup.Close();
            return;
        }
        RequestCreate(mapIndex, max, roomName, RoomPasswords.Sanitize(passwordText));
        createPopup.Close();
    }
    // 대기방의 방 정보 버튼 (방장만 보임): 지금 이름과 비밀번호를 채운 수정 창을 연다 (v1.3)
    private void OpenRoomEdit()
    {
        if (CurrentRoom == null || !IsHost(CurrentRoom) || Busy) return;

        SetCreateEditMode(true);
        if (createNameInput != null) createNameInput.SetTextWithoutNotify(CurrentRoom.roomName ?? "");
        if (createPasswordInput != null) createPasswordInput.SetTextWithoutNotify(CurrentRoom.password ?? "");
        createPopup.Open();
    }

    // 방 만들기 창을 방 만들기 모드와 방 정보 수정 모드 중 하나로 맞춘다. 처음 부를 때 원래 크기와 위치를 기억해 둔다
    private void SetCreateEditMode(bool edit)
    {
        createEditMode = edit;
        var window = createPopup.Window as RectTransform;
        if (window == null) return;

        var passwordSection = window.Find("PasswordSection") as RectTransform;
        if (!createLayoutSaved)
        {
            createWindowSize = window.sizeDelta;
            if (passwordSection != null) createPasswordPosition = passwordSection.anchoredPosition;
            createLayoutSaved = true;
        }

        SetChildActive(window, "MapSection", !edit);
        SetChildActive(window, "MaxPlayersSection", !edit);
        if (passwordSection != null && createPasswordInput != null)
            passwordSection.anchoredPosition = edit ? RoomEditPasswordPosition : createPasswordPosition;
        window.sizeDelta = edit ? new Vector2(createWindowSize.x, RoomEditWindowHeight) : createWindowSize;

        if (createTitleText != null) Loc.Bind(createTitleText, edit ? "방 정보 수정" : "방 만들기");
        if (createConfirmLabel != null) Loc.Bind(createConfirmLabel, edit ? "저장" : "방 만들기");
    }

    private static void SetChildActive(Transform root, string path, bool active)
    {
        var t = root.Find(path);
        if (t != null) t.gameObject.SetActive(active);
    }
    #endregion

    #region 내 정보

    // 내 정보 창 (v1.4.1 9번): 닉네임 변경, 꾸미기, 계정, 업적, 친구, 상점. 로비에서만 연다
    // (방 안에서는 대기방이 로비를 덮어서 원래 안 눌리지만 막아 둔다)
    private void OpenMyInfo()
    {
        if (Busy || !CanRequest || HasRoom) return;
        MyInfoPopup.Show(refreshButton != null ? refreshButton.image : null, nicknameText, new MyInfoPopup.Actions
        {
            ChangeNickname = ChangeNickname,
            Logout = LogoutToLogin,
            OpenEmailCard = GoToEmailSignup,
        });
    }

    // 내 정보 창에서 닉네임을 바꾼다. 로비에서만 한다: 방 안에서 바꾸면 다른 사람 화면에 옛 이름이 남는다.
    // 이 기기(타이틀에 쓰는 저장값, LocalPlayer, 프로필 카드)에 바로 적용하고, PlayFab 저장은 뒤에서 한다.
    private bool ChangeNickname(string nickname)
    {
        if (Busy) return false;
        if (HasRoom)
        {
            ShowToast("방 안에서는 닉네임을 바꿀 수 없어요");
            return false;
        }

        PlayerPrefs.SetString(TitleManager.SavedNicknameKey, nickname);
        PlayerPrefs.Save();
        LocalPlayer.Set(LocalPlayer.Id, nickname);
        RefreshNickname(nickname);
        SaveNickname(nickname);
        return true;
    }

    // PlayFab 표시 이름(풀네임)에 저장하고 로비 채팅을 다시 연결한다. 채팅 서버는 연결할 때 PlayFab에서 닉네임을 읽어 두어서,
    // 다시 연결하지 않으면 새 글이 옛 닉네임으로 나간다. 이미 올라온 글의 닉네임은 바뀌지 않는다.
    private async void SaveNickname(string nickname)
    {
        bool saved = await PhotonConnection.Instance.Profile.SyncNicknameAsync(nickname);
        if (this == null) return; // 기다리는 동안 로비를 떠났다
        if (saved && LobbyChat != null) LobbyChat.Reconnect();
        ShowToast(saved ? "닉네임을 바꿨어요" : "닉네임을 바꿨어요. 서버 저장은 다음 접속 때 다시 해 볼게요");
    }

    // 내 정보 창의 로그아웃 (이메일 계정만 버튼이 보인다). 타이틀로 간 뒤 이 기기는 새 계정으로 시작한다 (타이틀의 계정 카드와 같다)
    private void LogoutToLogin()
    {
        if (Busy) return;
        if (!SceneFlow.ToLogin("로그아웃했어요"))
        {
            ShowToast("로그인 화면이 아직 없어요");
            return;
        }
        PhotonConnection.Instance.Identity.ResetIdentity();
    }

    // 뉴비 옵션(v1.3)을 호스트에 알린다. 방 밖이면 호스트가 기억해 두었다가 방에 들어갈 때 쓴다.
    private void SendNewbieOption()
    {
        if (Net != null && IsUsable) Net.SendSetNewbieRequest(SettingsView.NewbieOn);
    }

    // 내가 꾸미기를 골랐다 (또는 계정에서 읽어 왔다): 내 정보와 (방 안이라면) 대기방의 내 자리에 바로 보인다
    private void HandlePortraitChanged()
    {
        RefreshProfilePortrait();
        if (roomSetup != null && roomSetup.IsOpen && CurrentRoom != null) ApplyRoomSnapshot(CurrentRoom);
    }

    private void RefreshProfilePortrait()
    {
        if (profilePortraitImage == null) return;
        var portrait = CharacterPortrait.For(PhotonConnection.Instance.Cosmetics.Chosen, 0);
        profilePortraitImage.sprite = portrait;
        profilePortraitImage.color = portrait != null ? Color.white : UIPalette.PlayerColor(0);
    }

    // TODO: 보유 마블을 채운다
    private void RefreshProfile()
    {
        marbleText.text = "-";
        shownRecordRevision = -1; // 전적도 다시 그린다
        RefreshRecord();
        RefreshProfilePortrait();
        
        string nickname = LocalPlayer.Nickname;
        if (!string.IsNullOrEmpty(nickname)) RefreshNickname(nickname);
    }
    
    // 전적(플레이 횟수, 승리 횟수)을 PlayFab에서 받아 온 값으로 채운다. 아직 못 받았거나 PlayFab을 안 쓰면 "-"
    private int shownRecordRevision = -1;

    private void RefreshRecord()
    {
        if (recordText == null) return;

        PlayFabProfile profile = PhotonConnection.Instance.Profile;
        shownRecordRevision = profile.Revision;
        recordText.text = profile.RecordLoaded ? GameRecord.Describe(profile.Games, profile.Wins) : "-";
    }

    // 전적이 바뀌었을 때만 다시 그린다. (받아 오는 데 걸리는 시간 때문에 로비가 뜬 뒤에 바뀔 수 있다)
    private void PollRecord()
    {
        if (recordText == null) return;
        if (PhotonConnection.Instance.Profile.Revision != shownRecordRevision) RefreshRecord();
    }

    private void RefreshNickname(string localNickname)
    {
        Debug.Log($"로비화면 닉네임 업데이트 -> {localNickname}");
        nicknameText.text = localNickname;
    }
    #endregion
}