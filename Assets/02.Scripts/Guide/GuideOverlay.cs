using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 따라 하기 안내 화면 (v1.4.2 6번). 화면을 어둡게 덮고 안내하는 곳만 밝게 남긴다. 어두운 곳은 눌리지 않는다.
/// 밝은 곳은 덮지 않아서 원래 버튼이 그대로 눌린다. (버튼 코드를 고치지 않는다)
/// 안내하던 곳이 사라지면(창이 닫힘, 시간이 지남) 안내도 끝나서, 화면이 막힌 채로 남지 않는다.
/// 씬과 프리팹을 고치지 않고 코드로 만든다. 모양은 신고 창(ReportPopup)의 도우미를 같이 쓴다.
/// </summary>
public class GuideOverlay : MonoBehaviour
{
    private const int SortingOrder = 147; // 내 정보(120), 규칙 안내(140), 플레이어 정보(145)보다 위, 업데이트와 신고(150), 로딩(200)보다 아래
    private const float Padding = 10f;    // 밝은 곳을 조금 넓게
    private const float Gap = 16f;        // 밝은 곳과 말풍선 사이, 화면 끝과의 사이
    private const float Border = 5f;
    private static readonly Vector2 WideBubble = new Vector2(660f, 190f);
    private static readonly Vector2 TallBubble = new Vector2(380f, 330f); // 밝은 곳이 위아래로 길 때 옆에 놓는다
    private static readonly Color DimColor = new Color(0f, 0f, 0f, 0.62f);

    private static GuideOverlay instance;

    public static bool IsOpen => instance != null && instance.gameObject.activeSelf;

    private Canvas canvas;
    private readonly RectTransform[] dims = new RectTransform[4];    // 위, 아래, 왼쪽, 오른쪽
    private readonly RectTransform[] borders = new RectTransform[4];
    private RectTransform cover;  // 밝은 곳을 누를 수 없는 단계에서 덮는 투명한 판
    private RectTransform bubble;
    private Image bubbleImage;
    private TMP_Text body;
    private Button nextButton, skipButton;
    private TMP_Text skipLabel;

    private List<GuideStep> steps;
    private int index;
    private Action onSkip;
    private float missing;

    /// <summary>안내를 차례로 보여 준다.</summary>
    /// <param name="skipText">그만두는 버튼의 글</param>
    /// <param name="shapeSource">바탕 모양을 빌려 올 그림</param>
    /// <param name="fontSource">글꼴을 빌려 올 글자</param>
    public static void Run(List<GuideStep> steps, string skipText, Action onSkip, Image shapeSource, TMP_Text fontSource)
    {
        ReportPopup.BorrowStyle(shapeSource, fontSource);
        if (instance == null) Create(); // 씬이 바뀌면 같이 없어지므로 다시 만든다
        instance.steps = steps;
        instance.onSkip = onSkip;
        Loc.Bind(instance.skipLabel, skipText);
        instance.gameObject.SetActive(true);
        instance.ShowStep(0);
    }

    private static void Create()
    {
        var go = new GameObject("Canvas_Guide", typeof(RectTransform));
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

        instance = go.AddComponent<GuideOverlay>();
        instance.canvas = canvas;
        instance.Build();
    }

    private void Build()
    {
        for (int i = 0; i < dims.Length; i++) dims[i] = NewPlate("Dim" + i, DimColor, true);
        cover = NewPlate("Cover", Color.clear, true);
        for (int i = 0; i < borders.Length; i++) borders[i] = NewPlate("Border" + i, UIPalette.Mint, false);

        bubble = ReportPopup.NewRect("Bubble", transform);
        bubble.anchorMin = bubble.anchorMax = bubble.pivot = Vector2.zero;
        bubbleImage = ReportPopup.AddShape(bubble, Color.white);

        body = ReportPopup.NewText("Body", bubble, 28f, UIPalette.Ink, TextAlignmentOptions.Center);
        ReportPopup.Stretch(body.rectTransform);
        body.rectTransform.offsetMin = new Vector2(24f, 84f);
        body.rectTransform.offsetMax = new Vector2(-24f, -16f);
        body.enableAutoSizing = true; // 영어가 길면 줄인다
        body.fontSizeMin = 16f;
        body.fontSizeMax = 28f;

        skipButton = ReportPopup.CreateButton(bubble, "SkipButton", "건너뛰기", UIPalette.Neutral, UIPalette.InkSub, 22f);
        PlaceButton(skipButton, 0f);
        skipLabel = skipButton.GetComponentInChildren<TMP_Text>(true);
        skipButton.onClick.AddListener(Skip);

        nextButton = ReportPopup.CreateButton(bubble, "NextButton", "다음", UIPalette.Mint, Color.white, 24f);
        PlaceButton(nextButton, 1f);
        nextButton.onClick.AddListener(() => ShowStep(index + 1));
    }

    // 말풍선 아래쪽의 왼쪽(0)이나 오른쪽(1)에 놓는다
    private static void PlaceButton(Button button, float side)
    {
        var rect = (RectTransform)button.transform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(side, 0f);
        rect.sizeDelta = new Vector2(150f, 52f);
        rect.anchoredPosition = new Vector2(side < 0.5f ? 20f : -20f, 18f);
    }

    private RectTransform NewPlate(string name, Color color, bool blocks)
    {
        var rect = ReportPopup.NewRect(name, transform);
        rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.zero;
        var image = rect.gameObject.AddComponent<Image>();
        image.color = color;
        image.raycastTarget = blocks;
        return rect;
    }

    // ───────────── 진행 ─────────────

    private void ShowStep(int next)
    {
        if (next >= steps.Count)
        {
            Close();
            return;
        }
        index = next;
        missing = 0f;
        Loc.Bind(body, steps[index].Text);
        nextButton.gameObject.SetActive(steps[index].Done == null);
        Layout();
    }

    private void Skip()
    {
        Action skip = onSkip;
        Close();
        skip?.Invoke();
    }

    private void Close() => gameObject.SetActive(false);

    // 버튼과 창이 움직이고 나서 자리를 맞추려고 LateUpdate에서 본다
    private void LateUpdate()
    {
        GuideStep step = steps[index];
        if (step.Done != null && step.Done())
        {
            ShowStep(index + 1);
            return;
        }
        Layout();
        if (missing > step.WaitSeconds) Close();
    }

    // ───────────── 자리 잡기 ─────────────

    private void Layout()
    {
        GuideStep step = steps[index];
        float scale = canvas.scaleFactor > 0f ? canvas.scaleFactor : 1f;
        var screen = new Vector2(Screen.width / scale, Screen.height / scale);

        RectTransform target = step.Target != null ? step.Target() : null;
        bool waiting = step.Target != null && (target == null || !target.gameObject.activeInHierarchy);
        missing = waiting ? missing + Time.unscaledDeltaTime : 0f;

        // 안내할 곳이 아직 없으면(방을 만드는 중) 아무것도 보이지 않고 기다린다. 그동안은 막지 않는다
        bool block = step.BlockOthers && !waiting;
        foreach (RectTransform dim in dims) dim.gameObject.SetActive(block);
        foreach (RectTransform border in borders) border.gameObject.SetActive(!waiting && target != null);
        cover.gameObject.SetActive(block && target != null && !step.Pressable);
        bubble.gameObject.SetActive(!waiting);
        if (waiting) return;

        Rect hole = target != null ? HoleOf(target, scale, screen) : new Rect(screen.x * 0.5f, screen.y * 0.5f, 0f, 0f);
        Place(dims[0], 0f, hole.yMax, screen.x, screen.y - hole.yMax);
        Place(dims[1], 0f, 0f, screen.x, hole.yMin);
        Place(dims[2], 0f, hole.yMin, hole.xMin, hole.height);
        Place(dims[3], hole.xMax, hole.yMin, screen.x - hole.xMax, hole.height);
        Place(cover, hole.xMin, hole.yMin, hole.width, hole.height);
        Place(borders[0], hole.xMin - Border, hole.yMax, hole.width + Border * 2f, Border);
        Place(borders[1], hole.xMin - Border, hole.yMin - Border, hole.width + Border * 2f, Border);
        Place(borders[2], hole.xMin - Border, hole.yMin, Border, hole.height);
        Place(borders[3], hole.xMax, hole.yMin, Border, hole.height);

        Rect spot = target != null ? BubbleSpot(hole, screen) : Centered(screen);
        Place(bubble, spot.x, spot.y, spot.width, spot.height);
        bubbleImage.raycastTarget = step.BlockOthers; // 보드에서 골라야 할 때는 말풍선 뒤의 칸도 눌리게
    }

    // 다른 캔버스에 있는 것의 자리를 이 캔버스의 자리로 바꾼다 (왼쪽 아래 기준)
    private static readonly Vector3[] corners = new Vector3[4];
    private static Rect HoleOf(RectTransform target, float scale, Vector2 screen)
    {
        Canvas owner = target.GetComponentInParent<Canvas>();
        if (owner != null) owner = owner.rootCanvas;
        Camera camera = owner == null || owner.renderMode == RenderMode.ScreenSpaceOverlay ? null : owner.worldCamera;

        target.GetWorldCorners(corners); // 0 왼쪽 아래, 2 오른쪽 위
        Vector2 min = RectTransformUtility.WorldToScreenPoint(camera, corners[0]) / scale;
        Vector2 max = RectTransformUtility.WorldToScreenPoint(camera, corners[2]) / scale;
        return Rect.MinMaxRect(
            Mathf.Clamp(min.x - Padding, 0f, screen.x), Mathf.Clamp(min.y - Padding, 0f, screen.y),
            Mathf.Clamp(max.x + Padding, 0f, screen.x), Mathf.Clamp(max.y + Padding, 0f, screen.y));
    }

    private static Rect Centered(Vector2 screen) =>
        new Rect((screen.x - WideBubble.x) * 0.5f, (screen.y - WideBubble.y) * 0.5f, WideBubble.x, WideBubble.y);

    /// <summary>말풍선 자리. 밝은 곳의 아래, 위, 오른쪽, 왼쪽 순서로 들어가는 곳에 놓는다. 어디에도 안 들어가면 화면 아래에 겹쳐 놓는다.</summary>
    public static Rect BubbleSpot(Rect hole, Vector2 screen)
    {
        float wideX = Mathf.Clamp(hole.center.x - WideBubble.x * 0.5f, Gap, screen.x - WideBubble.x - Gap);
        float tallY = Mathf.Clamp(hole.center.y - TallBubble.y * 0.5f, Gap, screen.y - TallBubble.y - Gap);

        if (hole.yMin >= WideBubble.y + Gap * 2f)
            return new Rect(wideX, hole.yMin - Gap - WideBubble.y, WideBubble.x, WideBubble.y);
        if (screen.y - hole.yMax >= WideBubble.y + Gap * 2f)
            return new Rect(wideX, hole.yMax + Gap, WideBubble.x, WideBubble.y);
        if (screen.x - hole.xMax >= TallBubble.x + Gap * 2f)
            return new Rect(hole.xMax + Gap, tallY, TallBubble.x, TallBubble.y);
        if (hole.xMin >= TallBubble.x + Gap * 2f)
            return new Rect(hole.xMin - Gap - TallBubble.x, tallY, TallBubble.x, TallBubble.y);
        return new Rect(wideX, Gap, WideBubble.x, WideBubble.y);
    }

    private static void Place(RectTransform rect, float x, float y, float width, float height)
    {
        rect.anchoredPosition = new Vector2(x, y);
        rect.sizeDelta = new Vector2(Mathf.Max(0f, width), Mathf.Max(0f, height));
    }
}