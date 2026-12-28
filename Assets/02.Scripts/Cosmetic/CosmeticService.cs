using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

/// <summary>
/// 내가 고른 꾸미기 (v1.4.2 5번). 계정(PlayFab 플레이어 데이터 "Loadout")에 저장하고, 이 기기에도 남겨 둔다. (친구 목록 FriendService와 같은 방식)
///
///   읽기   로비에 연결할 때 한 번 읽는다. (PhotonConnection.JoinLobby) 그 전에는 이 기기에 남겨 둔 모습을 쓴다.
///   쓰기   고르면 화면과 이 기기에 바로 남기고, 계정에는 내 정보 창을 닫을 때 마지막 모습을 한 번 쓴다. (SaveNowAsync)
///          쓰지 못하면 표시를 남겨 두고 다음 로비 연결 때 다시 쓴다.
///
/// 한 번도 고르지 않았으면 Chosen이 null이고, 게임에서는 자리마다 다른 기본 모습이 된다.
/// 이메일을 바꾸면 서버 함수 moveAccount가 새 계정에 옮긴다. 이름을 바꾸면 cloudscript.js의 MOVED_DATA_KEYS도 바꾼다.
/// </summary>
public class CosmeticService
{
    public const string LoadoutKey = "Loadout";
    private const string KeyPrefix = "Loadout.Local."; // 이 기기의 저장 키. 뒤에 내 계정 번호가 붙는다
    private const string NoAccount = "offline";        // 계정을 모를 때(혼자 하기, 로그인 전) 쓰는 이름

    /// <summary>계정에서 읽은 결과. 저장한 적이 없으면 Value가 null이다.</summary>
    public struct ReadResult
    {
        public string Error; // 읽지 못했으면 이유. 읽었으면 null
        public string Value;
    }

    /// <summary>계정에 저장하는 방법. 게임에서는 PlayFab을 쓴다. (PlayFabRemote)</summary>
    public interface IRemote
    {
        Task<ReadResult> ReadAsync();
        Task<string> WriteAsync(string value); // 못 쓰면 이유, 썼으면 null
    }

    private readonly Func<string> myAccountId;
    private readonly FriendService.IStore store;
    private readonly IRemote remote;
    private readonly Action<string> log;
    private Loadout chosen;
    private string loadedKey;
    private bool remoteLoaded; // 이번 로그인에서 계정의 모습을 읽었다
    private bool dirty;        // 골랐는데 아직 계정에 쓰지 못했다
    private int version;       // 고를 때마다 올린다. 쓰는 동안 또 바뀌었는지 보려고
    private int generation;    // 새 로그인이나 계정이 바뀔 때마다 올린다. 이전 로그인의 읽기와 쓰기 결과를 버리려고
    private Task<bool> flushTask;

    /// <summary>고른 모습이 바뀌었다. (열려 있는 화면이 다시 그린다)</summary>
    public event Action Changed;

    public CosmeticService(Func<string> myAccountId, FriendService.IStore store, IRemote remote, Action<string> log = null)
    {
        this.myAccountId = myAccountId;
        this.store = store;
        this.remote = remote;
        this.log = log ?? (_ => { });
    }

    /// <summary>내가 고른 모습. 고른 적이 없으면 null. 새 버전의 옷이 들어 있을 수 있으므로 그릴 때는 Normalized를 쓴다</summary>
    public Loadout Chosen { get { Ensure(); return chosen; } }

    /// <summary>모습을 고른다. 이 기기에는 바로 남고, 계정에는 SaveNowAsync가 쓴다.</summary>
    public void Pick(Loadout next)
    {
        Ensure();
        chosen = next.Copy();
        dirty = true;
        version++;
        SaveLocal();
        Changed?.Invoke();
    }

    /// <summary>새 로그인으로 본다. 로그인 화면이 뜰 때와 계정이 바뀌었을 때 부른다. 다음 로비 연결 때 계정에서 다시 읽는다.</summary>
    public void NewLogin()
    {
        loadedKey = null; // 다음에 볼 때 이 기기의 저장부터 다시 읽는다
        ResetRemote();
    }

    /// <summary>계정에서 읽어 온다. 이미 읽었으면 읽지 않고, 쓰지 못한 모습이 있으면 다시 쓴다. 연결 문제로 읽지 못했을 때만 false</summary>
    public async Task<bool> LoadAsync()
    {
        Ensure();
        if (string.IsNullOrEmpty(myAccountId())) return true;
        if (!remoteLoaded)
        {
            int myGeneration = generation;
            ReadResult read = await remote.ReadAsync();
            Ensure();
            if (myGeneration != generation) return true; // 읽는 동안 새 로그인이 됐다. 새 로그인이 다시 읽는다
            if (read.Error != null)
            {
                log($"고른 꾸미기를 읽지 못했습니다 ({read.Error})");
                return false;
            }

            // 아직 쓰지 못한 모습이 있으면 이 기기를 따르고, 아니면 계정을 따른다 (다른 기기에서 바꿨을 수 있다)
            if (!remoteLoaded && !dirty)
            {
                Loadout saved = Loadout.Read(read.Value);
                if (saved != null)
                {
                    chosen = saved;
                    SaveLocal();
                }
            }
            remoteLoaded = true;
            Changed?.Invoke(); // 새 계정이 고른 적이 없어도 이전 계정의 모습이 남지 않게 다시 그린다
        }
        if (dirty) _ = FlushAsync();
        return true;
    }

    /// <summary>아직 계정에 쓰지 못한 모습이 있으면 지금 쓰고 기다린다. 쓰지 못했으면 false</summary>
    public async Task<bool> SaveNowAsync()
    {
        Ensure();
        if (!dirty) return true;
        if (string.IsNullOrEmpty(myAccountId()) || !await LoadAsync()) return false;
        return !dirty || await FlushAsync();
    }

    private Task<bool> FlushAsync()
    {
        if (flushTask == null || flushTask.IsCompleted) flushTask = RunFlushAsync();
        return flushTask;
    }

    // 계정에 쓰인 모습이 지금 모습과 같아질 때까지 쓴다
    private async Task<bool> RunFlushAsync()
    {
        int myGeneration = generation;
        while (dirty)
        {
            int target = version;
            string error = await remote.WriteAsync(chosen.ToJson());
            if (myGeneration != generation) return false; // 쓰는 동안 새 로그인이 됐다
            if (error != null)
            {
                log($"고른 꾸미기를 계정에 저장하지 못했습니다. 다음 로비 연결 때 다시 씁니다 ({error})");
                return false;
            }
            if (version == target) dirty = false;
        }
        SaveLocal();
        return true;
    }

    private void ResetRemote()
    {
        generation++;
        remoteLoaded = false;
        flushTask = null;
    }

    // 내 계정 번호가 바뀌었으면 그 계정의 저장을 읽는다
    private void Ensure()
    {
        string id = myAccountId();
        string key = KeyPrefix + (string.IsNullOrEmpty(id) ? NoAccount : id);
        if (key == loadedKey) return;

        loadedKey = key;
        ResetRemote();
        chosen = null;
        dirty = false;
        try
        {
            string saved = store.Load(key);
            if (string.IsNullOrEmpty(saved)) return;
            JObject data = JObject.Parse(saved);
            chosen = Loadout.Read(data["look"]);
            dirty = chosen != null && data["dirty"]?.Type == JTokenType.Boolean && (bool)data["dirty"];
        }
        catch (Exception e)
        {
            log($"이 기기에 남겨 둔 꾸미기를 읽지 못했습니다 ({e.Message})");
        }
    }

    private void SaveLocal()
    {
        string saved = new JObject { ["look"] = JToken.Parse(chosen.ToJson()), ["dirty"] = dirty }.ToString(Newtonsoft.Json.Formatting.None);
        store.Save(loadedKey, saved);
        if (loadedKey != KeyPrefix + NoAccount) store.Save(KeyPrefix + NoAccount, saved); // 다음에 로그인하지 못하고 혼자 할 때 보여 줄 모습
    }

    /// <summary>PlayFab 플레이어 데이터에 저장하는 쪽.</summary>
    public sealed class PlayFabRemote : IRemote
    {
        private readonly PlayFabIdentity identity;

        public PlayFabRemote(PlayFabIdentity identity)
        {
            this.identity = identity;
        }

        public async Task<ReadResult> ReadAsync()
        {
            PlayFabRest.Result result = await identity.CallAsync("/Client/GetUserData", new { Keys = new[] { LoadoutKey } });
            if (!result.Ok) return new ReadResult { Error = result.ErrorCode ?? "unknown" };

            JToken value = result.Data?["Data"] is JObject data && data[LoadoutKey] is JObject item ? item["Value"] : null;
            return new ReadResult { Value = value?.Type == JTokenType.String ? (string)value : null };
        }

        public async Task<string> WriteAsync(string value)
        {
            PlayFabRest.Result result = await identity.CallAsync("/Client/UpdateUserData",
                new { Data = new Dictionary<string, string> { [LoadoutKey] = value }, Permission = "Private" });
            return result.Ok ? null : result.ErrorCode ?? "unknown";
        }
    }
}