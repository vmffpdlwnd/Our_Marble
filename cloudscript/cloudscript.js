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

// ───────────── 전적 보고와 맞대조 (v1.3.3 4번, 9번) ─────────────
//
// 전적은 호스트(방장 PC)가 관리하지만, 바로 쓰지 않고 참가자의 보고와 맞대 본 뒤에 쓴다. (GameReport.cs)
//
//   1. 게임이 끝나면 호스트가 참가자 모두의 결과를 reportGame으로 보낸다. 서버는 판 번호별로 Title Internal Data에 적어 둔다.
//   2. 참가자는 결과 창을 볼 때 자기 화면의 승자를 reportResult로 보낸다. 서버는 그 사람의 내부 데이터(MatchReport)에 적어 둔다.
//      호스트보다 먼저 와도 된다. (한 사람은 게임 하나에만 있어서 한 칸이면 된다)
//   3. 참가자 모두의 보고가 오면 바로, 안 온 사람이 있으면 호스트 보고 10분 뒤에 확정한다.
//      서버 함수는 타이머가 없어서, 다음 보고나 settleGame(방장의 10분 뒤 호출, 로비 연결 때 호출)이 확정한다.
//
// 확정 규칙 (decide): 승자만 비교한다. 호스트의 표를 기본으로 하고, 다른 쪽 표가 더 많을 때만 그쪽을 따른다(표가 같으면 호스트).
// 2명 판에서 서로 다르면 누가 맞는지 알 수 없어 무효다(아무도 기록하지 않는다). 보고가 안 온 사람은 비교에서 뺀다.
// 탈주와 잠수 판정은 호스트만 아는 정보라 맞대 보지 않는다.
//
// 돌려주는 값: { ok: true, state: "pending" | "recorded" | "void" | "duplicate" | "gone" } 또는 { ok: false, reason: "..." }
//   pending: 아직 확정하지 않았다   recorded: 확정해서 기록했다   void: 무효로 확정했다
//   duplicate: 이미 보고한 판이다   gone: 이미 확정됐거나 없는 판이다
//
// 한 번 실행에 서버 API를 15번까지 부를 수 있다. 확정은 13번 안에 끝난다. (판 1 + 보고 3 + 판 지우기 1 + 전적 읽기/쓰기 8)
// 같은 판을 두 곳에서 동시에 확정하면 두 번 셀 수 있다. 확정할 때 판을 먼저 지워서 그 틈을 줄인다.

var GAME_KEY_PREFIX = "Game_";            // 호스트 보고를 적어 두는 Title Internal Data 이름 앞부분 (뒤에 판 번호)
var MATCH_REPORT_KEY = "MatchReport";     // 참가자 보고를 적어 두는 내부 데이터 이름
var SETTLE_AFTER_MS = 10 * 60 * 1000;     // 안 온 보고를 기다리는 시간 10분 (LocalLobbyHost.ResultHoldSeconds와 같다)
var NONE = "none";                        // 사람 승자가 없다 (봇이 이김)

// 호스트의 보고
// 받는 값: { gameKey: "판 번호", players: [ { playFabId: "...", id: 게임 번호, won: true|false }, ... ] }
//   players: 기록할 사람. 봇은 넣지 않는다. 2명 이상이어야 한다. 탈주한 사람은 won: false로 들어 있다
//   id: 그 사람의 게임 번호. 참가자는 승자를 게임 번호로 보내서, 이것으로 계정을 찾는다
handlers.reportGame = function (args) {
    var gameKey = args && args.gameKey;
    var players = args && args.players;

    if (!isGameKey(gameKey)) return fail("BAD_GAME_KEY");
    if (!Array.isArray(players) || players.length > MAX_PLAYERS) return fail("BAD_PLAYERS");
    if (players.length < MIN_PLAYERS) return fail("BOT_GAME"); // 봇전은 기록하지 않는다 (v1.3.3 5번)

    var winners = 0, includesCaller = false, seenAccounts = {}, seenIds = {}, list = [];
    for (var i = 0; i < players.length; i++) {
        var p = players[i];
        if (!p || typeof p.playFabId !== "string" || p.playFabId.length === 0) return fail("BAD_PLAYER");
        if (typeof p.id !== "number") return fail("BAD_PLAYER_ID");
        if (seenAccounts[p.playFabId] || seenIds[p.id]) return fail("DUPLICATE_PLAYER");
        seenAccounts[p.playFabId] = true;
        seenIds[p.id] = true;
        if (p.won === true) winners++;
        if (p.playFabId === currentPlayerId) includesCaller = true;
        list.push({ playFabId: p.playFabId, id: p.id, won: p.won === true });
    }
    if (winners > 1) return fail("TOO_MANY_WINNERS");
    if (!includesCaller) return fail("CALLER_NOT_IN_GAME"); // 보고하는 호스트도 그 판의 참가자다

    // 같은 판을 두 번 보고하지 않는다 (방장이 바뀌거나 다시 보내도 한 번만 센다)
    var last = server.GetUserInternalData({ PlayFabId: currentPlayerId, Keys: [LAST_REPORT_KEY] });
    if (last.Data && last.Data[LAST_REPORT_KEY] && last.Data[LAST_REPORT_KEY].Value === gameKey) return { ok: true, state: "duplicate" };

    var game = { host: currentPlayerId, players: list, at: Date.now() };
    var lastData = {};
    lastData[LAST_REPORT_KEY] = gameKey;

    // 참가자의 보고가 이미 다 와 있으면 적어 두지 않고 바로 확정한다
    var reports = readReports(gameKey, game);
    if (reports.missing === 0) {
        server.UpdateUserInternalData({ PlayFabId: currentPlayerId, Data: lastData });
        return { ok: true, state: finish(gameKey, game, reports.votes, false) };
    }

    server.SetTitleInternalData({ Key: GAME_KEY_PREFIX + gameKey, Value: JSON.stringify(game) });
    server.UpdateUserInternalData({ PlayFabId: currentPlayerId, Data: lastData });
    log.info("reportGame " + gameKey + ": 호스트 보고를 받았습니다 (보고를 기다리는 사람 " + reports.missing + "명)");
    return { ok: true, state: "pending" };
};

// 참가자의 보고
// 받는 값: { gameKey: "판 번호", winnerId: 자기 화면의 승자 게임 번호 (사람 승자가 없으면 -1) }
handlers.reportResult = function (args) {
    var gameKey = args && args.gameKey;
    var winnerId = args && args.winnerId;
    if (!isGameKey(gameKey)) return fail("BAD_GAME_KEY");
    if (typeof winnerId !== "number") return fail("BAD_WINNER");

    var game = readGame(gameKey);
    if (game) {
        if (game.host === currentPlayerId) return { ok: true, state: "pending" }; // 호스트의 표는 호스트 보고다
        if (!findPlayer(game, currentPlayerId)) return fail("CALLER_NOT_IN_GAME");
    }

    // 호스트 보고가 아직 없어도 적어 둔다. 호스트가 보고할 때 읽는다
    var data = {};
    data[MATCH_REPORT_KEY] = JSON.stringify({ gameKey: gameKey, winnerId: winnerId });
    server.UpdateUserInternalData({ PlayFabId: currentPlayerId, Data: data });

    if (!game) return { ok: true, state: "pending" }; // 호스트 보고 전이거나, 이미 확정된 판
    return { ok: true, state: trySettle(gameKey, game) };
};

// 10분이 지났으면 확정한다. 판에 참가하지 않은 사람이 불러도 된다 (확정할 때가 됐는지는 서버가 정한다)
// 받는 값: { gameKey: "판 번호" }
handlers.settleGame = function (args) {
    var gameKey = args && args.gameKey;
    if (!isGameKey(gameKey)) return fail("BAD_GAME_KEY");

    var game = readGame(gameKey);
    if (!game) return { ok: true, state: "gone" };
    return { ok: true, state: trySettle(gameKey, game) };
};

// 보고가 다 왔거나 10분이 지났으면 확정한다
function trySettle(gameKey, game) {
    var reports = readReports(gameKey, game);
    var expired = Date.now() >= game.at + SETTLE_AFTER_MS;
    if (reports.missing > 0 && !expired) return "pending";
    return finish(gameKey, game, reports.votes, true);
}

// 확정해서 기록한다. stored: 판을 Title Internal Data에 적어 두었는지 (먼저 지운다)
function finish(gameKey, game, votes, stored) {
    if (stored) server.SetTitleInternalData({ Key: GAME_KEY_PREFIX + gameKey, Value: null });

    var result = decide(game, votes);
    if (result.isVoid) {
        log.info("맞대조 " + gameKey + ": 2명 판에서 승자가 서로 달라 무효입니다");
        return "void";
    }

    for (var i = 0; i < game.players.length; i++) {
        var account = game.players[i].playFabId;
        var record = readRecord(account);
        server.UpdatePlayerStatistics({
            PlayFabId: account,
            Statistics: [
                { StatisticName: GAMES_STAT, Value: record.games + 1 },
                { StatisticName: WINS_STAT, Value: record.wins + (account === result.winner ? 1 : 0) }
            ]
        });
    }

    log.info("맞대조 " + gameKey + ": 승자 " + result.winner + (result.overruled ? " (호스트와 달라 다수를 따름)" : "")
        + ", 참가자 보고 " + votes.length + "개, " + game.players.length + "명 기록");
    return "recorded";
}

// 승자를 정한다. votes: 호스트를 뺀 참가자의 표 (계정 또는 NONE)
// → { winner: 계정 또는 NONE, overruled: 호스트와 다른지 } 또는 { isVoid: true }
function decide(game, votes) {
    var hostVote = NONE;
    for (var i = 0; i < game.players.length; i++)
        if (game.players[i].won) hostVote = game.players[i].playFabId;

    if (game.players.length === 2 && votes.length === 1 && votes[0] !== hostVote) return { isVoid: true };

    var counts = {};
    counts[hostVote] = 1;
    for (var j = 0; j < votes.length; j++) counts[votes[j]] = (counts[votes[j]] || 0) + 1;

    // 호스트의 표보다 많은 표를 받은 쪽이 하나뿐일 때만 따른다
    var best = hostVote, bestCount = counts[hostVote], tied = false;
    for (var key in counts) {
        if (key === hostVote) continue;
        if (counts[key] > bestCount) { best = key; bestCount = counts[key]; tied = false; }
        else if (counts[key] === bestCount && best !== hostVote) tied = true;
    }
    if (tied) best = hostVote;
    return { winner: best, overruled: best !== hostVote };
}

// 호스트를 뺀 참가자의 보고를 읽는다. 이 판의 보고가 아니면 안 온 것으로 본다
// → { votes: [계정 또는 NONE, ...], missing: 안 온 사람 수 }
function readReports(gameKey, game) {
    var votes = [], missing = 0;
    for (var i = 0; i < game.players.length; i++) {
        var account = game.players[i].playFabId;
        if (account === game.host) continue;

        var report = null;
        var data = server.GetUserInternalData({ PlayFabId: account, Keys: [MATCH_REPORT_KEY] });
        var value = data && data.Data && data.Data[MATCH_REPORT_KEY] && data.Data[MATCH_REPORT_KEY].Value;
        try { report = value ? JSON.parse(value) : null; } catch (e) { report = null; }

        if (!report || report.gameKey !== gameKey) { missing++; continue; }
        var winner = findPlayerById(game, report.winnerId);
        votes.push(winner ? winner.playFabId : NONE); // 사람이 아닌 번호(봇, -1)는 사람 승자가 없다는 표다
    }
    return { votes: votes, missing: missing };
}

function readGame(gameKey) {
    var name = GAME_KEY_PREFIX + gameKey;
    var result = server.GetTitleInternalData({ Keys: [name] });
    var value = result && result.Data && result.Data[name];
    if (!value) return null;
    try { return JSON.parse(value); } catch (e) { return null; }
}

function findPlayer(game, playFabId) {
    for (var i = 0; i < game.players.length; i++) if (game.players[i].playFabId === playFabId) return game.players[i];
    return null;
}

function findPlayerById(game, id) {
    for (var i = 0; i < game.players.length; i++) if (game.players[i].id === id) return game.players[i];
    return null;
}

function isGameKey(gameKey) {
    return typeof gameKey === "string" && gameKey.length >= 1 && gameKey.length <= 64;
}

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