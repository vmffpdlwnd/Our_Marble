using System.Collections.Generic;
using System.Threading.Tasks;

/// <summary>
/// 전적은 호스트가 관리한다 (v1.3.3 4번). 게임이 끝나면 호스트(방장 PC)가 참가자 모두의 결과를 서버 함수 reportGame에 한 번에 보고한다.
/// 각자 자기 전적을 쓰지 않는다. (클라이언트의 통계 쓰기는 Game Manager에서 끈다)
///
///   누가    HostGameService.GameEnded를 들은 이 PC. 호스트는 방장 PC에서만 돌므로 방장만 보고한다.
///   언제    온라인 방의 게임이 끝났을 때. 혼자 하기(오프라인)에서는 보고하지 않는다.
///   봇전    시작할 때 사람이 1명이면 봇전이라 보고하지 않는다. (v1.3.3 5번, GameRecord.IsRecorded)
///   누구를  봇을 뺀 참가자 모두. 나간 사람도 사람 기록(PlayerRegistry)에 계정이 남아 있으면 같이 보고해서, 탈주해도 패배가 남는다.
///   승리    결과 창과 같다. 파산하지 않은 1등(FinalRank 1)만 승리다.
///   중복    판 번호(GameState.GameKey)를 같이 보내서, 서버가 같은 판을 두 번 세지 않는다.
///
/// 보고하지 못하면 다시 보내지 않는다. (로그만 남긴다) 실패한 판의 전적은 남지 않는다.
/// </summary>
public static class GameReport
{
    /// <summary>서버 함수 이름 (CloudScript/cloudscript.js의 handlers.reportGame)</summary>
    public const string ReportFunction = "reportGame";

    /// <summary>호스트가 게임을 끝냈을 때 부른다. (PhotonConnection이 HostGameService.GameEnded에 연결한다) log는 연결 로그(F2)에 남기는 함수다</summary>
    public static void OnHostGameEnded(GameState state, System.Action<string> log)
    {
        PhotonConnection photon = PhotonConnection.Instance;
        if (photon == null || state == null) return;
        if (!photon.LobbyBridge.IsActive || photon.OfflineMode) return; // 혼자 하기는 기록하지 않는다

        if (!GameRecord.IsRecorded(state.PlayerStates))
        {
            log("전적 보고: 사람이 1명인 봇전이라 기록하지 않습니다");
            return;
        }

        if (string.IsNullOrEmpty(state.GameKey))
        {
            log("전적 보고: 판 번호가 없는 게임이라 보고하지 않습니다 (예전 상태에서 이어받은 게임)");
            return;
        }

        List<object> players = new List<object>();
        foreach (PlayerState player in state.PlayerStates)
        {
            if (player.IsBot) continue;

            string account = AccountOf(photon, player.PlayerId);
            if (account == null)
            {
                log($"전적 보고: {player.PlayerId}번({player.Nickname})의 계정을 몰라서 뺍니다");
                continue;
            }

            players.Add(new { playFabId = account, won = !player.IsBankrupt && player.FinalRank == 1 });
        }

        if (players.Count == 0) return;
        _ = SendAsync(photon, state.GameKey, players, log);
    }

    // 게임 번호 사람의 계정. 사람 기록에 없으면, 나 자신(방장)일 때는 내 계정을 쓴다
    private static string AccountOf(PhotonConnection photon, long playerId)
    {
        string account = photon.Registry.AccountIdOf(playerId);
        if (account != null) return account;
        return playerId == LocalPlayer.Id ? photon.Identity.PlayFabId : null;
    }

    private static async Task SendAsync(PhotonConnection photon, string gameKey, List<object> players, System.Action<string> log)
    {
        PlayFabRest.Result result = await photon.Identity.CallAsync("/Client/ExecuteCloudScript",
            new { FunctionName = ReportFunction, FunctionParameter = new { gameKey, players }, GeneratePlayStreamEvent = false });

        if (!result.Ok)
        {
            log($"전적 보고: 서버 함수를 부르지 못했습니다 ({result.ErrorCode})");
            return;
        }

        // 함수가 없거나 함수 안에서 오류가 나도 호출 자체는 성공으로 오고, 오류는 Error에 담긴다
        Newtonsoft.Json.Linq.JToken error = result.Data?["Error"];
        if (error != null && error.Type != Newtonsoft.Json.Linq.JTokenType.Null)
        {
            log($"전적 보고: 서버 함수가 실패했습니다 ({(string)error["Error"]} {(string)error["Message"]})");
            return;
        }

        Newtonsoft.Json.Linq.JToken answer = result.Data?["FunctionResult"];
        if ((bool?)answer?["ok"] != true)
        {
            log($"전적 보고: 서버가 받지 않았습니다 ({(string)answer?["reason"]})");
            return;
        }

        log((bool?)answer["duplicate"] == true
            ? "전적 보고: 이미 보고한 판입니다"
            : $"전적 보고: {players.Count}명의 결과를 기록했습니다");

        // 내 전적도 바뀌었으니 다시 받아 온다
        _ = photon.Profile.SyncRecordAsync();
    }
}