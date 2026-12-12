using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 게임 화면의 채팅 창 (v1.4.0 5번). 대기방과 같은 방 채팅(ChatService.Room)이라, 대기방에서 하던 대화가 게임 중에도 이어 보인다.
/// 채팅 버튼으로 열고 닫는다. 닫혀 있는 동안 남의 글이 오면 버튼에 점이 켜진다.
///
/// 씬 구조 (게임 씬의 캔버스 아래에 만들고 이 컴포넌트를 붙인다)
///   InGameChat (이 컴포넌트)
///     ChatButton (Button) / Dot          닫혀 있을 때 새 글이 오면 켜지는 점
///     ChatPanel                           대기방 채팅 창(Canvas_RoomSetup의 ChatPanel)을 복사한다
///       Scroll (ScrollRect) / Viewport / Content / LineTemplate (Bubble/Name, Bubble/Body. 꺼 둔다)
///       Scroll/EmptyText
///       InputRow/Input (TMP_InputField), InputRow/SendButton
///       CloseButton (Button, 없어도 된다)
/// 창을 열어도 입력 칸에 바로 커서를 두지 않는다. (게임 화면의 다른 입력을 막지 않게)
/// </summary>
public class InGameChatView : MonoBehaviour
{
    private const float BubbleMaxWidth = 420f;    // 말풍선 글의 최대 너비. 창이 좁으면 창 너비의 80%
    private const float BubblePaddingX = 40f;
    private static readonly Color OtherBg = new Color32(238, 241, 247, 255);

    private Button chatButton;
    private GameObject dot;
    private GameObject panel;
    private ScrollRect scroll;
    private RectTransform content;
    private RectTransform lineTemplate;
    private GameObject emptyText;
    private TMP_InputField input;
    private Button sendButton;
    private Button closeButton;

    private bool bound;
    private bool open;

    public bool IsOpen => open;

    private void Awake()
    {
        Bind();
        if (!bound) return;
        SetOpen(false);
    }

    private void OnEnable()
    {
        if (!bound) return;
        RoomChatBridge.Attach(); // 게임 씬에서도 방 채팅을 보내고 받는다
        ChatService.Room.MessageReceived += OnMessage;
        RebuildLog(); // 대기방에서 하던 대화와 꺼져 있던 동안 온 글까지 다시 그린다
    }

    private void OnDisable()
    {
        ChatService.Room.MessageReceived -= OnMessage;
    }

    private void Bind()
    {
        chatButton = Find<Button>("ChatButton");
        dot = transform.Find("ChatButton/Dot")?.gameObject;
        panel = transform.Find("ChatPanel")?.gameObject;
        scroll = Find<ScrollRect>("ChatPanel/Scroll");
        content = Find<RectTransform>("ChatPanel/Scroll/Viewport/Content");
        lineTemplate = Find<RectTransform>("ChatPanel/Scroll/Viewport/Content/LineTemplate");
        emptyText = transform.Find("ChatPanel/Scroll/EmptyText")?.gameObject;
        input = Find<TMP_InputField>("ChatPanel/InputRow/Input");
        sendButton = Find<Button>("ChatPanel/InputRow/SendButton");
        closeButton = Find<Button>("ChatPanel/CloseButton");

        if (panel == null || content == null || lineTemplate == null || input == null)
        {
            Debug.LogError("[InGameChat] InGameChat의 구조가 다릅니다. (ChatButton, ChatPanel/Scroll/Viewport/Content/LineTemplate, ChatPanel/InputRow/Input)", this);
            return;
        }

        lineTemplate.gameObject.SetActive(false);
        input.characterLimit = ChatService.MaxLength;
        input.onSubmit.AddListener(_ => Submit());
        WebIMEInput.Attach(input, keepOpenOnSubmit: true); // 엔터로 보낸 뒤에도 계속 입력
        if (sendButton != null) sendButton.onClick.AddListener(Submit);
        if (chatButton != null) chatButton.onClick.AddListener(() => SetOpen(!open));
        if (closeButton != null) closeButton.onClick.AddListener(() => SetOpen(false));
        bound = true;
    }

    private T Find<T>(string path) where T : Component
    {
        var child = transform.Find(path);
        return child != null ? child.GetComponent<T>() : null;
    }

    /// <summary>채팅 창을 열거나 닫는다. 열면 새 글 점이 꺼지고 마지막 글로 내려간다.</summary>
    public void SetOpen(bool value)
    {
        if (!bound) return;
        open = value;
        panel.SetActive(value);
        if (value)
        {
            if (dot != null) dot.SetActive(false);
            ScrollToEnd();
        }
        else if (input.isFocused)
        {
            input.DeactivateInputField();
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

        // 보낸 사람 이름과 색은 방 서버가 돌려보낸 글에서 정해진다(RoomChatBridge). 여기 값은 쓰이지 않는다
        ChatService.Room.Send(LocalPlayer.Nickname ?? "", 0, text);
    }

    private void OnMessage(ChatMessage message)
    {
        AddLine(message);
        if (!open && !message.IsLocal && dot != null) dot.SetActive(true);
    }

    private void RebuildLog()
    {
        for (int i = content.childCount - 1; i >= 0; i--)
        {
            var child = content.GetChild(i);
            if (child == lineTemplate) continue;
            child.SetParent(null); // Destroy는 프레임 끝에 지워서, 먼저 떼어 줄 수에서 빠지게 한다
            Destroy(child.gameObject);
        }
        foreach (var message in ChatService.Room.History) AddLine(message, false);
        if (emptyText != null) emptyText.SetActive(ChatService.Room.History.Count == 0);
        ScrollToEnd();
    }

    // 그려 둔 줄 수 (견본 줄은 빼고 센다)
    private int LineCount => content.childCount - (lineTemplate.parent == content ? 1 : 0);

    // 내 메시지는 오른쪽에 민트색, 다른 사람 메시지는 왼쪽에 회색 말풍선으로 쌓는다. 말풍선 위에 플레이어 색 점, 닉네임, 보낸 시각이 붙는다. (대기방과 같다)
    private void AddLine(ChatMessage message, bool scrollToEnd = true)
    {
        if (!bound) return;
        var row = Instantiate(lineTemplate, content);
        row.gameObject.SetActive(true);
        var layout = row.GetComponent<HorizontalLayoutGroup>();
        if (layout != null) layout.childAlignment = message.IsLocal ? TextAnchor.UpperRight : TextAnchor.UpperLeft;

        var bubble = row.Find("Bubble");
        var bubbleImage = bubble.GetComponent<Image>();
        if (bubbleImage != null) bubbleImage.color = message.IsLocal ? UIPalette.ReadyBg : OtherBg;
        var nameText = bubble.Find("Name").GetComponent<TMP_Text>();
        var bodyText = bubble.Find("Body").GetComponent<TMP_Text>();
        string time = Loc.T("{0}시{1}분", message.Time.ToString("HH"), message.Time.ToString("mm"));
        nameText.text = $"<color={UIPalette.Hex(UIPalette.PlayerColor(message.ColorIndex))}>●</color> {Escape(Loc.TName(message.Sender))}  <size=80%>{time}</size>";
        bodyText.text = message.Text;
        bodyText.richText = false;

        // 글 길이에 맞춰 말풍선 너비를 정한다 (길면 최대 너비에서 줄바꿈)
        float maxWidth = Mathf.Min(BubbleMaxWidth, Mathf.Max(120f, content.rect.width * 0.8f - BubblePaddingX));
        float width = bodyText.GetPreferredValues(message.Text, maxWidth, 0f).x;
        width = Mathf.Max(width, nameText.GetPreferredValues(nameText.text).x);
        var element = bubble.GetComponent<LayoutElement>();
        if (element != null) element.preferredWidth = Mathf.Ceil(Mathf.Min(width, maxWidth)) + BubblePaddingX;

        // 기록은 최근 100개만 남으므로, 화면의 줄도 그보다 많아지면 가장 오래된 줄을 지운다
        while (LineCount > ChatService.Room.History.Count) RemoveOldestLine();

        if (emptyText != null) emptyText.SetActive(false);
        if (scrollToEnd) ScrollToEnd();
    }

    private void RemoveOldestLine()
    {
        for (int i = 0; i < content.childCount; i++)
        {
            var child = content.GetChild(i);
            if (child == lineTemplate) continue;
            child.SetParent(null);
            Destroy(child.gameObject);
            return;
        }
    }

    // 사용자가 쓴 글의 '<'가 서식으로 읽히지 않게 한다 (뒤에 보이지 않는 글자를 붙인다)
    private static string Escape(string text) => text?.Replace("<", "<\u200B");

    private void ScrollToEnd()
    {
        if (scroll == null || !open || !isActiveAndEnabled) return;
        Canvas.ForceUpdateCanvases();
        scroll.verticalNormalizedPosition = 0f;
    }
}