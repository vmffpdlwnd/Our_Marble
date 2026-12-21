using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 타이틀 화면 매니저. 닉네임을 입력하고 시작하면 LocalPlayer에 저장하고 로비로 간다.
/// 기존 로그인 씬(UI_LoginScene)의 가입 카드(SignupCard)를 닉네임 입력 카드로 다시 쓴다. (이메일·비밀번호 칸은 숨긴다)
/// 씬의 "UI" 루트를 찾아 이름으로 연결한다.
/// </summary>
public class TitleManager : MonoBehaviour
{
    // 지금은 호스트가 나 혼자인 싱글 모드라서 내 playerId를 고정한다. Photon을 붙일 때 접속한 플레이어 번호로 바꾼다.
    private const long LocalHostPlayerId = 1;

    /// <summary>이 기기에 저장한 닉네임. 로비의 내 정보 창(v1.4.1 9번)과 계정 카드(AccountCards)도 같은 키를 쓴다.</summary>
    public const string SavedNicknameKey = "Title.SavedNickname";

    [Header("연결")]
    [SerializeField] private Transform uiRoot;

    private TMP_InputField nicknameInput;
    private TMP_Text brandText; // 카드 제목. 처음이면 "닉네임 입력", 닉네임이 있으면 인사
    private Button startButton;
    private ToastView toast;
    private Button settingsButton;
    private SettingsView settingsView;

    private bool starting;

    private void Reset()
    {
        var ui = GameObject.Find("UI");
        if (ui != null) uiRoot = ui.transform;
    }

    private void Awake()
    {
        if (uiRoot == null) Reset();
        if (uiRoot == null) { Debug.LogError("[Title] 'UI' 루트를 찾을 수 없습니다.", this); enabled = false; return; }

        if (!Bind()) { enabled = false; return; }
        WireEvents();

        // 지난번에 쓴 닉네임을 채워 둔다. 닉네임이 있으면 칸을 숨기고 "시작"만 둔다
        nicknameInput.SetTextWithoutNotify(PlayerPrefs.GetString(SavedNicknameKey, ""));
        RefreshNicknameMode();
    }

    private void Start()
    {
        nicknameInput.ActivateInputField();

        // 로비에서 돌아온 경우처럼, 이전 화면이 남긴 안내가 있으면 띄운다
        string notice = SceneFlow.ConsumeLoginNotice();
        if (!string.IsNullOrEmpty(notice)) ShowToast(notice);
    }

    private static Transform Find(Transform root, string path)
    {
        var t = root.Find(path);
        if (t == null) Debug.LogWarning($"[Title] '{root.name}/{path}' 없음");
        return t;
    }

    private bool Bind()
    {
        var canvas = Find(uiRoot, "Canvas_Login");
        if (canvas == null) return false;

        // 닉네임 입력에는 가입 카드(SignupCard) 하나만 쓴다. 씬에는 닉네임 입력과 시작 버튼만 남겨 두었다.
        var signupCard = Find(canvas, "SignupCard");
        if (signupCard == null) return false;
        signupCard.gameObject.SetActive(true);

        nicknameInput = Find(signupCard, "NicknameInput")?.GetComponent<TMP_InputField>();
        startButton = Find(signupCard, "CompleteSignupButton")?.GetComponent<Button>();
        if (nicknameInput == null || startButton == null) return false;
        WebIMEInput.Attach(nicknameInput); // 웹에서 한글을 칠 수 있게 한다 (웹이 아니면 아무 일도 안 함)

        // 가입 카드의 글자를 시작 화면에 맞게 바꾼다
        brandText = signupCard.Find("BrandText")?.GetComponent<TMP_Text>();
        SetText(signupCard, "BrandText", "닉네임 입력");
        SetText(signupCard, "CompleteSignupButton/Label", "시작");

        // 타이틀 아래의 버전 글자는 씬에 v0.1.0으로 적혀 있어서, 실제 버전(Player Settings의 Version)으로 바꾼다
        SetText(canvas, "VersionText", VersionLabel());

        var toastTransform = uiRoot.Find("Canvas_Toast");
        if (toastTransform != null) toast = toastTransform.GetComponent<ToastView>();

        // 설정(언어, 소리). 씬에 설정 버튼(Canvas_Login/SettingsButton)과 Canvas_Settings가 없으면 건너뛴다.
        var settingsTransform = uiRoot.Find("Canvas_Settings");
        var settingsButtonTransform = canvas.Find("SettingsButton");
        if (settingsTransform != null && settingsButtonTransform != null)
        {
            settingsView = settingsTransform.GetComponent<SettingsView>();
            settingsButton = settingsButtonTransform.GetComponent<Button>();
            if (settingsView != null) settingsView.CloseImmediate(); // 씬에 켜진 채 놓았더라도 처음에는 닫아 둔다
        }
        else
        {
            Debug.LogWarning("[Title] 설정 버튼을 건너뜁니다. 씬에 UI/Canvas_Settings와 UI/Canvas_Login/SettingsButton이 둘 다 있어야 합니다.");
        }

        // 이메일 계정 카드(로그인, 회원가입, 비밀번호 찾기). 씬에 카드가 없으면 건너뛰고 닉네임 시작만 쓴다.
        var accountCards = gameObject.AddComponent<AccountCards>();
        accountCards.NicknameLoaded += RefreshNicknameMode; // 이메일로 로그인하면 그 계정의 닉네임으로 바뀐다
        accountCards.Init(canvas, signupCard, nicknameInput, ShowToast);
        return true;
    }

    private static void SetText(Transform root, string path, string text)
    {
        var t = root.Find(path);
        var label = t != null ? t.GetComponent<TMP_Text>() : null;
        if (label != null) Loc.Bind(label, text); // 언어가 바뀌면 자동으로 다시 번역한다
    }

    // 에디터와 개발 빌드에서는 코드 버전도 같이 보여 준다. (옛 빌드와 섞였을 때 구분하려고)
    private static string VersionLabel()
    {
        string label = $"v{Application.version}";
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        label += $" ({PhotonConnection.CodeRevision})";
#endif
        return label;
    }

    private void WireEvents()
    {
        nicknameInput.onValidateInput += NicknameChar;
        nicknameInput.onSubmit.AddListener(_ => TryStart()); // 엔터
        startButton.onClick.AddListener(TryStart);
        if (settingsButton != null && settingsView != null) settingsButton.onClick.AddListener(settingsView.Open);
    }

    // 닉네임에는 서식 문자(< >)를 넣을 수 없다. 화면의 글자는 서식 태그를 읽기 때문에, 닉네임에 <size=500> 같은 글이 있으면 방 목록과 자리 이름이 깨진다.
    private static char NicknameChar(string text, int index, char c) => c == '\t' || c == '<' || c == '>' ? '\0' : c;

    private static string CleanNickname(string nickname) => nickname.Replace("<", "").Replace(">", "").Trim();

    private void TryStart()
    {
        if (starting) return;

        // 칸이 숨겨져 있으면 저장한 닉네임으로 시작한다. 입력은 막아 두었지만 한 번 더 걸러 둔다
        string typed = nicknameInput.gameObject.activeSelf ? nicknameInput.text : PlayerPrefs.GetString(SavedNicknameKey, "");
        string nickname = CleanNickname(typed);
        if (nickname.Length == 0)
        {
            nicknameInput.gameObject.SetActive(true);
            UIFx.Shake(nicknameInput.transform);
            ShowToast("닉네임을 입력해 주세요");
            return;
        }

        starting = true;
        // 처음 닉네임을 정한 사람(새로 시작한 사람)이면 로비에 처음 들어갈 때 규칙 안내를 연다 (v1.4.1 9번)
        if (string.IsNullOrEmpty(CleanNickname(PlayerPrefs.GetString(SavedNicknameKey, "")))) PlayerPrefs.SetInt(RulesGuidePopup.OpenOnFirstLobbyKey, 1);
        PlayerPrefs.SetString(SavedNicknameKey, nickname);
        LocalPlayer.Set(LocalHostPlayerId, nickname);

        if (SceneFlow.ToLobby()) return;

        starting = false;
        LocalPlayer.Clear();
        ShowToast("로비 화면을 불러오지 못했어요");
    }

    // 닉네임을 정한 적이 없으면(처음) 닉네임 칸을 보이고, 있으면 칸을 숨기고 인사만 보인다 (v1.4.1 9번).
    // 닉네임은 로비의 내 정보 창에서 바꾼다. 기기 기록을 지우면 다시 처음처럼 칸이 나온다.
    private void RefreshNicknameMode()
    {
        string saved = CleanNickname(PlayerPrefs.GetString(SavedNicknameKey, ""));
        bool first = saved.Length == 0;
        nicknameInput.gameObject.SetActive(first);
        if (brandText == null) return;
        if (first) Loc.Bind(brandText, "닉네임 입력");
        else Loc.Bind(brandText, "{0}님, 어서 오세요", saved);
    }

    private void ShowToast(string message)
    {
        if (toast != null) toast.Show(message);
        else Debug.Log($"[Title] {message}");
    }
}