using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 이메일 연결 안내 창 (v1.4.1 3번). 띄울 때는 EmailNoticeRules가 정하고, 로비(LobbyManager)가 띄운다.
/// 씬과 프리팹을 고치지 않고 코드로 만든다. 만드는 방법과 모양은 신고 창(ReportPopup)의 것을 같이 쓴다.
/// </summary>
public class EmailNoticePopup : MonoBehaviour
{
    private const int SortingOrder = 140; // 설정(125)보다 위, 구버전 안내(150)보다 아래

    private static EmailNoticePopup instance;

    private Action onConnect;

    /// <param name="shapeSource">바탕 모양을 빌려 올 그림</param>
    /// <param name="fontSource">글꼴을 빌려 올 글자</param>
    /// <param name="connect">"이메일 연결"을 눌렀을 때 할 일</param>
    public static void Show(Image shapeSource, TMP_Text fontSource, Action connect)
    {
        ReportPopup.BorrowStyle(shapeSource, fontSource);
        if (instance == null) Create(); // 씬이 바뀌면 같이 없어지므로 다시 만든다
        instance.onConnect = connect;
        instance.gameObject.SetActive(true);
    }

    private static void Create()
    {
        var go = new GameObject("Canvas_EmailNotice", typeof(RectTransform));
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

        instance = go.AddComponent<EmailNoticePopup>();
        instance.Build();
    }

    private void Build()
    {
        var dim = ReportPopup.NewRect("Dim", transform);
        ReportPopup.Stretch(dim);
        dim.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.5f);

        var window = ReportPopup.NewRect("Window", transform);
        window.sizeDelta = new Vector2(720f, 400f);
        ReportPopup.AddShape(window, Color.white);

        TMP_Text title = ReportPopup.NewText("Title", window, 36f, UIPalette.Ink, TextAlignmentOptions.Center);
        ReportPopup.PlaceTop(title.rectTransform, 32f, 640f, 48f);
        Loc.Bind(title, "이메일을 연결해 주세요");

        TMP_Text message = ReportPopup.NewText("Message", window, 26f, UIPalette.Ink, TextAlignmentOptions.Center);
        ReportPopup.PlaceTop(message.rectTransform, 104f, 640f, 80f);
        Loc.Bind(message, "스토어판으로 옮길 때 전적을 지키려면 이메일을 연결해 주세요");

        TMP_Text hint = ReportPopup.NewText("Hint", window, 22f, UIPalette.InkSub, TextAlignmentOptions.Center);
        ReportPopup.PlaceTop(hint.rectTransform, 196f, 640f, 64f);
        Loc.Bind(hint, "지금 닉네임과 전적은 그대로 이어져요");

        AddButton(window, "NeverButton", "다시 보지 않기", UIPalette.Neutral, UIPalette.Ink, -220f, () =>
        {
            EmailNoticeRules.TurnOff();
            gameObject.SetActive(false);
        });
        AddButton(window, "LaterButton", "나중에", UIPalette.Neutral, UIPalette.Ink, 0f, () => gameObject.SetActive(false));
        AddButton(window, "ConnectButton", "이메일 연결", UIPalette.Mint, Color.white, 220f, () =>
        {
            gameObject.SetActive(false);
            onConnect?.Invoke();
        });
    }

    private static void AddButton(Transform window, string name, string label, Color background, Color textColor, float x, Action onClick)
    {
        Button button = ReportPopup.CreateButton(window, name, label, background, textColor, 28f);
        var rect = (RectTransform)button.transform;
        ReportPopup.PlaceTop(rect, 288f, 204f, 72f);
        rect.anchoredPosition += new Vector2(x, 0f);
        button.onClick.AddListener(() => onClick());
    }
}