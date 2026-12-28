using System;
using System.Threading.Tasks;
using Photon.Realtime;
using UnityEngine;

/// <summary>
/// 이 PC(브라우저)의 사용자를 PlayFab에서 알아보는 쪽. 계정을 만들지 않고 시작하는 "익명 로그인"이다.
///
///   사용자 구분   브라우저(PC)에 저장한 무작위 값(CustomId)으로 PlayFab에 로그인한다. 처음이면 계정이 자동으로 만들어진다.
///                 같은 브라우저는 같은 사용자다. "다른 사용자로 시작"은 이 값을 새로 만드는 것이다.
///   Photon 접속   접속할 때마다 PlayFab에서 Photon용 토큰을 받아 인증한다. Photon이 보는 사용자 ID는 PlayFab ID가 된다.
///                 (Photon이 토큰을 PlayFab에 확인하므로 남의 ID를 흉내 낼 수 없다)
///
/// 나중에 이메일과 비밀번호로 올릴 때(AddUsernamePassword)도 같은 계정을 이어서 쓰므로, 이 구조는 그대로 둔다.
/// </summary>
public class PlayFabIdentity
{
    private const string CustomIdKey = "PlayFab.CustomId";
    private const float RequestTimeoutSeconds = 4f;      // 요청 한 번의 제한 시간. 처음 연결은 인증서 확인 때문에 조금 걸릴 수 있다
    private const float SessionMaxAgeSeconds = 6 * 3600f; // 이보다 오래된 로그인은 새로 한다

    private readonly Action<string> log;
    private readonly string[] commandLineArgs;

    private string sessionTicket;
    private float loggedInAt;
    private Task<bool> loginTask;

    /// <summary>PlayFab이 이 사용자를 알아보는 값. (저장돼 있다. 개발용으로 -userSlot을 주면 뒤에 번호가 붙는다)</summary>
    public string CustomId { get; private set; }

    /// <summary>PlayFab이 붙인 사용자 ID. 로그인한 뒤에만 있다</summary>
    public string PlayFabId { get; private set; }

    /// <summary>이번 로그인으로 계정이 새로 만들어졌는지</summary>
    public bool NewlyCreated { get; private set; }

    public bool IsLoggedIn => !string.IsNullOrEmpty(sessionTicket);

    /// <summary>마지막 실패 이유 (화면과 로그에 보이는 문장)</summary>
    public string LastError { get; private set; }

    /// <summary>로그인 상태나 사용자가 바뀌었을 때 불린다. (테스트 창 표시용)</summary>
    public event Action Changed;

    /// <summary>
    /// 다른 계정으로 바뀌었을 때(이메일로 로그인, 다른 사용자로 시작) 불린다.
    /// 이전 계정의 닉네임, 전적, Photon 접속을 이 계정에서 다시 받아야 한다.
    /// </summary>
    public event Action AccountChanged;

    /// <summary>이 계정에 이메일이 연결돼 있는지. RefreshAccountInfoAsync나 이메일 가입, 로그인 뒤에 정해진다</summary>
    public bool HasEmail { get; private set; }

    /// <summary>이 계정에 연결된 이메일 (연결돼 있지 않으면 null)</summary>
    public string Email { get; private set; }

    /// <summary>서버에서 이 계정의 이메일을 확인했는지(또는 이메일을 붙이거나 로그인해서 알게 됐는지). 확인하기 전에는 HasEmail이 false여도 이메일이 없다는 뜻이 아니다.</summary>
    public bool AccountInfoLoaded { get; private set; }

    /// <summary>서버에 저장된 이 계정의 표시 이름 (닉네임#끝글자). RefreshAccountInfoAsync가 읽어 온다. 없으면 null</summary>
    public string ServerDisplayName { get; private set; }

    public PlayFabIdentity(Action<string> log, string[] commandLineArgs = null)
    {
        this.log = log ?? (_ => { });
        this.commandLineArgs = commandLineArgs ?? ReadCommandLine();
        LoadCustomId();
    }

    // ───────────── 사용자 값 ─────────────

    private void LoadCustomId()
    {
        string saved = PlayerPrefs.GetString(CustomIdKey, "");
        if (string.IsNullOrEmpty(saved))
        {
            saved = NewCustomId();
            PlayerPrefs.SetString(CustomIdKey, saved);
            PlayerPrefs.Save();
        }

        // 개발용: 같은 PC에서 빌드를 여러 개 띄우면 저장 공간을 같이 써서 모두 같은 사용자가 된다.
        // -userSlot 2 처럼 번호를 주면 그 실행만 다른 사용자로 만든다. (저장하지 않는다)
        string slot = ReadSlot();
        CustomId = slot == null ? saved : saved + "-slot" + slot;
    }

    private string ReadSlot()
    {
        for (int i = 0; i < commandLineArgs.Length - 1; i++)
        {
            if (string.Equals(commandLineArgs[i], "-userSlot", StringComparison.OrdinalIgnoreCase))
                return commandLineArgs[i + 1];
        }
        return null;
    }

    private static string[] ReadCommandLine()
    {
        try { return Environment.GetCommandLineArgs(); }
        catch { return new string[0]; }
    }

    private static string NewCustomId() => Guid.NewGuid().ToString("N");

    /// <summary>다른 사용자로 시작한다. 사용자 값을 새로 만들어 저장하고, 로그인 상태를 비운다.</summary>
    public void ResetIdentity()
    {
        string fresh = NewCustomId();
        PlayerPrefs.SetString(CustomIdKey, fresh);
        PlayerPrefs.Save();

        string slot = ReadSlot();
        CustomId = slot == null ? fresh : fresh + "-slot" + slot;

        sessionTicket = null;
        PlayFabId = null;
        NewlyCreated = false;
        LastError = null;
        HasEmail = false;
        Email = null;
        AccountInfoLoaded = false;
        ServerDisplayName = null;
        log("다른 사용자로 시작합니다. 다음 접속부터 새 PlayFab 계정을 씁니다");
        Changed?.Invoke();
        AccountChanged?.Invoke();
    }

    // ───────────── 로그인 ─────────────

    /// <summary>PlayFab에 로그인되어 있게 한다. 이미 되어 있으면 그대로, 아니면 로그인한다. (동시에 여러 번 부르면 한 번만 로그인한다)</summary>
    public Task<bool> EnsureLoggedIn()
    {
        if (IsLoggedIn && Time.realtimeSinceStartup - loggedInAt < SessionMaxAgeSeconds)
            return Task.FromResult(true);

        if (loginTask == null || loginTask.IsCompleted)
            loginTask = LoginAsync();
        return loginTask;
    }

    /// <summary>
    /// 로그인한 세션 티켓을 돌려준다. 로그인이 안 돼 있으면 먼저 로그인하고, 못 하면 null.
    /// 로비 채팅 서버(v1.4.0)가 이 티켓으로 PlayFab에 계정을 물어 닉네임을 받는다. 다른 곳에 저장하거나 화면에 보이지 않는다.
    /// </summary>
    public async Task<string> GetSessionTicketAsync()
    {
        return await EnsureLoggedIn() ? sessionTicket : null;
    }

    private async Task<bool> LoginAsync()
    {
        try
        {
            var body = new { TitleId = PlayFabConfig.TitleId, CustomId = CustomId, CreateAccount = true };
            PlayFabRest.Result result = await PlayFabRest.PostAsync("/Client/LoginWithCustomID", body, null, RequestTimeoutSeconds);

            if (!result.Ok)
            {
                Fail($"PlayFab 로그인 실패: {result.ErrorCode} {result.ErrorMessage}{Hint(result.ErrorCode, null)}");
                return false;
            }

            if (!AcceptLogin(result.Data))
            {
                Fail("PlayFab 로그인 응답에 세션 정보가 없습니다");
                return false;
            }

            log($"PlayFab 로그인 완료: {PlayFabId}{(NewlyCreated ? " (새 계정)" : "")}");
            Changed?.Invoke();
            return true;
        }
        catch (Exception e)
        {
            Fail("PlayFab 로그인 중 오류: " + e.Message);
            return false;
        }
    }

    // 로그인 응답의 세션 티켓과 PlayFab ID를 받아들인다. 응답에 없으면 false (이전 세션은 지운다)
    private bool AcceptLogin(Newtonsoft.Json.Linq.JObject data)
    {
        sessionTicket = (string)data["SessionTicket"];
        PlayFabId = (string)data["PlayFabId"];
        NewlyCreated = (bool?)data["NewlyCreated"] ?? false;
        loggedInAt = Time.realtimeSinceStartup;
        LastError = null;

        if (string.IsNullOrEmpty(sessionTicket) || string.IsNullOrEmpty(PlayFabId))
        {
            sessionTicket = null;
            return false;
        }
        return true;
    }

    // ───────────── Photon 인증 ─────────────

    /// <summary>
    /// Photon에 접속할 때 낼 인증 값을 만든다. PlayFab에서 Photon용 토큰을 새로 받아서 쓴다. (접속마다 새로 받는다)
    /// 실패하면 null을 돌려주고 LastError에 이유를 남긴다.
    /// </summary>
    public async Task<AuthenticationValues> CreatePhotonAuthAsync(string photonAppId)
    {
        try
        {
            if (!await EnsureLoggedIn()) return null;

            string appIdPrefix = AppIdPrefix(photonAppId);
            PlayFabRest.Result result = await RequestPhotonToken(photonAppId);

            // 로그인한 지 오래돼 세션이 끝났을 수 있다. 연결 문제가 아니면 한 번만 다시 로그인해서 다시 받아 본다.
            if (!result.Ok && IsSessionProblem(result))
            {
                log("PlayFab 세션이 끝난 것 같아 다시 로그인합니다");
                sessionTicket = null;
                if (!await EnsureLoggedIn()) return null;
                result = await RequestPhotonToken(photonAppId);
            }

            if (!result.Ok)
            {
                Fail($"Photon 토큰 요청 실패: {result.ErrorCode} {result.ErrorMessage}{Hint(result.ErrorCode, appIdPrefix)}");
                return null;
            }

            string token = (string)result.Data["PhotonCustomAuthenticationToken"];
            if (string.IsNullOrEmpty(token))
            {
                Fail("Photon 토큰이 비어 있습니다");
                return null;
            }

            // Photon이 PlayFab에 확인하는 값이다. "username"에는 사용자 이름이 아니라 PlayFab ID를 넣는다. (PlayFab의 안내)
            var auth = new AuthenticationValues { AuthType = CustomAuthenticationType.Custom };
            auth.AddAuthParameter("username", PlayFabId);
            auth.AddAuthParameter("token", token);
            return auth;
        }
        catch (Exception e)
        {
            Fail("Photon 인증 값을 만드는 중 오류: " + e.Message);
            return null;
        }
    }

    // 보낸 AppId는 전부 보여 주지 않고 앞 8자리만 보여 준다. (PlayFab 애드온에 넣은 값과 맞는지 눈으로 비교하는 용도)
    private static string AppIdPrefix(string appId) =>
        string.IsNullOrEmpty(appId) ? "(비어 있음)" : appId.Substring(0, Math.Min(8, appId.Length));

    // 자주 나는 오류는 무엇을 확인해야 하는지 같이 알려 준다
    private static string Hint(string errorCode, string appIdPrefix)
    {
        switch (errorCode)
        {
            case "InvalidTitleId":
                return $" → Title ID({PlayFabConfig.TitleId})가 맞는지 확인하세요";
            case "PlayerCreationDisabled":
                return " → PlayFab Game Manager의 Settings > API Features에서 'Disable Player Creation' 아래의 Custom ID(LoginWithCustomID) 항목 체크를 풀고 저장하세요. 반영에 몇 분 걸릴 수 있습니다";
            case "PhotonNotEnabledForTitle":
                return " → PlayFab 타이틀의 Add-ons에서 Photon 애드온이 설치되지 않았습니다";
            case "PhotonApplicationNotFound":
            case "PhotonApplicationNotAssociatedWithTitle":
                return $" → PlayFab Photon 애드온에 넣은 Realtime App ID가 이 앱이 보낸 Fusion AppId(앞 8자리 {appIdPrefix})와 같은지 확인하세요";
            case "TIMEOUT":
            case "NETWORK":
                return " → PlayFab에 연결하지 못했습니다. 인터넷, VPN, 방화벽을 확인하세요";
            default:
                return "";
        }
    }

    /// <summary>
    /// 로그인한 사용자로 PlayFab API를 부른다. 로그인이 안 돼 있으면 먼저 로그인하고,
    /// 세션이 끝났다고 거절당하면(연결 문제가 아니면) 한 번만 다시 로그인해서 다시 부른다.
    /// </summary>
    public async Task<PlayFabRest.Result> CallAsync(string path, object body)
    {
        if (!await EnsureLoggedIn()) return PlayFabRest.Result.Fail("NOT_LOGGED_IN", LastError ?? "PlayFab에 로그인하지 못했습니다");

        PlayFabRest.Result result = await PlayFabRest.PostAsync(path, body, sessionTicket, RequestTimeoutSeconds);
        if (!result.Ok && LooksLikeExpiredSession(result.ErrorCode))
        {
            // 호출한 내용이 잘못된 것이 아니라 세션이 끝난 경우에만 다시 로그인한다
            log("PlayFab 세션이 끝난 것 같아 다시 로그인합니다");
            sessionTicket = null;
            if (!await EnsureLoggedIn()) return PlayFabRest.Result.Fail("NOT_LOGGED_IN", LastError ?? "PlayFab에 로그인하지 못했습니다");
            result = await PlayFabRest.PostAsync(path, body, sessionTicket, RequestTimeoutSeconds);
        }
        return result;
    }

    private static bool LooksLikeExpiredSession(string errorCode) =>
        errorCode == "NotAuthenticated" || errorCode == "InvalidSessionTicket" || errorCode == "ExpiredAuthToken";

    private Task<PlayFabRest.Result> RequestPhotonToken(string photonAppId)
    {
        return PlayFabRest.PostAsync("/Client/GetPhotonAuthenticationToken", new { PhotonApplicationId = photonAppId }, sessionTicket, RequestTimeoutSeconds);
    }

    // 연결이 안 되거나(NETWORK, TIMEOUT) 응답을 못 읽은 경우가 아니면, PlayFab이 우리 세션을 거절한 것으로 본다
    private static bool IsSessionProblem(PlayFabRest.Result result)
    {
        return result.ErrorCode != "NETWORK" && result.ErrorCode != "TIMEOUT" && result.ErrorCode != "BAD_RESPONSE";
    }

    private void Fail(string message)
    {
        LastError = message;
        log(message);
        Changed?.Invoke();
    }

    // ───────────── 이메일 계정 ─────────────

    /// <summary>
    /// 이 계정에 이메일이 연결돼 있는지 서버에서 확인한다. (화면에 "가입하기"를 보여 줄지 정하려고 로비가 뜰 때 부른다)
    /// 확인하지 못해도 게임에는 영향이 없다.
    /// </summary>
    public async Task<bool> RefreshAccountInfoAsync()
    {
        try
        {
            PlayFabRest.Result result = await CallAsync("/Client/GetAccountInfo", new { });
            if (!result.Ok) return false;

            string email = (string)result.Data["AccountInfo"]?["PrivateInfo"]?["Email"];
            string displayName = (string)result.Data["AccountInfo"]?["TitleInfo"]?["DisplayName"];
            bool has = !string.IsNullOrEmpty(email);
            bool firstTime = !AccountInfoLoaded;
            AccountInfoLoaded = true;
            if (firstTime || has != HasEmail || email != Email || displayName != ServerDisplayName)
            {
                HasEmail = has;
                Email = has ? email : null;
                ServerDisplayName = string.IsNullOrEmpty(displayName) ? null : displayName;
                Changed?.Invoke();
            }
            return true;
        }
        catch (Exception e)
        {
            log("계정 정보를 확인하는 중 오류: " + e.Message);
            return false;
        }
    }

    /// <summary>
    /// 지금 쓰는 계정에 이메일과 비밀번호를 붙인다. (익명 계정을 이메일 계정으로 올린다. 닉네임과 전적은 그대로 이어진다)
    /// 로그인 이름은 PlayFab이 요구해서 계정 ID로 자동으로 정한다. 사용자는 이메일로 로그인한다.
    /// </summary>
    public async Task<AccountResult> RegisterEmailAsync(string email, string password)
    {
        string problem = AccountRules.CheckEmail(email) ?? AccountRules.CheckPassword(password);
        if (problem != null) return AccountResult.Invalid(problem);

        try
        {
            if (!await EnsureLoggedIn()) return AccountResult.Fail("NOT_LOGGED_IN", AccountRules.MessageFor("NOT_LOGGED_IN"));

            string trimmed = email.Trim();
            PlayFabRest.Result result = await CallAsync("/Client/AddUsernamePassword", new { Username = PlayFabId, Email = trimmed, Password = password });
            if (!result.Ok)
            {
                log($"이메일 가입 실패: {result.ErrorCode}");
                return AccountResult.Fail(result.ErrorCode, AccountRules.MessageFor(result.ErrorCode));
            }

            HasEmail = true;
            Email = trimmed;
            AccountInfoLoaded = true;
            log("이메일 계정으로 가입했습니다");
            Changed?.Invoke();
            return AccountResult.Success();
        }
        catch (Exception e)
        {
            log("이메일 가입 중 오류: " + e.Message);
            return AccountResult.Fail("ERROR", "처리하지 못했어요");
        }
    }

    /// <summary>
    /// 가입 1단계. 지금 계정에 이메일을 붙이고(아무도 모르는 임시 비밀번호로), 비밀번호를 정하는 메일을 보낸다.
    /// 사용자는 메일의 링크에서 비밀번호를 정하고, CheckEmailPasswordAsync로 확인하면 가입이 끝난다.
    /// 이메일을 붙이는 데 성공하면 Ok다. 메일 발송만 실패해도 이메일은 이미 붙었으므로 Ok이고 Message에 안내가 담긴다.
    /// (이때는 RequestPasswordResetAsync로 메일을 다시 보내면 된다)
    /// </summary>
    public async Task<AccountResult> StartEmailSignupAsync(string email)
    {
        string problem = AccountRules.CheckEmail(email);
        if (problem != null) return AccountResult.Invalid(problem);

        try
        {
            if (!await EnsureLoggedIn()) return AccountResult.Fail("NOT_LOGGED_IN", AccountRules.MessageFor("NOT_LOGGED_IN"));

            string trimmed = email.Trim();
            PlayFabRest.Result result = await CallAsync("/Client/AddUsernamePassword",
                new { Username = PlayFabId, Email = trimmed, Password = SignupRules.NewTemporaryPassword() });
            if (!result.Ok)
            {
                log($"가입 1단계(이메일 연결) 실패: {result.ErrorCode}");
                return AccountResult.Fail(result.ErrorCode, AccountRules.MessageFor(result.ErrorCode));
            }

            HasEmail = true;
            Email = trimmed;
            AccountInfoLoaded = true;
            log("가입 1단계: 이메일을 연결했습니다. 비밀번호를 정하는 메일을 보냅니다");
            Changed?.Invoke();

            AccountResult mail = await RequestPasswordResetAsync(trimmed);
            if (!mail.Ok)
            {
                log($"가입 1단계: 이메일은 연결했지만 메일을 보내지 못했습니다: {mail.ErrorCode}");
                return AccountResult.Success(SignupRules.MailFailedMessage);
            }

            return AccountResult.Success();
        }
        catch (Exception e)
        {
            log("가입 1단계 중 오류: " + e.Message);
            return AccountResult.Fail("ERROR", "처리하지 못했어요");
        }
    }

    /// <summary>
    /// 가입 2단계. 이메일과 비밀번호가 맞는지만 확인한다. (로그인해서 계정을 바꾸지 않는다. 이 이메일은 이미 지금 계정에 붙어 있다)
    /// 이메일이 다른 계정에 연결돼 있으면 실패한다.
    /// </summary>
    public async Task<AccountResult> CheckEmailPasswordAsync(string email, string password)
    {
        string problem = AccountRules.CheckEmail(email) ?? AccountRules.CheckPassword(password);
        if (problem != null) return AccountResult.Invalid(problem);

        try
        {
            PlayFabRest.Result result = await PlayFabRest.PostAsync("/Client/LoginWithEmailAddress",
                new { TitleId = PlayFabConfig.TitleId, Email = email.Trim(), Password = password }, null, RequestTimeoutSeconds);
            if (!result.Ok)
            {
                log($"가입 2단계(비밀번호 확인) 실패: {result.ErrorCode}");
                return AccountResult.Fail(result.ErrorCode, AccountRules.MessageFor(result.ErrorCode));
            }

            string id = (string)result.Data?["PlayFabId"];
            if (!string.IsNullOrEmpty(PlayFabId) && !string.IsNullOrEmpty(id) && id != PlayFabId)
            {
                log($"가입 2단계: 이 이메일은 다른 계정({id})에 연결돼 있습니다");
                return AccountResult.Fail("OTHER_ACCOUNT", AccountRules.MessageFor("OTHER_ACCOUNT"));
            }

            log("가입 2단계: 이메일과 비밀번호를 확인했습니다");
            return AccountResult.Success();
        }
        catch (Exception e)
        {
            log("가입 2단계 중 오류: " + e.Message);
            return AccountResult.Fail("ERROR", "처리하지 못했어요");
        }
    }

    /// <summary>
    /// 이메일과 비밀번호로 로그인한다. 성공하면 이 기기가 그 계정으로 바뀌고, 이 기기의 사용자 값을 그 계정에 연결해서
    /// 다음부터는 이메일을 다시 넣지 않아도 자동으로 그 계정으로 로그인된다.
    /// (이 기기에서 쓰던 익명 계정은 더 이상 이 기기와 연결되지 않는다)
    /// 실패하면 지금 계정과 세션은 그대로다.
    /// </summary>
    public async Task<AccountResult> LoginWithEmailAsync(string email, string password)
    {
        string problem = AccountRules.CheckEmail(email) ?? AccountRules.CheckPassword(password);
        if (problem != null) return AccountResult.Invalid(problem);

        try
        {
            string trimmed = email.Trim();
            PlayFabRest.Result result = await PlayFabRest.PostAsync("/Client/LoginWithEmailAddress",
                new { TitleId = PlayFabConfig.TitleId, Email = trimmed, Password = password }, null, RequestTimeoutSeconds);

            if (!result.Ok)
            {
                log($"이메일 로그인 실패: {result.ErrorCode}");
                return AccountResult.Fail(result.ErrorCode, AccountRules.MessageFor(result.ErrorCode));
            }

            // 이메일을 바꿔 새 계정으로 옮긴 옛 계정이면(v1.3.3) 그 계정으로 바꾸지 않는다. 서버가 옛 계정을 다 지우기 전까지는 옛 이메일로 로그인 자체는 된다.
            if (await IsMovedAccountAsync((string)result.Data?["SessionTicket"]))
            {
                log("이메일을 바꾼 옛 계정이라 로그인하지 않습니다");
                return AccountResult.Fail("MOVED", AccountRules.MessageFor("MOVED"));
            }

            // 성공한 응답만 받아들인다. 응답이 이상하면 지금 세션을 그대로 둔다.
            string oldTicket = sessionTicket, oldId = PlayFabId; bool oldNew = NewlyCreated; float oldAt = loggedInAt;
            if (!AcceptLogin(result.Data))
            {
                sessionTicket = oldTicket; PlayFabId = oldId; NewlyCreated = oldNew; loggedInAt = oldAt;
                return AccountResult.Fail("BAD_RESPONSE", "로그인 응답을 읽지 못했어요");
            }

            HasEmail = true;
            Email = trimmed;
            AccountInfoLoaded = true;
            log($"이메일로 로그인했습니다: {PlayFabId}");

            // 이 기기의 사용자 값을 이 계정에 연결한다. (이미 다른 계정에 연결돼 있으면 ForceLink로 옮긴다)
            PlayFabRest.Result link = await CallAsync("/Client/LinkCustomID", new { CustomId = CustomId, ForceLink = true });
            string warning = null;
            if (!link.Ok)
            {
                log($"이 기기를 계정에 연결하지 못했습니다: {link.ErrorCode}");
                warning = "이 기기에서 자동 로그인을 연결하지 못했어요. 다음에 실행하면 다시 로그인해야 할 수 있어요";
            }

            Changed?.Invoke();
            AccountChanged?.Invoke();
            return AccountResult.Success(warning);
        }
        catch (Exception e)
        {
            log("이메일 로그인 중 오류: " + e.Message);
            return AccountResult.Fail("ERROR", "처리하지 못했어요");
        }
    }

    // ───────────── 이메일 변경 (v1.3.3) ─────────────

    /// <summary>
    /// 이메일 변경을 맡는 서버 함수(CloudScript)의 이름. v1.3.3 4번에서 올린다.
    ///   { check: true }          준비됐는지만 묻는다. 돌려주는 값: { ok: true }
    ///   { newTicket: "..." }     새 계정의 세션 티켓으로 새 계정이 부른 사람의 것인지 확인하고, 부른 사람(옛 계정)의 전적, 제재 단계, 업적, 친구, 차단을 새 계정에 넘긴다.
    ///                            그다음 옛 계정에 옮겨 간 표시(MovedToKey, 읽기 전용 계정 데이터)를 남기고 옛 계정을 지운다. 돌려주는 값: { ok: true }
    /// </summary>
    public const string MoveAccountFunction = "moveAccount";

    /// <summary>이메일을 바꿔 옮겨 간 옛 계정에 서버가 남기는 표시(읽기 전용 계정 데이터). 값은 새 계정의 PlayFab ID다</summary>
    public const string MovedToKey = "MovedTo";

    /// <summary>
    /// 이메일을 바꾸기 전에, 아직 계정에 쓰지 못한 것(친구, 차단, 업적)을 쓰는 일. PhotonConnection이 넣는다 (v1.4.2 3번).
    /// 서버가 옛 계정에 저장된 값을 옮기므로 먼저 써 둬야 한다. 쓰지 못했으면 false
    /// </summary>
    public Func<Task<bool>> SaveBeforeMove;

    // 새 계정을 만들었지만 옮기기를 끝내지 못했을 때, 같은 이메일로 다시 하면 그 계정을 다시 쓰려고 이 기기에 남기는 값 (이메일 \n 임시 비밀번호)
    private const string PendingChangeKey = "Account.PendingEmailChange";

    /// <summary>
    /// 이메일을 바꾼다. PlayFab에는 로그인 이메일을 바꾸는 API가 없어서 새 계정 생성 → 데이터 넘김 → 옛 계정 삭제로 바꾼다. (기획서 "이메일 변경")
    ///   1. 다른 계정이 쓰는 이메일이면 바꾸지 않는다. ("사용 중인 이메일이에요")
    ///   2. 서버 함수가 준비됐는지 묻는다. 없거나 실패하면 바꾸지 않는다. (서버 함수는 4번에서 올린다)
    ///   3. 새 이메일과 아무도 모르는 임시 비밀번호로 새 계정을 만든다. (가입 1단계와 같은 방식)
    ///   4. 옛 계정의 세션으로 서버 함수를 불러 데이터 넘김과 옛 계정 삭제를 맡긴다. 실패하면 바꾸지 않는다.
    ///   5. 이 기기를 새 계정에 연결하고 새 계정으로 바꾼 뒤, 새 이메일로 비밀번호를 정하는 메일을 보낸다.
    /// 3에서 만든 새 계정은 4가 실패해도 남아서 그 이메일을 쓰고 있다. 그래서 이메일과 임시 비밀번호를 이 기기에 남겨 두고,
    /// 같은 이메일로 다시 하면 새로 만들지 않고 그 계정으로 이어 간다. (남겨 두지 않으면 "사용 중인 이메일"이 되어 다시 할 수 없다)
    /// 닉네임은 로비에 들어갈 때 새 계정에 다시 저장된다. 진행 중이던 게임에는 다시 들어갈 수 없다. (재접속은 계정 ID로 알아본다)
    /// </summary>
    public async Task<AccountResult> ChangeEmailAsync(string newEmail)
    {
        string problem = AccountRules.CheckEmail(newEmail);
        if (problem != null) return AccountResult.Invalid(problem);

        try
        {
            if (!await EnsureLoggedIn()) return AccountResult.Fail("NOT_LOGGED_IN", AccountRules.MessageFor("NOT_LOGGED_IN"));
            if (!HasEmail) return AccountResult.Fail("NO_EMAIL", AccountRules.MessageFor("NO_EMAIL"));

            string email = newEmail.Trim();
            if (SignupRules.SameEmail(email, Email)) return AccountResult.Invalid("지금 쓰는 이메일과 같아요");

            string pendingPassword = PendingChangePassword(email); // 전에 이 이메일로 만들다 만 새 계정의 임시 비밀번호. 없으면 null

            // 1) 다른 계정이 쓰는 이메일인지. 없으면 PlayFab이 AccountNotFound로 답한다. (전에 만들다 만 내 새 계정이면 막지 않는다)
            // 연결 문제가 아닌 다른 오류면 계속한다. 새 계정을 만들 때 PlayFab이 한 번 더 막아 준다 (EmailAddressNotAvailable)
            if (pendingPassword == null)
            {
                PlayFabRest.Result lookup = await CallAsync("/Client/GetAccountInfo", new { Email = email });
                if (lookup.Ok) return AccountResult.Fail("EMAIL_IN_USE", AccountRules.MessageFor("EMAIL_IN_USE"));
                if (lookup.ErrorCode == "NETWORK" || lookup.ErrorCode == "TIMEOUT" || lookup.ErrorCode == "NOT_LOGGED_IN")
                    return AccountResult.Fail(lookup.ErrorCode, AccountRules.MessageFor(lookup.ErrorCode));
                if (lookup.ErrorCode != "AccountNotFound") log($"이메일 변경: 새 이메일을 미리 확인하지 못했지만 계속합니다 ({lookup.ErrorCode})");
            }

            // 2) 서버 함수가 준비됐는지. 새 계정을 만들기 전에 물어서, 준비되지 않았으면 아무것도 바꾸지 않는다
            if (!await CallMoveAccountAsync(new { check = true }, "준비 확인"))
                return AccountResult.Fail("SERVER_UNAVAILABLE", AccountRules.MessageFor("SERVER_UNAVAILABLE"));

            // 옮길 값을 먼저 계정에 쓴다. 쓰지 못했으면 아무것도 바꾸지 않는다 (v1.4.2 3번)
            if (SaveBeforeMove != null && !await SaveBeforeMove())
                return AccountResult.Fail("NETWORK", AccountRules.MessageFor("NETWORK"));

            // 3) 새 계정. 전에 만들다 만 계정이 있으면 그 계정으로 로그인해서 이어 간다
            PlayFabRest.Result created = pendingPassword != null
                ? await PlayFabRest.PostAsync("/Client/LoginWithEmailAddress", new { TitleId = PlayFabConfig.TitleId, Email = email, Password = pendingPassword }, null, RequestTimeoutSeconds)
                : await RegisterForChangeAsync(email);
            if (!created.Ok)
            {
                log($"이메일 변경: 새 계정을 만들지 못했습니다 ({created.ErrorCode}){Hint(created.ErrorCode, null)}");
                if (pendingPassword != null) ClearPendingChange(); // 남겨 둔 값이 맞지 않는다 (그사이 비밀번호를 바꿨거나 계정이 없어졌다)
                return created.ErrorCode == "EmailAddressNotAvailable" || created.ErrorCode == "InvalidEmailOrPassword"
                    ? AccountResult.Fail("EMAIL_IN_USE", AccountRules.MessageFor("EMAIL_IN_USE"))
                    : AccountResult.Fail(created.ErrorCode, AccountRules.MessageFor(created.ErrorCode));
            }

            string newTicket = (string)created.Data?["SessionTicket"];
            string newId = (string)created.Data?["PlayFabId"];
            if (string.IsNullOrEmpty(newTicket) || string.IsNullOrEmpty(newId))
                return AccountResult.Fail("BAD_RESPONSE", "처리하지 못했어요");

            // 4) 데이터 넘김과 옛 계정 삭제. 옛 계정의 세션으로 불러야 한다 (서버는 부른 사람의 계정만 지운다)
            if (!await CallMoveAccountAsync(new { newTicket }, "옮기기"))
                return AccountResult.Fail("MOVE_FAILED", AccountRules.MessageFor("MOVE_FAILED"));
            ClearPendingChange();

            // 5) 이 기기의 사용자 값을 새 계정에 연결한다. (다음 실행부터 새 계정으로 자동 로그인된다)
            PlayFabRest.Result link = await PlayFabRest.PostAsync("/Client/LinkCustomID", new { CustomId = CustomId, ForceLink = true }, newTicket, RequestTimeoutSeconds);
            string warning = null;
            if (!link.Ok)
            {
                log($"이메일 변경: 이 기기를 새 계정에 연결하지 못했습니다 ({link.ErrorCode})");
                warning = "이 기기에서 자동 로그인을 연결하지 못했어요. 다음에 실행하면 새 이메일로 로그인해 주세요";
            }

            if (!AcceptLogin(created.Data)) return AccountResult.Fail("BAD_RESPONSE", "처리하지 못했어요");
            HasEmail = true;
            Email = email;
            AccountInfoLoaded = true;
            ServerDisplayName = null;
            log($"이메일을 바꿨습니다. 새 계정 {newId}로 옮겼고, 서버가 옛 계정을 지웁니다");
            Changed?.Invoke();
            AccountChanged?.Invoke();

            // 새 이메일로 비밀번호를 정하는 메일
            AccountResult mail = await RequestPasswordResetAsync(email);
            if (!mail.Ok)
            {
                log($"이메일 변경: 메일을 보내지 못했습니다 ({mail.ErrorCode})");
                return AccountResult.Success(warning ?? "이메일은 바꿨지만 메일을 보내지 못했어요. 다른 기기에서 로그인하려면 비밀번호 찾기로 메일을 다시 받아 주세요");
            }
            return AccountResult.Success(warning ?? "변경했어요. 메일을 확인해 주세요");
        }
        catch (Exception e)
        {
            log("이메일 변경 중 오류: " + e.Message);
            return AccountResult.Fail("ERROR", "처리하지 못했어요");
        }
    }

    // 새 계정을 만든다. 만들면 이메일과 임시 비밀번호를 이 기기에 남긴다 (옮기기를 끝내지 못하면 다시 할 때 이어 가려고)
    private async Task<PlayFabRest.Result> RegisterForChangeAsync(string email)
    {
        string password = SignupRules.NewTemporaryPassword();
        PlayFabRest.Result result = await PlayFabRest.PostAsync("/Client/RegisterPlayFabUser",
            new { TitleId = PlayFabConfig.TitleId, Email = email, Password = password, RequireBothUsernameAndEmail = false },
            null, RequestTimeoutSeconds);

        if (result.Ok)
        {
            PlayerPrefs.SetString(PendingChangeKey, email + "\n" + password);
            PlayerPrefs.Save();
        }
        return result;
    }

    // 전에 이 이메일로 만들다 만 새 계정의 임시 비밀번호. 없거나 다른 이메일이면 null
    private static string PendingChangePassword(string email)
    {
        string[] saved = PlayerPrefs.GetString(PendingChangeKey, "").Split(new[] { '\n' }, 2);
        return saved.Length == 2 && SignupRules.SameEmail(saved[0], email) ? saved[1] : null;
    }

    private static void ClearPendingChange()
    {
        PlayerPrefs.DeleteKey(PendingChangeKey);
        PlayerPrefs.Save();
    }

    // 서버 함수 moveAccount를 지금 계정(옛 계정)의 세션으로 부른다. 서버가 { ok: true }로 답했을 때만 true
    private async Task<bool> CallMoveAccountAsync(object parameter, string step)
    {
        PlayFabRest.Result result = await CallAsync("/Client/ExecuteCloudScript",
            new { FunctionName = MoveAccountFunction, FunctionParameter = parameter, GeneratePlayStreamEvent = false });
        if (!result.Ok)
        {
            log($"이메일 변경({step}): 서버 함수를 부르지 못했습니다 ({result.ErrorCode})");
            return false;
        }

        // 함수가 없거나 함수 안에서 오류가 나도 호출 자체는 성공으로 오고, 오류는 Error에 담긴다
        Newtonsoft.Json.Linq.JToken error = result.Data?["Error"];
        if (error != null && error.Type != Newtonsoft.Json.Linq.JTokenType.Null)
        {
            log($"이메일 변경({step}): 서버 함수가 실패했습니다 ({(string)error["Error"]} {(string)error["Message"]})");
            return false;
        }

        bool ok = (bool?)result.Data?["FunctionResult"]?["ok"] ?? false;
        if (!ok) log($"이메일 변경({step}): 서버 함수가 ok로 답하지 않았습니다");
        return ok;
    }

    // 방금 로그인한 계정이 이메일을 바꿔 옮겨 간 옛 계정인지. (서버가 지우기 전까지는 옛 이메일로 로그인이 된다)
    // 그 계정의 세션 티켓으로 읽기 전용 계정 데이터의 MovedTo를 읽는다. 읽지 못하면 false
    private async Task<bool> IsMovedAccountAsync(string ticket)
    {
        if (string.IsNullOrEmpty(ticket)) return false;

        PlayFabRest.Result result = await PlayFabRest.PostAsync("/Client/GetUserReadOnlyData", new { Keys = new[] { MovedToKey } }, ticket, RequestTimeoutSeconds);
        return result.Ok && !string.IsNullOrEmpty((string)result.Data?["Data"]?[MovedToKey]?["Value"]);
    }

    /// <summary>비밀번호를 다시 정할 수 있는 링크를 이메일로 보낸다. (로그인하지 않은 상태에서도 쓴다)</summary>
    public async Task<AccountResult> RequestPasswordResetAsync(string email)
    {
        string problem = AccountRules.CheckEmail(email);
        if (problem != null) return AccountResult.Invalid(problem);

        try
        {
            PlayFabRest.Result result = await PlayFabRest.PostAsync("/Client/SendAccountRecoveryEmail",
                new { TitleId = PlayFabConfig.TitleId, Email = email.Trim() }, null, RequestTimeoutSeconds);

            if (!result.Ok)
            {
                log($"비밀번호 재설정 메일 실패: {result.ErrorCode} {result.ErrorMessage}");
                return AccountResult.Fail(result.ErrorCode, AccountRules.MessageFor(result.ErrorCode));
            }

            return AccountResult.Success("비밀번호를 다시 정하는 메일을 보냈어요. 메일함을 확인해 주세요");
        }
        catch (Exception e)
        {
            log("비밀번호 재설정 중 오류: " + e.Message);
            return AccountResult.Fail("ERROR", "처리하지 못했어요");
        }
    }
}