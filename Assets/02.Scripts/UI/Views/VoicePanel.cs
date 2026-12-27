using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 음성 버튼과 음성 창 (v1.4.1 2번). 씬과 프리팹을 고치지 않고 코드로 만든다. 만드는 도우미는 ReportPopup의 것을 같이 쓴다.
/// - 음성 버튼: 대기방 제목 줄(RoomSetupView)과 게임 화면의 채팅 버튼 옆(InGameChatView). 누르면 창이 열린다.
///   음성을 쓸 수 없을 때(혼자 하기 등)는 보이지 않는다.
/// - 음성 창: 참여와 나가기, 마이크 켜고 끄기, 사람마다 음소거. 씬이 바뀌어도 남는다.
/// </summary>
public class VoicePanel : MonoBehaviour
{
    private const int SortingOrder = 130; // 설정(125)보다 위, 신고(150)보다 아래
    private const int Rows = 3;           // 나를 뺀 최대 인원

#if UNITY_WEBGL && !UNITY_EDITOR
    private const string StartingMessage = "마이크를 허용해 주세요";
    private const string NoMicrophoneMessage = "마이크를 쓸 수 없어요. 브라우저에서 허용하거나 새 창에서 열어 주세요";
#else
    private const string StartingMessage = "마이크를 준비하고 있어요";
    private const string NoMicrophoneMessage = "마이크를 쓸 수 없어요. 마이크 연결과 Windows 마이크 권한을 확인해 주세요";
#endif

    private static VoicePanel instance;

    private class Row
    {
        public GameObject root;
        public TMP_Text name;
        public TMP_Text state;
        public Button mute;
        public TMP_Text muteLabel;
        public int refId;
        public bool muted;
    }

    private readonly Row[] rows = new Row[Rows];
    private TMP_Text status;
    private Button joinButton;
    private TMP_Text joinLabel;
    private Button micButton;
    private TMP_Text micLabel;

    // ───────────── 음성 버튼 ─────────────

    private const float IconInset = 0.2f; // 버튼 안에서 아이콘을 안쪽으로 들이는 비율(한쪽)

    /// <summary>parent에 마이크 아이콘 버튼을 만든다. 위치와 크기는 부르는 쪽이 정하거나, beside를 주면 그 버튼의 높이를 한 변으로 하는 정사각형이 되어 맞은편에 따라다닌다.</summary>
    public static Button CreateOpenButton(Transform parent, Image shapeSource, TMP_Text fontSource, RectTransform beside = null)
    {
        ReportPopup.BorrowStyle(shapeSource, fontSource);
        Button button = ReportPopup.CreateButton(parent, "VoiceButton", "음성", UIPalette.Neutral, UIPalette.Ink, 24f);
        Transform label = button.transform.Find("Label");
        if (label != null) Destroy(label.gameObject); // 글자 대신 아이콘을 쓴다

        RectTransform iconRect = ReportPopup.NewRect("Icon", button.transform);
        iconRect.anchorMin = new Vector2(IconInset, IconInset);
        iconRect.anchorMax = new Vector2(1f - IconInset, 1f - IconInset);
        iconRect.offsetMin = iconRect.offsetMax = Vector2.zero;
        var icon = iconRect.gameObject.AddComponent<Image>();
        icon.preserveAspect = true;
        icon.raycastTarget = false; // 누르는 것은 버튼 바탕이 받는다

        var layout = button.gameObject.AddComponent<LayoutElement>(); // 부모가 자동 배치를 해도 끼어들지 않게
        layout.ignoreLayout = true;
        button.onClick.AddListener(Open);
        button.gameObject.AddComponent<OpenButton>().Init(button, icon, beside);
        return button;
    }

    // 음성을 쓸 수 있는지와 지금 상태를 버튼에 보여 준다. 끄면 다시 켤 수 없어서 CanvasGroup으로 숨긴다
    // 상태: 참여 전(회색, 마이크) / 마이크 켜짐(민트, 흰 마이크) / 마이크 꺼짐(연한 빨강, 사선 마이크)
    private class OpenButton : MonoBehaviour
    {
        private CanvasGroup group;
        private Image background;
        private Image icon;
        private RectTransform beside;
        private int shown = -1;
        private bool? shownVisible;

        public void Init(Button button, Image iconImage, RectTransform besideButton)
        {
            group = gameObject.AddComponent<CanvasGroup>();
            background = button.GetComponent<Image>();
            icon = iconImage;
            beside = besideButton;
            Refresh();
        }

        private void LateUpdate() => Refresh();

        private void Refresh()
        {
            VoiceChat voice = VoiceChat.Instance;
            bool visible = voice != null && voice.Available;
            if (visible != shownVisible)
            {
                shownVisible = visible;
                group.alpha = visible ? 1f : 0f;
                group.interactable = group.blocksRaycasts = visible;
            }
            if (!visible) return;

            if (beside != null) Follow();

            int state = !voice.Joined ? 0 : voice.MicOn ? 1 : 2;
            if (state == shown) return;
            shown = state;
            icon.sprite = MicIcon.Get(state == 2);
            background.color = state == 0 ? UIPalette.Neutral : state == 1 ? UIPalette.Mint : UIPalette.RedBg;
            icon.color = state == 0 ? UIPalette.Ink : state == 1 ? Color.white : UIPalette.RedText;
        }

        // 옆 버튼의 높이를 한 변으로 하는 정사각형으로, 화면 가운데를 기준으로 옆 버튼의 맞은편(거울처럼 반대쪽)에 둔다.
        // 게임 화면에서는 채팅 버튼이 주사위 버튼 왼쪽 틈에 있고, 안쪽에 두면 주사위 버튼을, 바깥쪽에 두면 플레이어 카드를 가려서 주사위 버튼 오른쪽 틈을 쓴다.
        // 가운데(중심) 점으로 맞추므로 옆 버튼과 폭이 달라도 화면 가운데에서 같은 거리에 놓인다.
        // 매 프레임 부르지만 이미 제자리면 아무것도 쓰지 않는다. 같은 값이라도 위치를 다시 쓰면 이 버튼이 있는 캔버스 전체를 매 프레임 다시 만든다.
        private const float SameSpot = 0.01f; // 픽셀

        private void Follow()
        {
            var rect = (RectTransform)transform;
            float side = beside.rect.height;
            Vector3 besideCenter = beside.TransformPoint(beside.rect.center);
            Vector3 target = new Vector3(Screen.width - besideCenter.x, besideCenter.y, besideCenter.z);

            bool inPlace = rect.anchorMin == beside.anchorMin && rect.anchorMax == beside.anchorMax && rect.pivot == beside.pivot
                && Mathf.Abs(rect.rect.width - side) < SameSpot && Mathf.Abs(rect.rect.height - side) < SameSpot
                && (rect.TransformPoint(rect.rect.center) - target).sqrMagnitude < SameSpot * SameSpot;
            if (inPlace) return;

            rect.anchorMin = beside.anchorMin;
            rect.anchorMax = beside.anchorMax;
            rect.pivot = beside.pivot;
            rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, side);
            rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, side);

            Vector3 centerOffset = rect.TransformPoint(rect.rect.center) - rect.position;
            rect.position = target - centerOffset;
        }
    }

    // ───────────── 열기와 닫기 ─────────────

    public static void Open()
    {
        if (instance == null) Create();
        instance.gameObject.SetActive(true);
        instance.Refresh();
    }

    private void Close() => gameObject.SetActive(false);

    private void Update()
    {
        // 방에서 나가면 창도 닫는다
        if (VoiceChat.Instance == null || !VoiceChat.Instance.Available) Close();
    }

    private static void Create()
    {
        var go = new GameObject("Canvas_Voice", typeof(RectTransform));
        go.layer = LayerMask.NameToLayer("UI");
        DontDestroyOnLoad(go);

        var canvas = go.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = SortingOrder;
        var scaler = go.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        ScreenSettings.Apply(scaler); // UI 크기 설정 (v1.4.1 5번)
        scaler.matchWidthOrHeight = 0.5f;
        go.AddComponent<GraphicRaycaster>();

        instance = go.AddComponent<VoicePanel>();
        instance.Build();
        VoiceChat.Instance.Changed += instance.Refresh;
        VoiceChat.Instance.MicrophoneFailed += OnMicrophoneFailed;
        SceneManager.sceneLoaded += instance.OnSceneLoaded;
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode) => Close();

    private void OnDestroy()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        if (VoiceChat.Instance == null) return;
        VoiceChat.Instance.Changed -= Refresh;
        VoiceChat.Instance.MicrophoneFailed -= OnMicrophoneFailed;
    }

    private static void OnMicrophoneFailed()
    {
        ToastView toast = FindAnyObjectByType<ToastView>(FindObjectsInactive.Include);
        if (toast != null) toast.Show(NoMicrophoneMessage);
    }

    // ───────────── 창 만들기 ─────────────

    private void Build()
    {
        var dim = ReportPopup.NewRect("Dim", transform);
        ReportPopup.Stretch(dim);
        dim.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.5f);

        var window = ReportPopup.NewRect("Window", transform);
        window.sizeDelta = new Vector2(640f, 520f);
        ReportPopup.AddShape(window, Color.white);

        TMP_Text title = ReportPopup.NewText("Title", window, 36f, UIPalette.Ink, TextAlignmentOptions.Center);
        ReportPopup.PlaceTop(title.rectTransform, 28f, 576f, 48f);
        Loc.Bind(title, "음성 채팅");

        status = ReportPopup.NewText("Status", window, 22f, UIPalette.InkSub, TextAlignmentOptions.Center);
        ReportPopup.PlaceTop(status.rectTransform, 84f, 576f, 36f);
        status.enableAutoSizing = true;
        status.fontSizeMin = 14f;
        status.fontSizeMax = 22f;

        for (int i = 0; i < Rows; i++) rows[i] = CreateRow(window, 136f + i * 72f);

        micButton = ReportPopup.CreateButton(window, "MicButton", "마이크 끄기", UIPalette.Neutral, UIPalette.Ink, 26f);
        ReportPopup.PlaceTop((RectTransform)micButton.transform, 360f, 280f, 64f);
        ((RectTransform)micButton.transform).anchoredPosition += new Vector2(-148f, 0f);
        micButton.onClick.AddListener(() => VoiceChat.Instance.SetMic(!VoiceChat.Instance.MicOn));
        micLabel = micButton.GetComponentInChildren<TMP_Text>();

        joinButton = ReportPopup.CreateButton(window, "JoinButton", "음성 참여", UIPalette.Mint, Color.white, 26f);
        ReportPopup.PlaceTop((RectTransform)joinButton.transform, 360f, 280f, 64f);
        ((RectTransform)joinButton.transform).anchoredPosition += new Vector2(148f, 0f);
        joinButton.onClick.AddListener(() =>
        {
            if (VoiceChat.Instance.Joined) VoiceChat.Instance.Leave();
            else VoiceChat.Instance.Join();
        });
        joinLabel = joinButton.GetComponentInChildren<TMP_Text>();

        Button close = ReportPopup.CreateButton(window, "CloseButton", "닫기", UIPalette.Neutral, UIPalette.Ink, 26f);
        ReportPopup.PlaceTop((RectTransform)close.transform, 436f, 576f, 60f);
        close.onClick.AddListener(Close);
    }

    private Row CreateRow(Transform window, float top)
    {
        var rect = ReportPopup.NewRect("Row", window);
        ReportPopup.PlaceTop(rect, top, 576f, 64f);
        ReportPopup.AddShape(rect, UIPalette.Neutral);

        var row = new Row { root = rect.gameObject };
        row.name = ReportPopup.NewText("Name", rect, 26f, UIPalette.Ink, TextAlignmentOptions.MidlineLeft);
        Place(row.name.rectTransform, 20f, 250f);
        row.name.overflowMode = TextOverflowModes.Ellipsis;
        row.state = ReportPopup.NewText("State", rect, 20f, UIPalette.InkSub, TextAlignmentOptions.MidlineLeft);
        Place(row.state.rectTransform, 280f, 130f);

        row.mute = ReportPopup.CreateButton(rect, "MuteButton", "음소거", Color.white, UIPalette.Ink, 20f);
        Place((RectTransform)row.mute.transform, 420f, 140f);
        ((RectTransform)row.mute.transform).sizeDelta = new Vector2(140f, 44f);
        row.mute.onClick.AddListener(() => VoiceChat.Instance.SetMuted(row.refId, !row.muted));
        row.muteLabel = row.mute.GetComponentInChildren<TMP_Text>();
        return row;
    }

    // 줄의 왼쪽에서 x만큼 떨어진 곳에 놓는다
    private static void Place(RectTransform rect, float x, float width)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 0.5f);
        rect.anchoredPosition = new Vector2(x, 0f);
        rect.sizeDelta = new Vector2(width, 48f);
    }

    private void Refresh()
    {
        if (!gameObject.activeSelf) return;
        VoiceChat voice = VoiceChat.Instance;

        string message = !voice.Joined ? "참여하면 같은 방에서 음성에 참여한 사람과 이야기해요"
            : voice.Starting ? StartingMessage
            : voice.Peers.Count == 0 ? "아직 음성에 참여한 다른 사람이 없어요"
            : voice.MicOn ? "마이크가 켜져 있어요" : "마이크가 꺼져 있어요";
        Loc.Bind(status, message);

        Loc.Bind(joinLabel, voice.Joined ? "음성 나가기" : "음성 참여");
        joinButton.targetGraphic.color = voice.Joined ? UIPalette.RedBg : UIPalette.Mint;
        joinLabel.color = voice.Joined ? UIPalette.RedText : Color.white;
        micButton.interactable = voice.Joined && !voice.Starting;
        Loc.Bind(micLabel, voice.MicOn ? "마이크 끄기" : "마이크 켜기");

        int index = 0;
        foreach (VoiceChat.Peer peer in voice.Peers)
        {
            if (index >= Rows) break;
            Row row = rows[index++];
            row.root.SetActive(true);
            row.refId = peer.RefId;
            row.muted = peer.Muted;
            RoomChatBridge.Who(peer.PlayerId, out string name, out _);
            row.name.text = Loc.TName(name);
            row.name.richText = false;
            Loc.Bind(row.state, peer.State == "connected" ? "연결됨" : peer.State == "failed" || peer.State == "disconnected" ? "연결 안 됨" : "연결 중");
            Loc.Bind(row.muteLabel, peer.Blocked ? "차단됨" : peer.Muted ? "음소거 해제" : "음소거");
            row.mute.interactable = !peer.Blocked; // 차단한 사람은 차단을 풀어야 들린다 (v1.4.1 9-2)
        }
        for (; index < Rows; index++) rows[index].root.SetActive(false);
    }
}