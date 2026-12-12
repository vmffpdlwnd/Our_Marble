using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 로비 전체 채팅 창 (v1.4.0 4번). ChatService.Lobby의 기록을 그리고, 보낸 글을 ChatService.Lobby로 넘긴다.
/// 연결은 LobbyChatClient가 맡고, 이 창은 그 상태만 본다.
/// - 로비 채팅을 쓰지 않는 때(혼자 하기, 점검, 서버 주소 없음, 다른 곳에서 접속, 차단)는 창을 숨긴다. (기획서: 로비 채팅 서버에 연결하지 못하면 숨김)
/// - 연결하는 중에는 창은 보이되 입력을 막고, 안내 글을 보여 준다.
/// - 서버가 글을 받지 않으면(너무 빠름, 도배) 토스트로 알린다.
///
/// 씬 구조는 대기방 채팅 창(Canvas_RoomSetup의 ChatPanel)과 같다. 그 ChatPanel을 Canvas_Lobby 아래에 복사해 이름을 LobbyChatPanel로 바꾸면 된다.
///   LobbyChatPanel
///     Scroll (ScrollRect) / Viewport / Content / LineTemplate (Bubble/Name, Bubble/Body. 꺼 둔다)
///     Scroll/EmptyText
///     InputRow/Input (TMP_InputField), InputRow/SendButton
/// LobbyManager가 Awake에서 이 컴포넌트를 붙이고 Init을 부른다.
/// 숨길 때 오브젝트를 끄지 않고 CanvasGroup으로 가린다. (꺼지면 상태가 바뀌어도 다시 켤 수 없다)
/// </summary>
public class LobbyChatView : MonoBehaviour
{
    private const float BubbleMaxWidth = 520f;    // 말풍선 글의 최대 너비. 창이 좁으면 창 너비의 80%
    private const float BubblePaddingX = 40f;
    private static readonly Color OtherBg = new Color32(238, 241, 247, 255);

    private LobbyChatClient client;
    private ToastView toast;

    private CanvasGroup group;
    private ScrollRect scroll;
    private RectTransform content;
    private RectTransform lineTemplate;
    private GameObject emptyText;
    private TMP_InputField input;
    private Button sendButton;
    private TMP_Text placeholder;

    private bool bound;

    public void Init(LobbyChatClient client, ToastView toast)
    {
        this.client = client;
        this.toast = toast;
        Bind();
        if (!bound) return;

        ChatService.Lobby.MessageReceived += OnMessage;
        client.StateChanged += Refresh;
        client.SendRejected += OnSendRejected;

        RebuildLog();
        Refresh();
    }

    private void OnDestroy()
    {
        ChatService.Lobby.MessageReceived -= OnMessage;
        if (client != null)
        {
            client.StateChanged -= Refresh;
            client.SendRejected -= OnSendRejected;
        }
    }

    private void Bind()
    {
        group = UIFx.EnsureGroup(gameObject);
        scroll = Find<ScrollRect>("Scroll");
        content = Find<RectTransform>("Scroll/Viewport/Content");
        lineTemplate = Find<RectTransform>("Scroll/Viewport/Content/LineTemplate");
        emptyText = transform.Find("Scroll/EmptyText")?.gameObject;
        input = Find<TMP_InputField>("InputRow/Input");
        sendButton = Find<Button>("InputRow/SendButton");

        if (content == null || lineTemplate == null || input == null)
        {
            Debug.LogError("[LobbyChat] LobbyChatPanel의 구조가 대기방 채팅 창과 다릅니다. (Scroll/Viewport/Content/LineTemplate, InputRow/Input)", this);
            group.alpha = 0f;
            group.blocksRaycasts = false;
            return;
        }

        lineTemplate.gameObject.SetActive(false);
        placeholder = input.placeholder as TMP_Text;
        input.characterLimit = ChatService.MaxLength;
        input.onSubmit.AddListener(_ => Submit());
        WebIMEInput.Attach(input, keepOpenOnSubmit: true); // 엔터로 보낸 뒤에도 계속 입력
        if (sendButton != null) sendButton.onClick.AddListener(Submit);
        bound = true;
    }

    private T Find<T>(string path) where T : Component
    {
        var child = transform.Find(path);
        return child != null ? child.GetComponent<T>() : null;
    }

    // ───────────── 상태 ─────────────

    private LobbyChatClient.State lastState = LobbyChatClient.State.Off;

    private void Refresh()
    {
        if (!bound || client == null) return;
        LobbyChatClient.State state = client.Current;

        bool visible = state == LobbyChatClient.State.Connecting || state == LobbyChatClient.State.Online;
        group.alpha = visible ? 1f : 0f;
        group.blocksRaycasts = visible;
        group.interactable = visible;

        bool online = state == LobbyChatClient.State.Online;
        input.interactable = online;
        if (sendButton != null) sendButton.interactable = online;
        if (placeholder != null) placeholder.text = Loc.T(online ? "메시지를 입력하세요" : "로비 채팅에 연결하는 중...");

        // 다른 곳에서 같은 계정으로 로비 채팅에 들어가 여기서 꺼졌으면 한 번 알린다
        if (state == LobbyChatClient.State.Stopped && lastState != LobbyChatClient.State.Stopped && toast != null)
            toast.Show("다른 곳에서 같은 계정으로 로비 채팅에 들어가서 여기서는 껐어요");
        lastState = state;
    }

    private void OnSendRejected(string code, int waitMs)
    {
        if (toast == null) return;
        switch (code)
        {
            case "rate":
                toast.Show("조금 천천히 보내 주세요");
                break;
            case "muted":
                toast.ShowText(Loc.T("너무 빨리 보내서 {0}초 동안 보낼 수 없어요", Mathf.CeilToInt(waitMs / 1000f)));
                break;
            default: // offline, auth
                toast.Show("로비 채팅에 연결되지 않았어요");
                break;
        }
    }

    // ───────────── 보내고 받기 ─────────────

    private void Submit()
    {
        if (!bound) return;
        string text = input.text;
        input.text = string.Empty;
        input.ActivateInputField(); // 엔터로 보낸 뒤에도 계속 입력할 수 있게 한다
        if (string.IsNullOrWhiteSpace(text)) return;

        // 보낸 사람 이름은 서버가 PlayFab에서 받은 닉네임으로 바꿔 쓴다. 여기 이름은 쓰이지 않는다
        ChatService.Lobby.Send(LocalPlayer.Nickname ?? "", -1, text);
    }

    private void OnMessage(ChatMessage message) => AddLine(message);

    private void RebuildLog()
    {
        for (int i = content.childCount - 1; i >= 0; i--)
        {
            var child = content.GetChild(i);
            if (child == lineTemplate) continue;
            child.SetParent(null); // Destroy는 프레임 끝에 지워서, 바로 아래에서 줄 수를 셀 때 빠지게 먼저 뗀다
            Destroy(child.gameObject);
        }
        foreach (var message in ChatService.Lobby.History) AddLine(message, false);
        if (emptyText != null) emptyText.SetActive(ChatService.Lobby.History.Count == 0);
        ScrollToEnd();
    }

    // 그려 둔 줄 수 (견본 줄은 빼고 센다)
    private int LineCount => content.childCount - (lineTemplate.parent == content ? 1 : 0);

    private void AddLine(ChatMessage message, bool scrollToEnd = true)
    {
        if (!bound) return;

        // 다시 연결하면 LobbyChatClient가 기록을 비우고 지난 메시지로 새로 채운다. 비운 뒤 첫 글이 오면 화면도 새로 그린다
        if (scrollToEnd && ChatService.Lobby.History.Count == 1 && LineCount > 0)
        {
            RebuildLog();
            return;
        }

        var row = Instantiate(lineTemplate, content);
        row.gameObject.SetActive(true);
        var layout = row.GetComponent<HorizontalLayoutGroup>();
        if (layout != null) layout.childAlignment = message.IsLocal ? TextAnchor.UpperRight : TextAnchor.UpperLeft;

        var bubble = row.Find("Bubble");
        var bubbleImage = bubble.GetComponent<Image>();
        if (bubbleImage != null) bubbleImage.color = message.IsLocal ? UIPalette.ReadyBg : OtherBg;
        var nameText = bubble.Find("Name").GetComponent<TMP_Text>();
        var bodyText = bubble.Find("Body").GetComponent<TMP_Text>();

        // 로비 채팅은 플레이어 색이 없어서 닉네임과 보낸 시각만 붙인다
        string time = Loc.T("{0}시{1}분", message.Time.ToString("HH"), message.Time.ToString("mm"));
        nameText.text = $"{Escape(message.Sender)}  <size=80%>{time}</size>";
        bodyText.text = message.Text;
        bodyText.richText = false;

        // 글 길이에 맞춰 말풍선 너비를 정한다 (길면 최대 너비에서 줄바꿈)
        float maxWidth = Mathf.Min(BubbleMaxWidth, Mathf.Max(120f, content.rect.width * 0.8f - BubblePaddingX));
        float width = bodyText.GetPreferredValues(message.Text, maxWidth, 0f).x;
        width = Mathf.Max(width, nameText.GetPreferredValues(nameText.text).x);
        var element = bubble.GetComponent<LayoutElement>();
        if (element != null) element.preferredWidth = Mathf.Ceil(Mathf.Min(width, maxWidth)) + BubblePaddingX;

        // 기록은 최근 100개만 남으므로, 화면의 줄도 그보다 많아지면 가장 오래된 줄을 지운다
        while (LineCount > ChatService.Lobby.History.Count) RemoveOldestLine();

        if (emptyText != null) emptyText.SetActive(false);
        if (scrollToEnd) ScrollToEnd();
    }

    private void RemoveOldestLine()
    {
        for (int i = 0; i < content.childCount; i++)
        {
            var child = content.GetChild(i);
            if (child == lineTemplate) continue;
            child.SetParent(null); // 이번 프레임의 줄 수 세기에서 바로 빠지게 한다
            Destroy(child.gameObject);
            return;
        }
    }

    // 사용자가 쓴 글의 '<'가 서식으로 읽히지 않게 한다 (뒤에 보이지 않는 글자를 붙인다)
    private static string Escape(string text) => text?.Replace("<", "<\u200B");

    private void ScrollToEnd()
    {
        if (scroll == null || !isActiveAndEnabled) return;
        Canvas.ForceUpdateCanvases();
        scroll.verticalNormalizedPosition = 0f;
    }
}