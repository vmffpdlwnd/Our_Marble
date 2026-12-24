using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

/// <summary>친구나 차단 목록의 한 사람. 계정 번호(PlayFab ID)로 구분하고, 화면에 보일 닉네임을 같이 기억한다.</summary>
public sealed class FriendEntry
{
    public string AccountId;
    public string Nickname;
}

/// <summary>친구 추가, 차단 등의 결과. 화면은 이걸 보고 안내를 고른다.</summary>
public enum FriendResult
{
    Done,        // 바뀌었다
    AlreadyDone, // 이미 그 상태다 (이미 친구, 이미 차단, 목록에 없음)
    Self,        // 나 자신
    Blocked,     // 차단한 사람이라 친구로 추가할 수 없다 (차단을 먼저 푼다)
    Full,        // 목록이 가득 찼다
    Invalid,     // 계정 번호를 모른다
}

/// <summary>
/// 친구와 차단 목록 (v1.4.1 9번). 지금은 서버 없이 이 기기에 계정별로 저장한다(임시).
/// v1.4.2에서 저장소만 PlayFab(친구는 AddFriend, 차단은 플레이어 데이터 "Blocked")으로 바꾼다. 화면과 규칙은 그대로 쓴다.
/// 내 계정 번호가 바뀌면(로그인, 로그아웃) 그 계정의 목록을 다시 읽는다.
/// 차단하면 친구에서 빠지고, 차단한 사람은 친구로 추가할 수 없다.
/// Unity를 쓰지 않아서 에디터 없이 시험할 수 있다. 저장 방법은 IStore로 받는다.
/// </summary>
public class FriendService
{
    public const int MaxFriends = 100;
    public const int MaxBlocked = 100;
    private const string KeyPrefix = "Social.Local."; // 이 기기의 임시 저장 키. 뒤에 내 계정 번호가 붙는다
    private const string NoAccount = "offline";      // 계정을 모를 때(혼자 하기, 로그인 전) 쓰는 이름

    /// <summary>저장 방법. 게임에서는 PlayerPrefs를 쓴다.</summary>
    public interface IStore
    {
        string Load(string key);
        void Save(string key, string value);
    }

    private readonly Func<string> myAccountId;
    private readonly IStore store;
    private readonly List<FriendEntry> friends = new List<FriendEntry>();
    private readonly List<FriendEntry> blocked = new List<FriendEntry>();
    private string loadedKey;

    /// <summary>목록이 바뀌었다. (열려 있는 화면이 다시 그린다)</summary>
    public event Action Changed;

    public FriendService(Func<string> myAccountId, IStore store)
    {
        this.myAccountId = myAccountId ?? (() => null);
        this.store = store;
    }

    public IReadOnlyList<FriendEntry> Friends { get { Ensure(); return friends; } }
    public IReadOnlyList<FriendEntry> Blocked { get { Ensure(); return blocked; } }

    public bool IsFriend(string accountId) => Find(Friends, accountId) >= 0;
    public bool IsBlocked(string accountId) => Find(Blocked, accountId) >= 0;

    public FriendResult AddFriend(string accountId, string nickname)
    {
        FriendResult problem = Check(accountId);
        if (problem != FriendResult.Done) return problem;
        if (IsBlocked(accountId)) return FriendResult.Blocked;
        if (IsFriend(accountId)) return Rename(friends, accountId, nickname);
        if (friends.Count >= MaxFriends) return FriendResult.Full;

        friends.Add(new FriendEntry { AccountId = accountId, Nickname = Clean(nickname) });
        return Commit();
    }

    public FriendResult RemoveFriend(string accountId)
    {
        Ensure();
        int index = Find(friends, accountId);
        if (index < 0) return FriendResult.AlreadyDone;
        friends.RemoveAt(index);
        return Commit();
    }

    /// <summary>차단한다. 친구였으면 친구에서도 뺀다.</summary>
    public FriendResult Block(string accountId, string nickname)
    {
        FriendResult problem = Check(accountId);
        if (problem != FriendResult.Done) return problem;
        if (IsBlocked(accountId)) return Rename(blocked, accountId, nickname);
        if (blocked.Count >= MaxBlocked) return FriendResult.Full;

        int friend = Find(friends, accountId);
        if (friend >= 0) friends.RemoveAt(friend);
        blocked.Add(new FriendEntry { AccountId = accountId, Nickname = Clean(nickname) });
        return Commit();
    }

    public FriendResult Unblock(string accountId)
    {
        Ensure();
        int index = Find(blocked, accountId);
        if (index < 0) return FriendResult.AlreadyDone;
        blocked.RemoveAt(index);
        return Commit();
    }

    /// <summary>다시 만난 사람의 닉네임이 바뀌었으면 목록의 이름도 바꾼다. (플레이어 정보 창을 열 때 부른다)</summary>
    public void Remember(string accountId, string nickname)
    {
        if (string.IsNullOrEmpty(accountId) || string.IsNullOrEmpty(nickname)) return;
        Ensure();
        bool changed = false;
        foreach (List<FriendEntry> list in new[] { friends, blocked })
        {
            int index = Find(list, accountId);
            if (index >= 0 && list[index].Nickname != Clean(nickname))
            {
                list[index].Nickname = Clean(nickname);
                changed = true;
            }
        }
        if (changed) Commit();
    }

    // ───────────── 내부 ─────────────

    private FriendResult Check(string accountId)
    {
        if (string.IsNullOrEmpty(accountId)) return FriendResult.Invalid;
        string me = myAccountId();
        if (!string.IsNullOrEmpty(me) && accountId == me) return FriendResult.Self;
        Ensure();
        return FriendResult.Done;
    }

    private FriendResult Rename(List<FriendEntry> list, string accountId, string nickname)
    {
        int index = Find(list, accountId);
        if (index >= 0 && !string.IsNullOrEmpty(nickname) && list[index].Nickname != Clean(nickname))
        {
            list[index].Nickname = Clean(nickname);
            Commit();
        }
        return FriendResult.AlreadyDone;
    }

    private static int Find(IReadOnlyList<FriendEntry> list, string accountId)
    {
        if (string.IsNullOrEmpty(accountId)) return -1;
        for (int i = 0; i < list.Count; i++) if (list[i].AccountId == accountId) return i;
        return -1;
    }

    private static string Clean(string nickname) => (nickname ?? "").Trim();

    private string CurrentKey()
    {
        string me = myAccountId();
        return KeyPrefix + (string.IsNullOrEmpty(me) ? NoAccount : me);
    }

    // 내 계정이 바뀌었으면 그 계정의 목록을 읽는다
    private void Ensure()
    {
        string key = CurrentKey();
        if (key == loadedKey) return;
        loadedKey = key;
        friends.Clear();
        blocked.Clear();
        Parse(store?.Load(key), friends, blocked);
        Changed?.Invoke();
    }

    private FriendResult Commit()
    {
        store?.Save(loadedKey, Serialize(friends, blocked));
        Changed?.Invoke();
        return FriendResult.Done;
    }

    /// <summary>저장한 글을 읽는다. 깨진 글이면 빈 목록으로 본다(이 기기의 임시 저장이라 되살릴 곳이 없다).</summary>
    public static void Parse(string json, List<FriendEntry> friends, List<FriendEntry> blocked)
    {
        if (string.IsNullOrWhiteSpace(json)) return;
        try
        {
            if (!(JToken.Parse(json) is JObject root)) return;
            ReadList(root["friends"], friends, MaxFriends);
            ReadList(root["blocked"], blocked, MaxBlocked);
            // 같은 사람이 두 목록에 다 있으면 차단을 따른다
            friends.RemoveAll(f => Find(blocked, f.AccountId) >= 0);
        }
        catch (JsonException)
        {
            friends.Clear();
            blocked.Clear();
        }
    }

    private static void ReadList(JToken token, List<FriendEntry> list, int max)
    {
        if (!(token is JArray array)) return;
        foreach (JToken item in array)
        {
            if (!(item is JObject entry)) continue;
            string id = entry["id"]?.Type == JTokenType.String ? (string)entry["id"] : null;
            if (string.IsNullOrEmpty(id) || Find(list, id) >= 0 || list.Count >= max) continue;
            string name = entry["name"]?.Type == JTokenType.String ? (string)entry["name"] : "";
            list.Add(new FriendEntry { AccountId = id, Nickname = Clean(name) });
        }
    }

    public static string Serialize(List<FriendEntry> friends, List<FriendEntry> blocked)
    {
        var root = new JObject
        {
            ["friends"] = ToArray(friends),
            ["blocked"] = ToArray(blocked),
        };
        return root.ToString(Formatting.None);
    }

    private static JArray ToArray(List<FriendEntry> list)
    {
        var array = new JArray();
        foreach (FriendEntry entry in list) array.Add(new JObject { ["id"] = entry.AccountId, ["name"] = entry.Nickname });
        return array;
    }
}