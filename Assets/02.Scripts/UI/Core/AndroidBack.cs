using UnityEngine;

/// <summary>
/// 안드로이드의 뒤로 가기 (v1.4.3 1번). Unity는 뒤로 가기를 Esc 키로 알려 준다.
/// 위에 뜬 창부터 닫고, 게임 중이면 나가기를 묻고, 닫을 것이 없으면 두 번 눌러야 앱을 끈다.
///
/// Esc를 LobbyManager와 AccountCards도 읽어서, 한 번 누른 것으로 두 가지가 같이 닫히지 않게
/// 처리한 쪽이 Use를 부르고 나머지는 Pressed로 확인한다. Windows와 웹에서는 아래의 컴포넌트가 생기지 않아 전과 같다.
///
/// 처리 순서: 이 컴포넌트의 Update(위에 뜬 창) → 각 화면의 Update → 이 컴포넌트의 LateUpdate(아무도 안 썼으면 종료).
/// </summary>
[DefaultExecutionOrder(-100)]
public class AndroidBack : MonoBehaviour
{
    private static int usedFrame = -1;

    /// <summary>이번 프레임에 뒤로 가기(Esc)를 눌렀고 아직 아무도 쓰지 않았으면 true.</summary>
    public static bool Pressed => Input.GetKeyDown(KeyCode.Escape) && usedFrame != Time.frameCount;

    public static void Use() => usedFrame = Time.frameCount;

#if UNITY_ANDROID
    private const float QuitWindow = 2.5f; // 이 시간 안에 한 번 더 누르면 끈다 (초). 토스트가 떠 있는 동안이다

    // 코드로 만든 창들의 캔버스 이름. 위에 그려지는 것부터 적는다. 닫기는 모두 SetActive(false)라 여기서 바로 끈다.
    // 캔버스 이름을 바꾸면 여기도 고친다. 내 정보 창은 LobbyManager가 닫는다.
    private static readonly string[] PopupCanvases =
    {
        "Canvas_Report", "Canvas_Update", "Canvas_PlayerInfo", "Canvas_EmailNotice", "Canvas_RulesGuide", "Canvas_Voice"
    };

    private float quitUntil;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Create()
    {
        var go = new GameObject("AndroidBack");
        DontDestroyOnLoad(go);
        go.AddComponent<AndroidBack>();
    }

    private void Update()
    {
        if (!Pressed) return;

        if (GuideOverlay.IsOpen) { Use(); return; } // 따라 하기 안내 중에는 안내하는 버튼으로만 넘어간다

        foreach (string name in PopupCanvases)
        {
            GameObject popup = GameObject.Find(name); // 켜져 있는 것만 찾아진다
            if (popup == null) continue;
            popup.SetActive(false);
            Use();
            return;
        }

        SettingsView settings = FindAnyObjectByType<SettingsView>(); // 켜져 있는 것만 찾아진다
        if (settings != null && settings.IsOpen)
        {
            settings.Close();
            Use();
            return;
        }

        UIManager game = FindAnyObjectByType<UIManager>();
        if (game != null)
        {
            game.OnBackPressed();
            Use();
        }
    }

    private void LateUpdate()
    {
        if (!Pressed) return;
        Use();

        if (Time.unscaledTime < quitUntil)
        {
            ScreenSettings.Quit();
            return;
        }

        quitUntil = Time.unscaledTime + QuitWindow;
        ToastView toast = FindAnyObjectByType<ToastView>(FindObjectsInactive.Include);
        if (toast != null) toast.Show("한 번 더 누르면 종료돼요");
    }
#endif
}