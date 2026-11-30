using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

/// <summary>
/// 접속 규칙 2 (v1.3.3): 한 사람은 게임 하나에만. 내가 하던 게임 방의 코드를 기기가 아니라 계정(PlayFab 계정 데이터)에 기억한다.
///
///   기억하기   게임이 시작되면 방 코드를 쓰고, 게임이 끝나거나 일부러 나가거나 돌아갈 수 없게 되면 지운다. (PhotonLobbyBridge.LastGameRoom)
///   읽기       로그인 화면을 지난 뒤 로비에 연결할 때마다 읽는다. 그래서 다른 기기에서 로그인해도 로비 목록에 "이어하기"가 보인다.
///   막기       기억한 게임이 아직 진행 중이면 다른 방을 만들거나 들어갈 수 없다. (PhotonLobbyBridge.BlockedByOtherGame)
///
/// 예전(v1.3.2 이하)에는 이 기기의 PlayerPrefs(Photon.LastGameRoom)에만 있어서, 다른 기기에는 이어하기가 안 보였다.
/// 쓰기는 기다리지 않는다. 화면 진행을 막지 않으려고 메모리 값을 먼저 바꾸고, 계정에는 뒤에서 마지막 값을 쓴다.
/// 쓰지 못하면(연결 문제) 다음 로비 연결 때 다시 쓴다.
/// </summary>
public class PlayingRoom
{
    /// <summary>방 코드를 저장하는 PlayFab 계정 데이터 키</summary>
    public const string UserDataKey = "PlayingRoom";

    private const string OldDeviceKey = "Photon.LastGameRoom"; // v1.3.2 이하가 이 기기에 남긴 값. 이제 쓰지 않는다

    private readonly PlayFabIdentity identity;
    private readonly Action<string> log;

    private string code = "";     // 지금 기억한 방 코드 (없으면 빈 문자열)
    private bool dirty;           // 이 기기가 바꿨는데 아직 계정에 쓰지 못했다
    private bool writing;
    private int generation;       // 새 로그인마다 올린다. 이전 로그인의 읽기와 쓰기 결과를 버리려고

    /// <summary>내가 하던 게임 방의 코드. 없으면 빈 문자열</summary>
    public string Code => code;

    public PlayingRoom(PlayFabIdentity identity, Action<string> log)
    {
        this.identity = identity;
        this.log = log ?? (_ => { });

        // 기기에 남은 예전 값은 지운다. 남겨 두면 계정과 다른 방이 이어하기로 보일 수 있다
        if (PlayerPrefs.HasKey(OldDeviceKey))
        {
            PlayerPrefs.DeleteKey(OldDeviceKey);
            PlayerPrefs.Save();
        }
    }

    /// <summary>새 로그인으로 본다. 로그인 화면이 뜰 때와 계정이 바뀌었을 때 부른다. 다음 로비 연결 때 계정에서 다시 읽는다.</summary>
    public void NewLogin()
    {
        generation++;
        code = "";
        dirty = false;
        writing = false;
    }

    /// <summary>
    /// 계정에서 읽어 온다. 로비에 연결할 때 부른다. (PhotonConnection.JoinLobby)
    /// 이 기기가 바꿨는데 아직 계정에 쓰지 못한 값이 있으면 읽지 않고 그 값을 다시 쓴다. (이 기기의 값이 더 새롭다)
    /// 읽지 못하면 지금 값을 그대로 둔다.
    /// </summary>
    public async Task LoadAsync()
    {
        if (writing) return;
        if (dirty) { _ = FlushAsync(); return; }

        int myGeneration = generation;
        PlayFabRest.Result result = await identity.CallAsync("/Client/GetUserData", new { Keys = new[] { UserDataKey } });
        if (myGeneration != generation || dirty) return; // 읽는 동안 새 로그인이 됐거나 이 기기가 값을 바꿨다

        if (!result.Ok)
        {
            log($"계정에 기억한 게임 방을 읽지 못했습니다 ({result.ErrorCode})");
            return;
        }

        string saved = (string)result.Data?["Data"]?[UserDataKey]?["Value"] ?? "";
        if (code == saved) return;

        code = saved;
        if (saved.Length > 0) log($"계정에 기억한 게임 방: {PhotonConnection.FormatCode(saved)}");
    }

    /// <summary>방 코드를 기억한다. 비우면 지운다. 메모리 값은 바로 바뀌고, 계정에는 뒤에서 쓴다.</summary>
    public void Set(string value)
    {
        value = value ?? "";
        if (code == value) return;

        code = value;
        dirty = true;
        _ = FlushAsync();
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
                string target = code;
                PlayFabRest.Result result = target.Length > 0
                    ? await identity.CallAsync("/Client/UpdateUserData", new { Data = new Dictionary<string, string> { [UserDataKey] = target }, Permission = "Private" })
                    : await identity.CallAsync("/Client/UpdateUserData", new { KeysToRemove = new[] { UserDataKey } });

                if (myGeneration != generation) return; // 쓰는 동안 새 로그인이 됐다. 새 로그인이 다시 읽는다
                if (!result.Ok)
                {
                    log($"게임 방을 계정에 기억하지 못했습니다. 다음 로비 연결 때 다시 씁니다 ({result.ErrorCode})");
                    return; // dirty가 남아서 다음 LoadAsync가 서버 값으로 덮지 않고 다시 쓴다
                }
                if (code == target) dirty = false; // 쓰는 동안 또 바뀌었으면 마지막 값을 한 번 더 쓴다
            }
        }
        finally
        {
            if (myGeneration == generation) writing = false;
        }
    }
}