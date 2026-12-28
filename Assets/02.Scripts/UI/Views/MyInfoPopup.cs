using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 내 정보 창 (v1.4.1 9번). 로비의 프로필 초상화를 누르면 열린다. 로비에서만 열리고(방 안이면 열지 않는다), 프로필 변경은 이 창에서만 한다.
/// 탭은 프로필(닉네임, 계정, 초상화), 꾸미기(CosmeticPanel), 업적(목록), 친구(풀네임이나 계정 번호로 추가, 친구와 차단 목록, 삭제와 차단 해제), 상점(준비 중 안내. 분리 작업에서 채운다).
/// 씬과 프리팹을 고치지 않고 코드로 만든다. 만드는 방법과 모양은 신고 창(ReportPopup), 규칙 안내 창(RulesGuidePopup)과 같다.
/// 닉네임 저장, 초상화 선택, 로그아웃, 이메일 화면 이동은 로비(LobbyManager)가 넘겨 준 함수로 한다. 이 창은 화면만 맡는다.
/// </summary>
public class MyInfoPopup : MonoBehaviour
{
    private const int SortingOrder = 120; // 대기방(100)과 방 만들기(110)보다 위, 설정(125)과 토스트(300)보다 아래
    private const float WindowWidth = 1120f;
    private const float WindowHeight = 820f;
    private const float TabWidth = 196f;
    private const float TabHeight = 56f;
    private const float TabGap = 12f;
    private const float PortraitCell = 112f;
    private const int EmailMaxChars = 26; // 계정 줄에 보여 줄 이메일의 최대 글자 수 (타이틀의 계정 카드와 같다)

    /// <summary>닉네임 칸의 최대 글자 수. 타이틀의 닉네임 칸(씬에서 20)과 같아야 한다.</summary>
    public const int NicknameLimit = 20;

    private static readonly string[] TabTitles = { "프로필", "꾸미기", "업적", "친구", "상점" };
    private const int CosmeticTab = 1;
    private const int AchievementTab = 2;
    private const int FriendTab = 3;

    private static MyInfoPopup instance;

    /// <summary>로비가 넘겨 주는 일들. 창을 열 때마다 새로 받는다.</summary>
    public sealed class Actions
    {
        public Action<int> PickPortrait;          // 초상화를 골랐다
        public Func<string, bool> ChangeNickname; // 닉네임을 바꾼다. 바꾸기 시작했으면 true (방 안 등 못 바꾸면 false)
        public Action Logout;                     // 로그아웃 (이메일 계정만)
        public Action OpenEmailCard;              // 타이틀의 이메일 계정 카드로 간다
    }

    private Actions actions;

    private Button[] tabButtons;
    private GameObject[] panels;
    private int selected;

    // 프로필 탭
    private Image bigPortrait;
    private TMP_InputField nicknameInput;
    private Button nicknameButton;
    private TMP_Text accountText;
    private TMP_Text fullNameText;
    private Button emailButton;
    private Button logoutButton;
    private bool logoutConfirmed;
    private readonly List<PortraitItem> portraitItems = new List<PortraitItem>();

    // 꾸미기 탭 (v1.4.2 5번)
    private CosmeticPanel cosmeticPanel;

    // 업적 탭
    private RectTransform achievementContent;
    private TMP_Text achievementSummary;

    // 친구 탭
    private TMP_Text myFullNameText;
    private ListBox friendBox;
    private ListBox blockedBox;
    private TMP_InputField friendInput;
    private Button addFriendButton;
    private bool findingFriend; // 친구를 찾는 중. 두 번 눌러도 한 번만 찾는다
    private FriendService watched; // 목록이 바뀌면 다시 그리려고 구독한 곳
    private string removeAsked; // 삭제를 한 번 누른 친구의 계정 번호. 한 번 더 누르면 지운다

    // 친구나 차단 목록 한 칸
    private sealed class ListBox
    {
        public TMP_Text Heading;
        public TMP_Text Empty;
        public ScrollRect Scroll;
        public RectTransform Content;
    }

    private sealed class PortraitItem
    {
        public int Id;
        public Image Ring;
    }

    /// <param name="shapeSource">바탕 모양을 빌려 올 그림</param>
    /// <param name="fontSource">글꼴을 빌려 올 글자</param>
    public static void Show(Image shapeSource, TMP_Text fontSource, Actions actions)
    {
        ReportPopup.BorrowStyle(shapeSource, fontSource);
        if (instance == null) Create(); // 씬이 바뀌면 같이 없어지므로 다시 만든다
        instance.actions = actions;
        instance.gameObject.SetActive(true);
        instance.logoutConfirmed = false;
        instance.Select(0);
    }

    /// <summary>열려 있으면 닫는다. (방에 들어갈 때 로비가 부른다)</summary>
    public static void Hide()
    {
        if (instance != null) instance.Close();
    }

    public static bool IsOpen => instance != null && instance.gameObject.activeSelf;

    private static void Create()
    {
        var go = new GameObject("Canvas_MyInfo", typeof(RectTransform));
        go.layer = LayerMask.NameToLayer("UI");

        var canvas = go.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = SortingOrder;
        var scaler = go.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        ScreenSettings.Apply(scaler); // UI 크기 설정 (v1.4.1 5번)
        scaler.matchWidthOrHeight = 0.5f;
        go.AddComponent<GraphicRaycaster>();

        instance = go.AddComponent<MyInfoPopup>();
        instance.Build();
    }

    private void OnEnable()
    {
        PortraitLibrary.Changed += RefreshPortraits;
        SceneManager.sceneLoaded += OnSceneLoaded;
        watched = PhotonConnection.Instance != null ? PhotonConnection.Instance.Friends : null;
        if (watched != null) watched.Changed += OnFriendsChanged;
    }

    private void OnDisable()
    {
        PortraitLibrary.Changed -= RefreshPortraits;
        SceneManager.sceneLoaded -= OnSceneLoaded;
        if (watched != null) watched.Changed -= OnFriendsChanged;
        watched = null;
    }

    // 로비를 떠나면(게임, 로그인 화면) 닫는다
    private void OnSceneLoaded(Scene scene, LoadSceneMode mode) => Close();

    private void Close() => gameObject.SetActive(false);

    // 열려 있는 동안 계정 정보(이메일, 풀네임)가 늦게 도착할 수 있어서 바뀌었는지 본다
    private int shownProfileRevision = -1;

    private void Update()
    {
        if (selected != 0 || PhotonConnection.Instance == null) return;
        if (PhotonConnection.Instance.Profile.Revision != shownProfileRevision) RefreshAccount();
    }

    // ───────────── 창 만들기 ─────────────

    private void Build()
    {
        // 바깥을 누르면 닫힌다
        var dim = ReportPopup.NewRect("Dim", transform);
        ReportPopup.Stretch(dim);
        var dimImage = dim.gameObject.AddComponent<Image>();
        dimImage.color = new Color(0f, 0f, 0f, 0.5f);
        var dimButton = dim.gameObject.AddComponent<Button>();
        dimButton.targetGraphic = dimImage;
        dimButton.transition = Selectable.Transition.None;
        dimButton.onClick.AddListener(Close);

        var window = ReportPopup.NewRect("Window", transform);
        window.sizeDelta = new Vector2(WindowWidth, WindowHeight);
        ReportPopup.AddShape(window, Color.white);

        TMP_Text title = ReportPopup.NewText("Title", window, 40f, UIPalette.Ink, TextAlignmentOptions.Center);
        title.fontStyle = FontStyles.Bold;
        ReportPopup.PlaceTop(title.rectTransform, 24f, 1000f, 52f);
        Loc.Bind(title, "내 정보");

        BuildTabs(window);

        panels = new GameObject[TabTitles.Length];
        panels[0] = BuildProfilePanel(NewPanel(window, "ProfilePanel"));
        cosmeticPanel = CosmeticPanel.Build(NewPanel(window, "CosmeticPanel"));
        panels[CosmeticTab] = cosmeticPanel.gameObject;
        panels[AchievementTab] = BuildAchievementPanel(NewPanel(window, "AchievementPanel"));
        panels[FriendTab] = BuildFriendPanel(NewPanel(window, "FriendPanel"));
        panels[4] = BuildShopPanel(NewPanel(window, "ShopPanel"));

        Button close = ReportPopup.CreateButton(window, "CloseButton", "닫기", UIPalette.Mint, Color.white, 28f);
        var closeRect = (RectTransform)close.transform;
        closeRect.anchorMin = closeRect.anchorMax = new Vector2(0.5f, 0f);
        closeRect.pivot = new Vector2(0.5f, 0f);
        closeRect.sizeDelta = new Vector2(240f, 64f);
        closeRect.anchoredPosition = new Vector2(0f, 28f);
        close.onClick.AddListener(Close);
    }

    private void BuildTabs(RectTransform window)
    {
        tabButtons = new Button[TabTitles.Length];
        float total = TabTitles.Length * TabWidth + (TabTitles.Length - 1) * TabGap;
        for (int i = 0; i < TabTitles.Length; i++)
        {
            int index = i; // 눌렀을 때 쓸 번호
            Button button = ReportPopup.CreateButton(window, "Tab" + i, TabTitles[i], UIPalette.Neutral, UIPalette.Ink, 26f);
            var rect = (RectTransform)button.transform;
            ReportPopup.PlaceTop(rect, 92f, TabWidth, TabHeight);
            rect.anchoredPosition += new Vector2(-total * 0.5f + TabWidth * 0.5f + i * (TabWidth + TabGap), 0f);
            button.onClick.AddListener(() => Select(index));
            tabButtons[i] = button;
        }
    }

    // 탭 하나가 쓰는 영역. 탭 버튼 아래부터 닫기 버튼 위까지
    private static RectTransform NewPanel(RectTransform window, string name)
    {
        var panel = ReportPopup.NewRect(name, window);
        panel.anchorMin = Vector2.zero;
        panel.anchorMax = Vector2.one;
        panel.offsetMin = new Vector2(40f, 112f);
        panel.offsetMax = new Vector2(-40f, -168f);
        return panel;
    }

    private void Select(int index)
    {
        selected = index;
        for (int i = 0; i < tabButtons.Length; i++)
        {
            bool on = i == selected;
            if (tabButtons[i].targetGraphic != null) tabButtons[i].targetGraphic.color = on ? UIPalette.Mint : UIPalette.Neutral;
            var label = tabButtons[i].GetComponentInChildren<TMP_Text>(true);
            if (label != null) label.color = on ? Color.white : UIPalette.Ink;
            panels[i].SetActive(on);
        }

        if (index == 0) RefreshProfile();
        else if (index == CosmeticTab) cosmeticPanel.Refresh();
        else if (index == AchievementTab) RefreshAchievements();
        else if (index == FriendTab) RefreshFriends();
    }

    // ───────────── 프로필 탭 ─────────────
    // 위: 큰 초상화 | 닉네임 칸과 변경 버튼, 계정 줄, 계정 버튼들
    // 아래: 초상화 고르기 (스크롤)

    private GameObject BuildProfilePanel(RectTransform panel)
    {
        // 큰 초상화
        var portraitRect = ReportPopup.NewRect("Portrait", panel);
        portraitRect.anchorMin = portraitRect.anchorMax = new Vector2(0f, 1f);
        portraitRect.pivot = new Vector2(0f, 1f);
        portraitRect.sizeDelta = new Vector2(176f, 176f);
        portraitRect.anchoredPosition = new Vector2(8f, -4f);
        bigPortrait = AddRoundPortrait(portraitRect, UIPalette.Mint, 6f);

        // 닉네임 줄
        const float left = 216f;
        TMP_Text nicknameLabel = NewLeftText("NicknameLabel", panel, 26f, UIPalette.InkSub, left, -4f, 160f, 64f);
        Loc.Bind(nicknameLabel, "닉네임");

        nicknameInput = CreateInput(panel, "NicknameInput", "새 닉네임", NicknameLimit);
        PlaceLeft((RectTransform)nicknameInput.transform, left + 160f, -4f, 420f, 64f);
        nicknameInput.onValidateInput += NicknameChar;
        nicknameInput.onSubmit.AddListener(_ => SubmitNickname());

        nicknameButton = ReportPopup.CreateButton(panel, "NicknameButton", "변경", UIPalette.Mint, Color.white, 26f);
        PlaceLeft((RectTransform)nicknameButton.transform, left + 596f, -4f, 140f, 64f);
        nicknameButton.onClick.AddListener(SubmitNickname);

        // 계정 줄
        TMP_Text accountLabel = NewLeftText("AccountLabel", panel, 26f, UIPalette.InkSub, left, -84f, 160f, 40f);
        Loc.Bind(accountLabel, "계정");
        accountText = NewLeftText("AccountText", panel, 26f, UIPalette.Ink, left + 160f, -84f, 600f, 40f);
        fullNameText = NewLeftText("FullNameText", panel, 22f, UIPalette.InkSub, left + 160f, -120f, 600f, 32f);

        // 계정 버튼들: 계정 번호 복사 | 이메일 연결(또는 변경) | 로그아웃(이메일 계정만)
        Button copyButton = ReportPopup.CreateButton(panel, "CopyIdButton", "계정 번호 복사", UIPalette.Neutral, UIPalette.Ink, 22f);
        PlaceLeft((RectTransform)copyButton.transform, left, -160f, 230f, 52f);
        copyButton.onClick.AddListener(() => ShowToastText(AppLinks.CopyAccountId()));

        emailButton = ReportPopup.CreateButton(panel, "EmailButton", "이메일 연결", UIPalette.Neutral, UIPalette.Ink, 22f);
        PlaceLeft((RectTransform)emailButton.transform, left + 246f, -160f, 230f, 52f);
        emailButton.onClick.AddListener(() => actions?.OpenEmailCard?.Invoke());

        logoutButton = ReportPopup.CreateButton(panel, "LogoutButton", "로그아웃", UIPalette.RedBg, UIPalette.RedText, 22f);
        PlaceLeft((RectTransform)logoutButton.transform, left + 492f, -160f, 230f, 52f);
        logoutButton.onClick.AddListener(PressLogout);

        // 초상화 고르기
        TMP_Text portraitTitle = NewLeftText("PortraitTitle", panel, 28f, UIPalette.Ink, 8f, -232f, 400f, 40f);
        portraitTitle.fontStyle = FontStyles.Bold;
        Loc.Bind(portraitTitle, "초상화");

        RectTransform grid = NewScroll(panel, "PortraitScroll", 280f, out _);
        var layout = grid.gameObject.AddComponent<GridLayoutGroup>();
        layout.cellSize = new Vector2(PortraitCell, PortraitCell);
        layout.spacing = new Vector2(20f, 20f);
        layout.padding = new RectOffset(8, 8, 8, 8);
        layout.childAlignment = TextAnchor.UpperLeft;

        foreach (int id in PortraitLibrary.Ids)
        {
            int picked = id; // 눌렀을 때 쓸 번호
            var cell = ReportPopup.NewRect("Portrait" + id, grid);
            Image ring = cell.gameObject.AddComponent<Image>();
            ring.sprite = CircleSprite.Get();
            ring.color = UIPalette.Neutral;
            var button = cell.gameObject.AddComponent<Button>();
            button.targetGraphic = ring;
            button.onClick.AddListener(() => PickPortrait(picked));

            var inner = ReportPopup.NewRect("Inner", cell);
            ReportPopup.Stretch(inner);
            inner.offsetMin = new Vector2(6f, 6f);
            inner.offsetMax = new Vector2(-6f, -6f);
            Image face = AddRoundPortrait(inner, Color.clear, 0f);
            face.sprite = PortraitLibrary.Get(id);

            portraitItems.Add(new PortraitItem { Id = id, Ring = ring });
        }
        LayoutRebuilder.ForceRebuildLayoutImmediate(grid);

        return panel.gameObject;
    }

    private void RefreshProfile()
    {
        nicknameInput.SetTextWithoutNotify(LocalPlayer.Nickname ?? "");
        logoutConfirmed = false;
        RefreshAccount();
        RefreshPortraits();
    }

    // 계정 줄: 이메일 계정인지, 풀네임, 이메일 버튼 글자, 로그아웃 버튼(이메일 계정만)
    private void RefreshAccount()
    {
        PhotonConnection photon = PhotonConnection.Instance;
        PlayFabIdentity identity = photon.Identity;
        shownProfileRevision = photon.Profile.Revision;

        if (identity.HasEmail) Loc.Bind(accountText, "이메일 계정 ({0})", AccountRules.ShortenEmail(identity.Email, EmailMaxChars));
        else Loc.Bind(accountText, "이 기기의 계정 (이메일을 연결하면 다른 기기에서도 이어서 해요)");

        string fullName = photon.Profile.DisplayName;
        if (string.IsNullOrEmpty(fullName)) Loc.Bind(fullNameText, "풀네임: 아직 저장되지 않았어요");
        else Loc.Bind(fullNameText, "풀네임: {0}", fullName);

        Loc.Bind(emailButton.GetComponentInChildren<TMP_Text>(true), identity.HasEmail ? "이메일 변경" : "이메일 연결");
        logoutButton.gameObject.SetActive(identity.HasEmail); // 이 기기의 계정은 로그아웃하면 돌아올 수 없어서 버튼을 두지 않는다
    }

    private void RefreshPortraits()
    {
        if (bigPortrait == null) return;
        bigPortrait.sprite = PortraitLibrary.Selected;
        int current = PortraitLibrary.SelectedId;
        foreach (PortraitItem item in portraitItems)
            item.Ring.color = item.Id == current ? UIPalette.Mint : UIPalette.Neutral;
    }

    private void PickPortrait(int id)
    {
        if (id == PortraitLibrary.SelectedId) return;
        actions?.PickPortrait?.Invoke(id); // 로비가 PortraitLibrary.Select를 하면 Changed로 다시 그려진다
    }

    // 닉네임에는 서식 문자(< >)와 탭을 넣을 수 없다 (타이틀의 닉네임 칸과 같다)
    private static char NicknameChar(string text, int index, char c) => c == '\t' || c == '<' || c == '>' ? '\0' : c;

    private void SubmitNickname()
    {
        string nickname = (nicknameInput.text ?? "").Replace("<", "").Replace(">", "").Trim();
        if (nickname.Length == 0)
        {
            UIFx.Shake(nicknameInput.transform);
            ShowToast("닉네임을 입력해 주세요");
            return;
        }
        if (nickname == LocalPlayer.Nickname)
        {
            ShowToast("지금 쓰는 닉네임이에요");
            return;
        }

        if (actions?.ChangeNickname == null || !actions.ChangeNickname(nickname)) return;
        nicknameInput.SetTextWithoutNotify(nickname);
        nicknameInput.DeactivateInputField();
    }

    // 로그아웃은 한 번 알려 주고 한 번 더 누르면 한다 (타이틀의 계정 카드와 같은 방식)
    private void PressLogout()
    {
        if (!logoutConfirmed)
        {
            logoutConfirmed = true;
            ShowToast("로그아웃하려면 한 번 더 눌러 주세요. 이메일로 다시 로그인할 수 있어요");
            return;
        }
        actions?.Logout?.Invoke();
    }

    // ───────────── 업적 탭 ─────────────

    private GameObject BuildAchievementPanel(RectTransform panel)
    {
        achievementSummary = NewLeftText("Summary", panel, 28f, UIPalette.Ink, 8f, -4f, 1000f, 44f);
        achievementSummary.fontStyle = FontStyles.Bold;

        achievementContent = NewScroll(panel, "AchievementScroll", 64f, out _);
        var layout = achievementContent.gameObject.AddComponent<VerticalLayoutGroup>();
        layout.spacing = 12f;
        layout.padding = new RectOffset(4, 4, 4, 4);
        layout.childAlignment = TextAnchor.UpperLeft;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;
        return panel.gameObject;
    }

    private void RefreshAchievements()
    {
        ClearChildren(achievementContent);
        AchievementService service = PhotonConnection.Instance.Achievements;

        if (!service.Loaded)
        {
            Loc.Bind(achievementSummary, "업적");
            AddNote(achievementContent, "업적 진행도를 아직 불러오지 못했어요. 온라인에 연결되면 보여요");
        }
        else
        {
            int unlocked = 0;
            foreach (AchievementDef def in AchievementRules.All) if (service.IsUnlocked(def)) unlocked++;
            Loc.Bind(achievementSummary, "달성한 업적 {0} / {1}", unlocked, AchievementRules.All.Length);
            foreach (AchievementDef def in AchievementRules.All) AddAchievementRow(def, service.ProgressOf(def), service.IsUnlocked(def));
        }

        LayoutRebuilder.ForceRebuildLayoutImmediate(achievementContent);
        achievementContent.anchoredPosition = Vector2.zero;
    }

    // 한 줄: [달성 표시] 이름과 설명 ... 진행도
    private void AddAchievementRow(AchievementDef def, int progress, bool done)
    {
        var row = ReportPopup.NewRect("Achievement_" + def.Id, achievementContent);
        ReportPopup.AddShape(row, done ? UIPalette.ReadyBg : UIPalette.Neutral);
        var element = row.gameObject.AddComponent<LayoutElement>();
        element.minHeight = element.preferredHeight = 104f;

        var mark = ReportPopup.NewRect("Mark", row);
        mark.anchorMin = mark.anchorMax = new Vector2(0f, 0.5f);
        mark.pivot = new Vector2(0f, 0.5f);
        mark.sizeDelta = new Vector2(56f, 56f);
        mark.anchoredPosition = new Vector2(24f, 0f);
        Image markImage = mark.gameObject.AddComponent<Image>();
        markImage.sprite = CircleSprite.Get();
        markImage.color = done ? UIPalette.Mint : UIPalette.StarEmpty; // 달성하면 민트 원. 글꼴에 없는 기호(✓)는 쓰지 않는다

        TMP_Text name = ReportPopup.NewText("Name", row, 28f, UIPalette.Ink, TextAlignmentOptions.BottomLeft);
        name.fontStyle = FontStyles.Bold;
        SetRowText(name.rectTransform, 0.5f, 1f);
        Loc.Bind(name, def.Name);

        TMP_Text description = ReportPopup.NewText("Description", row, 22f, UIPalette.InkSub, TextAlignmentOptions.TopLeft);
        SetRowText(description.rectTransform, 0f, 0.5f);
        Loc.Bind(description, def.Description);

        TMP_Text count = ReportPopup.NewText("Progress", row, 28f, done ? UIPalette.ReadyText : UIPalette.Ink, TextAlignmentOptions.Right);
        count.rectTransform.anchorMin = new Vector2(1f, 0f);
        count.rectTransform.anchorMax = new Vector2(1f, 1f);
        count.rectTransform.pivot = new Vector2(1f, 0.5f);
        count.rectTransform.sizeDelta = new Vector2(160f, 0f);
        count.rectTransform.anchoredPosition = new Vector2(-28f, 0f);
        count.text = $"{progress} / {def.Target}";
    }

    // 업적 줄의 이름과 설명 자리: 달성 표시 오른쪽부터 진행도 왼쪽까지, 세로는 bottom~top 비율
    private static void SetRowText(RectTransform rect, float bottom, float top)
    {
        rect.anchorMin = new Vector2(0f, bottom);
        rect.anchorMax = new Vector2(1f, top);
        rect.offsetMin = new Vector2(104f, 4f);
        rect.offsetMax = new Vector2(-200f, -4f);
    }

    // ───────────── 친구 탭 ─────────────
    // 위: 내 풀네임과 복사, 친구 추가 칸
    // 아래: 친구 | 차단 목록 두 칸

    private GameObject BuildFriendPanel(RectTransform panel)
    {
        myFullNameText = NewLeftText("MyFullName", panel, 24f, UIPalette.Ink, 8f, -4f, 760f, 52f);
        Button copyName = ReportPopup.CreateButton(panel, "CopyFullNameButton", "풀네임 복사", UIPalette.Neutral, UIPalette.Ink, 22f);
        PlaceLeft((RectTransform)copyName.transform, 800f, -4f, 220f, 52f);
        copyName.onClick.AddListener(CopyFullName);

        friendInput = CreateInput(panel, "FriendInput", "친구의 풀네임 (예: 철수#C2A9)이나 계정 번호", PlayFabProfile.MaxDisplayNameLength);
        PlaceLeft((RectTransform)friendInput.transform, 8f, -72f, 776f, 64f);
        friendInput.onSubmit.AddListener(_ => AddFriendByInput());
        addFriendButton = ReportPopup.CreateButton(panel, "AddFriendButton", "친구 추가", UIPalette.Mint, Color.white, 24f);
        PlaceLeft((RectTransform)addFriendButton.transform, 800f, -72f, 220f, 64f);
        addFriendButton.onClick.AddListener(AddFriendByInput);

        friendBox = BuildListBox(panel, "FriendBox", 0f, "아직 친구가 없어요. 풀네임으로 찾거나, 채팅과 대기방에서 이름을 눌러 추가해 보세요");
        blockedBox = BuildListBox(panel, "BlockedBox", 1f, "차단한 사람이 없어요. 차단하면 그 사람의 채팅과 음성이 보이지 않아요");
        return panel.gameObject;
    }

    // 친구와 차단 목록 칸. side가 0이면 왼쪽, 1이면 오른쪽 반
    private static ListBox BuildListBox(RectTransform panel, string name, float side, string empty)
    {
        var box = ReportPopup.NewRect(name, panel);
        box.anchorMin = new Vector2(side * 0.5f, 0f);
        box.anchorMax = new Vector2(side * 0.5f + 0.5f, 1f);
        box.offsetMin = new Vector2(side > 0f ? 10f : 0f, 0f);
        box.offsetMax = new Vector2(side > 0f ? 0f : -10f, -156f);
        ReportPopup.AddShape(box, UIPalette.Neutral);

        TMP_Text heading = ReportPopup.NewText("Title", box, 28f, UIPalette.Ink, TextAlignmentOptions.Left);
        heading.fontStyle = FontStyles.Bold;
        heading.rectTransform.anchorMin = new Vector2(0f, 1f);
        heading.rectTransform.anchorMax = new Vector2(1f, 1f);
        heading.rectTransform.pivot = new Vector2(0.5f, 1f);
        heading.rectTransform.offsetMin = new Vector2(24f, -64f);
        heading.rectTransform.offsetMax = new Vector2(-24f, -16f);

        RectTransform content = NewScroll(box, "Scroll", 64f, out ScrollRect scroll);
        var layout = content.gameObject.AddComponent<VerticalLayoutGroup>();
        layout.spacing = 8f;
        layout.childAlignment = TextAnchor.UpperLeft;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;

        // 목록이 비었을 때의 안내
        TMP_Text note = ReportPopup.NewText("Empty", box, 24f, UIPalette.InkSub, TextAlignmentOptions.Center);
        note.rectTransform.anchorMin = Vector2.zero;
        note.rectTransform.anchorMax = Vector2.one;
        note.rectTransform.offsetMin = new Vector2(32f, 24f);
        note.rectTransform.offsetMax = new Vector2(-32f, -72f);
        Loc.Bind(note, empty);
        return new ListBox { Heading = heading, Empty = note, Scroll = scroll, Content = content };
    }

    private void RefreshFriends()
    {
        removeAsked = null;
        FillLists(true);

        string fullName = PhotonConnection.Instance.Profile.DisplayName;
        if (string.IsNullOrEmpty(fullName)) Loc.Bind(myFullNameText, "내 풀네임: 아직 저장되지 않았어요");
        else Loc.Bind(myFullNameText, "내 풀네임: {0}", fullName);
    }

    // 목록이 바뀌었다 (추가, 삭제, 차단 해제, 계정에서 읽어 옴). 친구 탭을 보고 있으면 다시 그린다
    private void OnFriendsChanged()
    {
        if (selected == FriendTab && friendBox != null) FillLists(false);
    }

    // 입력칸의 풀네임이나 계정 번호로 친구를 찾아 추가한다
    private async void AddFriendByInput()
    {
        if (findingFriend) return;
        PhotonConnection photon = PhotonConnection.Instance;
        if (photon.OfflineMode) { ShowToast("서버에 연결돼 있을 때 추가할 수 있어요"); return; }

        findingFriend = true;
        addFriendButton.interactable = false;
        try
        {
            FriendRemote.FindResult found = await photon.People.FindAsync(friendInput.text);
            if (this == null) return; // 찾는 동안 씬이 바뀌어 창이 없어졌다

            switch (found.Status)
            {
                case FriendRemote.FindStatus.BadInput: ShowToast("풀네임(예: 철수#C2A9)이나 계정 번호를 입력해 주세요"); return;
                case FriendRemote.FindStatus.NotFound: ShowToast("그런 플레이어를 찾지 못했어요. 풀네임을 다시 확인해 주세요"); return;
                case FriendRemote.FindStatus.Failed: ShowToast("지금은 찾을 수 없어요. 잠시 후 다시 해 주세요"); return;
            }

            switch (photon.Friends.AddFriend(found.AccountId, found.Nickname))
            {
                case FriendResult.Done:
                    friendInput.text = "";
                    ShowToast("친구로 추가했어요");
                    break;
                case FriendResult.AlreadyDone: ShowToast("이미 친구예요"); break;
                case FriendResult.Self: ShowToast("나는 친구로 추가할 수 없어요"); break;
                case FriendResult.Blocked: ShowToast("차단을 먼저 풀어 주세요"); break;
                case FriendResult.Full: ShowToast("친구는 100명까지 추가할 수 있어요"); break;
                default: ShowToast("이 플레이어는 친구로 추가할 수 없어요"); break;
            }
        }
        finally
        {
            findingFriend = false;
            if (addFriendButton != null) addFriendButton.interactable = true;
        }
    }

    // 두 목록을 다시 그린다. toTop이 아니면 보던 자리를 지킨다
    private void FillLists(bool toTop)
    {
        FriendService service = PhotonConnection.Instance.Friends;
        Loc.Bind(friendBox.Heading, "친구 ({0})", service.Friends.Count);
        Loc.Bind(blockedBox.Heading, "차단 목록 ({0})", service.Blocked.Count);
        FillList(friendBox, service.Friends, "삭제", RemoveFriend, toTop);
        FillList(blockedBox, service.Blocked, "차단 해제", Unblock, toTop);
    }

    private static void FillList(ListBox box, IReadOnlyList<FriendEntry> entries, string buttonKo, Action<FriendEntry> onClick, bool toTop)
    {
        ClearChildren(box.Content);
        box.Empty.gameObject.SetActive(entries.Count == 0);
        box.Scroll.gameObject.SetActive(entries.Count > 0);
        foreach (FriendEntry entry in entries) AddPersonRow(box.Content, entry, buttonKo, onClick);

        LayoutRebuilder.ForceRebuildLayoutImmediate(box.Content);
        if (toTop) box.Content.anchoredPosition = Vector2.zero;
    }

    // 한 줄: 풀네임 ... 버튼
    private static void AddPersonRow(RectTransform content, FriendEntry entry, string buttonKo, Action<FriendEntry> onClick)
    {
        var row = ReportPopup.NewRect("Person_" + entry.AccountId, content);
        ReportPopup.AddShape(row, Color.white);
        var element = row.gameObject.AddComponent<LayoutElement>();
        element.minHeight = element.preferredHeight = 72f;

        TMP_Text name = ReportPopup.NewText("Name", row, 24f, UIPalette.Ink, TextAlignmentOptions.MidlineLeft);
        name.rectTransform.anchorMin = Vector2.zero;
        name.rectTransform.anchorMax = Vector2.one;
        name.rectTransform.offsetMin = new Vector2(20f, 4f);
        name.rectTransform.offsetMax = new Vector2(-164f, -4f);
        name.richText = false; // 닉네임의 글자가 서식으로 읽히지 않게
        name.enableAutoSizing = true; // 긴 이름은 줄인다
        name.fontSizeMin = 14f;
        name.fontSizeMax = 24f;
        name.text = PlayerInfoPopup.FullName(entry.Nickname, entry.AccountId);

        Button button = ReportPopup.CreateButton(row, "ActionButton", buttonKo, UIPalette.Neutral, UIPalette.Ink, 20f);
        var rect = (RectTransform)button.transform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(1f, 0.5f);
        rect.sizeDelta = new Vector2(136f, 52f);
        rect.anchoredPosition = new Vector2(-10f, 0f);
        button.onClick.AddListener(() => onClick(entry));
    }

    // 지우면 다시 만나야 추가할 수 있어서, 한 번 알려 주고 한 번 더 누르면 지운다
    private void RemoveFriend(FriendEntry entry)
    {
        if (removeAsked != entry.AccountId)
        {
            removeAsked = entry.AccountId;
            ShowToast("한 번 더 누르면 친구에서 삭제해요");
            return;
        }
        removeAsked = null;
        PhotonConnection.Instance.Friends.RemoveFriend(entry.AccountId); // 목록은 OnFriendsChanged가 다시 그린다
        ShowToast("친구에서 삭제했어요");
    }

    private void Unblock(FriendEntry entry)
    {
        PhotonConnection.Instance.Friends.Unblock(entry.AccountId);
        ShowToast("차단을 풀었어요");
    }

    private void CopyFullName()
    {
        string fullName = PhotonConnection.Instance.Profile.DisplayName;
        if (string.IsNullOrEmpty(fullName)) { ShowToast("풀네임이 아직 저장되지 않았어요. 잠시 후 다시 눌러 주세요"); return; }
        // 브라우저가 복사를 막으면 손으로 옮겨 적을 수 있게 풀네임을 보여 준다
        ShowToastText(ClipboardCopy.Copy(fullName) ? Loc.T("풀네임을 복사했어요") : Loc.T("복사하지 못했어요. 풀네임: {0}", fullName));
    }

    // ───────────── 상점 탭 (준비 중. 분리 작업에서 채운다) ─────────────

    private static GameObject BuildShopPanel(RectTransform panel)
    {
        ReportPopup.AddShape(panel, UIPalette.Neutral);
        TMP_Text title = ReportPopup.NewText("Title", panel, 36f, UIPalette.Ink, TextAlignmentOptions.Center);
        title.fontStyle = FontStyles.Bold;
        title.rectTransform.anchorMin = new Vector2(0f, 0.5f);
        title.rectTransform.anchorMax = new Vector2(1f, 0.5f);
        title.rectTransform.sizeDelta = new Vector2(0f, 56f);
        title.rectTransform.anchoredPosition = new Vector2(0f, 32f);
        Loc.Bind(title, "상점은 준비 중이에요");

        TMP_Text body = ReportPopup.NewText("Body", panel, 26f, UIPalette.InkSub, TextAlignmentOptions.Center);
        body.rectTransform.anchorMin = new Vector2(0f, 0.5f);
        body.rectTransform.anchorMax = new Vector2(1f, 0.5f);
        body.rectTransform.sizeDelta = new Vector2(-80f, 80f);
        body.rectTransform.anchoredPosition = new Vector2(0f, -36f);
        Loc.Bind(body, "초상화와 말, 보드를 꾸미는 아이템을 이곳에서 살 수 있게 될 거예요");
        return panel.gameObject;
    }

    // ───────────── 도우미 ─────────────

    private static void ShowToast(string message)
    {
        ToastView toast = FindAnyObjectByType<ToastView>(FindObjectsInactive.Include);
        if (toast != null) toast.Show(message);
    }

    // 이미 번역한 글을 그대로 띄운다
    private static void ShowToastText(string text)
    {
        ToastView toast = FindAnyObjectByType<ToastView>(FindObjectsInactive.Include);
        if (toast != null) toast.ShowText(text);
    }

    // 탭 영역의 왼쪽 위를 기준으로 놓는다
    private static void PlaceLeft(RectTransform rect, float x, float y, float width, float height)
    {
        rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
        rect.pivot = new Vector2(0f, 1f);
        rect.sizeDelta = new Vector2(width, height);
        rect.anchoredPosition = new Vector2(x, y);
    }

    private static TMP_Text NewLeftText(string name, Transform parent, float size, Color color, float x, float y, float width, float height)
    {
        TMP_Text text = ReportPopup.NewText(name, parent, size, color, TextAlignmentOptions.MidlineLeft);
        PlaceLeft(text.rectTransform, x, y, width, height);
        text.enableAutoSizing = true; // 영어가 길면 줄인다
        text.fontSizeMin = 14f;
        text.fontSizeMax = size;
        return text;
    }

    // 둥근 초상화: 원 모양으로 자르는 칸 안에 그림을 넣는다. ringColor가 보이는 테두리 두께는 ring
    private static Image AddRoundPortrait(RectTransform rect, Color ringColor, float ring)
    {
        if (ring > 0f)
        {
            Image back = rect.gameObject.AddComponent<Image>();
            back.sprite = CircleSprite.Get();
            back.color = ringColor;
            back.raycastTarget = false;
        }

        var mask = ReportPopup.NewRect("Mask", rect);
        ReportPopup.Stretch(mask);
        mask.offsetMin = new Vector2(ring, ring);
        mask.offsetMax = new Vector2(-ring, -ring);
        Image maskImage = mask.gameObject.AddComponent<Image>();
        maskImage.sprite = CircleSprite.Get();
        maskImage.raycastTarget = false;
        mask.gameObject.AddComponent<Mask>().showMaskGraphic = false;

        var face = ReportPopup.NewRect("Face", mask);
        ReportPopup.Stretch(face);
        Image image = face.gameObject.AddComponent<Image>();
        image.preserveAspect = true;
        image.raycastTarget = false;
        return image;
    }

    // top부터 탭 영역 바닥까지 위아래로 밀어 보는 영역. 안쪽 내용(content)을 돌려준다
    private static RectTransform NewScroll(RectTransform panel, string name, float top, out ScrollRect scroll)
    {
        var root = ReportPopup.NewRect(name, panel);
        root.anchorMin = Vector2.zero;
        root.anchorMax = Vector2.one;
        root.offsetMin = Vector2.zero;
        root.offsetMax = new Vector2(0f, -top);
        ReportPopup.AddShape(root, UIPalette.Neutral); // 바탕이 되는 둥근 칸. 끌기도 이 그림이 받는다

        var viewport = ReportPopup.NewRect("Viewport", root);
        viewport.anchorMin = Vector2.zero;
        viewport.anchorMax = Vector2.one;
        viewport.offsetMin = new Vector2(16f, 16f);
        viewport.offsetMax = new Vector2(-16f, -16f);
        viewport.gameObject.AddComponent<RectMask2D>();

        var content = ReportPopup.NewRect("Content", viewport);
        content.anchorMin = new Vector2(0f, 1f);
        content.anchorMax = new Vector2(1f, 1f);
        content.pivot = new Vector2(0.5f, 1f);
        content.anchoredPosition = Vector2.zero;
        content.sizeDelta = Vector2.zero;
        var fitter = content.gameObject.AddComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        scroll = root.gameObject.AddComponent<ScrollRect>();
        scroll.viewport = viewport;
        scroll.content = content;
        scroll.horizontal = false;
        scroll.vertical = true;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 40f;
        return content;
    }

    // 한 줄 입력칸 (신고 창의 입력칸과 같은 모양)
    private static TMP_InputField CreateInput(Transform parent, string name, string placeholderKo, int limit)
    {
        var root = ReportPopup.NewRect(name, parent);
        root.gameObject.SetActive(false); // 연결을 마치기 전에 입력칸이 켜지지 않게
        Image background = ReportPopup.AddShape(root, UIPalette.Neutral);

        var viewport = ReportPopup.NewRect("TextArea", root);
        viewport.anchorMin = Vector2.zero;
        viewport.anchorMax = Vector2.one;
        viewport.offsetMin = new Vector2(20f, 8f);
        viewport.offsetMax = new Vector2(-20f, -8f);
        viewport.gameObject.AddComponent<RectMask2D>();

        TMP_Text placeholder = ReportPopup.NewText("Placeholder", viewport, 24f, UIPalette.InkSub, TextAlignmentOptions.MidlineLeft);
        ReportPopup.Stretch(placeholder.rectTransform);
        Loc.Bind(placeholder, placeholderKo);

        TMP_Text text = ReportPopup.NewText("Text", viewport, 24f, UIPalette.Ink, TextAlignmentOptions.MidlineLeft);
        ReportPopup.Stretch(text.rectTransform);
        text.richText = false;

        var field = root.gameObject.AddComponent<TMP_InputField>();
        field.targetGraphic = background;
        field.textViewport = viewport;
        field.textComponent = text;
        field.placeholder = placeholder;
        field.fontAsset = text.font;
        field.pointSize = 24f;
        field.lineType = TMP_InputField.LineType.SingleLine;
        field.richText = false;
        field.characterLimit = limit;
        root.gameObject.SetActive(true);

        WebIMEInput.Attach(field); // 웹에서 한글을 칠 수 있게 한다
        return field;
    }

    private static void AddNote(RectTransform content, string ko)
    {
        TMP_Text note = ReportPopup.NewText("Note", content, 24f, UIPalette.InkSub, TextAlignmentOptions.Center);
        var element = note.gameObject.AddComponent<LayoutElement>();
        element.minHeight = element.preferredHeight = 120f;
        Loc.Bind(note, ko);
    }

    // 지운 줄이 이번 프레임의 배치에 남지 않게, 먼저 끄고 지운다
    private static void ClearChildren(RectTransform content)
    {
        for (int i = content.childCount - 1; i >= 0; i--)
        {
            GameObject child = content.GetChild(i).gameObject;
            child.SetActive(false);
            Destroy(child);
        }
    }
}