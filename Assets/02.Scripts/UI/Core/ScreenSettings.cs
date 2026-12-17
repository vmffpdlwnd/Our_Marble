using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 화면 설정과 게임 종료 (v1.4.1 5번). Windows에서만 쓴다. 웹은 화면 크기를 브라우저가 정한다.
///
///   해상도, 전체 화면   Unity가 그 PC에 스스로 저장해서 다음 실행에도 남는다. 여기서는 따로 저장하지 않는다.
///   UI 크기             PlayerPrefs에 저장하고, 모든 CanvasScaler의 기준 해상도를 나눠서 맞춘다.
///                       설정창은 처음 열기 전에는 꺼져 있어서, 화면 설정은 설정창이 아니라 여기서 적용한다.
///
/// 씬에 있는 캔버스는 씬이 열릴 때 맞추고, 코드로 만드는 캔버스는 만드는 곳에서 Apply를 부른다.
/// </summary>
public static class ScreenSettings
{
#if UNITY_STANDALONE
    public static bool Supported => true;
#else
    public static bool Supported => false;
#endif

    private const string ScaleKey = "Settings.UiScale";
    private static readonly Vector2 BaseResolution = new Vector2(1920f, 1080f); // 모든 화면을 이 크기로 만들었다

    public static float UiScale =>
        Supported ? ScreenRules.ScaleSteps[ScreenRules.ScaleIndex(PlayerPrefs.GetFloat(ScaleKey, 1f))] : 1f;

    public static void SetUiScale(float scale)
    {
        PlayerPrefs.SetFloat(ScaleKey, scale);
        PlayerPrefs.Save();
        ApplyAll();
    }

    public static void SetScreen(int width, int height, bool fullscreen) =>
        Screen.SetResolution(width, height, fullscreen ? FullScreenMode.FullScreenWindow : FullScreenMode.Windowed);

    public static void Apply(CanvasScaler scaler)
    {
        if (scaler == null || scaler.uiScaleMode != CanvasScaler.ScaleMode.ScaleWithScreenSize) return;
        scaler.referenceResolution = BaseResolution / UiScale; // 기준이 작아질수록 화면의 것이 커진다
    }

    public static void Quit()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false; // 에디터에서는 Application.Quit이 아무 일도 하지 않는다
#else
        Application.Quit();
#endif
    }

    private static void ApplyAll()
    {
        foreach (CanvasScaler scaler in Object.FindObjectsByType<CanvasScaler>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            Apply(scaler);
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Start()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => ApplyAll();
}