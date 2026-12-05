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
///   탈주    판이 끝날 때 연결이 없는 사람은 1등이어도 패배로 보고한다. (v1.3.3 6번)
///   봇 취급 접속 중인데 대신 진행된 비율이 기준(GameRecord.BotTreatedAutoRatio)을 넘은 사람은 그 판에서 봇 취급이라 보고하지 않는다.
///           봇 취급을 빼고 남은 사람이 2명 미만이면 판 전체를 보고하지 않는다. 방장도 같은 규칙이다.
///   승리    결과 창과 같다. 파산하지 않은 1등(FinalRank 1)만 승리다. 1등이 탈주했거나 봇 취급이면 아무도 승리하지 않는다. (봇이 1등인 판과 같다)
///   중복    판 번호(GameState.GameKey)를 같이 보내서, 서버가 같은 판을 두 번 세지 않는다.
///
/// 보고하지 못하면 다시 보내지 않는다. (로그만 남긴다) 실패한 판의 전적은 남지 않는다.
/// </summary>
public static class GameReport
{
    /// <summary>서버 함수 이름 (CloudScript/cloudscript.js의 handlers.reportGame)</summary>
    public const string ReportFunction = "reportGame";

    /// <summary>호스트가 게임을 끝냈을 때 부른다. (PhotonConnection이 HostGameService.GameEnded에 연결한다) log는 연결 로그(F2)에 남기는 함수다</summary>
    public static void OnHostGameEnded(GameState state, HostGameService host, System.Action<string> log)
    {
        PhotonConnection photon = PhotonConnection.Instance;
        if (photon == null || state == null || host == null) return;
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
        List<string> excluded = new List<string>(); // 봇 취급한 사람의 계정. 서버가 보고한 사람(방장)이 이 판의 참가자인지 볼 때 같이 본다
        foreach (PlayerState player in state.PlayerStates)
        {
            if (player.IsBot) continue;

            bool left = host.IsDisconnected(player.PlayerId);
            float autoRatio = host.AutoPlayRatio(player.PlayerId);
            if (!left && autoRatio > GameRecord.BotTreatedAutoRatio)
            {
                log($"전적 보고: {player.Nickname}은(는) 접속 중 대신 진행된 비율이 {autoRatio:P0}라 이 판에서 봇 취급합니다 (기록 없음)");
                string botTreated = AccountOf(photon, player.PlayerId);
                if (botTreated != null) excluded.Add(botTreated);
                continue;
            }

            string account = AccountOf(photon, player.PlayerId);
            if (account == null)
            {
                log($"전적 보고: {player.PlayerId}번({player.Nickname})의 계정을 몰라서 뺍니다");
                continue;
            }

            bool won = !left && !player.IsBankrupt && player.FinalRank == 1;
            if (left) log($"전적 보고: {player.Nickname}은(는) 연결이 없어 탈주로 패배를 기록합니다");
            players.Add(new { playFabId = account, won });
        }

        if (players.Count < GameRecord.MinHumans)
        {
            log($"전적 보고: 봇 취급을 빼고 남은 사람이 {players.Count}명이라 이 판은 기록하지 않습니다");
            return;
        }
        _ = SendAsync(photon, state.GameKey, players, excluded, log);
    }

    // 게임 번호 사람의 계정. 사람 기록에 없으면, 나 자신(방장)일 때는 내 계정을 쓴다
    private static string AccountOf(PhotonConnection photon, long playerId)
    {
        string account = photon.Registry.AccountIdOf(playerId);
        if (account != null) return account;
        return playerId == LocalPlayer.Id ? photon.Identity.PlayFabId : null;
    }

    private static async Task SendAsync(PhotonConnection photon, string gameKey, List<object> players, List<string> excluded, System.Action<string> log)
    {
        PlayFabRest.Result result = await photon.Identity.CallAsync("/Client/ExecuteCloudScript",
            new { FunctionName = ReportFunction, FunctionParameter = new { gameKey, players, excluded }, GeneratePlayStreamEvent = false });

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