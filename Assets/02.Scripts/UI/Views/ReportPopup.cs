using System;
using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 신고 창과 "신고" 버튼 (v1.4.0 7번). 씬과 프리팹을 고치지 않고 코드로 만든다.
/// 둥근 바탕 그림과 글꼴은 버튼을 붙이는 화면의 것을 빌려 와서 게임 UI와 같은 모양이 된다.
/// 창은 씬이 바뀌어도 남는다. (결과 창은 시간이 지나면 대기방으로 돌아가는데, 적던 신고가 사라지지 않게)
/// </summary>
public class ReportPopup : MonoBehaviour
{
    private const int SortingOrder = 150; // 결과 창(120), 설정(125)보다 위, 로딩(200)과 토스트(300)보다 아래
    private const float WindowWidth = 640f;
    private const float WindowHeight = 530f;

    private static ReportPopup instance;
    private static Sprite shape;      // 둥근 사각형
    private static float shapePpu = 1f;
    private static TMP_FontAsset font;

    private RectTransform window;
    private TMP_Text targetText;
    private Image[] categoryBackgrounds;
    private TMP_Text[] categoryLabels;
    private TMP_InputField input;
    private Button sendButton;

    private PlayerReport.Target target;
    private int selected = -1;
    private bool sending;

    // ───────────── "신고" 버튼 ─────────────

    /// <summary>
    /// parent에 작은 "정보" 버튼을 만들거나(처음) 다시 쓴다. 누르면 플레이어 정보 창을 연다 (v1.4.2 4번. 전에는 바로 신고였다). onClick이 null이면 숨긴다. 위치와 크기는 부르는 쪽이 정한다.
    /// </summary>
    /// <param name="shapeSource">바탕 모양을 빌려 올 그림</param>
    /// <param name="fontSource">글꼴을 빌려 올 글자</param>
    public static Button SetInfoButton(ref Button button, Transform parent, Image shapeSource, TMP_Text fontSource, Action onClick)
    {
        if (onClick == null)
        {
            if (button != null) button.gameObject.SetActive(false);
            return null;
        }

        BorrowStyle(shapeSource, fontSource);
        if (button == null)
        {
            button = CreateButton(parent, "InfoButton", "정보", Color.white, UIPalette.Ink, 20f);
            var layout = button.gameObject.AddComponent<LayoutElement>(); // 부모가 자동 배치를 해도 끼어들지 않게
            layout.ignoreLayout = true;
        }

        button.gameObject.SetActive(true);
        button.transform.SetAsLastSibling();
        button.onClick.RemoveAllListeners();
        button.onClick.AddListener(() => onClick());
        return button;
    }

    internal static void BorrowStyle(Image shapeSource, TMP_Text fontSource)
    {
        if (shapeSource != null && shapeSource.sprite != null)
        {
            shape = shapeSource.sprite;
            shapePpu = shapeSource.pixelsPerUnitMultiplier;
        }
        if (fontSource != null && fontSource.font != null) font = fontSource.font;
    }

    // ───────────── 열기와 닫기 ─────────────

    /// <summary>이 게임 번호의 사람을 신고하는 창을 연다. 신고할 수 없으면 이유를 토스트로 알린다.</summary>
    public static void Request(long playerId, string nickname)
    {
        if (!PlayerReport.TryGetTarget(playerId, nickname, out PlayerReport.Target found))
        {
            Toast("이 플레이어는 지금 신고할 수 없어요");
            return;
        }
        if (PlayerReport.HasReported(found))
        {
            Toast("이미 신고한 플레이어예요");
            return;
        }

        if (instance == null) Create();
        instance.Show(found);
    }

    /// <summary>방 밖(로비 채팅)의 사람을 계정 번호로 신고하는 창을 연다 (v1.4.1 9번 플레이어 정보). 신고할 수 없으면 이유를 토스트로 알린다.</summary>
    public static void RequestAccount(string accountId, string nickname)
    {
        if (!PlayerReport.TryGetAccountTarget(accountId, nickname, out PlayerReport.Target found))
        {
            Toast("이 플레이어는 지금 신고할 수 없어요");
            return;
        }
        if (PlayerReport.HasReported(found))
        {
            Toast("이미 신고한 플레이어예요");
            return;
        }

        if (instance == null) Create();
        instance.Show(found);
    }

    private void Show(PlayerReport.Target found)
    {
        target = found;
        selected = -1;
        sending = false;
        sendButton.interactable = true;
        input.text = "";
        Loc.Bind(targetText, "{0} 님을 신고해요", Loc.TName(found.Nickname));
        RefreshCategories();

        gameObject.SetActive(true);
        window.DOKill();
        window.localScale = Vector3.one * 0.9f;
        window.DOScale(1f, 0.25f).SetEase(Ease.OutBack).SetUpdate(true).SetLink(gameObject);
    }

    private void Close() => gameObject.SetActive(false);

    private void Select(int index)
    {
        selected = index;
        RefreshCategories();
    }

    private void RefreshCategories()
    {
        for (int i = 0; i < categoryBackgrounds.Length; i++)
        {
            categoryBackgrounds[i].color = i == selected ? UIPalette.Mint : UIPalette.Neutral;
            categoryLabels[i].color = i == selected ? Color.white : UIPalette.Ink;
        }
    }

    private async void Send()
    {
        if (sending) return;
        if (selected < 0)
        {
            UIFx.Shake(window);
            Toast("신고 항목을 골라 주세요");
            return;
        }

        sending = true;
        sendButton.interactable = false;
        PlayerReport.Target sentTo = target;
        PlayerReport.Outcome outcome = await PlayerReport.SendAsync(sentTo, PlayerReport.Categories[selected], input.text);
        if (this == null) return; // 그사이에 게임을 껐다

        // 보내는 동안 창을 닫고 다른 사람의 창을 열었으면 그 창은 건드리지 않는다
        bool sameWindow = gameObject.activeSelf && target.AccountId == sentTo.AccountId;
        sending = false;
        sendButton.interactable = true;

        switch (outcome)
        {
            case PlayerReport.Outcome.Sent:
                Toast("신고를 보냈어요. 운영자가 확인할게요");
                if (sameWindow) Close();
                break;
            case PlayerReport.Outcome.LimitReached:
                Toast("오늘은 더 신고할 수 없어요 (하루 5번)");
                if (sameWindow) Close();
                break;
            default:
                Toast("신고를 보내지 못했어요. 잠시 후 다시 시도해 주세요");
                break;
        }
    }

    // 토스트는 씬마다 있어서 그때그때 찾는다
    private static void Toast(string message)
    {
        ToastView toast = FindAnyObjectByType<ToastView>(FindObjectsInactive.Include);
        if (toast != null) toast.Show(message);
    }

    // 로그인 화면으로 밀려나면(다른 기기 로그인 등) 창을 닫는다
    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (scene.name == "LoginScene") Close();
    }

    private void OnDestroy() => SceneManager.sceneLoaded -= OnSceneLoaded;

    // ───────────── 창 만들기 ─────────────

    private static void Create()
    {
        var go = new GameObject("Canvas_Report", typeof(RectTransform));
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

        instance = go.AddComponent<ReportPopup>();
        instance.Build();
        SceneManager.sceneLoaded += instance.OnSceneLoaded;
    }

    private void Build()
    {
        // 뒤를 어둡게 덮어 다른 버튼이 눌리지 않게 한다
        var dim = NewRect("Dim", transform);
        dim.anchorMin = Vector2.zero;
        dim.anchorMax = Vector2.one;
        dim.offsetMin = dim.offsetMax = Vector2.zero;
        dim.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.5f);

        window = NewRect("Window", transform);
        window.sizeDelta = new Vector2(WindowWidth, WindowHeight);
        AddShape(window, Color.white);

        TMP_Text title = NewText("Title", window, 36f, UIPalette.Ink, TextAlignmentOptions.Center);
        PlaceTop(title.rectTransform, 28f, 576f, 48f);
        Loc.Bind(title, "신고하기");

        targetText = NewText("Target", window, 24f, UIPalette.InkSub, TextAlignmentOptions.Center);
        PlaceTop(targetText.rectTransform, 84f, 576f, 36f);

        // 항목: 윗줄 3개, 아랫줄 2개
        int count = PlayerReport.Categories.Length;
        categoryBackgrounds = new Image[count];
        categoryLabels = new TMP_Text[count];
        for (int i = 0; i < count; i++)
        {
            int index = i;
            Button button = CreateButton(window, "Category" + i, PlayerReport.Categories[i], UIPalette.Neutral, UIPalette.Ink, 22f);
            bool first = i < 3;
            int column = first ? i : i - 3;
            int columns = first ? 3 : count - 3;
            var rect = (RectTransform)button.transform;
            PlaceTop(rect, first ? 140f : 208f, 184f, 56f);
            rect.anchoredPosition += new Vector2((column - (columns - 1) * 0.5f) * 196f, 0f);
            button.onClick.AddListener(() => Select(index));
            categoryBackgrounds[i] = button.GetComponent<Image>();
            categoryLabels[i] = button.GetComponentInChildren<TMP_Text>();
        }

        input = CreateInput(window);
        PlaceTop((RectTransform)input.transform, 292f, 576f, 64f);

        TMP_Text hint = NewText("Hint", window, 20f, UIPalette.InkSub, TextAlignmentOptions.Center);
        PlaceTop(hint.rectTransform, 368f, 576f, 32f);
        Loc.Bind(hint, "신고는 운영자만 볼 수 있어요");

        Button cancel = CreateButton(window, "CancelButton", "취소", UIPalette.Neutral, UIPalette.Ink, 28f);
        PlaceTop((RectTransform)cancel.transform, 426f, 280f, 72f);
        ((RectTransform)cancel.transform).anchoredPosition += new Vector2(-148f, 0f);
        cancel.onClick.AddListener(Close);

        sendButton = CreateButton(window, "SendButton", "보내기", UIPalette.RedText, Color.white, 28f);
        PlaceTop((RectTransform)sendButton.transform, 426f, 280f, 72f);
        ((RectTransform)sendButton.transform).anchoredPosition += new Vector2(148f, 0f);
        sendButton.onClick.AddListener(Send);
    }

    private static TMP_InputField CreateInput(Transform parent)
    {
        var root = NewRect("DetailInput", parent);
        root.gameObject.SetActive(false); // 연결을 마치기 전에 입력칸이 켜지지 않게
        Image background = AddShape(root, UIPalette.Neutral);

        var viewport = NewRect("TextArea", root);
        viewport.anchorMin = Vector2.zero;
        viewport.anchorMax = Vector2.one;
        viewport.offsetMin = new Vector2(20f, 8f);
        viewport.offsetMax = new Vector2(-20f, -8f);
        viewport.gameObject.AddComponent<RectMask2D>();

        TMP_Text placeholder = NewText("Placeholder", viewport, 24f, UIPalette.InkSub, TextAlignmentOptions.MidlineLeft);
        Stretch(placeholder.rectTransform);
        Loc.Bind(placeholder, "어떤 일이 있었는지 적어 주세요");

        TMP_Text text = NewText("Text", viewport, 24f, UIPalette.Ink, TextAlignmentOptions.MidlineLeft);
        Stretch(text.rectTransform);
        text.richText = false;

        var field = root.gameObject.AddComponent<TMP_InputField>();
        field.targetGraphic = background;
        field.textViewport = viewport;
        field.textComponent = text;
        field.placeholder = placeholder;
        if (font != null) field.fontAsset = font;
        field.pointSize = 24f;
        field.lineType = TMP_InputField.LineType.SingleLine;
        field.richText = false;
        field.characterLimit = PlayerReport.DetailLimit;
        root.gameObject.SetActive(true);

        WebIMEInput.Attach(field); // 웹에서 한글을 칠 수 있게 한다
        return field;
    }

    // ───────────── 도우미 ─────────────

    internal static RectTransform NewRect(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.layer = parent.gameObject.layer;
        var rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        return rect;
    }

    internal static Image AddShape(RectTransform rect, Color color)
    {
        var image = rect.gameObject.AddComponent<Image>();
        image.sprite = shape;
        image.type = shape != null ? Image.Type.Sliced : Image.Type.Simple;
        image.pixelsPerUnitMultiplier = shapePpu;
        image.color = color;
        return image;
    }

    internal static TMP_Text NewText(string name, Transform parent, float size, Color color, TextAlignmentOptions alignment)
    {
        var text = NewRect(name, parent).gameObject.AddComponent<TextMeshProUGUI>();
        if (font != null) text.font = font;
        text.fontSize = size;
        text.color = color;
        text.alignment = alignment;
        text.raycastTarget = false;
        return text;
    }

    internal static Button CreateButton(Transform parent, string name, string label, Color background, Color textColor, float fontSize)
    {
        var rect = NewRect(name, parent);
        Image image = AddShape(rect, background);
        var button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = image;

        TMP_Text text = NewText("Label", rect, fontSize, textColor, TextAlignmentOptions.Center);
        Stretch(text.rectTransform);
        // 영어는 한국어보다 길어서, 칸에 안 들어가면 글자를 줄인다
        text.enableAutoSizing = true;
        text.fontSizeMin = 12f;
        text.fontSizeMax = fontSize;
        Loc.Bind(text, label);
        return button;
    }

    internal static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }

    // 창 위쪽 가운데를 기준으로 놓는다
    internal static void PlaceTop(RectTransform rect, float top, float width, float height)
    {
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 1f);
        rect.pivot = new Vector2(0.5f, 1f);
        rect.sizeDelta = new Vector2(width, height);
        rect.anchoredPosition = new Vector2(0f, -top);
    }
}