///////////////////////////////////////////////////////////////////////////////////////////////////////
//
// Our Marble 서버 함수 (PlayFab CloudScript, Legacy) — v1.3.3
//
// 올리는 곳: Game Manager → 타이틀 → Live Ops → CloudScript → Revisions (Legacy) → Upload new revision
// 이 파일 전체를 올리고 새 리비전을 Live로 만든다. Live로 바꾸는 때는 그 버전의 마지막 "배포 전 서버 적용과 확인"이다. (docs/작업규칙.md "배포 절차")
// (기본 예제 스크립트는 쓰지 않는다. 예제 함수도 아무 클라이언트나 부를 수 있다)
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
// 이메일을 바꿀 때 새 계정에 그대로 옮기는 플레이어 데이터 (v1.4.2 3번). 계정에 저장하는 것이 늘면 여기에도 넣는다
// 업적(AchievementRules.UserDataKey), 친구와 차단(FriendRemote.FriendsKey, BlockedKey), 꾸미기(CosmeticService.LoadoutKey, v1.4.2 5번)
var MOVED_DATA_KEYS = ["Achievements", "Friends", "Blocked", "Loadout"];
var SECRET_KEY_NAME = "AdminSecretKey";   // Title Internal Data에 둔 비밀 키의 이름

// ───────────── 전적 보고와 맞대조 (v1.3.3 4번, 9번) ─────────────
//
// 전적은 호스트(방장 PC)가 관리하지만, 바로 쓰지 않고 참가자의 보고와 맞대 본 뒤에 쓴다. (GameReport.cs)
//
//   1. 게임이 끝나면 호스트가 참가자 모두의 결과를 reportGame으로 보낸다. 서버는 판 번호별로 Title Internal Data에 적어 둔다.
//   2. 참가자는 결과 창을 볼 때 자기 화면의 승자를 reportResult로 보낸다. 서버는 그 사람의 읽기 전용 데이터(MatchReport)에 적어 둔다.
//      호스트보다 먼저 와도 된다. (한 사람은 게임 하나에만 있어서 한 칸이면 된다)
//   3. 참가자 모두의 보고가 오면 바로, 안 온 사람이 있으면 호스트 보고 10분 뒤에 확정한다.
//      서버 함수는 타이머가 없어서, 다음 보고나 settleGame(방장의 10분 뒤 호출, 로비 연결 때 호출)이 확정한다.
//
// 확정 규칙 (decide): 승자만 비교한다. 호스트의 표를 기본으로 하고, 다른 쪽 표가 더 많을 때만 그쪽을 따른다(표가 같으면 호스트).
// 2명 판에서 서로 다르면 무효다(아무도 기록하지 않는다). 보고가 안 온 사람은 비교에서 뺀다.
// 탈주와 잠수 판정은 호스트만 아는 정보라 맞대 보지 않는다.
// 확정할 때 경고와 제재 단계도 같이 정한다 (v1.3.3 11번, 아래 "경고와 제재 단계").
//
// 돌려주는 값: { ok: true, state: "pending" | "recorded" | "void" | "duplicate" | "gone" } 또는 { ok: false, reason: "..." }
//   pending: 아직 확정하지 않았다   recorded: 확정해서 기록했다   void: 무효로 확정했다
//   duplicate: 이미 보고한 판이다   gone: 이미 확정됐거나 없는 판이다
//
// 한 번 실행에 서버 API를 15번까지 부를 수 있다. 그래서 참가자의 전적, 보고, 제재 단계를 사람마다 한 번(GetPlayerCombinedInfo)에 읽는다.
// (보고와 제재 단계를 읽기 전용 데이터에 두는 이유다. 내부 데이터는 이 호출로 읽을 수 없다)
// 확정은 14번 안에 끝난다. (판 1 + 사람마다 읽기 4 + 판 지우기 1 + 전적 쓰기 4 + 제재 단계 쓰기 최대 4)
// 같은 판을 두 곳에서 동시에 확정하면 두 번 셀 수 있다. 확정할 때 판을 먼저 지워서 그 틈을 줄인다.

var GAME_KEY_PREFIX = "Game_";            // 호스트 보고를 적어 두는 Title Internal Data 이름 앞부분 (뒤에 판 번호)
var MATCH_REPORT_KEY = "MatchReport";     // 참가자 보고를 적어 두는 읽기 전용 데이터 이름
var SETTLE_AFTER_MS = 10 * 60 * 1000;     // 안 온 보고를 기다리는 시간 10분 (LocalLobbyHost.ResultHoldSeconds와 같다)
var NONE = "none";                        // 사람 승자가 없다 (봇이 이김)

// 호스트의 보고
// 받는 값: { gameKey: "판 번호", players: [ { playFabId: "...", id: 게임 번호, won: true|false, deserted: true|false }, ... ] }
//   players: 기록할 사람. 봇은 넣지 않는다. 2명 이상이어야 한다. 탈주한 사람은 won: false, deserted: true로 들어 있다
//   id: 그 사람의 게임 번호. 참가자는 승자를 게임 번호로 보내서, 이것으로 계정을 찾는다
//   deserted: 탈주(파산 신청, 잠수 50% 이상). 탈주한 판은 제재 단계를 내리는 "끝까지 한 판"으로 세지 않는다 (11번)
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
        list.push({ playFabId: p.playFabId, id: p.id, won: p.won === true, deserted: p.deserted === true });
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
    var reads = readPlayers(gameKey, game, null);
    if (reads.missing === 0) {
        server.UpdateUserInternalData({ PlayFabId: currentPlayerId, Data: lastData });
        return { ok: true, state: finish(gameKey, game, reads, false) };
    }

    server.SetTitleInternalData({ Key: GAME_KEY_PREFIX + gameKey, Value: JSON.stringify(game) });
    server.UpdateUserInternalData({ PlayFabId: currentPlayerId, Data: lastData });
    log.info("reportGame " + gameKey + ": 호스트 보고를 받았습니다 (보고를 기다리는 사람 " + reads.missing + "명)");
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

        // 이 보고로 다 모였거나 10분이 지났으면 바로 확정한다. 내 보고는 적지 않고 읽은 셈 친다 (서버 호출을 아끼려고)
        var mine = { account: currentPlayerId, winnerId: winnerId };
        var reads = readPlayers(gameKey, game, mine);
        if (reads.missing === 0 || isExpired(game)) return { ok: true, state: finish(gameKey, game, reads, true) };
    }

    // 아직 확정하지 않으면 적어 둔다. 호스트 보고 전이면 호스트가 보고할 때 읽는다
    var data = {};
    data[MATCH_REPORT_KEY] = JSON.stringify({ gameKey: gameKey, winnerId: winnerId });
    server.UpdateUserReadOnlyData({ PlayFabId: currentPlayerId, Data: data });
    return { ok: true, state: "pending" }; // 호스트 보고 전이거나, 다른 사람의 보고를 기다린다
};

// 10분이 지났으면 확정한다. 판에 참가하지 않은 사람이 불러도 된다 (확정할 때가 됐는지는 서버가 정한다)
// 받는 값: { gameKey: "판 번호" }
handlers.settleGame = function (args) {
    var gameKey = args && args.gameKey;
    if (!isGameKey(gameKey)) return fail("BAD_GAME_KEY");

    var game = readGame(gameKey);
    if (!game) return { ok: true, state: "gone" };

    var reads = readPlayers(gameKey, game, null);
    if (reads.missing > 0 && !isExpired(game)) return { ok: true, state: "pending" };
    return { ok: true, state: finish(gameKey, game, reads, true) };
};

function isExpired(game) {
    return Date.now() >= game.at + SETTLE_AFTER_MS;
}

// 확정해서 기록한다. stored: 판을 Title Internal Data에 적어 두었는지 (먼저 지운다)
function finish(gameKey, game, reads, stored) {
    if (stored) server.SetTitleInternalData({ Key: GAME_KEY_PREFIX + gameKey, Value: null });

    var now = Date.now();
    var result = decide(game, reads.votes);
    if (result.isVoid) {
        // 누가 틀렸는지 몰라서 이 판으로는 아무도 단계가 오르지 않는다. 대신 두 사람 모두에게 무효 기록을 남긴다 (무효 누적)
        var a = game.players[0].playFabId, b = game.players[1].playFabId;
        addVoid(reads.info[a].sanction, b, now);
        addVoid(reads.info[b].sanction, a, now);
        saveSanctions(game, reads.info);
        log.info("맞대조 " + gameKey + ": 2명 판에서 승자가 서로 달라 무효입니다 (두 사람에게 무효 기록)");
        return "void";
    }

    var hostVote = hostVoteOf(game);
    for (var i = 0; i < game.players.length; i++) {
        var player = game.players[i];
        var account = player.playFabId;
        var info = reads.info[account];
        server.UpdatePlayerStatistics({
            PlayFabId: account,
            Statistics: [
                { StatisticName: GAMES_STAT, Value: info.games + 1 },
                { StatisticName: WINS_STAT, Value: info.wins + (account === result.winner ? 1 : 0) }
            ]
        });

        // 경고와 제재 단계: 확정된 승자와 다른 승자를 보고했으면 오르고, 끝까지 한 판이면 내려가는 쪽으로 센다
        var vote = account === game.host ? hostVote : reads.voteOf[account]; // 보고가 안 온 사람은 undefined
        if (vote !== undefined && vote !== result.winner) levelUp(info.sanction, now, "mismatch");
        else if (!player.deserted) countFinished(info.sanction);
    }
    saveSanctions(game, reads.info);

    log.info("맞대조 " + gameKey + ": 승자 " + result.winner + (result.overruled ? " (호스트와 달라 다수를 따름)" : "")
        + ", 참가자 보고 " + reads.votes.length + "개, " + game.players.length + "명 기록");
    return "recorded";
}

// 호스트가 보고한 승자 (계정 또는 NONE)
function hostVoteOf(game) {
    for (var i = 0; i < game.players.length; i++)
        if (game.players[i].won) return game.players[i].playFabId;
    return NONE;
}

// 승자를 정한다. votes: 호스트를 뺀 참가자의 표 (계정 또는 NONE)
// → { winner: 계정 또는 NONE, overruled: 호스트와 다른지 } 또는 { isVoid: true }
function decide(game, votes) {
    var hostVote = hostVoteOf(game);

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

// 참가자 모두의 전적, 보고, 제재 단계를 사람마다 한 번에 읽는다.
// mine: 지금 보고하는 참가자의 보고 { account, winnerId } (적지 않고 이것으로 센다). 없으면 null
// → { info: { 계정: { games, wins, sanction } }, votes: [호스트를 뺀 표], voteOf: { 계정: 표 }, missing: 보고가 안 온 사람 수 }
function readPlayers(gameKey, game, mine) {
    var info = {}, votes = [], voteOf = {}, missing = 0, now = Date.now();
    for (var i = 0; i < game.players.length; i++) {
        var account = game.players[i].playFabId;
        var result = server.GetPlayerCombinedInfo({ PlayFabId: account, InfoRequestParameters: COMBINED_INFO });
        var payload = (result && result.InfoResultPayload) || {};
        var stats = readStats(payload.PlayerStatistics);
        var data = payload.UserReadOnlyData || {};
        info[account] = { games: stats.games, wins: stats.wins, sanction: readSanction(valueOf(data, SANCTION_KEY), now) };

        if (account === game.host) continue;

        var report = mine && mine.account === account ? { gameKey: gameKey, winnerId: mine.winnerId } : parseJson(valueOf(data, MATCH_REPORT_KEY));
        if (!report || report.gameKey !== gameKey) { missing++; continue; } // 이 판의 보고가 아니면 안 온 것으로 본다

        var winner = findPlayerById(game, report.winnerId);
        var vote = winner ? winner.playFabId : NONE; // 사람이 아닌 번호(봇, -1)는 사람 승자가 없다는 표다
        votes.push(vote);
        voteOf[account] = vote;
    }
    return { info: info, votes: votes, voteOf: voteOf, missing: missing };
}

// GetPlayerCombinedInfo로 읽을 것: 전적 통계와 읽기 전용 데이터(보고, 제재 단계). 나머지는 모두 끈다
var COMBINED_INFO = {
    GetPlayerStatistics: true, PlayerStatisticNames: [GAMES_STAT, WINS_STAT],
    GetUserReadOnlyData: true, UserReadOnlyDataKeys: [MATCH_REPORT_KEY, "Sanction"],
    GetUserAccountInfo: false, GetUserInventory: false, GetUserVirtualCurrency: false, GetUserData: false,
    GetCharacterInventories: false, GetCharacterList: false, GetTitleData: false, GetPlayerProfile: false
};

function readGame(gameKey) {
    var name = GAME_KEY_PREFIX + gameKey;
    var result = server.GetTitleInternalData({ Keys: [name] });
    var value = result && result.Data && result.Data[name];
    return parseJson(value);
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

// ───────────── 경고와 제재 단계 (v1.3.3 11번, 기획서 "경고와 제재 단계") ─────────────
//
// 롤의 탈주 제재 단계(0~7)를 그대로 쓰고, 대기열 지연 대신 방 생성 불가(0~3), 계정 정지 대신 온라인 차단(4~7)을 건다.
// 막는 일은 클라이언트가 한다 (SanctionRules.cs, 로비에서 방 만들기와 온라인 연결). 서버는 단계와 제재 시각만 정한다.
//
//   오르는 때   맞대조로 확정된 승자와 다른 승자를 보고한 사람(호스트 포함). 한 판에서 최대 한 단계. 7단계에서 또 걸리면 7단계 제재를 다시 받는다
//   무효 누적   2명 판 무효는 두 사람 모두에게 무효 기록(상대, 시각)만 남긴다. 최근 30일 안에 서로 다른 상대가 3명이 되면 한 단계 오르고
//              그 기록을 지운다. 같은 상대는 몇 번이어도 1명이다 (둘이 짜고 한 사람을 몰아가지 못하게)
//   제재        오를 때 그 단계의 제재가 한 번 걸린다 (until까지). 내려갈 때는 제재가 없다
//   내려가는 때 0~3단계는 끝까지 한 판(확정된 판 중 탈주하지 않고 다른 승자를 보고하지 않은 판. 무효 판은 세지 않는다)을
//              1번(0단계), 5번(1~3단계) 하면 한 단계 내려간다(0단계에서 내려가면 기록 없음). 4~7단계는 차단이 끝나면 3단계가 된다
//
// 저장: 읽기 전용 데이터 "Sanction" (서버만 쓰고, 클라이언트는 읽어서 막기와 안내에 쓴다). 운영자가 Game Manager에서 고칠 수 있다.
//   { "level": 0~7 (-1이면 단계 없음), "until": 제재가 끝나는 시각(ms, 0이면 없음), "progress": 끝까지 한 판 수,
//     "reason": "mismatch"(다른 승자 보고) | "void"(무효 누적), "voids": [ { "o": 상대 계정, "t": 시각(ms) }, ... ] }
//   단계도 무효 기록도 없으면 키를 지운다.

var SANCTION_KEY = "Sanction";            // SanctionRules.UserDataKey와 같다
var MAX_LEVEL = 7;
var FIRST_ONLINE_BAN_LEVEL = 4;           // 4단계부터 온라인 차단 (SanctionRules.FirstOnlineBanLevel)
var MINUTE = 60 * 1000, HOUR = 60 * MINUTE, DAY = 24 * HOUR;
var BAN_MS = [1 * MINUTE, 5 * MINUTE, 10 * MINUTE, 15 * MINUTE, 24 * HOUR, 3 * DAY, 7 * DAY, 14 * DAY];
var STEP_DOWN_GAMES = [1, 5, 5, 5];       // 0~3단계에서 한 단계 내려가는 데 필요한 끝까지 한 판 수
var VOID_WINDOW_MS = 30 * DAY;            // 무효 기록을 보는 기간
var VOID_OPPONENTS = 3;                   // 서로 다른 상대가 이만큼이면 한 단계 오른다

// 저장된 값을 읽고, 지금 시각에 맞게 정리한다: 4~7단계 차단이 끝났으면 3단계, 30일이 지난 무효 기록은 버린다.
// 읽은 그대로의 모양(before)을 같이 남겨, 바뀐 것만 쓴다
function readSanction(value, now) {
    var raw = parseJson(value) || {};
    var level = typeof raw.level === "number" ? Math.max(-1, Math.min(MAX_LEVEL, Math.floor(raw.level))) : -1;
    var s = {
        level: level,
        until: typeof raw.until === "number" ? raw.until : 0,
        progress: typeof raw.progress === "number" ? raw.progress : 0,
        reason: typeof raw.reason === "string" ? raw.reason : "",
        voids: []
    };
    if (Array.isArray(raw.voids))
        for (var i = 0; i < raw.voids.length; i++) {
            var v = raw.voids[i];
            if (v && typeof v.o === "string" && typeof v.t === "number" && v.t > now - VOID_WINDOW_MS) s.voids.push({ o: v.o, t: v.t });
        }

    if (s.level >= FIRST_ONLINE_BAN_LEVEL && now >= s.until) { s.level = FIRST_ONLINE_BAN_LEVEL - 1; s.progress = 0; s.until = 0; }
    s.before = JSON.stringify(sanctionData(s));
    return s;
}

function sanctionData(s) {
    return { level: s.level, until: s.until, progress: s.progress, reason: s.reason, voids: s.voids };
}

function levelUp(s, now, reason) {
    s.level = s.level < 0 ? 0 : Math.min(s.level + 1, MAX_LEVEL);
    s.progress = 0;
    s.reason = reason;
    s.until = now + BAN_MS[s.level];
    s.raised = true; // 로그용 (저장하지 않는다)
}

// 끝까지 한 판. 0~3단계일 때만 센다
function countFinished(s) {
    if (s.level < 0 || s.level >= FIRST_ONLINE_BAN_LEVEL) return;
    s.progress++;
    if (s.progress >= STEP_DOWN_GAMES[s.level]) {
        s.level--;      // 지금 걸린 방 생성 불가는 until까지 그대로 둔다 (내려갈 때는 제재를 새로 걸지도, 풀지도 않는다)
        s.progress = 0;
    }
}

function addVoid(s, opponent, now) {
    s.voids.push({ o: opponent, t: now });
    var distinct = {}, count = 0;
    for (var i = 0; i < s.voids.length; i++) if (!distinct[s.voids[i].o]) { distinct[s.voids[i].o] = true; count++; }
    if (count >= VOID_OPPONENTS) {
        levelUp(s, now, "void");
        s.voids = []; // 근거가 된 기록을 지운다. 다시 오르려면 새로 서로 다른 상대 3명이 필요하다
    }
}

// 바뀐 사람만 쓴다. 단계도 무효 기록도 없으면 지운다
function saveSanctions(game, info) {
    for (var i = 0; i < game.players.length; i++) {
        var account = game.players[i].playFabId;
        var s = info[account].sanction;
        var json = JSON.stringify(sanctionData(s));
        if (json === s.before) continue;

        if (s.level < 0 && s.voids.length === 0) {
            server.UpdateUserReadOnlyData({ PlayFabId: account, KeysToRemove: [SANCTION_KEY] });
        } else {
            var data = {};
            data[SANCTION_KEY] = json;
            server.UpdateUserReadOnlyData({ PlayFabId: account, Data: data });
        }
        if (s.raised) log.info("제재 단계: " + account + " → " + s.level + "단계 (" + s.reason + ")");
    }
}

// ───────────── 이메일 변경: 데이터 넘김과 옛 계정 삭제 (v1.3.3 3번, PlayFabIdentity.ChangeEmailAsync) ─────────────
//
// 옛 계정의 세션으로 부른다. (currentPlayerId = 옛 계정)
//   { check: true }        준비됐는지만 묻는다. 비밀 키가 들어 있으면 { ok: true }
//   { newTicket: "..." }   새 계정의 세션 티켓으로 새 계정이 부른 사람의 것인지 확인하고,
//                          옛 계정의 전적, 제재 단계, 업적, 친구, 차단을 새 계정에 넘긴 뒤, 옛 계정에 옮겨 간 표시를 남기고 옛 계정을 지운다. → { ok: true }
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

    // 제재 단계도 넘긴다 (v1.3.3 11번). 이메일을 바꿔 새 계정으로 제재를 피하지 못하게
    var sanction = server.GetUserReadOnlyData({ PlayFabId: currentPlayerId, Keys: [SANCTION_KEY] });
    var sanctionValue = valueOf(sanction && sanction.Data, SANCTION_KEY);
    if (sanctionValue) {
        var copied = {};
        copied[SANCTION_KEY] = sanctionValue;
        server.UpdateUserReadOnlyData({ PlayFabId: newId, Data: copied });
    }

    // 업적, 친구, 차단, 꾸미기도 넘긴다 (v1.4.2 3번). 저장한 적이 있는 것만 쓴다
    var saved = server.GetUserData({ PlayFabId: currentPlayerId, Keys: MOVED_DATA_KEYS });
    var movedData = {}, movedCount = 0;
    for (var i = 0; i < MOVED_DATA_KEYS.length; i++) {
        var value = valueOf(saved && saved.Data, MOVED_DATA_KEYS[i]);
        if (value === null) continue;
        movedData[MOVED_DATA_KEYS[i]] = value;
        movedCount++;
    }
    if (movedCount > 0) server.UpdateUserData({ PlayFabId: newId, Data: movedData, Permission: "Private" });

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

// 플레이 횟수와 승리 횟수
function readRecord(playFabId) {
    var result = server.GetPlayerStatistics({ PlayFabId: playFabId, StatisticNames: [GAMES_STAT, WINS_STAT] });
    return readStats(result && result.Statistics);
}

// 통계 목록에서 플레이 횟수와 승리 횟수. 한 번도 기록하지 않은 통계는 목록에 없다 (0으로 본다)
function readStats(list) {
    var games = 0, wins = 0;
    list = list || [];
    for (var i = 0; i < list.length; i++) {
        if (list[i].StatisticName === GAMES_STAT) games = list[i].Value;
        else if (list[i].StatisticName === WINS_STAT) wins = list[i].Value;
    }
    return { games: games, wins: wins };
}

// 사용자 데이터 묶음({ 키: { Value: "..." } })에서 값. 없으면 null
function valueOf(data, key) {
    return data && data[key] && typeof data[key].Value === "string" ? data[key].Value : null;
}

function parseJson(value) {
    if (!value) return null;
    try { return JSON.parse(value); } catch (e) { return null; }
}

// Title Internal Data의 비밀 키. 없으면 null
function readSecretKey() {
    var result = server.GetTitleInternalData({ Keys: [SECRET_KEY_NAME] });
    var value = result && result.Data && result.Data[SECRET_KEY_NAME];
    return value ? value : null;
}