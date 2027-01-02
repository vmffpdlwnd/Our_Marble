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
/// 창의 위치와 크기는 씬에서 맞추지 않아도 된다. 열 때마다 채팅 버튼 바로 위에(위가 좁으면 아래에) 안의 내용 크기로 놓고, 바탕이 없으면 흰 바탕을 깐다. (LayoutPanel)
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
    private bool logDirty = true;   // 닫혀 있는 동안 온 글이 있어 열 때 다시 그려야 하는지

    public bool IsOpen => open;

    private void Awake()
    {
        Bind();
        if (!bound) return;
        if (dot != null) dot.SetActive(false);
        SetOpen(false);
    }

    // ───────────── 창 자리 ─────────────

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

        // 버튼의 왼쪽 위에 창의 왼쪽 아래를 붙인다 (InGameChat 안의 좌표)
        Rect areaRect = area.rect;
        Vector2 at = new Vector2(areaRect.center.x, areaRect.center.y);
        if (chatButton != null)
        {
            var buttonRect = (RectTransform)chatButton.transform;
            Vector3[] corners = new Vector3[4];
            buttonRect.GetWorldCorners(corners); // 0 왼쪽 아래, 1 왼쪽 위, 2 오른쪽 위
            Vector2 bottomLeft = area.InverseTransformPoint(corners[0]);
            Vector2 topLeft = area.InverseTransformPoint(corners[1]);
            at = topLeft + new Vector2(0f, PanelGap);
            // 위에 자리가 없으면 버튼 아래에 놓는다
            if (at.y + size.y > areaRect.yMax) at = new Vector2(bottomLeft.x, bottomLeft.y - PanelGap - size.y);
        }

        // 화면 밖으로 나가지 않게 한다
        at.x = Mathf.Clamp(at.x, areaRect.xMin, Mathf.Max(areaRect.xMin, areaRect.xMax - size.x));
        at.y = Mathf.Clamp(at.y, areaRect.yMin, Mathf.Max(areaRect.yMin, areaRect.yMax - size.y));
        panelRect.anchoredPosition = at; // 기준점이 가운데라 InGameChat 안의 좌표를 그대로 쓴다

        // 대기방에서는 뒤의 창이 흰 바탕을 깔아 줬다. 바탕이 없으면 깔아서 게임판 위에서도 글이 읽히고, 뒤의 게임판이 눌리지 않게 한다
        var background = panel.GetComponent<Image>();
        if (background == null)
        {
            background = panel.AddComponent<Image>();
            background.color = Color.white;
        }
        // 그림 없는 바탕은 네모로 그려지므로, 창 안의 둥근 그림(목록 바탕)을 빌려 모서리를 둥글게 한다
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

    private void OnEnable()
    {
        if (!bound) return;
        RoomChatBridge.Attach(); // 게임 씬에서도 방 채팅을 보내고 받는다
        ChatService.Room.MessageReceived += OnMessage;
        ChatService.Room.HistoryChanged += OnHistoryChanged;
        logDirty = true; // 대기방에서 하던 대화와 꺼져 있던 동안 온 글까지 창을 열 때 다시 그린다
    }

    private void OnDisable()
    {
        ChatService.Room.MessageReceived -= OnMessage;
        ChatService.Room.HistoryChanged -= OnHistoryChanged;
    }

    // 차단하거나 풀어서 보일 글이 달라졌다. 게임 중에도 차단할 수 있다 (v1.4.2 4번)
    private void OnHistoryChanged()
    {
        if (open) RebuildLog();
        else logDirty = true;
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
        StyleChatButton();
        StyleDot();
        CreateVoiceButton();
        bound = true;
    }

    /// <summary>
    /// 채팅 버튼을 창의 보내기 버튼과 같은 모양으로 맞춘다. 씬에서 기본 버튼을 만들어도 게임 UI와 어울리게 하려고.
    /// (바탕 그림과 색, 누를 때 색, 글꼴과 글자 색, 크기, 누르면 살짝 줄어드는 효과)
    /// </summary>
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

        var buttonRect = (RectTransform)chatButton.transform;
        buttonRect.sizeDelta = ((RectTransform)sendButton.transform).sizeDelta;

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

    // 음성 버튼을 채팅 버튼 옆에 둔다 (v1.4.1). 음성을 쓸 수 없으면 버튼이 스스로 숨는다
    private void CreateVoiceButton()
    {
        if (chatButton == null || sendButton == null) return;
        VoicePanel.CreateOpenButton(chatButton.transform.parent, sendButton.GetComponent<Image>(),
            sendButton.GetComponentInChildren<TMP_Text>(true), (RectTransform)chatButton.transform);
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
        Debug.Log($"[InGameChat] 보내기: {text}");

        // 보낸 사람 이름과 색은 방 서버가 돌려보낸 글에서 정해진다(RoomChatBridge). 여기 값은 쓰이지 않는다
        ChatService.Room.Send(LocalPlayer.Nickname ?? "", 0, text);
    }

    // 창이 닫혀 있으면 줄을 만들지 않고 점만 켠다. 한 번도 켜진 적 없는 창 안의 글자(TMP)는 크기를 잴 수 없어서,
    // 닫힌 채로 줄을 만들다 오류가 나면 점까지 켜지지 않았다. 줄은 창을 열 때 한꺼번에 그린다
    private void OnMessage(ChatMessage message)
    {
        if (!open)
        {
            logDirty = true;
            if (!message.IsLocal && dot != null) dot.SetActive(true);
            return;
        }
        AddLine(message);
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
        // 남의 이름을 누르면 플레이어 정보 (대기방 채팅과 같다)
        long senderId = message.PlayerId;
        string sender = message.Sender;
        PlayerInfoPopup.SetClick(nameText, message.IsLocal || senderId == 0 ? null
            : (System.Action)(() => PlayerInfoPopup.ShowRoomPlayer(senderId, sender, bubbleImage, nameText)));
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