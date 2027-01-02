using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 로비 위쪽의 공지 띠 (v1.4.1 6번). 공지는 PlayFab Title Data의 GameLive에서 받는다. (GameLiveRules)
/// 닫으면 같은 번호의 공지는 다시 뜨지 않는다. 번호가 바뀌면 다시 뜬다.
/// 씬과 프리팹을 고치지 않고 코드로 만든다. 만드는 방법과 모양은 신고 창(ReportPopup)의 것을 같이 쓴다.
/// 창이 아니라 띠라서 뒤의 화면을 가리지 않고 누를 수 있게 둔다. (닫기 버튼만 눌린다)
/// </summary>
public class NoticeBanner : MonoBehaviour
{
    private const int SortingOrder = 60;          // 로비 화면 위, 설정(125)과 팝업보다 아래
    private const float Height = 56f;
    private const string ClosedKey = "GameLive.ClosedNotice"; // 마지막으로 닫은 공지 번호

    private static NoticeBanner instance;

    private TMP_Text label;
    private int shownId;
    private string shownText;

    /// <summary>
    /// 매 프레임 불러도 된다. 보일 공지가 있고 닫지 않았으면 띄우고, 아니면 숨긴다.
    /// </summary>
    /// <param name="allowed">지금 띠를 보여도 되는 상태인지 (로비 목록 화면일 때)</param>
    /// <param name="shapeSource">바탕 모양을 빌려 올 그림</param>
    /// <param name="fontSource">글꼴을 빌려 올 글자</param>
    public static void Poll(bool allowed, Image shapeSource, TMP_Text fontSource)
    {
        PhotonConnection photon = PhotonConnection.Instance;
        GameLiveData live = photon != null ? photon.Live : null;
        bool show = allowed && live != null && live.HasNotice && PlayerPrefs.GetInt(ClosedKey, 0) != live.NoticeId;

        if (!show)
        {
            if (instance != null && instance.gameObject.activeSelf) instance.gameObject.SetActive(false);
            return;
        }

        if (instance == null)
        {
            ReportPopup.BorrowStyle(shapeSource, fontSource);
            Create(); // 씬이 바뀌면 같이 없어지므로 다시 만든다
        }
        if (!instance.gameObject.activeSelf) instance.gameObject.SetActive(true);
        instance.Refresh(live);
    }

    private static void Create()
    {
        var go = new GameObject("Canvas_Notice", typeof(RectTransform));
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

        instance = go.AddComponent<NoticeBanner>();
        instance.Build();
    }

    private void Build()
    {
        var bar = ReportPopup.NewRect("Bar", transform);
        bar.anchorMin = new Vector2(0f, 1f);
        bar.anchorMax = new Vector2(1f, 1f);
        bar.pivot = new Vector2(0.5f, 1f);
        bar.sizeDelta = new Vector2(0f, Height);
        bar.anchoredPosition = Vector2.zero;
        Image background = bar.gameObject.AddComponent<Image>();
        background.color = new Color(UIPalette.Ink.r, UIPalette.Ink.g, UIPalette.Ink.b, 0.92f);
        background.raycastTarget = false; // 띠 자리는 뒤의 화면이 눌리게 둔다

        label = ReportPopup.NewText("Message", bar, 26f, Color.white, TextAlignmentOptions.MidlineLeft);
        label.textWrappingMode = TextWrappingModes.NoWrap; // 한 줄로 두고 길면 말줄임표
        label.overflowMode = TextOverflowModes.Ellipsis;
        label.rectTransform.anchorMin = Vector2.zero;
        label.rectTransform.anchorMax = Vector2.one;
        label.rectTransform.offsetMin = new Vector2(32f, 0f);
        label.rectTransform.offsetMax = new Vector2(-(Height + 16f), 0f); // 닫기 버튼 자리

        Button close = ReportPopup.CreateButton(bar, "CloseButton", "×", UIPalette.Neutral, UIPalette.Ink, 30f);
        var closeRect = (RectTransform)close.transform;
        closeRect.anchorMin = closeRect.anchorMax = new Vector2(1f, 0.5f);
        closeRect.pivot = new Vector2(1f, 0.5f);
        closeRect.sizeDelta = new Vector2(Height - 16f, Height - 16f);
        closeRect.anchoredPosition = new Vector2(-12f, 0f);
        close.onClick.AddListener(Close);
    }

    // 글이나 언어가 바뀐 때만 글자를 바꾼다
    private void Refresh(GameLiveData live)
    {
        string text = live.NoticeText(Loc.Language == GameLanguage.English);
        if (live.NoticeId == shownId && text == shownText) return;

        shownId = live.NoticeId;
        shownText = text;
        label.text = text;
    }

    private void Close()
    {
        PlayerPrefs.SetInt(ClosedKey, shownId);
        PlayerPrefs.Save();
        gameObject.SetActive(false);
    }
}