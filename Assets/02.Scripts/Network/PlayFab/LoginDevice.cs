using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

/// <summary>
/// 접속 규칙 1 (v1.3.3): 로그인은 한 기기에서만 된다. 나중에 로그인한 기기가 이기고, 먼저 있던 기기는 로그인 화면으로 간다.
///
///   기기 구분   로그인 화면을 지나 로비에 처음 연결할 때마다 무작위 값(기기 표시)을 새로 만든다.
///               앱을 실행한 것 하나하나가 다른 기기라서, 같은 컴퓨터의 웹과 exe도(같은 브라우저의 두 탭도) 다른 기기다.
///   차지하기    로비에 처음 연결할 때 기기 표시를 PlayFab 계정 데이터(UserData)에 쓴다. 다른 기기가 쓰던 값은 덮어쓴다.
///   확인하기    그 뒤로는 로비에 다시 연결할 때와, 온라인으로 있는 동안(로비, 대기방, 게임) CheckSeconds마다 읽는다.
///               내가 쓴 값과 다르면 다른 기기가 나중에 로그인한 것이라 Displaced를 알린다.
///
/// 전용 서버가 없어서 PlayFab 계정 데이터로 정한다. 다른 기기가 로그인한 뒤 이 기기가 알아채기까지 최대 CheckSeconds가 걸린다.
/// 읽거나 쓰지 못하면(연결 문제) 밀려난 것으로 보지 않는다. 연결이 잠깐 불안정한 것만으로 로그인 화면으로 보내지 않으려고다.
/// 혼자 하기(오프라인)에서는 차지하지도 확인하지도 않는다.
/// </summary>
public class LoginDevice
{
    /// <summary>기기 표시를 저장하는 PlayFab 계정 데이터 키</summary>
    public const string UserDataKey = "LoginDevice";

    /// <summary>온라인으로 있는 동안 기기 표시를 다시 읽는 간격(초). 짧을수록 빨리 알아채지만 PlayFab 호출이 늘어난다</summary>
    public const float CheckSeconds = 30f;

    private readonly PlayFabIdentity identity;
    private readonly Action<string> log;

    private string token;       // 이번 로그인에서 이 기기의 표시
    private bool claimed;       // 이번 로그인에서 기기 표시를 계정에 썼는지
    private bool checking;      // 읽는 중 (겹쳐서 읽지 않게)
    private float nextCheckAt;

    /// <summary>다른 기기가 나중에 로그인해서 이 기기가 밀려났는지. 로그인 화면으로 돌아가면(NewLogin) 풀린다</summary>
    public bool Displaced { get; private set; }

    /// <summary>밀려난 것을 처음 알았을 때 한 번 불린다. (PhotonConnection이 로그인 화면으로 보낸다)</summary>
    public event Action DisplacedDetected;

    public LoginDevice(PlayFabIdentity identity, Action<string> log)
    {
        this.identity = identity;
        this.log = log ?? (_ => { });
        NewLogin();
    }

    /// <summary>
    /// 새 로그인으로 본다. 로그인 화면이 뜰 때와 계정이 바뀌었을 때 부른다.
    /// 기기 표시를 새로 만들고, 다음 로비 연결 때 계정에 쓴다. (로그인 화면을 다시 지나면 이 기기가 나중에 로그인한 기기가 된다)
    /// </summary>
    public void NewLogin()
    {
        token = Guid.NewGuid().ToString("N");
        claimed = false;
        Displaced = false;
    }

    /// <summary>
    /// 로비에 연결할 때 부른다. 이번 로그인에서 처음이면 기기 표시를 계정에 쓰고, 이미 썼으면 아직 내 표시인지 확인한다.
    /// 다른 기기에 밀려났으면 false. 읽거나 쓰지 못한 경우는 true다. (연결 문제로 막지 않는다. 쓰지 못했으면 다음 연결 때 다시 쓴다)
    /// </summary>
    public async Task<bool> ClaimOrVerifyAsync()
    {
        if (Displaced) return false;
        if (!claimed) { await ClaimAsync(); return !Displaced; }
        return await VerifyAsync();
    }

    /// <summary>온라인으로 있는 동안 매 프레임 부른다. CheckSeconds마다 기기 표시를 읽는다.</summary>
    public void Tick()
    {
        if (!claimed || Displaced || checking || Time.unscaledTime < nextCheckAt) return;
        nextCheckAt = Time.unscaledTime + CheckSeconds;
        _ = VerifyAsync();
    }

    private async Task ClaimAsync()
    {
        string mine = token;
        PlayFabRest.Result result = await identity.CallAsync("/Client/UpdateUserData",
            new { Data = new Dictionary<string, string> { [UserDataKey] = mine }, Permission = "Private" });

        if (mine != token) return; // 쓰는 동안 로그인 화면으로 돌아갔다. 새 로그인이 다시 쓴다
        if (!result.Ok)
        {
            log($"이 기기를 로그인한 기기로 기록하지 못했습니다. 다음 연결 때 다시 기록합니다 ({result.ErrorCode})");
            return;
        }

        claimed = true;
        nextCheckAt = Time.unscaledTime + CheckSeconds;
        log("이 기기를 로그인한 기기로 기록했습니다. 다른 기기에서 같은 계정으로 로그인하면 이 기기는 로그인 화면으로 갑니다");
    }

    // 계정에 적힌 기기 표시가 아직 내 것인지 읽는다. 다른 기기의 것이면 밀려난 것이다. 읽지 못하면 true (막지 않는다)
    private async Task<bool> VerifyAsync()
    {
        if (!claimed || Displaced) return !Displaced;

        string mine = token;
        checking = true;
        PlayFabRest.Result result;
        try { result = await identity.CallAsync("/Client/GetUserData", new { Keys = new[] { UserDataKey } }); }
        finally { checking = false; }

        if (mine != token) return true; // 읽는 동안 로그인 화면으로 돌아갔다. 이전 로그인의 결과는 쓰지 않는다
        if (!result.Ok)
        {
            log($"로그인한 기기를 확인하지 못해 그대로 둡니다 ({result.ErrorCode})");
            return true;
        }

        string saved = (string)result.Data?["Data"]?[UserDataKey]?["Value"];
        if (string.IsNullOrEmpty(saved) || saved == mine) return true; // 비어 있으면 누가 지운 것이라 밀려난 것으로 보지 않는다

        Displaced = true;
        log("다른 기기에서 같은 계정으로 로그인했습니다");
        DisplacedDetected?.Invoke();
        return false;
    }
}