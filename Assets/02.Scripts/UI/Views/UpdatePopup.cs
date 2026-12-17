using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 구버전 안내 창 (v1.4.0 7번). "받으러 가기"를 누르면 업데이트를 받는 페이지를 연다. (주소는 AppLinks)
/// 씬과 프리팹을 고치지 않고 코드로 만든다. 만드는 방법과 모양은 신고 창(ReportPopup)의 것을 같이 쓴다.
/// </summary>
public class UpdatePopup : MonoBehaviour
{
    private const int SortingOrder = 150; // 대기방(100)과 설정(125)보다 위, 토스트(300)보다 아래

    private static UpdatePopup instance;

    private Button getButton;
    private string url;

    /// <param name="shapeSource">바탕 모양을 빌려 올 그림</param>
    /// <param name="fontSource">글꼴을 빌려 올 글자</param>
    public static void Show(Image shapeSource, TMP_Text fontSource)
    {
        ReportPopup.BorrowStyle(shapeSource, fontSource);
        if (instance == null) Create(); // 씬이 바뀌면 같이 없어지므로 다시 만든다
        instance.gameObject.SetActive(true);
        instance.LoadUrl();
    }

    // 주소를 읽기 전이나 읽지 못했을 때는 "받으러 가기"를 누를 수 없다
    private async void LoadUrl()
    {
        getButton.interactable = !string.IsNullOrEmpty(url);
        string loaded = await AppLinks.LoadUpdateUrlAsync();
        if (this == null) return; // 그사이에 씬이 바뀌었다

        url = loaded;
        getButton.interactable = !string.IsNullOrEmpty(url);
    }

    private static void Create()
    {
        var go = new GameObject("Canvas_Update", typeof(RectTransform));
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

        instance = go.AddComponent<UpdatePopup>();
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
        Loc.Bind(title, "업데이트가 필요해요");

        TMP_Text message = ReportPopup.NewText("Message", window, 26f, UIPalette.Ink, TextAlignmentOptions.Center);
        ReportPopup.PlaceTop(message.rectTransform, 104f, 640f, 72f);
        Loc.Bind(message, "새 버전이 나왔어요. 업데이트 전에는 혼자 하기만 할 수 있어요");

        // itch.io 앱의 자동 업데이트는 내려받는 Windows판에만 해당한다
        if (Application.platform != RuntimePlatform.WebGLPlayer)
        {
            TMP_Text hint = ReportPopup.NewText("Hint", window, 22f, UIPalette.InkSub, TextAlignmentOptions.Center);
            ReportPopup.PlaceTop(hint.rectTransform, 192f, 640f, 64f);
            Loc.Bind(hint, "itch.io 앱으로 설치하면 다음부터 자동으로 업데이트돼요");
        }

        Button close = ReportPopup.CreateButton(window, "CloseButton", "닫기", UIPalette.Neutral, UIPalette.Ink, 28f);
        ReportPopup.PlaceTop((RectTransform)close.transform, 288f, 300f, 72f);
        ((RectTransform)close.transform).anchoredPosition += new Vector2(-160f, 0f);
        close.onClick.AddListener(() => gameObject.SetActive(false));

        getButton = ReportPopup.CreateButton(window, "GetButton", "받으러 가기", UIPalette.Mint, Color.white, 28f);
        ReportPopup.PlaceTop((RectTransform)getButton.transform, 288f, 300f, 72f);
        ((RectTransform)getButton.transform).anchoredPosition += new Vector2(160f, 0f);
        getButton.onClick.AddListener(() => AppLinks.Open(url));
    }
}