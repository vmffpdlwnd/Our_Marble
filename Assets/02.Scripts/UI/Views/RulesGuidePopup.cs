using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 규칙 안내 창 (v1.4.1 7번). 설정창의 "규칙 안내" 버튼이 연다. 타이틀, 로비, 게임이 같은 설정창이라 어디서든 볼 수 있다.
/// 씬과 프리팹을 고치지 않고 코드로 만든다. 만드는 방법과 모양은 신고 창(ReportPopup)의 것을 같이 쓴다.
/// 글은 줄마다 Loc.Bind로 묶어서, 창이 열려 있는 동안 언어를 바꿔도 따라 바뀐다.
/// 규칙 숫자(월급, 인수가 등)는 기획서 "게임 규칙"과 같아야 한다. 규칙을 바꾸면 이 파일의 글도 같이 고친다.
/// </summary>
public class RulesGuidePopup : MonoBehaviour
{
    private const int SortingOrder = 140; // 설정(125)보다 위, 구버전 안내(150)보다 아래
    private const float WindowWidth = 1120f;
    private const float WindowHeight = 820f;
    private const float TabWidth = 204f;
    private const float TabHeight = 56f;
    private const float TabGap = 12f;

    private static RulesGuidePopup instance;

    public static bool IsOpen => instance != null && instance.gameObject.activeSelf;

    private RectTransform content;
    private ScrollRect scroll;
    private Button[] tabButtons;
    private int selected = -1;

    /// <param name="shapeSource">바탕 모양을 빌려 올 그림</param>
    /// <param name="fontSource">글꼴을 빌려 올 글자</param>
    public static void Show(Image shapeSource, TMP_Text fontSource)
    {
        ReportPopup.BorrowStyle(shapeSource, fontSource);
        if (instance == null) Create(); // 씬이 바뀌면 같이 없어지므로 다시 만든다
        instance.gameObject.SetActive(true);
        instance.Select(0);
    }

    private static void Create()
    {
        var go = new GameObject("Canvas_RulesGuide", typeof(RectTransform));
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

        instance = go.AddComponent<RulesGuidePopup>();
        instance.Build();
    }

    private void Close() => gameObject.SetActive(false);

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
        Loc.Bind(title, "규칙 안내");

        BuildTabs(window);
        BuildScroll(window);

        Button close = ReportPopup.CreateButton(window, "CloseButton", "닫기", UIPalette.Mint, Color.white, 28f);
        var closeRect = (RectTransform)close.transform;
        closeRect.anchorMin = closeRect.anchorMax = new Vector2(0.5f, 0f);
        closeRect.pivot = new Vector2(0.5f, 0f);
        closeRect.sizeDelta = new Vector2(240f, 64f);
        closeRect.anchoredPosition = new Vector2(158f, 28f);
        close.onClick.AddListener(Close);

        // 따라 하기 안내를 처음부터 다시 (v1.4.2 6번)
        Button learn = ReportPopup.CreateButton(window, "LearnButton", "따라 하며 배우기", UIPalette.Neutral, UIPalette.Ink, 26f);
        var learnRect = (RectTransform)learn.transform;
        learnRect.anchorMin = learnRect.anchorMax = learnRect.pivot = new Vector2(0.5f, 0f);
        learnRect.sizeDelta = new Vector2(300f, 64f);
        learnRect.anchoredPosition = new Vector2(-128f, 28f);
        learn.onClick.AddListener(RestartGuide);
    }

    // 로비면 바로 시작하고, 타이틀이면 로비에 들어갈 때, 게임이면 다음 창부터 나온다. 이 창은 설정창에서 열리므로 설정창도 닫는다
    private void RestartGuide()
    {
        GuideProgress.Restart();
        Close();
        var settings = FindFirstObjectByType<SettingsView>();
        if (settings != null) settings.Close();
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

    // 글이 길어서 위아래로 밀어 보는 영역. 마우스 휠과 끌기로 움직인다
    private void BuildScroll(RectTransform window)
    {
        var root = ReportPopup.NewRect("Scroll", window);
        root.anchorMin = Vector2.zero;
        root.anchorMax = Vector2.one;
        root.offsetMin = new Vector2(40f, 112f);
        root.offsetMax = new Vector2(-40f, -168f);
        ReportPopup.AddShape(root, UIPalette.Neutral); // 바탕이 되는 둥근 칸. 끌기도 이 그림이 받는다

        var viewport = ReportPopup.NewRect("Viewport", root);
        viewport.anchorMin = Vector2.zero;
        viewport.anchorMax = Vector2.one;
        viewport.offsetMin = new Vector2(24f, 16f);
        viewport.offsetMax = new Vector2(-24f, -16f);
        viewport.gameObject.AddComponent<RectMask2D>();

        content = ReportPopup.NewRect("Content", viewport);
        content.anchorMin = new Vector2(0f, 1f);
        content.anchorMax = new Vector2(1f, 1f);
        content.pivot = new Vector2(0.5f, 1f);
        content.anchoredPosition = Vector2.zero;
        content.sizeDelta = Vector2.zero;

        var layout = content.gameObject.AddComponent<VerticalLayoutGroup>();
        layout.spacing = 10f;
        layout.padding = new RectOffset(8, 8, 4, 4);
        layout.childAlignment = TextAnchor.UpperLeft;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;

        var fitter = content.gameObject.AddComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        scroll = root.gameObject.AddComponent<ScrollRect>();
        scroll.viewport = viewport;
        scroll.content = content;
        scroll.horizontal = false;
        scroll.vertical = true;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 40f;
    }

    // ───────────── 탭 고르기와 글 채우기 ─────────────

    private void Select(int index)
    {
        selected = index;
        for (int i = 0; i < tabButtons.Length; i++)
        {
            bool on = i == selected;
            if (tabButtons[i].targetGraphic != null) tabButtons[i].targetGraphic.color = on ? UIPalette.Mint : UIPalette.Neutral;
            var label = tabButtons[i].GetComponentInChildren<TMP_Text>(true);
            if (label != null) label.color = on ? Color.white : UIPalette.Ink;
        }

        // 지운 글이 이번 프레임의 배치에 남지 않게, 먼저 끄고 지운다
        for (int i = content.childCount - 1; i >= 0; i--)
        {
            GameObject child = content.GetChild(i).gameObject;
            child.SetActive(false);
            Destroy(child);
        }

        bool first = true;
        foreach (Section section in Tabs[index])
        {
            if (!first) AddSpace(8f); // 묶음 사이를 조금 띄운다
            first = false;
            AddHeading(section.heading);
            foreach (string line in section.lines) AddLine(line);
        }

        LayoutRebuilder.ForceRebuildLayoutImmediate(content);
        content.anchoredPosition = Vector2.zero; // 탭을 바꾸면 맨 위부터 보인다
    }

    private void AddSpace(float height)
    {
        var space = ReportPopup.NewRect("Space", content);
        var element = space.gameObject.AddComponent<LayoutElement>();
        element.minHeight = height;
        element.preferredHeight = height;
    }

    private void AddHeading(string ko)
    {
        TMP_Text heading = ReportPopup.NewText("Heading", content, 32f, UIPalette.Ink, TextAlignmentOptions.Left);
        heading.fontStyle = FontStyles.Bold;
        Loc.Bind(heading, ko);
    }

    // 앞에 점을 붙인 한 줄. 점과 글을 따로 두어서 글이 두 줄이 되어도 점 아래로 들어가지 않는다
    private void AddLine(string ko)
    {
        var row = ReportPopup.NewRect("Line", content);
        var layout = row.gameObject.AddComponent<HorizontalLayoutGroup>();
        layout.spacing = 10f;
        layout.padding = new RectOffset(14, 0, 0, 0);
        layout.childAlignment = TextAnchor.UpperLeft;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = false;

        TMP_Text bullet = ReportPopup.NewText("Bullet", row, 26f, UIPalette.InkSub, TextAlignmentOptions.TopLeft);
        bullet.text = "•";
        var bulletElement = bullet.gameObject.AddComponent<LayoutElement>();
        bulletElement.minWidth = 16f;
        bulletElement.preferredWidth = 16f;
        bulletElement.flexibleWidth = 0f;

        TMP_Text body = ReportPopup.NewText("Text", row, 26f, UIPalette.Ink, TextAlignmentOptions.TopLeft);
        var bodyElement = body.gameObject.AddComponent<LayoutElement>();
        bodyElement.minWidth = 0f;
        bodyElement.flexibleWidth = 1f;
        Loc.Bind(body, ko);
    }

    // ───────────── 안내 글 ─────────────
    // 기획서 "6. 게임 규칙"을 플레이어가 읽기 쉽게 줄인 것이다. 번역표(en.txt)의 키는 아래 글과 한 글자도 다르면 안 된다.

    private readonly struct Section
    {
        public readonly string heading;
        public readonly string[] lines;

        public Section(string heading, params string[] lines)
        {
            this.heading = heading;
            this.lines = lines;
        }
    }

    private static readonly string[] TabTitles =
    {
        "기본", "땅과 돈", "특수 칸", "황금열쇠", "도움 장치",
    };

    private static readonly Section[][] Tabs =
    {
        // 기본
        new[]
        {
            new Section("게임 목표",
                "2~4명이 번갈아 주사위를 굴려 보드를 돌며 땅을 사고, 다른 사람에게서 통행료를 받아요.",
                "끝까지 살아남거나, 정해진 라운드가 끝났을 때 총자산이 가장 많으면 이겨요.",
                "총자산은 현금과 가진 땅의 투자금을 더한 값이에요. 같으면 현금이 많은 사람이 앞서요."),
            new Section("내 차례",
                "주사위를 굴려 이동하고, 도착한 칸에서 일이 벌어져요. 땅 구매, 건설, 인수 같은 선택은 제한 시간 안에 해야 해요.",
                "더블이 나오면 한 번 더 굴려요. 3번 연속 더블이면 이동하지 못하고 무인도로 가요."),
            new Section("게임이 끝나는 때",
                "한 명만 남거나, 다음 라운드가 최대 라운드를 넘으면 끝나요.",
                "방장은 대기방에서 인원, 봇 수, 초기 자금, 최대 라운드, 월급을 바꿀 수 있어요."),
        },
        // 땅과 돈
        new[]
        {
            new Section("땅 사기와 짓기",
                "주인 없는 땅에 도착하면 땅값을 내고 살 수 있어요.",
                "내 땅에 도착하면 땅, 별장, 빌딩, 호텔 순서로 한 단계씩 지을 수 있어요. 건설비는 올라가는 한 단계의 비용만 내요.",
                "관광지는 건설할 수 없고 땅 기준 통행료를 받아요.",
                "같은 줄의 관광지를 가진 사람은, 그 줄에 있는 자기 땅의 통행료를 1.5배로 받아요."),
            new Section("통행료와 인수",
                "남의 땅에 도착하면 주인에게 통행료를 내요. 지은 단계가 높을수록 비싸요.",
                "통행료를 내고도 현금이 인수가 이상이면 그 땅을 인수할 수 있어요. 건물은 그대로 남아요.",
                "투자금은 땅값에 지금 단계까지 지은 건물 비용을 더한 값이에요. 인수가는 투자금의 200%예요."),
            new Section("돈이 모자랄 때",
                "현금이 통행료보다 적으면 땅을 팔아서 메워요. 매각가는 투자금의 50%예요.",
                "땅을 전부 팔아도 모자라면 파산해요. 재산은 땅 주인에게 넘어가고, 땅은 주인 없는 땅으로 돌아가요.",
                "내 차례에는 상단바의 파산 신청 버튼으로 스스로 파산할 수도 있어요. 이때 재산은 은행으로 가요.",
                "파산한 사람은 게임이 끝날 때까지 지켜볼 수 있어요."),
        },
        // 특수 칸
        new[]
        {
            new Section("출발과 월급",
                "출발 칸을 지나가거나 도착하면 월급을 받아요. 세계여행으로 이동하다 지나가도 받아요.",
                "무인도로 가거나 뒤로 가는 카드로 움직일 때는 월급을 받지 못해요."),
            new Section("무인도",
                "도착하면 3턴 동안 영업정지예요. 그 사이 더블이 나오면 풀려나고, 그 더블만큼 이동해요.",
                "더블이 아니면 이동하지 못하고 남은 턴이 하나씩 줄어요.",
                "탈출권이 있으면 바로 빠져나올 수 있어요.",
                "프랜차이즈 거리에서는 영업정지라고 나와요."),
            new Section("세계여행",
                "도착하면 다음 차례에 가고 싶은 칸을 골라 이동해요. 세계여행 칸은 고를 수 없어요.",
                "세계여행으로 도착한 뒤에는 더블이 나와도 차례가 넘어가요.",
                "프랜차이즈 거리에서는 배달 출장이라고 나와요."),
            new Section("세금과 기부금",
                "세무조사 칸에 도착하면 세금 100,000원을 내요. 현금이 모자라면 가진 만큼만 내요.",
                "낸 세금은 적립금으로 쌓이고, 기부금 수령 칸에 도착한 사람이 쌓인 돈을 전부 받아요.",
                "기부금 납부 칸에 도착하면 기부금을 내요."),
        },
        // 황금열쇠
        new[]
        {
            new Section("황금열쇠 칸",
                "도착하면 카드를 한 장 뽑아요. 카드는 매번 전체에서 무작위로 나와요."),
            new Section("바로 쓰이는 카드",
                "돈을 받거나 내고, 칸을 이동하고, 무인도로 가기도 해요.",
                "다른 사람 모두와 돈을 주고받거나, 내 건물 수만큼 수리비를 내기도 해요.",
                "무작위 상대와 위치를 바꾸거나, 내 땅 하나의 다음 통행료를 2배로 만드는 카드도 있어요."),
            new Section("들고 있다 쓰는 카드",
                "프리패스: 통행료를 면제받아요.",
                "반값 쿠폰: 통행료를 반값만 내요.",
                "구조 헬기: 무인도에서 탈출해요.",
                "경영권 방어: 내 땅을 인수당하지 않아요.",
                "공사 할인권: 건설비를 50% 깎아 줘요.",
                "성과급: 월급을 2배로 받아요. 자동으로 쓰여요.",
                "같은 카드를 이미 들고 있으면 새로 뽑은 카드는 버려져요."),
        },
        // 도움 장치
        new[]
        {
            new Section("순위 보정",
                "1등과 꼴찌의 격차가 크게 벌어지면, 판이 한쪽으로 기울지 않게 도와줘요.",
                "1등은 주사위와 황금열쇠에서 불리해지고, 꼴찌는 유리해져요.",
                "봇이 사람보다 앞서 있으면 봇의 판단이 약해져요."),
            new Section("뉴비 옵션",
                "설정창에서 켜면 황금열쇠에서 무인도가 빠지고 더블이 더 잘 나와요. 3번 연속 더블이어도 무인도에 가지 않아요.",
                "대신 땅 매각과 세계여행 목적지는 자동으로 정해져요.",
                "뉴비 옵션을 켜고 이겨도 승리로 세요."),
            new Section("제한 시간과 자리 비움",
                "내 차례에는 1분 안에 선택해야 해요. 시간이 지나면 대신 진행하고 자리 비움으로 표시돼요.",
                "자리 비움 중에는 8초만 기다려요. 직접 선택하거나 다시 접속하면 풀려요.",
                "상단바의 자리 비움 버튼을 누르면 바로 자리 비움이 돼요. 다시 누르면 돌아와요.",
                "연결이 끊긴 사람은 바로 자리 비움으로 표시되고, 다시 접속하면 이어서 할 수 있어요."),
        },
    };
}