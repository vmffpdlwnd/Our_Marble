using System;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 플레이어 정보 창 (v1.4.1 9번). 다른 사람의 이름이나 초상화를 누르면 뜨는 작은 창이다.
/// 여는 곳: 로비 채팅 이름(LobbyChatView), 대기방 자리와 채팅 이름(RoomSetupView), 게임 화면의 플레이어 카드(PlayerInfoView)와 채팅 이름(InGameChatView), 결과 카드(GameResultView). 봇과 나는 열지 않는다.
/// 보이는 것: 초상화, 닉네임, 풀네임. 버튼: 친구 추가/삭제, 차단/해제, 신고. 프로필을 바꾸는 기능은 없다(내 정보 창에서만).
/// 친구와 차단은 FriendService가 맡는다.
/// 풀네임은 먼저 "닉네임#계정 번호 끝 4글자"로 보여 주고, PlayFab에 물어서 정확한 값으로 바꾼다. (겹쳐서 꼬리가 더 길어진 드문 경우만 다르다. v1.4.2 3번)
/// 손가락으로도 누르기 쉽게 버튼을 크게 둔다 (v1.4.2 모바일).
/// </summary>
public class PlayerInfoPopup : MonoBehaviour
{
    private const int SortingOrder = 145; // 내 정보(120), 설정(125), 규칙 안내(140)보다 위, 신고(150)와 토스트(300)보다 아래
    private const float WindowWidth = 760f;
    private const float WindowHeight = 520f;
    private const int TailLength = 4; // 풀네임 꼬리 길이 (PlayFabProfile의 첫 꼬리 길이와 같다)

    /// <summary>창에 보여 줄 사람.</summary>
    public struct Target
    {
        public string AccountId; // 계정 번호 (PlayFab ID). 친구, 차단, 신고에 쓴다
        public string Nickname;
        public Sprite Portrait;  // 없으면 기본 초상화
        public long PlayerId;    // 방 안의 게임 번호. 0이면 방 밖(로비 채팅)이라 계정 번호로 신고한다
    }

    private static PlayerInfoPopup instance;

    private Target target;
    private RectTransform window;
    private Image portrait;
    private TMP_Text nameText;
    private TMP_Text fullNameText;
    private TMP_Text stateText;
    private Button friendButton;
    private Button blockButton;

    // ───────────── 여는 곳에서 부르는 것 ─────────────

    /// <summary>로비 채팅 글의 보낸 사람(계정 번호를 안다)으로 연다.</summary>
    public static void ShowAccount(string accountId, string nickname, Image shapeSource, TMP_Text fontSource)
    {
        Show(new Target { AccountId = accountId, Nickname = nickname }, shapeSource, fontSource);
    }

    /// <summary>
    /// 대기방이나 게임의 사람(게임 번호)으로 연다. 계정 번호와 초상화는 방 정보에서 찾는다.
    /// 재접속해서 게임에 바로 들어오면 방 정보가 없을 수 있어, 초상화를 아는 곳(게임 화면)은 portrait로 넘긴다.
    /// </summary>
    public static void ShowRoomPlayer(long playerId, string nickname, Image shapeSource, TMP_Text fontSource, Sprite portrait = null)
    {
        if (playerId == LocalPlayer.Id) return;
        PhotonConnection photon = PhotonConnection.Instance;
        string account = photon.OfflineMode ? null : photon.LobbyBridge.AccountIdOf(playerId);

        Sprite face = portrait;
        var players = LobbyManager.CurrentRoom?.Players;
        int index = players != null ? players.FindIndex(p => p.playerId == playerId) : -1;
        if (index >= 0)
        {
            if (players[index].bot) return; // 봇은 열지 않는다
            if (face == null) face = CharacterPortrait.For(players[index].loadout, index);
            if (string.IsNullOrEmpty(nickname)) nickname = players[index].nickname;
        }

        Show(new Target { AccountId = account, Nickname = nickname, Portrait = face, PlayerId = playerId }, shapeSource, fontSource);
    }

    /// <summary>글자나 그림을 누르면 onClick을 부르게 한다. onClick이 null이면 누를 수 없게 한다. (채팅 이름, 대기방 자리)</summary>
    public static void SetClick(Graphic graphic, Action onClick)
    {
        if (graphic == null) return;
        Button button = graphic.GetComponent<Button>();
        if (onClick == null)
        {
            if (button != null) button.onClick.RemoveAllListeners();
            if (button != null) button.interactable = false;
            return;
        }

        if (button == null)
        {
            button = graphic.gameObject.AddComponent<Button>();
            button.transition = Selectable.Transition.None; // 모양은 그대로 두고 누르기만 받는다
        }
        button.targetGraphic = graphic;
        graphic.raycastTarget = true;
        button.interactable = true;
        button.onClick.RemoveAllListeners();
        button.onClick.AddListener(() => onClick());
    }

    private static void Show(Target target, Image shapeSource, TMP_Text fontSource)
    {
        if (string.IsNullOrEmpty(target.AccountId))
        {
            ShowToast("이 플레이어의 정보는 지금 볼 수 없어요");
            return;
        }
        if (target.AccountId == PhotonConnection.Instance.Identity.PlayFabId) return; // 나는 열지 않는다 (내 정보 창에서 본다)

        ReportPopup.BorrowStyle(shapeSource, fontSource);
        if (instance == null) Create(); // 씬이 바뀌면 같이 없어지므로 다시 만든다
        instance.Open(target);
    }

    public static bool IsOpen => instance != null && instance.gameObject.activeSelf;

    public static void Hide()
    {
        if (instance != null) instance.Close();
    }

    // ───────────── 창 만들기 ─────────────

    private static void Create()
    {
        var go = new GameObject("Canvas_PlayerInfo", typeof(RectTransform));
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

        instance = go.AddComponent<PlayerInfoPopup>();
        instance.Build();
    }

    private FriendService watched; // 목록이 바뀌면 버튼을 다시 그리려고 구독한 곳

    private void OnEnable()
    {
        SceneManager.sceneLoaded += OnSceneLoaded;
        watched = PhotonConnection.Instance != null ? PhotonConnection.Instance.Friends : null;
        if (watched != null) watched.Changed += Refresh;
    }

    private void OnDisable()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        if (watched != null) watched.Changed -= Refresh;
        watched = null;
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode) => Close();

    private void Close() => gameObject.SetActive(false);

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

        window = ReportPopup.NewRect("Window", transform);
        window.sizeDelta = new Vector2(WindowWidth, WindowHeight);
        ReportPopup.AddShape(window, Color.white);

        TMP_Text title = ReportPopup.NewText("Title", window, 36f, UIPalette.Ink, TextAlignmentOptions.Center);
        title.fontStyle = FontStyles.Bold;
        ReportPopup.PlaceTop(title.rectTransform, 24f, 680f, 48f);
        Loc.Bind(title, "플레이어 정보");

        // 초상화 (왼쪽)
        var face = ReportPopup.NewRect("Portrait", window);
        face.anchorMin = face.anchorMax = new Vector2(0f, 1f);
        face.pivot = new Vector2(0f, 1f);
        face.sizeDelta = new Vector2(160f, 160f);
        face.anchoredPosition = new Vector2(48f, -100f);
        Image ring = face.gameObject.AddComponent<Image>();
        ring.sprite = CircleSprite.Get();
        ring.color = UIPalette.Neutral;
        var mask = ReportPopup.NewRect("Mask", face);
        ReportPopup.Stretch(mask);
        mask.offsetMin = new Vector2(6f, 6f);
        mask.offsetMax = new Vector2(-6f, -6f);
        Image maskImage = mask.gameObject.AddComponent<Image>();
        maskImage.sprite = CircleSprite.Get();
        mask.gameObject.AddComponent<Mask>().showMaskGraphic = false;
        var faceImage = ReportPopup.NewRect("Face", mask);
        ReportPopup.Stretch(faceImage);
        portrait = faceImage.gameObject.AddComponent<Image>();
        portrait.preserveAspect = true;

        // 이름, 풀네임, 상태 (오른쪽)
        nameText = NewInfoText("Nickname", 40f, UIPalette.Ink, -104f, 56f);
        nameText.fontStyle = FontStyles.Bold;
        fullNameText = NewInfoText("FullName", 24f, UIPalette.InkSub, -164f, 36f);
        stateText = NewInfoText("State", 24f, UIPalette.ReadyText, -204f, 36f);

        // 버튼 세 개: 친구 | 차단 | 신고. 손가락으로 누르기 쉽게 크게
        const float buttonWidth = 208f, buttonHeight = 80f, gap = 20f;
        friendButton = NewActionButton("FriendButton", "친구 추가", UIPalette.Mint, Color.white, -(buttonWidth + gap), buttonWidth, buttonHeight);
        friendButton.onClick.AddListener(ToggleFriend);
        blockButton = NewActionButton("BlockButton", "차단", UIPalette.RedBg, UIPalette.RedText, 0f, buttonWidth, buttonHeight);
        blockButton.onClick.AddListener(ToggleBlock);
        Button reportButton = NewActionButton("ReportButton", "신고", UIPalette.Neutral, UIPalette.RedText, buttonWidth + gap, buttonWidth, buttonHeight);
        reportButton.onClick.AddListener(Report);

        Button close = ReportPopup.CreateButton(window, "CloseButton", "닫기", UIPalette.Neutral, UIPalette.Ink, 26f);
        var closeRect = (RectTransform)close.transform;
        closeRect.anchorMin = closeRect.anchorMax = new Vector2(0.5f, 0f);
        closeRect.pivot = new Vector2(0.5f, 0f);
        closeRect.sizeDelta = new Vector2(200f, 60f);
        closeRect.anchoredPosition = new Vector2(0f, 28f);
        close.onClick.AddListener(Close);
    }

    private TMP_Text NewInfoText(string name, float size, Color color, float y, float height)
    {
        TMP_Text text = ReportPopup.NewText(name, window, size, color, TextAlignmentOptions.MidlineLeft);
        var rect = text.rectTransform;
        rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
        rect.pivot = new Vector2(0f, 1f);
        rect.sizeDelta = new Vector2(500f, height);
        rect.anchoredPosition = new Vector2(236f, y);
        text.enableAutoSizing = true; // 긴 닉네임이나 영어는 줄인다
        text.fontSizeMin = 14f;
        text.fontSizeMax = size;
        return text;
    }

    private Button NewActionButton(string name, string label, Color background, Color textColor, float x, float width, float height)
    {
        Button button = ReportPopup.CreateButton(window, name, label, background, textColor, 28f);
        var rect = (RectTransform)button.transform;
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0f);
        rect.pivot = new Vector2(0.5f, 0f);
        rect.sizeDelta = new Vector2(width, height);
        rect.anchoredPosition = new Vector2(x, 116f);
        return button;
    }

    // ───────────── 보여 주기 ─────────────

    private void Open(Target shown)
    {
        target = shown;
        PhotonConnection.Instance.Friends.Remember(target.AccountId, target.Nickname); // 닉네임이 바뀌었으면 목록의 이름도 바꾼다

        portrait.sprite = target.Portrait != null ? target.Portrait : CharacterPortrait.For(null, 0); // 로비 채팅에서 연 사람의 모습은 몰라서 기본 모습
        nameText.text = Loc.TName(target.Nickname ?? "");
        Loc.Bind(fullNameText, "풀네임: {0}", FullName(target.Nickname, target.AccountId));
        Refresh();

        gameObject.SetActive(true);
        transform.SetAsLastSibling();
        ShowExactFullName(target.AccountId);
    }

    // PlayFab에 저장된 풀네임으로 바꾼다. 묻는 동안 다른 사람을 열었거나 창이 없어졌으면 그만둔다
    private async void ShowExactFullName(string accountId)
    {
        string exact = await PhotonConnection.Instance.People.FullNameOfAsync(accountId);
        if (this == null || string.IsNullOrEmpty(exact) || target.AccountId != accountId) return;
        Loc.Bind(fullNameText, "풀네임: {0}", exact);
    }

    /// <summary>"닉네임#계정 번호 끝 4글자". PlayFab 표시 이름과 같은 규칙의 첫 모양이다.</summary>
    public static string FullName(string nickname, string accountId)
    {
        string id = (accountId ?? "").ToUpperInvariant();
        string tail = id.Length > TailLength ? id.Substring(id.Length - TailLength) : id;
        return (nickname ?? "").Trim() + "#" + tail;
    }

    // 친구, 차단 상태에 맞춰 버튼 글자와 안내를 바꾼다
    private void Refresh()
    {
        if (friendButton == null || string.IsNullOrEmpty(target.AccountId)) return;
        FriendService friends = PhotonConnection.Instance.Friends;
        bool isFriend = friends.IsFriend(target.AccountId);
        bool isBlocked = friends.IsBlocked(target.AccountId);

        SetButton(friendButton, isFriend ? "친구 삭제" : "친구 추가", isFriend ? UIPalette.Neutral : UIPalette.Mint, isFriend ? UIPalette.Ink : Color.white);
        friendButton.interactable = !isBlocked; // 차단한 사람은 차단을 먼저 푼다
        SetButton(blockButton, isBlocked ? "차단 해제" : "차단", isBlocked ? UIPalette.Neutral : UIPalette.RedBg, isBlocked ? UIPalette.Ink : UIPalette.RedText);

        if (isBlocked) { Loc.Bind(stateText, "차단한 사람이에요"); stateText.color = UIPalette.RedText; }
        else if (isFriend) { Loc.Bind(stateText, "친구예요"); stateText.color = UIPalette.ReadyText; }
        else stateText.text = "";
    }

    private static void SetButton(Button button, string label, Color background, Color textColor)
    {
        if (button.targetGraphic != null) button.targetGraphic.color = background;
        TMP_Text text = button.GetComponentInChildren<TMP_Text>(true);
        if (text == null) return;
        Loc.Bind(text, label);
        text.color = textColor;
    }

    // ───────────── 버튼 ─────────────

    private void ToggleFriend()
    {
        FriendService friends = PhotonConnection.Instance.Friends;
        if (friends.IsFriend(target.AccountId))
        {
            friends.RemoveFriend(target.AccountId);
            ShowToast("친구에서 삭제했어요");
            return;
        }

        switch (friends.AddFriend(target.AccountId, target.Nickname))
        {
            case FriendResult.Done: ShowToast("친구로 추가했어요"); break;
            case FriendResult.Blocked: ShowToast("차단을 먼저 풀어 주세요"); break;
            case FriendResult.Full: ShowToast("친구는 100명까지 추가할 수 있어요"); break;
            case FriendResult.AlreadyDone: break;
            default: ShowToast("이 플레이어는 친구로 추가할 수 없어요"); break;
        }
    }

    private void ToggleBlock()
    {
        FriendService friends = PhotonConnection.Instance.Friends;
        if (friends.IsBlocked(target.AccountId))
        {
            friends.Unblock(target.AccountId);
            ShowToast("차단을 풀었어요");
            return;
        }

        switch (friends.Block(target.AccountId, target.Nickname))
        {
            case FriendResult.Done: ShowToast("차단했어요. 내 정보의 친구 탭에서 풀 수 있어요"); break;
            case FriendResult.Full: ShowToast("차단은 100명까지 할 수 있어요"); break;
            case FriendResult.AlreadyDone: break;
            default: ShowToast("이 플레이어는 차단할 수 없어요"); break;
        }
    }

    // 방 안이면 게임 번호로(방과 판을 같이 남긴다), 방 밖(로비 채팅)이면 계정 번호로 신고한다
    private void Report()
    {
        if (target.PlayerId > 0) ReportPopup.Request(target.PlayerId, target.Nickname);
        else ReportPopup.RequestAccount(target.AccountId, target.Nickname);
    }

    private static void ShowToast(string message)
    {
        ToastView toast = FindAnyObjectByType<ToastView>(FindObjectsInactive.Include);
        if (toast != null) toast.Show(message);
    }
}