using System.Collections.Generic;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using UnityEngine;

/// <summary>
/// 전적은 호스트가 관리하고, 참가자의 보고와 맞대 본 뒤에 기록한다 (v1.3.3 4번, 9번 맞대조). 서버 쪽은 cloudscript/cloudscript.js에 있다.
/// 각자 자기 전적을 쓰지 않는다. (클라이언트의 통계 쓰기는 Game Manager에서 끈다)
///
///   호스트  HostGameService.GameEnded를 들은 이 PC(방장)가 참가자 모두의 결과를 reportGame에 보낸다. 서버는 바로 쓰지 않고 적어 둔다.
///   참가자  결과 창을 볼 때 자기 화면의 승자를 reportResult에 보낸다. (UIManager.ShowGameResultPopup이 SendMyResult를 부른다)
///           게임이 끝날 때 끊겨 있다가 돌아와 결과를 본 사람(v1.3.3 8번)도 이때 보낸다.
///   확정    참가자 보고가 다 오면 서버가 바로 확정한다. 안 온 사람이 있으면 호스트 보고 10분 뒤에 확정한다.
///           서버 함수는 타이머가 없어서, 방장이 10분 뒤에 settleGame을 부르고, 로비에 들어올 때마다 확정되지 않은 판을 settleGame으로 확인한다.
///   규칙    승자만 비교한다. 호스트 결과가 기본이고, 다른 쪽 표가 더 많을 때만 그쪽을 따른다(표가 같으면 호스트). 2명 판에서 서로 다르면 무효다.
///
///   봇전    시작할 때 사람이 1명이면 봇전이라 보고하지 않는다. (v1.3.3 5번, GameRecord.IsRecorded)
///   누구를  봇을 뺀 참가자 모두. 나간 사람도 사람 기록(PlayerRegistry)에 계정이 남아 있으면 같이 보고해서, 탈주해도 패배가 남는다.
///   탈주    파산 신청(파산)과, 잠수 라운드가 절반 이상인 사람(HostGameService.IsDeserted)은 패배다. 방장도 같은 규칙이다. (v1.3.3 7번)
///   승리    결과 창과 같다. 파산하지 않았고 탈주가 아닌 첫 등수(RankingRules.FindWinner)다. 1등이 탈주했으면 다음 등수가 승자다.
///   중복    판 번호(GameState.GameKey)를 같이 보내서, 서버가 같은 판을 두 번 세지 않는다.
///   제재    확정할 때 서버가 경고와 제재 단계도 정한다 (v1.3.3 11번). 확정된 승자와 다른 승자를 보고하면 오르고, 탈주하지 않고 끝까지 한 판이면 내려가는 쪽으로 센다.
///           그래서 탈주한 사람(deserted)을 같이 보낸다. 이 PC가 막고 안내하는 일은 SanctionRules와 PhotonLobbyBridge가 한다.
///
/// 보고하지 못하면 다시 보내지 않는다. (로그만 남긴다) 호스트 보고가 실패한 판의 전적은 남지 않는다.
/// </summary>
public static class GameReport
{
    /// <summary>서버 함수 이름 (cloudscript/cloudscript.js의 handlers)</summary>
    public const string ReportFunction = "reportGame";     // 호스트의 보고
    public const string ResultFunction = "reportResult";   // 참가자의 보고 (v1.3.3 9번)
    public const string SettleFunction = "settleGame";     // 10분이 지난 판 확정 (v1.3.3 9번)

    private const string PendingKey = "Record.PendingGame"; // 확정되지 않은 판 번호. 로비에 들어올 때 확정됐는지 확인한다
    private const int SettleDelaySeconds = 10 * 60 + 15;    // 방장이 확정을 부르는 때. 서버의 10분보다 조금 늦게 부른다

    private static string lastVotedGame; // 이 PC가 마지막으로 참가자 보고를 보낸 판. 같은 판을 두 번 보내지 않는다

    // ───────────── 호스트 ─────────────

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

        // 승자: 결과 창과 같은 기준. 등수(FinalRank) 순으로 보며 파산하지 않았고 탈주가 아닌 첫 사람
        List<long> deserted = host.DesertedPlayerIds();
        PlayerState winner = WinnerOf(state, deserted);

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

            if (deserted.Contains(player.PlayerId)) log($"전적 보고: {player.Nickname}은(는) 오랜 잠수로 탈주 처리해 패배를 기록합니다");
            // id: 참가자는 승자를 게임 번호로 보내서, 서버가 이것으로 계정을 찾는다 (v1.3.3 9번)
            // deserted: 탈주(파산 신청, 오랜 잠수)한 판은 경고 단계를 내리는 "끝까지 한 판"으로 세지 않는다 (v1.3.3 11번)
            players.Add(new
            {
                playFabId = account,
                id = player.PlayerId,
                won = winner != null && winner.PlayerId == player.PlayerId,
                deserted = deserted.Contains(player.PlayerId) || host.DeclaredBankruptcy(player.PlayerId),
            });
        }

        if (players.Count < GameRecord.MinHumans) return;
        _ = HostReportAsync(photon, state.GameKey, players, log);
    }

    private static async Task HostReportAsync(PhotonConnection photon, string gameKey, List<object> players, System.Action<string> log)
    {
        string answer = await CallAsync(photon, ReportFunction, new { gameKey, players }, "전적 보고", log);
        if (answer == null) return;

        HandleAnswer(photon, gameKey, answer, "전적 보고", log);

        // 보고가 안 온 사람이 있으면 10분 뒤에 확정을 부른다. 그 전에 다 오면 서버가 이미 확정했고, 확정 호출은 "gone"으로 끝난다
        if (answer == "pending")
        {
            await Task.Delay(SettleDelaySeconds * 1000);
            await SettleAsync(photon, gameKey, log);
        }
    }

    // ───────────── 참가자 (v1.3.3 9번) ─────────────

    /// <summary>
    /// 결과 창을 볼 때 내 화면의 승자를 서버에 보낸다. (UIManager.ShowGameResultPopup) 방장이 맞대 볼 표다.
    /// 이 PC가 이 판의 호스트면 보내지 않는다. (호스트의 표는 호스트 보고다) 혼자 하기, 봇전, 판 번호가 없는 게임도 보내지 않는다.
    /// </summary>
    /// <param name="winner">결과 창이 승자로 보여 준 사람 (탈주 처리한 사람을 뺀 첫 등수). 없거나 봇이면 사람 승자가 없다는 표다</param>
    public static void SendMyResult(GameState state, PlayerState winner)
    {
        PhotonConnection photon = PhotonConnection.Instance;
        if (photon == null || state == null) return;
        if (!photon.LobbyBridge.IsActive || photon.OfflineMode) return;
        if (string.IsNullOrEmpty(state.GameKey) || state.GameKey == lastVotedGame) return;
        if (!GameRecord.IsRecorded(state.PlayerStates)) return;
        if (!state.PlayerStates.Exists(p => p.PlayerId == LocalPlayer.Id)) return;

        HostGameService host = HostGameService.Current;
        if (host != null && host.DebugState != null && host.DebugState.GameKey == state.GameKey) return; // 내가 이 판의 호스트다

        lastVotedGame = state.GameKey;
        long winnerId = winner != null && !winner.IsBot ? winner.PlayerId : -1; // 봇이 이겼으면 사람 승자가 없다
        _ = VoteAsync(photon, state.GameKey, winnerId, photon.WriteLog);
    }

    private static async Task VoteAsync(PhotonConnection photon, string gameKey, long winnerId, System.Action<string> log)
    {
        string answer = await CallAsync(photon, ResultFunction, new { gameKey, winnerId }, "결과 보고", log);
        if (answer != null) HandleAnswer(photon, gameKey, answer, "결과 보고", log);
    }

    // ───────────── 확정 ─────────────

    /// <summary>확정되지 않은 판이 있으면 서버에 확정을 부탁한다. 로비 씬에 들어올 때 부른다. (PhotonAutoStart) 10분이 안 지났으면 그대로 둔다</summary>
    public static async Task SettlePendingAsync()
    {
        PhotonConnection photon = PhotonConnection.Instance;
        if (photon == null || !photon.LobbyBridge.IsActive || photon.OfflineMode) return;

        string gameKey = PlayerPrefs.GetString(PendingKey, "");
        if (string.IsNullOrEmpty(gameKey)) return;

        await SettleAsync(photon, gameKey, photon.WriteLog);
    }

    private static async Task SettleAsync(PhotonConnection photon, string gameKey, System.Action<string> log)
    {
        string answer = await CallAsync(photon, SettleFunction, new { gameKey }, "전적 확정", log);
        if (answer != null) HandleAnswer(photon, gameKey, answer, "전적 확정", log);
    }

    // 서버의 답(state)에 따라 확정되지 않은 판을 기억하거나 지운다. 기록됐으면 내 전적을 다시 받아 온다
    private static void HandleAnswer(PhotonConnection photon, string gameKey, string state, string what, System.Action<string> log)
    {
        switch (state)
        {
            case "pending":
                PlayerPrefs.SetString(PendingKey, gameKey);
                log($"{what}: 서버가 받았습니다. 다른 사람의 보고를 기다립니다");
                break;
            case "recorded":
                log($"{what}: 맞대 보고 결과를 기록했습니다");
                break;
            case "void":
                log($"{what}: 2명 판에서 승자가 서로 달라 무효가 됐습니다");
                break;
            case "duplicate":
                log($"{what}: 이미 보고한 판입니다");
                break;
            default:
                log($"{what}: 이미 확정됐거나 없는 판입니다");
                break;
        }

        if (state != "pending" && PlayerPrefs.GetString(PendingKey, "") == gameKey) PlayerPrefs.DeleteKey(PendingKey);
        if (state == "recorded" || state == "gone") _ = photon.Profile.SyncRecordAsync(); // 내 전적이 바뀌었을 수 있다
    }

    // ───────────── 도우미 ─────────────

    // 서버 함수를 부르고 답의 state를 돌려준다. 실패하면 로그를 남기고 null
    private static async Task<string> CallAsync(PhotonConnection photon, string function, object parameter, string what, System.Action<string> log)
    {
        PlayFabRest.Result result = await photon.Identity.CallAsync("/Client/ExecuteCloudScript",
            new { FunctionName = function, FunctionParameter = parameter, GeneratePlayStreamEvent = false });

        if (!result.Ok)
        {
            log($"{what}: 서버 함수를 부르지 못했습니다 ({result.ErrorCode})");
            return null;
        }

        // 함수가 없거나 함수 안에서 오류가 나도 호출 자체는 성공으로 오고, 오류는 Error에 담긴다
        JToken error = result.Data?["Error"];
        if (error != null && error.Type != JTokenType.Null)
        {
            log($"{what}: 서버 함수가 실패했습니다 ({(string)error["Error"]} {(string)error["Message"]})");
            return null;
        }

        JToken answer = result.Data?["FunctionResult"];
        if ((bool?)answer?["ok"] != true)
        {
            log($"{what}: 서버가 받지 않았습니다 ({(string)answer?["reason"]})");
            return null;
        }

        return (string)answer["state"] ?? "gone";
    }

    // 결과 창과 같은 기준의 승자 (RankingRules.FindWinner). 봇일 수도 있다
    private static PlayerState WinnerOf(GameState state, ICollection<long> deserted)
    {
        List<PlayerState> ranked = new List<PlayerState>(state.PlayerStates);
        ranked.Sort((a, b) => a.FinalRank.CompareTo(b.FinalRank));
        return RankingRules.FindWinner(ranked, deserted);
    }

    // 게임 번호 사람의 계정. 사람 기록에 없으면, 나 자신(방장)일 때는 내 계정을 쓴다
    private static string AccountOf(PhotonConnection photon, long playerId)
    {
        string account = photon.Registry.AccountIdOf(playerId);
        if (account != null) return account;
        return playerId == LocalPlayer.Id ? photon.Identity.PlayFabId : null;
    }
}