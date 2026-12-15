using System;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 씬 이동을 한곳에서 맡는다. 로그인 → 로비 → 게임 → (같은 방으로) 로비 → 로그인.
/// 씬 경로와 이동 규칙은 여기에만 있고, 각 화면은 To...()만 부른다.
/// 이동에 성공하면 true, 씬 파일이 없거나(에디터) 빌드 설정에 없으면(빌드) false를 돌려준다. 실패했을 때의 안내는 부른 쪽이 정한다.
/// </summary>
public static class SceneFlow
{
    public const string LoginScenePath = "Assets/01.Scenes/LoginScene.unity";
    public const string LobbyScenePath = "Assets/01.Scenes/LobbyScene.unity";
    public const string GameScenePath = "Assets/01.Scenes/GameScene.unity";

    // 게임을 마치고 같은 방으로 돌아오는 중이면 true. 로비 씬이 읽고(ConsumeReopenRoomSetup) 지운다.
    private static bool reopenRoomSetup;

    // 로그인 화면이 열리자마자 토스트로 보여줄 안내. (예: 연결이 끊겨 돌아온 경우) 로그인 씬이 읽고(ConsumeLoginNotice) 지운다.
    private static string pendingLoginNotice;

    // 로비의 이메일 연결 안내에서 "이메일 연결"을 눌렀다. 로그인 씬(AccountCards)이 읽고(ConsumeOpenEmailCard) 지운다.
    private static bool openEmailCard;

    // 게임에서 나가는 중 (나가기를 여러 번 눌러도 한 번만 처리한다)
    private static bool leavingGame;

    /// <summary>
    /// 지금(또는 마지막으로) 들어간 게임의 맵 번호. ToGame이 정하고, 게임 씬의 BoardManager가 이 번호로 보드를 고른다.
    /// 0이면 정해지지 않은 것이라 BoardManager의 기본 보드를 쓴다.
    /// </summary>
    public static int GameMapId { get; private set; }

    // 에디터에서 도메인 리로드 없이 플레이를 다시 시작해도 이전 플레이의 값이 남지 않게 한다
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        reopenRoomSetup = false;
        pendingLoginNotice = null;
        openEmailCard = false;
        leavingGame = false;
        GameMapId = 0;
    }

    /// <summary>로그인 화면으로 간다. (로비의 나가기, 연결 끊김) notice를 주면 로그인 화면에서 토스트로 띄운다.</summary>
    public static bool ToLogin(string notice = null)
    {
        LocalPlayer.Clear(); // 타이틀로 돌아가면 닉네임을 다시 정한다.
        LocalLobbyHost.Reset(); // 방 정보도 모두 버린다
        HostGameService.Reset(); // 진행 중이던 게임도 버린다
        LobbyNetwork.Instance.ClearQueue(); // 이 접속에서 쌓인 로비 메시지는 다음 접속에 넘기지 않는다
        pendingLoginNotice = notice;
        if (Load(LoginScenePath, false)) return true;

        pendingLoginNotice = null;
        return false;
    }

    /// <summary>로그인 화면에 띄울 안내를 읽고 지운다. 없으면 null. 로그인 씬이 시작할 때 한 번 부른다.</summary>
    public static string ConsumeLoginNotice()
    {
        string notice = pendingLoginNotice;
        pendingLoginNotice = null;
        return notice;
    }

    /// <summary>로그인 화면으로 가서 이메일 가입 카드를 바로 연다. (v1.4.1 3번 이메일 연결 안내)</summary>
    public static bool ToEmailSignup()
    {
        openEmailCard = true;
        if (ToLogin()) return true;

        openEmailCard = false;
        return false;
    }

    /// <summary>이메일 가입 카드를 바로 열어야 하는지 읽고 지운다. 로그인 씬이 시작할 때 한 번 부른다.</summary>
    public static bool ConsumeOpenEmailCard()
    {
        bool value = openEmailCard;
        openEmailCard = false;
        return value;
    }

    /// <summary>로비로 간다. 로그인 성공 후, 또는 게임에서 방을 떠날 때. 방 정보는 로비가 비운다.</summary>
    public static bool ToLobby() => Load(LobbyScenePath, false);

    /// <summary>
    /// 게임 화면에서 나가기를 눌러 로비로 간다. 씬만 바꾸면 Photon 연결이 게임 방에 그대로 남아 새 방을 만들거나 들어갈 수 없고,
    /// 내가 방장이면 다른 사람들의 게임을 이어받을 새 방장도 정해지지 않는다. 그래서 방과 연결을 먼저 정리한 뒤 로비로 간다.
    /// keepResume: 로비에서 이어하기로 돌아올 수 있게 남길지. 파산했거나 게임이 끝났으면 false다.
    /// </summary>
    public static async void LeaveGameToLobby(bool keepResume)
    {
        if (leavingGame) return;
        leavingGame = true;
        try
        {
            PhotonConnection photon = PhotonConnection.Instance;
            if (photon.LobbyBridge.IsActive) await photon.LobbyBridge.LeaveGame(keepResume);
            else LocalLobbyHost.Reset(); // 혼자 하기: 이 PC의 방은 나와 봇만 쓰던 것이라 버린다

            HostGameService.Reset(); // 이 PC가 돌리던 게임 호스트는 버린다. 방장이었다면 남은 사람 중 새 방장이 이어받는다
        }
        catch (Exception e)
        {
            Debug.LogError($"[SceneFlow] 게임에서 나가며 정리하다 오류가 났습니다. 로비로는 그대로 갑니다.\n{e}");
        }
        finally
        {
            leavingGame = false;
            ToLobby();
        }
    }

    /// <summary>방 설정 화면에서 게임 씬으로 간다. mapId: 방의 맵 번호 (게임 씬이 이 번호의 보드를 쓴다)</summary>
    public static bool ToGame(int mapId)
    {
        GameMapId = mapId;
        return Load(GameScenePath, false);
    }

    /// <summary>게임이 끝나 같은 방을 유지한 채 로비로 돌아간다. 로비는 방 설정을 다시 연다.</summary>
    public static bool ReturnToRoom() => Load(LobbyScenePath, true);

    /// <summary>같은 방으로 돌아온 것인지 읽고 지운다. 로비 씬이 시작할 때 한 번 부른다.</summary>
    public static bool ConsumeReopenRoomSetup()
    {
        bool value = reopenRoomSetup;
        reopenRoomSetup = false;
        return value;
    }

    /// <summary>같은 방으로 돌아온 것인지 지우지 않고 본다. (로비의 방 정보를 비울지 정할 때)</summary>
    public static bool IsReturningToRoom => reopenRoomSetup;

    private static bool Load(string path, bool toRoom)
    {
        reopenRoomSetup = toRoom;
        if (TryLoadScene(path)) return true;

        reopenRoomSetup = false;
        Debug.LogError($"[SceneFlow] 씬을 불러올 수 없습니다: {path}");
        return false;
    }

    private static bool TryLoadScene(string path)
    {
        bool inBuild = SceneUtility.GetBuildIndexByScenePath(path) >= 0;
#if UNITY_EDITOR
        if (!inBuild)
        {
            // 빌드 설정에 없는 씬도 에디터 플레이 중에는 경로로 불러온다
            if (!System.IO.File.Exists(path)) return false;
            UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(
                path, new LoadSceneParameters(LoadSceneMode.Single));
            return true;
        }
#else
        if (!inBuild) return false;
#endif
        SceneManager.LoadScene(path);
        return true;
    }
}