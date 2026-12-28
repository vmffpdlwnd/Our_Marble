using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

/// <summary>
/// 친구 기능이 PlayFab에 묻는 쪽 (v1.4.2 3번).
///   친구와 차단 목록의 저장: 플레이어 데이터 "Friends", "Blocked". (FriendService가 언제 읽고 쓸지 정한다)
///   사람 찾기: 풀네임(철수#C2A9)이나 계정 번호로 계정을 찾는다.
///   풀네임 묻기: 계정 번호로 정확한 풀네임을 알아낸다.
/// 이메일을 바꾸면 서버 함수 moveAccount가 두 데이터를 새 계정에 옮긴다. 이름을 바꾸면 cloudscript.js의 MOVED_DATA_KEYS도 바꾼다.
/// </summary>
public class FriendRemote : FriendService.IRemote
{
    public const string FriendsKey = "Friends";
    public const string BlockedKey = "Blocked";
    private const int MinAccountIdLength = 8; // 계정 번호로 볼 가장 짧은 길이. 짧은 닉네임을 계정 번호로 잘못 보지 않게

    public enum FindStatus
    {
        Found,
        NotFound, // 그런 사람이 없다
        BadInput, // 풀네임도 계정 번호도 아니다
        Failed,   // 연결 문제 등으로 묻지 못했다
    }

    public struct FindResult
    {
        public FindStatus Status;
        public string AccountId;
        public string Nickname;
    }

    private readonly PlayFabIdentity identity;
    private readonly Dictionary<string, string> fullNames = new Dictionary<string, string>(); // 이번 실행에서 물어본 풀네임

    public FriendRemote(PlayFabIdentity identity)
    {
        this.identity = identity;
    }

    // ───────────── 목록 저장 ─────────────

    public async Task<FriendService.RemoteLists> ReadAsync()
    {
        PlayFabRest.Result result = await identity.CallAsync("/Client/GetUserData", new { Keys = new[] { FriendsKey, BlockedKey } });
        if (!result.Ok) return new FriendService.RemoteLists { Error = result.ErrorCode };

        JToken data = result.Data?["Data"];
        return new FriendService.RemoteLists { Friends = ValueOf(data, FriendsKey), Blocked = ValueOf(data, BlockedKey) };
    }

    public async Task<string> WriteAsync(string friends, string blocked)
    {
        PlayFabRest.Result result = await identity.CallAsync("/Client/UpdateUserData",
            new { Data = new Dictionary<string, string> { [FriendsKey] = friends, [BlockedKey] = blocked }, Permission = "Private" });
        return result.Ok ? null : result.ErrorCode;
    }

    // ───────────── 사람 찾기 ─────────────

    /// <summary>풀네임이나 계정 번호로 사람을 찾는다.</summary>
    public async Task<FindResult> FindAsync(string input)
    {
        if (!TryReadInput(input, out string fullName, out string accountId)) return new FindResult { Status = FindStatus.BadInput };

        PlayFabRest.Result result = fullName != null
            ? await identity.CallAsync("/Client/GetAccountInfo", new { TitleDisplayName = fullName })
            : await identity.CallAsync("/Client/GetAccountInfo", new { PlayFabId = accountId });
        if (!result.Ok)
        {
            bool missing = result.ErrorCode == "AccountNotFound" || result.ErrorCode == "InvalidParams";
            return new FindResult { Status = missing ? FindStatus.NotFound : FindStatus.Failed };
        }

        JToken account = result.Data?["AccountInfo"];
        string foundId = TextOf(account, "PlayFabId");
        if (string.IsNullOrEmpty(foundId)) return new FindResult { Status = FindStatus.NotFound };

        string foundName = DisplayNameOf(account) ?? fullName;
        if (!string.IsNullOrEmpty(foundName)) fullNames[foundId] = foundName;
        return new FindResult { Status = FindStatus.Found, AccountId = foundId, Nickname = PlayFabProfile.ExtractNickname(foundName) ?? "" };
    }

    /// <summary>
    /// 입력칸의 글을 읽는다. #이 있으면 풀네임(# 뒤는 대문자로), 없으면 계정 번호로 본다. 둘 다 아니면 false
    /// </summary>
    public static bool TryReadInput(string input, out string fullName, out string accountId)
    {
        fullName = null;
        accountId = null;
        string text = (input ?? "").Trim();

        int mark = text.LastIndexOf('#');
        if (mark >= 0)
        {
            string nickname = text.Substring(0, mark).Trim();
            string tail = text.Substring(mark + 1).Trim().ToUpperInvariant();
            if (nickname.Length == 0 || !IsHex(tail)) return false;
            fullName = nickname + "#" + tail;
            return true;
        }

        if (text.Length < MinAccountIdLength || !IsHex(text)) return false;
        accountId = text.ToUpperInvariant();
        return true;
    }

    // ───────────── 풀네임 ─────────────

    /// <summary>이 계정의 정확한 풀네임. 한 번 물어본 것은 기억한다. 알 수 없으면 null</summary>
    public async Task<string> FullNameOfAsync(string accountId)
    {
        if (string.IsNullOrEmpty(accountId)) return null;
        if (fullNames.TryGetValue(accountId, out string known)) return known;

        PlayFabRest.Result result = await identity.CallAsync("/Client/GetAccountInfo", new { PlayFabId = accountId });
        string name = result.Ok ? DisplayNameOf(result.Data?["AccountInfo"]) : null;
        if (!string.IsNullOrEmpty(name)) fullNames[accountId] = name;
        return name;
    }

    // ───────────── 도우미 ─────────────

    private static bool IsHex(string text)
    {
        if (text.Length == 0) return false;
        foreach (char c in text) if (!Uri.IsHexDigit(c)) return false;
        return true;
    }

    private static string DisplayNameOf(JToken account) =>
        account is JObject found && found["TitleInfo"] is JObject title ? TextOf(title, "DisplayName") : null;

    private static string ValueOf(JToken data, string key) => data is JObject map && map[key] is JObject item ? TextOf(item, "Value") : null;

    private static string TextOf(JToken token, string key) =>
        token is JObject map && map[key]?.Type == JTokenType.String ? (string)map[key] : null;
}