using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 안드로이드 화면 맞춤 (v1.4.3 1번). 두 가지를 한다.
///
/// 1. 16:9가 아닌 화면에서 UI가 잘리지 않게 모든 CanvasScaler를 Expand로 바꾼다. 화면은 1920x1080으로 만들었는데,
///    가로와 세로를 반씩 맞추면(Match 0.5) 긴 폰에서는 세로가 1080보다 작아져 아래 버튼이 잘린다.
///    Expand는 어느 쪽도 1920x1080보다 작아지지 않는다.
///
/// 2. 노치와 카메라 구멍에 UI가 가리지 않게 한다.
/// Android 15부터는 "Render outside safe area"를 꺼도 화면이 노치까지 그려져서 코드로 맞춘다.
///
/// 씬과 프리팹을 고치지 않도록, 모든 화면 캔버스를 위에서부터 내려가며 본다.
///   화면 전체를 덮는 것(배경, 어두운 가림막, 묶음 오브젝트)   그대로 두고 그 자식을 본다. 노치 자리까지 덮여야 한다
///   그 밖의 것(버튼, 창, 카드)                                앵커를 안전한 영역 안으로 옮기고 더 내려가지 않는다
/// 노치가 없는 기기에서는 아무것도 바꾸지 않는다.
/// </summary>
public class SafeAreaFitter : MonoBehaviour
{
#if UNITY_ANDROID
    private const float RefreshInterval = 0.2f; // 코드로 새로 만든 캔버스를 찾는 간격 (초)
    private const float Same = 0.0001f;

    // 안내의 가림막은 가리키는 곳의 화면 좌표로 놓아서, 옮기면 구멍이 어긋난다
    private const string GuideCanvas = "Canvas_Guide";

    private struct Anchors
    {
        public Vector2 min, max;               // 만든 사람이 정한 값
        public Vector2 appliedMin, appliedMax; // 여기서 써 넣은 값
    }

    private readonly Dictionary<RectTransform, Anchors> moved = new Dictionary<RectTransform, Anchors>();
    private readonly List<Canvas> canvases = new List<Canvas>();
    private float refreshAt;

    private void OnEnable() => SceneManager.sceneLoaded += OnSceneLoaded;
    private void OnDisable() => SceneManager.sceneLoaded -= OnSceneLoaded;

    // 새 씬의 캔버스는 간격을 기다리지 않고 바로 맞춘다
    private void OnSceneLoaded(Scene scene, LoadSceneMode mode) => refreshAt = 0f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Create()
    {
        var go = new GameObject("SafeAreaFitter");
        DontDestroyOnLoad(go);
        go.AddComponent<SafeAreaFitter>();
    }

    private void LateUpdate()
    {
        if (Time.unscaledTime >= refreshAt) Refresh();

        Rect safe = Screen.safeArea;
        var min = new Vector2(safe.xMin / Screen.width, safe.yMin / Screen.height);
        var max = new Vector2(safe.xMax / Screen.width, safe.yMax / Screen.height);

        // 노치가 없고 옮겨 둔 것도 없으면 할 일이 없다
        if (moved.Count == 0 && Near(min, Vector2.zero) && Near(max, Vector2.one)) return;

        foreach (Canvas canvas in canvases)
            if (canvas != null) FitChildren(canvas.transform, min, max);
    }

    private void Refresh()
    {
        refreshAt = Time.unscaledTime + RefreshInterval;

        canvases.Clear();
        foreach (Canvas canvas in FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            Transform parent = canvas.transform.parent;
            bool root = parent == null || parent.GetComponentInParent<Canvas>(true) == null;
            if (!root || canvas.renderMode == RenderMode.WorldSpace) continue;

            var scaler = canvas.GetComponent<CanvasScaler>();
            if (scaler != null) scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            if (canvas.name != GuideCanvas) canvases.Add(canvas);
        }

        // 씬이 바뀌며 없어진 것은 버린다
        var gone = new List<RectTransform>();
        foreach (RectTransform rect in moved.Keys)
            if (rect == null) gone.Add(rect);
        foreach (RectTransform rect in gone) moved.Remove(rect);
    }

    private void FitChildren(Transform parent, Vector2 safeMin, Vector2 safeMax)
    {
        for (int i = 0; i < parent.childCount; i++)
        {
            var rect = parent.GetChild(i) as RectTransform;
            if (rect == null) continue;
            // 비율을 맞춰 화면을 채우는 그림(타이틀 배경)은 AspectRatioFitter가 앵커를 정한다. 건드리면 서로 덮어쓴다
            if (rect.GetComponent<AspectRatioFitter>() != null) continue;

            if (!moved.ContainsKey(rect) && CoversScreen(rect)) FitChildren(rect, safeMin, safeMax);
            else Fit(rect, safeMin, safeMax);
        }
    }

    // 자동 배치(LayoutGroup)나 스크롤, 마스크는 자식을 따로 옮길 수 없어서 덩어리째 옮긴다
    private static bool CoversScreen(RectTransform rect) =>
        Near(rect.anchorMin, Vector2.zero) && Near(rect.anchorMax, Vector2.one)
        && Near(rect.offsetMin, Vector2.zero) && Near(rect.offsetMax, Vector2.zero)
        && rect.GetComponent<LayoutGroup>() == null
        && rect.GetComponent<ScrollRect>() == null
        && rect.GetComponent<RectMask2D>() == null;

    private void Fit(RectTransform rect, Vector2 safeMin, Vector2 safeMax)
    {
        // 처음 보거나, 다른 코드가 앵커를 새로 정했으면 그 값을 원래 값으로 삼는다
        if (!moved.TryGetValue(rect, out Anchors anchors)
            || !Near(rect.anchorMin, anchors.appliedMin) || !Near(rect.anchorMax, anchors.appliedMax))
        {
            anchors.min = rect.anchorMin;
            anchors.max = rect.anchorMax;
        }

        Vector2 size = safeMax - safeMin;
        anchors.appliedMin = safeMin + Vector2.Scale(anchors.min, size);
        anchors.appliedMax = safeMin + Vector2.Scale(anchors.max, size);
        moved[rect] = anchors;

        // 같은 값을 다시 쓰면 캔버스를 매번 다시 만들어서, 다를 때만 쓴다
        if (!Near(rect.anchorMin, anchors.appliedMin)) rect.anchorMin = anchors.appliedMin;
        if (!Near(rect.anchorMax, anchors.appliedMax)) rect.anchorMax = anchors.appliedMax;
    }

    private static bool Near(Vector2 a, Vector2 b) => (a - b).sqrMagnitude < Same * Same;
#endif
}