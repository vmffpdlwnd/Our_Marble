using System;
using System.Collections.Generic;
using System.Threading.Tasks;

/// <summary>
/// 업적 진행도를 PlayFab 계정 데이터에 저장하고 불러온다 (v1.4.1 8번). 계산은 AchievementRules가 한다.
///
///   읽기       로비에 연결할 때 한 번 읽는다. (PhotonConnection.JoinLobby) 이번 로그인에서 읽었으면 다시 읽지 않는다.
///              로그인은 한 기기에서만 되므로(LoginDevice) 이 기기의 값이 가장 새롭다.
///   올리기     게임 결과 창이 뜰 때 한 판을 알린다. (ReportGame) 진행도를 올리고, 새로 달성한 업적은 Unlocked로 알린다.
///   쓰기       기다리지 않는다. 화면 진행을 막지 않으려고 메모리 값을 먼저 바꾸고, 계정에는 뒤에서 마지막 값을 쓴다.
///              쓰지 못하면(연결 문제) 다음 로비 연결 때 다시 쓴다.
///
/// 진행도를 읽지 못했거나 저장된 글이 깨졌으면 올리지 않고 쓰지도 않는다. (빈 값으로 덮어써서 모아 둔 진행도를 잃지 않으려고)
/// 클라이언트가 직접 쓰므로 조작할 수 있다. 보상이 없어서 지금은 그대로 둔다 (기획서 "업적 (계획)").
/// 구조는 PlayingRoom과 같다.
/// </summary>
public class AchievementService
{
    private readonly PlayFabIdentity identity;
    private readonly Action<string> log;

    private Dictionary<string, int> progress = new Dictionary<string, int>();
    private bool loaded;        // 이번 로그인에서 계정의 진행도를 읽었다
    private bool dirty;         // 이 기기가 바꿨는데 아직 계정에 쓰지 못했다
    private bool writing;
    private int version;        // 진행도를 바꿀 때마다 올린다. 쓰는 동안 또 바뀌었는지 보려고
    private int generation;     // 새 로그인마다 올린다. 이전 로그인의 읽기와 쓰기 결과를 버리려고
    private int lastGameSerial; // 마지막으로 센 판 번호. 같은 판을 두 번 세지 않는다

    /// <summary>업적을 새로 달성했을 때 하나씩 불린다. (달성 팝업을 띄운다)</summary>
    public event Action<AchievementDef> Unlocked;

    public AchievementService(PlayFabIdentity identity, Action<string> log)
    {
        this.identity = identity;
        this.log = log ?? (_ => { });
    }

    /// <summary>이 업적의 진행도(0부터 목표까지). 아직 읽지 못했으면 0</summary>
    public int ProgressOf(AchievementDef def) => AchievementRules.ProgressOf(progress, def);

    public bool IsUnlocked(AchievementDef def) => AchievementRules.IsUnlocked(progress, def);

    /// <summary>이번 로그인에서 계정의 진행도를 읽었는지. 내 정보 창의 업적 목록이 본다 (v1.4.1 9번)</summary>
    public bool Loaded => loaded;

    /// <summary>새 로그인으로 본다. 로그인 화면이 뜰 때와 계정이 바뀌었을 때 부른다. 다음 로비 연결 때 계정에서 다시 읽는다.</summary>
    public void NewLogin()
    {
        generation++;
        progress = new Dictionary<string, int>();
        loaded = false;
        dirty = false;
        writing = false;
    }

    /// <summary>
    /// 계정에서 읽어 온다. 로비에 연결할 때 부른다. 이번 로그인에서 이미 읽었으면 읽지 않고, 쓰지 못한 값이 있으면 다시 쓴다.
    /// 읽지 못하거나 저장된 글이 깨졌으면 읽지 않은 채로 둔다. (다음 로비 연결 때 다시 읽는다)
    /// </summary>
    public async Task LoadAsync()
    {
        if (loaded)
        {
            if (dirty && !writing) _ = FlushAsync();
            return;
        }

        int myGeneration = generation;
        PlayFabRest.Result result = await identity.CallAsync("/Client/GetUserData", new { Keys = new[] { AchievementRules.UserDataKey } });
        if (myGeneration != generation || loaded) return; // 읽는 동안 새 로그인이 됐거나, 다른 호출이 먼저 읽었다

        if (!result.Ok)
        {
            log($"업적 진행도를 읽지 못했습니다 ({result.ErrorCode})");
            return;
        }

        string saved = (string)result.Data?["Data"]?[AchievementRules.UserDataKey]?["Value"] ?? "";
        if (!AchievementRules.TryParse(saved, out Dictionary<string, int> parsed))
        {
            log("저장된 업적 진행도가 깨져 있어서 읽지 않고, 덮어쓰지도 않습니다");
            return;
        }

        progress = parsed;
        loaded = true;
        log($"업적 진행도를 읽었습니다 ({parsed.Count}개)");
    }

    /// <summary>아직 계정에 쓰지 못한 것이 있으면 지금 쓰고 기다린다. 이메일을 바꾸기 전에 부른다 (v1.4.2 3번). 쓰지 못했으면 false</summary>
    public async Task<bool> SaveNowAsync()
    {
        while (writing) await Task.Yield();
        if (loaded && dirty) await FlushAsync();
        return !dirty;
    }

    /// <summary>
    /// 한 판이 끝났다고 알린다. 결과 창이 뜰 때 한 번 부른다. (UIManager.ShowGameResultPopup)
    /// won은 내가 이겼는지. gameSerial은 몇 번째 게임인지로, 같은 판을 두 번 세지 않는다. (0 이하면 구분하지 않는다)
    /// 진행도를 읽지 못해서 올릴 수 없으면 이번 판은 세지 않는다.
    /// </summary>
    public void ReportGame(bool won, int gameSerial)
    {
        if (gameSerial > 0 && gameSerial == lastGameSerial) return;
        lastGameSerial = gameSerial;
        _ = ReportGameAsync(won);
    }

    private async Task ReportGameAsync(bool won)
    {
        int myGeneration = generation;
        if (!loaded)
        {
            await LoadAsync(); // 아직 읽지 못했으면 지금 한 번 읽어 본다
            if (myGeneration != generation) return;
        }

        if (!loaded)
        {
            log("업적 진행도를 읽지 못해 이번 판은 세지 않습니다");
            return;
        }

        List<AchievementDef> unlocked = AchievementRules.ApplyGame(progress, won);
        version++;
        dirty = true;
        _ = FlushAsync();

        foreach (AchievementDef def in unlocked)
        {
            log($"업적 달성: {def.Id}");
            Unlocked?.Invoke(def);
        }
    }

    // 계정에 쓰인 값이 지금 값과 같아질 때까지 쓴다. (쓰는 동안 값이 또 바뀌면 마지막 값을 한 번 더 쓴다)
    private async Task FlushAsync()
    {
        if (writing) return;
        writing = true;
        int myGeneration = generation;
        try
        {
            while (myGeneration == generation && dirty)
            {
                int target = version;
                string json = AchievementRules.Serialize(progress);
                PlayFabRest.Result result = await identity.CallAsync("/Client/UpdateUserData",
                    new { Data = new Dictionary<string, string> { [AchievementRules.UserDataKey] = json }, Permission = "Private" });

                if (myGeneration != generation) return; // 쓰는 동안 새 로그인이 됐다. 새 로그인이 다시 읽는다
                if (!result.Ok)
                {
                    log($"업적 진행도를 계정에 저장하지 못했습니다. 다음 로비 연결 때 다시 씁니다 ({result.ErrorCode})");
                    return; // dirty가 남아서 다음 LoadAsync가 다시 쓴다
                }
                if (version == target) dirty = false; // 쓰는 동안 또 바뀌었으면 마지막 값을 한 번 더 쓴다
            }
        }
        finally
        {
            if (myGeneration == generation) writing = false;
        }
    }
}