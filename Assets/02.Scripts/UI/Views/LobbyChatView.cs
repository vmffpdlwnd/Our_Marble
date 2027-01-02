using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 로비 전체 채팅 창 (v1.4.0 4번). ChatService.Lobby의 기록을 그리고, 보낸 글을 ChatService.Lobby로 넘긴다.
/// 연결은 LobbyChatClient가 맡고, 이 창은 그 상태만 본다.
/// 인게임 채팅 창(InGameChatView)과 같은 모양이다. 채팅 버튼으로 열고 닫고, 닫혀 있는 동안 남의 글이 오면 버튼에 점이 켜진다.
/// - 로비 채팅을 쓰지 않는 때(혼자 하기, 점검, 서버 주소 없음, 다른 곳에서 접속, 차단)는 버튼까지 통째로 숨긴다. (기획서: 로비 채팅 서버에 연결하지 못하면 숨김)
/// - 연결하는 중에는 창을 열 수 있지만 입력을 막고, 안내 글을 보여 준다.
/// - 서버가 글을 받지 않으면(너무 빠름, 도배) 토스트로 알린다.
///
/// 씬 구조는 게임 씬의 InGameChat과 같다. 그걸 복사해 Canvas_Lobby 아래에 붙이고 이름을 LobbyChat으로 바꾼 뒤 InGameChatView 컴포넌트만 지우면 된다.
///   LobbyChat
///     ChatButton (Button) / Dot
///     ChatPanel
///       Scroll (ScrollRect) / Viewport / Content / LineTemplate (Bubble/Name, Bubble/Body. 꺼 둔다)
///       Scroll/EmptyText
///       InputRow/Input (TMP_InputField), InputRow/SendButton
///       CloseButton (Button, 없어도 된다)
/// LobbyManager가 Awake에서 이 컴포넌트를 붙이고 Init을 부른다.
/// 창의 위치와 크기, 채팅 버튼 모양은 씬에서 맞추지 않아도 된다. 인게임 채팅 창과 같은 방법으로 코드가 맞춘다.
/// 숨길 때 오브젝트를 끄지 않고 CanvasGroup으로 가린다. (꺼지면 상태가 바뀌어도 다시 켤 수 없다)
/// </summary>
public class LobbyChatView : MonoBehaviour
{
    private const float BubbleMaxWidth = 420f;    // 말풍선 글의 최대 너비. 창이 좁으면 창 너비의 80%
    private const float BubblePaddingX = 40f;
    private static readonly Color OtherBg = new Color32(238, 241, 247, 255);

    private LobbyChatClient client;
    private ToastView toast;

    private CanvasGroup group;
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
    private TMP_Text placeholder;

    private bool bound;
    private bool open;
    private bool logDirty = true;   // 닫혀 있는 동안 온 글이 있어 열 때 다시 그려야 하는지
    private System.DateTime litAfter;   // 이 시각 뒤에 온 글만 새 글 점을 켠다 (다시 받은 지난 메시지로는 켜지 않게)

    public void Init(LobbyChatClient client, ToastView toast)
    {
        this.client = client;
        this.toast = toast;
        Bind();
        if (!bound) return;

        if (dot != null) dot.SetActive(false);
        SetOpen(false);
        litAfter = System.DateTime.Now.AddSeconds(-1);

        ChatService.Lobby.MessageReceived += OnMessage;
        ChatService.Lobby.HistoryChanged += OnHistoryChanged;
        client.StateChanged += Refresh;
        client.SendRejected += OnSendRejected;

        logDirty = true; // 지난 대화는 창을 열 때 그린다
        Refresh();
    }

    private void OnDestroy()
    {
        ChatService.Lobby.MessageReceived -= OnMessage;
        ChatService.Lobby.HistoryChanged -= OnHistoryChanged;
        if (client != null)
        {
            client.StateChanged -= Refresh;
            client.SendRejected -= OnSendRejected;
        }
    }

    private void Bind()
    {
        group = UIFx.EnsureGroup(gameObject);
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
            Debug.LogError("[LobbyChat] LobbyChat의 구조가 인게임 채팅 창과 다릅니다. (ChatButton, ChatPanel/Scroll/Viewport/Content/LineTemplate, ChatPanel/InputRow/Input)", this);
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
        if (chatButton != null) chatButton.onClick.AddListener(() => SetOpen(!open));
        if (closeButton != null) closeButton.onClick.AddListener(() => SetOpen(false));
        StyleChatButton();
        StyleDot();
        bound = true;
    }

    private T Find<T>(string path) where T : Component
    {
        var child = transform.Find(path);
        return child != null ? child.GetComponent<T>() : null;
    }

    // ───────────── 열고 닫기 ─────────────

    /// <summary>채팅 창을 열거나 닫는다. 열면 새 글 점이 꺼지고 마지막 글로 내려간다.</summary>
    public void SetOpen(bool value)
    {
        if (!bound) return;
        open = value;
        if (value) LayoutPanel(); // 열 때마다 버튼 위에 놓는다 (화면 크기가 바뀌었어도 맞게)
        panel.SetActive(value);
        if (value)
        {
            if (dot != null) dot.SetActive(false);
            if (logDirty) RebuildLog(); // 닫혀 있는 동안 온 글은 창이 켜진 뒤에 그린다
            ScrollToEnd();
        }
        else if (input.isFocused)
        {
            input.DeactivateInputField();
        }
    }

    // ───────────── 창 자리와 모양 (InGameChatView와 같다) ─────────────

    private const float PanelGap = 8f;       // 버튼과 창 사이
    private const float PanelPadding = 16f;  // 창 테두리와 안의 내용 사이
    private bool padded;                     // 안의 내용을 안쪽으로 한 번 옮겼는지

    /// <summary>
    /// 창을 채팅 버튼 위에 안의 내용 크기로 놓는다. 대기방 창을 복사해 오면 위치와 크기가 대기방 기준이라 화면 밖에 놓이거나 내용이 삐져나오기 때문이다.
    /// 안의 내용(Scroll, InputRow)은 왼쪽 위 기준으로 놓여 있으므로, 그 오른쪽 끝과 아래 끝이 창 크기다.
    /// </summary>
    private void LayoutPanel()
    {
        var area = (RectTransform)transform;
        var panelRect = (RectTransform)panel.transform;

        // 안의 내용이 차지하는 크기
        Vector2 size = Vector2.zero;
        foreach (RectTransform child in panelRect)
        {
            if (!child.gameObject.activeSelf || child.name == "CloseButton") continue;
            size.x = Mathf.Max(size.x, child.anchoredPosition.x + child.rect.width);
            size.y = Mathf.Max(size.y, -child.anchoredPosition.y + child.rect.height);
        }
        if (padded) size -= new Vector2(PanelPadding, PanelPadding); // 이미 안쪽으로 옮겨 둔 만큼은 빼고 잰다
        if (size.x <= 0f || size.y <= 0f) size = new Vector2(600f, 500f);

        // 안의 내용을 테두리에서 조금 떼어 놓는다 (처음 한 번만)
        if (!padded)
        {
            foreach (RectTransform child in panelRect)
            {
                if (child.name == "CloseButton") continue;
                child.anchoredPosition += new Vector2(PanelPadding, -PanelPadding);
            }
            padded = true;
        }
        size += new Vector2(PanelPadding * 2f, PanelPadding * 2f);

        // 대기방 창은 열고 닫을 때 크기를 0에서 키우는 연출을 써서, 복사해 오면 크기(Scale)가 0으로 남아 있을 수 있다. 0이면 켜져도 안 보인다
        panelRect.localScale = Vector3.one;
        panelRect.anchorMin = panelRect.anchorMax = new Vector2(0.5f, 0.5f);
        panelRect.pivot = new Vector2(0f, 0f);
        panelRect.sizeDelta = size;

        // 버튼의 왼쪽 위에 창의 왼쪽 아래를 붙인다 (LobbyChat 안의 좌표)
        Rect areaRect = area.rect;
        Vector2 at = new Vector2(areaRect.center.x, areaRect.center.y);
        if (chatButton != null)
        {
            var buttonRect = (RectTransform)chatButton.transform;
            Vector3[] corners = new Vector3[4];
            buttonRect.GetWorldCorners(corners); // 0 왼쪽 아래, 1 왼쪽 위
            Vector2 bottomLeft = area.InverseTransformPoint(corners[0]);
            Vector2 topLeft = area.InverseTransformPoint(corners[1]);
            at = topLeft + new Vector2(0f, PanelGap);
            // 위에 자리가 없으면 버튼 아래에 놓는다
            if (at.y + size.y > areaRect.yMax) at = new Vector2(bottomLeft.x, bottomLeft.y - PanelGap - size.y);
        }

        // 화면 밖으로 나가지 않게 한다
        at.x = Mathf.Clamp(at.x, areaRect.xMin, Mathf.Max(areaRect.xMin, areaRect.xMax - size.x));
        at.y = Mathf.Clamp(at.y, areaRect.yMin, Mathf.Max(areaRect.yMin, areaRect.yMax - size.y));
        panelRect.anchoredPosition = at; // 기준점이 가운데라 LobbyChat 안의 좌표를 그대로 쓴다

        // 바탕이 없으면 흰 바탕을 깔고, 그림 없는 바탕은 네모로 그려지므로 창 안의 둥근 그림(목록 바탕)을 빌려 모서리를 둥글게 한다
        var background = panel.GetComponent<Image>();
        if (background == null)
        {
            background = panel.AddComponent<Image>();
            background.color = Color.white;
        }
        if (background.sprite == null && scroll != null)
        {
            var rounded = scroll.GetComponent<Image>();
            if (rounded != null && rounded.sprite != null)
            {
                background.sprite = rounded.sprite;
                background.type = Image.Type.Sliced;
                background.pixelsPerUnitMultiplier = rounded.pixelsPerUnitMultiplier;
                background.color = Color.white;
            }
        }
    }

    /// <summary>채팅 버튼을 창의 보내기 버튼과 같은 모양으로 맞춘다. (바탕 그림과 색, 누를 때 색, 글꼴과 글자 색, 크기, 누름 효과)</summary>
    private void StyleChatButton()
    {
        if (chatButton == null || sendButton == null) return;

        var from = sendButton.GetComponent<Image>();
        var to = chatButton.GetComponent<Image>();
        if (from != null && to != null)
        {
            to.sprite = from.sprite;
            to.type = from.type;
            to.color = from.color;
            to.pixelsPerUnitMultiplier = from.pixelsPerUnitMultiplier;
        }
        chatButton.transition = sendButton.transition;
        chatButton.colors = sendButton.colors;

        var fromLabel = sendButton.GetComponentInChildren<TMP_Text>(true);
        var toLabel = chatButton.GetComponentInChildren<TMP_Text>(true);
        if (fromLabel != null && toLabel != null)
        {
            toLabel.font = fromLabel.font;
            toLabel.fontSharedMaterial = fromLabel.fontSharedMaterial;
            toLabel.fontSize = fromLabel.fontSize;
            toLabel.fontStyle = fromLabel.fontStyle;
            toLabel.color = fromLabel.color;
            toLabel.alignment = TextAlignmentOptions.Center;
        }

        ((RectTransform)chatButton.transform).sizeDelta = ((RectTransform)sendButton.transform).sizeDelta;

        if (sendButton.GetComponent<ButtonPressEffect>() != null && chatButton.GetComponent<ButtonPressEffect>() == null)
            chatButton.gameObject.AddComponent<ButtonPressEffect>();
    }

    /// <summary>
    /// 새 글 점을 채팅 버튼 오른쪽 위의 작은 빨간 동그라미로 맞춘다.
    /// 씬에서는 기본 Image(흰 네모)로 만들어 두어도 된다. 그림은 코드로 그린 동그라미(CircleSprite)를 쓴다.
    /// </summary>
    private void StyleDot()
    {
        if (dot == null) return;
        var rect = (RectTransform)dot.transform;
        rect.anchorMin = rect.anchorMax = new Vector2(1f, 1f);   // 버튼 오른쪽 위
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = new Vector2(-8f, -8f);
        rect.sizeDelta = new Vector2(18f, 18f);
        rect.localScale = Vector3.one;

        var image = dot.GetComponent<Image>();
        if (image == null) image = dot.AddComponent<Image>();
        image.sprite = CircleSprite.Get();
        image.type = Image.Type.Simple;
        image.preserveAspect = true;
        image.color = UIPalette.Red;
        image.raycastTarget = false; // 점이 버튼 클릭을 가로채지 않게
    }

    // ───────────── 상태 ─────────────

    private LobbyChatClient.State lastState = LobbyChatClient.State.Off;

    private void Refresh()
    {
        if (!bound || client == null) return;
        LobbyChatClient.State state = client.Current;

        // 로비 채팅을 안 쓰는 때는 버튼까지 통째로 숨긴다
        bool visible = state == LobbyChatClient.State.Connecting || state == LobbyChatClient.State.Online;
        group.alpha = visible ? 1f : 0f;
        group.blocksRaycasts = visible;
        group.interactable = visible;
        if (!visible && open) SetOpen(false);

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
#if !UNITY_ANDROID
        input.ActivateInputField(); // 엔터로 보낸 뒤에도 계속 입력할 수 있게 한다. 안드로이드는 키보드의 "완료"가 엔터라서, 다시 켜면 키보드가 또 뜬다
#endif
        if (string.IsNullOrWhiteSpace(text)) return;
        Debug.Log($"[LobbyChat] 보내기: {text}");

        // 보낸 사람 이름은 서버가 PlayFab에서 받은 닉네임으로 바꿔 쓴다. 여기 이름은 쓰이지 않는다
        ChatService.Lobby.Send(LocalPlayer.Nickname ?? "", -1, text);
    }

    // 창이 닫혀 있으면 줄을 만들지 않고 점만 켠다. 한 번도 켜진 적 없는 창 안의 글자(TMP)는 크기를 잴 수 없어서,
    // 닫힌 채로 줄을 만들다 오류가 나면 점까지 켜지지 않았다. 줄은 창을 열 때 한꺼번에 그린다
    private void OnMessage(ChatMessage message)
    {
        if (!open)
        {
            logDirty = true;
            if (!message.IsLocal && message.Time >= litAfter && dot != null) dot.SetActive(true);
            return;
        }
        AddLine(message);
    }

    // 차단하거나 풀어서 보일 글이 달라졌다 (v1.4.1 9-2)
    private void OnHistoryChanged()
    {
        if (open) RebuildLog();
        else logDirty = true;
    }

    private void RebuildLog()
    {
        logDirty = false;
        for (int i = content.childCount - 1; i >= 0; i--)
        {
            var child = content.GetChild(i);
            if (child == lineTemplate) continue;
            child.SetParent(null); // Destroy는 프레임 끝에 지워서, 먼저 떼어 줄 수에서 빠지게 한다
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

        // 다른 사람의 이름을 누르면 플레이어 정보 창 (v1.4.1 9번)
        string account = message.AccountId, sender = message.Sender;
        PlayerInfoPopup.SetClick(nameText, message.IsLocal || string.IsNullOrEmpty(account) ? (System.Action)null
            : () => PlayerInfoPopup.ShowAccount(account, sender, bubbleImage, nameText));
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