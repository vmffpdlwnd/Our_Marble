///////////////////////////////////////////////////////////////////////////////////////////////////////
//
// Our Marble 서버 함수 (PlayFab CloudScript, Legacy) — v1.3.3
//
// 올리는 곳: Game Manager → 타이틀 → Automation → CloudScript → Revisions (Legacy) → Upload new revision
// 이 파일 전체를 올리고 새 리비전을 Live로 만든다. (기본 예제 스크립트는 쓰지 않는다. 예제 함수도 아무 클라이언트나 부를 수 있다)
//
// 클라이언트는 ExecuteCloudScript로 부른다. currentPlayerId는 부른 사람의 PlayFab ID로, 서버가 정해서 속일 수 없다.
// 한 번 실행에 서버 API를 15번까지 부를 수 있다(Settings → Limits). http.request는 이 수에 들어가지 않는다.
//
// 비밀 키는 이 파일에 넣지 않는다. Title Internal Data(서버만 읽는 타이틀 데이터)의 AdminSecretKey에 넣는다.
//
///////////////////////////////////////////////////////////////////////////////////////////////////////

var GAMES_STAT = "Games";   // 플레이 횟수 (PlayFabProfile.GamesStat)
var WINS_STAT = "Wins";     // 승리 횟수 (PlayFabProfile.WinsStat)
var MAX_PLAYERS = 4;        // 한 판의 최대 인원 (LocalLobbyHost.MaxPlayersLimit)
var MIN_PLAYERS = 2;        // 기록하는 판의 최소 사람 수. 사람이 1명이면 봇전이라 기록하지 않는다 (GameRecord.MinHumans)
var LAST_REPORT_KEY = "LastReportedGame"; // 호스트가 마지막으로 보고한 판 (부른 사람의 내부 데이터)
var MOVED_TO_KEY = "MovedTo";             // 이메일을 바꿔 옮겨 간 옛 계정의 표시 (PlayFabIdentity.MovedToKey)
var SECRET_KEY_NAME = "AdminSecretKey";   // Title Internal Data에 둔 비밀 키의 이름

// ───────────── 전적 보고 (v1.3.3 4번) ─────────────
//
// 게임이 끝나면 호스트(방장 PC)가 참가자 모두의 결과를 한 번에 보고한다. (GameReport.cs)
// 받는 값: { gameKey: "판 번호", players: [ { playFabId: "...", won: true|false }, ... ], excluded: ["...", ...] }
//   players: 기록할 사람. 봇은 넣지 않는다. 2명 이상이어야 한다. 탈주한 사람은 won: false로 들어 있다
//   excluded: 접속 중 AFK로 봇 취급해 기록하지 않는 사람 (v1.3.3 6번). 기록하지 않고, 보고한 사람이 참가자인지 볼 때만 쓴다
// 돌려주는 값: { ok: true, recorded: 기록한 사람 수 } 또는 { ok: true, duplicate: true } (이미 보고한 판)
//
// 지금은 호스트가 보낸 결과를 믿는다. 호스트가 결과를 꾸미는 것은 v1.3.3 7번(맞대조)에서 막는다.
handlers.reportGame = function (args) {
    var gameKey = args && args.gameKey;
    var players = args && args.players;
    var excluded = (args && Array.isArray(args.excluded)) ? args.excluded : [];

    if (typeof gameKey !== "string" || gameKey.length < 1 || gameKey.length > 64) return fail("BAD_GAME_KEY");
    if (!Array.isArray(players) || players.length > MAX_PLAYERS) return fail("BAD_PLAYERS");
    if (players.length < MIN_PLAYERS) return fail("BOT_GAME"); // 봇전은 기록하지 않는다 (v1.3.3 5번)

    var winners = 0, includesCaller = false, seen = {};
    for (var i = 0; i < players.length; i++) {
        var p = players[i];
        if (!p || typeof p.playFabId !== "string" || p.playFabId.length === 0) return fail("BAD_PLAYER");
        if (seen[p.playFabId]) return fail("DUPLICATE_PLAYER");
        seen[p.playFabId] = true;
        if (p.won === true) winners++;
        if (p.playFabId === currentPlayerId) includesCaller = true;
    }
    if (winners > 1) return fail("TOO_MANY_WINNERS");
    if (excluded.indexOf(currentPlayerId) >= 0) includesCaller = true; // 방장이 봇 취급돼도 그 판의 참가자다
    if (!includesCaller) return fail("CALLER_NOT_IN_GAME"); // 보고하는 호스트도 그 판의 참가자다

    // 같은 판을 두 번 보고하지 않는다 (방장이 바뀌거나 다시 보내도 한 번만 센다)
    var last = server.GetUserInternalData({ PlayFabId: currentPlayerId, Keys: [LAST_REPORT_KEY] });
    if (last.Data && last.Data[LAST_REPORT_KEY] && last.Data[LAST_REPORT_KEY].Value === gameKey) return { ok: true, duplicate: true };

    var recorded = 0;
    for (var j = 0; j < players.length; j++) {
        var record = readRecord(players[j].playFabId);
        server.UpdatePlayerStatistics({
            PlayFabId: players[j].playFabId,
            Statistics: [
                { StatisticName: GAMES_STAT, Value: record.games + 1 },
                { StatisticName: WINS_STAT, Value: record.wins + (players[j].won === true ? 1 : 0) }
            ]
        });
        recorded++;
    }

    server.UpdateUserInternalData({ PlayFabId: currentPlayerId, Data: { LastReportedGame: gameKey } });
    log.info("reportGame " + gameKey + ": " + recorded + "명 기록");
    return { ok: true, recorded: recorded };
};

// ───────────── 이메일 변경: 데이터 넘김과 옛 계정 삭제 (v1.3.3 3번, PlayFabIdentity.ChangeEmailAsync) ─────────────
//
// 옛 계정의 세션으로 부른다. (currentPlayerId = 옛 계정)
//   { check: true }        준비됐는지만 묻는다. 비밀 키가 들어 있으면 { ok: true }
//   { newTicket: "..." }   새 계정의 세션 티켓으로 새 계정이 부른 사람의 것인지 확인하고,
//                          옛 계정의 전적을 새 계정에 넘긴 뒤, 옛 계정에 옮겨 간 표시를 남기고 옛 계정을 지운다. → { ok: true }
// 몇 번을 다시 불러도 결과가 같다. (전적은 더하지 않고 같은 값으로 쓴다) 그래서 중간에 실패하면 클라이언트가 다시 부르면 된다.
handlers.moveAccount = function (args) {
    var key = readSecretKey();
    if (args && args.check === true) return key ? { ok: true } : fail("NO_SECRET_KEY");
    if (!key) return fail("NO_SECRET_KEY");

    var ticket = args && args.newTicket;
    if (typeof ticket !== "string" || ticket.length === 0) return fail("NO_TICKET");

    // 새 계정이 부른 사람의 것인지: 새 계정의 세션 티켓은 그 계정으로 로그인한 사람만 가지고 있다
    var auth = server.AuthenticateSessionTicket({ SessionTicket: ticket });
    var newId = auth && auth.UserInfo && auth.UserInfo.PlayFabId;
    if (!newId) return fail("BAD_TICKET");
    if (newId === currentPlayerId) return fail("SAME_ACCOUNT");

    // 전적 넘기기: 옛 계정의 값을 새 계정에 그대로 쓴다
    var record = readRecord(currentPlayerId);
    server.UpdatePlayerStatistics({
        PlayFabId: newId,
        Statistics: [
            { StatisticName: GAMES_STAT, Value: record.games },
            { StatisticName: WINS_STAT, Value: record.wins }
        ]
    });

    // 옮겨 간 표시: 지워지기 전에 옛 이메일로 로그인하면 클라이언트가 이 표시를 보고 막는다
    var moved = {};
    moved[MOVED_TO_KEY] = newId;
    server.UpdateUserReadOnlyData({ PlayFabId: currentPlayerId, Data: moved });

    // 옛 계정 삭제 (관리자 API). PlayFab이 대기열에 넣고 천천히 지운다. 다 지워지면 옛 이메일을 다른 계정이 쓸 수 있다
    var response = http.request(
        "https://" + script.titleId + ".playfabapi.com/Admin/DeleteMasterPlayerAccount",
        "post",
        JSON.stringify({ PlayFabId: currentPlayerId }),
        "application/json",
        { "X-SecretKey": key });

    var parsed = null;
    try { parsed = JSON.parse(response); } catch (e) { }
    if (!parsed || parsed.code !== 200) {
        log.error("moveAccount: 옛 계정을 지우지 못했습니다", { response: response });
        return fail("DELETE_FAILED");
    }

    log.info("moveAccount: " + currentPlayerId + " → " + newId + " (전적 " + record.games + "판 " + record.wins + "승을 넘기고 옛 계정을 지웁니다)");
    return { ok: true };
};

// ───────────── 도우미 ─────────────

function fail(reason) {
    log.error("실패: " + reason);
    return { ok: false, reason: reason };
}

// 플레이 횟수와 승리 횟수. 한 번도 기록하지 않은 통계는 목록에 없다 (0으로 본다)
function readRecord(playFabId) {
    var result = server.GetPlayerStatistics({ PlayFabId: playFabId, StatisticNames: [GAMES_STAT, WINS_STAT] });
    var games = 0, wins = 0;
    var list = (result && result.Statistics) || [];
    for (var i = 0; i < list.length; i++) {
        if (list[i].StatisticName === GAMES_STAT) games = list[i].Value;
        else if (list[i].StatisticName === WINS_STAT) wins = list[i].Value;
    }
    return { games: games, wins: wins };
}

// Title Internal Data의 비밀 키. 없으면 null
function readSecretKey() {
    var result = server.GetTitleInternalData({ Keys: [SECRET_KEY_NAME] });
    var value = result && result.Data && result.Data[SECRET_KEY_NAME];
    return value ? value : null;
}