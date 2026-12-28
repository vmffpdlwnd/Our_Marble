using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.Threading.Tasks;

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
/// 친구와 차단 목록 (v1.4.1 9번). 계정(PlayFab 플레이어 데이터 "Friends", "Blocked")에 저장한다 (v1.4.2 3번).
///
///   읽기   로비에 연결할 때 한 번 읽는다. (PhotonConnection.JoinLobby) 그 전에는 이 기기에 남겨 둔 목록을 쓴다.
///   쓰기   기다리지 않는다. 화면의 목록과 이 기기의 저장을 먼저 바꾸고, 계정에는 뒤에서 마지막 값을 쓴다.
///          쓰지 못하면(연결 문제) 다음 로비 연결 때 다시 쓴다. 게임을 껐다 켜도 이 기기의 저장에 표시가 남아 있다.
///
/// 처음 읽을 때 이 기기의 목록과 계정의 목록을 맞추는 방법은 Origin을 본다.
/// 계정에 저장된 글이 깨졌으면 읽지 않고 덮어쓰지도 않는다. (이 기기의 목록만 쓴다)
/// 내 계정 번호가 바뀌면(로그인, 로그아웃) 그 계정의 목록을 다시 읽는다.
/// 차단하면 친구에서 빠지고, 차단한 사람은 친구로 추가할 수 없다.
/// Unity를 쓰지 않아서 에디터 없이 시험할 수 있다. 이 기기의 저장은 IStore, 계정의 저장은 IRemote로 받는다.
/// </summary>
public class FriendService
{
    public const int MaxFriends = 100;
    public const int MaxBlocked = 100;
    private const string KeyPrefix = "Social.Local."; // 이 기기의 저장 키. 뒤에 내 계정 번호가 붙는다
    private const string NoAccount = "offline";      // 계정을 모를 때(혼자 하기, 로그인 전) 쓰는 이름

    /// <summary>이 기기의 목록이 어디까지 계정과 같은지.</summary>
    private enum Origin
    {
        Local,  // 계정과 맞춘 적이 없다 (v1.4.1에서 저장한 목록, 처음 쓰는 기기). 계정의 목록과 합친다
        Synced, // 계정과 같다. 계정의 목록을 따른다 (다른 기기에서 바꿨을 수 있다)
        Edited, // 계정과 맞춘 뒤 이 기기에서 바꿨는데 아직 계정에 쓰지 못했다. 이 기기의 목록을 따른다
    }

    /// <summary>계정에서 읽은 결과. 저장한 적이 없는 목록은 null이다.</summary>
    public sealed class RemoteLists
    {
        public string Error; // 읽지 못했으면 이유. 읽었으면 null
        public string Friends;
        public string Blocked;
    }

    /// <summary>계정에 저장하는 방법. 게임에서는 PlayFab을 쓴다. (FriendRemote)</summary>
    public interface IRemote
    {
        Task<RemoteLists> ReadAsync();
        Task<string> WriteAsync(string friends, string blocked); // 못 쓰면 이유, 썼으면 null
    }

    /// <summary>이 기기에 저장하는 방법. 게임에서는 PlayerPrefs를 쓴다.</summary>
    public interface IStore
    {
        string Load(string key);
        void Save(string key, string value);
    }

    private readonly Func<string> myAccountId;
    private readonly IStore store;
    private readonly IRemote remote;
    private readonly Action<string> log;
    private readonly List<FriendEntry> friends = new List<FriendEntry>();
    private readonly List<FriendEntry> blocked = new List<FriendEntry>();
    private string loadedKey;
    private Origin origin;
    private bool remoteLoaded;     // 이번 로그인에서 계정의 목록을 읽었다
    private bool dirty;            // 바꿨는데 아직 계정에 쓰지 못했다
    private int version;           // 목록을 바꿀 때마다 올린다. 쓰는 동안 또 바뀌었는지 보려고
    private int generation;        // 새 로그인이나 계정이 바뀔 때마다 올린다. 이전 로그인의 읽기와 쓰기 결과를 버리려고
    private Task<bool> flushTask;

    /// <summary>목록이 바뀌었다. (열려 있는 화면이 다시 그린다)</summary>
    public event Action Changed;

    public FriendService(Func<string> myAccountId, IStore store, IRemote remote = null, Action<string> log = null)
    {
        this.remote = remote;
        this.log = log ?? (_ => { });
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

    // ───────────── 계정에 저장 (v1.4.2 3번) ─────────────

    /// <summary>새 로그인으로 본다. 로그인 화면이 뜰 때와 계정이 바뀌었을 때 부른다. 다음 로비 연결 때 계정에서 다시 읽는다.</summary>
    public void NewLogin()
    {
        loadedKey = null; // 다음에 목록을 볼 때 이 기기의 저장부터 다시 읽는다
        ResetRemote();
    }

    /// <summary>
    /// 계정에서 읽어 온다. 로비에 연결할 때 부른다. 이번 로그인에서 이미 읽었으면 읽지 않고, 쓰지 못한 값이 있으면 다시 쓴다.
    /// 연결 문제로 읽지 못했을 때만 false. (저장된 글이 깨졌으면 다시 읽어도 같으므로 true)
    /// </summary>
    public async Task<bool> LoadAsync()
    {
        Ensure();
        if (remote == null || string.IsNullOrEmpty(myAccountId())) return true;
        if (remoteLoaded)
        {
            if (dirty) _ = FlushAsync();
            return true;
        }

        int myGeneration = generation;
        RemoteLists read = await remote.ReadAsync();
        Ensure();
        if (myGeneration != generation || remoteLoaded) return true; // 읽는 동안 새 로그인이 됐거나, 다른 호출이 먼저 읽었다

        if (read.Error != null)
        {
            log($"친구와 차단 목록을 읽지 못했습니다 ({read.Error})");
            return false;
        }

        var savedFriends = new List<FriendEntry>();
        var savedBlocked = new List<FriendEntry>();
        if (!TryReadMap(read.Friends, savedFriends, MaxFriends) || !TryReadMap(read.Blocked, savedBlocked, MaxBlocked))
        {
            log("계정에 저장된 친구와 차단 목록이 깨져 있어서 읽지 않고, 덮어쓰지도 않습니다");
            return true;
        }

        bool saved = read.Friends != null || read.Blocked != null; // 계정에 저장한 적이 있다
        if (saved && origin == Origin.Synced) Replace(savedFriends, savedBlocked);
        else if (saved && origin == Origin.Local) Merge(savedFriends, savedBlocked);

        remoteLoaded = true;
        dirty = ToMap(friends) != ToMap(savedFriends) || ToMap(blocked) != ToMap(savedBlocked);
        origin = dirty ? Origin.Edited : Origin.Synced;
        SaveLocal();
        log($"친구와 차단 목록을 읽었습니다 (친구 {friends.Count}명, 차단 {blocked.Count}명)");
        Changed?.Invoke();
        if (dirty) _ = FlushAsync();
        return true;
    }

    /// <summary>아직 계정에 쓰지 못한 것이 있으면 지금 쓰고 기다린다. 이메일을 바꾸기 전에 부른다. 쓰지 못했으면 false</summary>
    public async Task<bool> SaveNowAsync()
    {
        if (!await LoadAsync()) return false;
        return !dirty || !remoteLoaded || await FlushAsync();
    }

    private Task<bool> FlushAsync()
    {
        if (flushTask == null || flushTask.IsCompleted) flushTask = RunFlushAsync();
        return flushTask;
    }

    // 계정에 쓰인 값이 지금 값과 같아질 때까지 쓴다. (쓰는 동안 값이 또 바뀌면 마지막 값을 한 번 더 쓴다)
    private async Task<bool> RunFlushAsync()
    {
        int myGeneration = generation;
        while (dirty)
        {
            int target = version;
            string error = await remote.WriteAsync(ToMap(friends), ToMap(blocked));
            if (myGeneration != generation) return false; // 쓰는 동안 새 로그인이 됐다. 새 로그인이 다시 읽는다
            if (error != null)
            {
                log($"친구와 차단 목록을 계정에 저장하지 못했습니다. 다음 로비 연결 때 다시 씁니다 ({error})");
                return false;
            }
            if (version == target) dirty = false;
        }
        origin = Origin.Synced;
        SaveLocal();
        return true;
    }

    private void ResetRemote()
    {
        generation++;
        remoteLoaded = false;
        dirty = false;
        flushTask = null;
    }

    private void Replace(List<FriendEntry> savedFriends, List<FriendEntry> savedBlocked)
    {
        friends.Clear();
        blocked.Clear();
        friends.AddRange(savedFriends);
        blocked.AddRange(savedBlocked);
        friends.RemoveAll(f => Find(blocked, f.AccountId) >= 0);
    }

    // 계정의 목록 뒤에 이 기기에만 있던 사람을 붙인다. 한쪽에서라도 차단했으면 차단을 따른다
    private void Merge(List<FriendEntry> savedFriends, List<FriendEntry> savedBlocked)
    {
        foreach (FriendEntry entry in friends) if (Find(savedFriends, entry.AccountId) < 0 && savedFriends.Count < MaxFriends) savedFriends.Add(entry);
        foreach (FriendEntry entry in blocked) if (Find(savedBlocked, entry.AccountId) < 0 && savedBlocked.Count < MaxBlocked) savedBlocked.Add(entry);
        var mergedFriends = new List<FriendEntry>(savedFriends);
        var mergedBlocked = new List<FriendEntry>(savedBlocked);
        Replace(mergedFriends, mergedBlocked);
    }

    /// <summary>계정에 쓰는 글. 값의 크기에 한도가 있어서 { "계정 번호": "닉네임" }으로 짧게 쓴다.</summary>
    public static string ToMap(List<FriendEntry> list)
    {
        var map = new JObject();
        foreach (FriendEntry entry in list) map[entry.AccountId] = entry.Nickname;
        return map.ToString(Formatting.None);
    }

    /// <summary>계정에서 읽은 글을 푼다. 저장한 적이 없으면(null) 빈 목록이다. 글이 깨졌으면 false</summary>
    public static bool TryReadMap(string json, List<FriendEntry> list, int max)
    {
        if (string.IsNullOrWhiteSpace(json)) return true;
        try
        {
            if (!(JToken.Parse(json) is JObject map)) return false;
            foreach (JProperty item in map.Properties())
            {
                if (list.Count >= max) break;
                if (item.Name.Length == 0) continue;
                list.Add(new FriendEntry { AccountId = item.Name, Nickname = Clean(item.Value.Type == JTokenType.String ? (string)item.Value : "") });
            }
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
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
        ResetRemote();
        string saved = store?.Load(key);
        Parse(saved, friends, blocked);
        origin = ReadOrigin(saved);
        Changed?.Invoke();
    }

    private FriendResult Commit()
    {
        if (origin == Origin.Synced) origin = Origin.Edited;
        SaveLocal();
        version++;
        dirty = true;
        if (remoteLoaded) _ = FlushAsync(); // 아직 읽지 못했으면 다음에 읽을 때 맞춘다
        Changed?.Invoke();
        return FriendResult.Done;
    }

    private void SaveLocal()
    {
        JObject root = JObject.Parse(Serialize(friends, blocked));
        if (origin != Origin.Local) root["sync"] = origin == Origin.Synced ? "synced" : "edited";
        store?.Save(loadedKey, root.ToString(Formatting.None));
    }

    private static Origin ReadOrigin(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return Origin.Local;
        try
        {
            string sync = JToken.Parse(json) is JObject root && root["sync"]?.Type == JTokenType.String ? (string)root["sync"] : null;
            return sync == "synced" ? Origin.Synced : sync == "edited" ? Origin.Edited : Origin.Local;
        }
        catch (JsonException)
        {
            return Origin.Local;
        }
    }

    /// <summary>저장한 글을 읽는다. 깨진 글이면 빈 목록으로 본다(계정에 저장된 목록을 다시 읽어 온다).</summary>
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