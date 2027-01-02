using UnityEngine;

/// <summary>
/// 따라 하기 안내를 어디까지 봤는지 (v1.4.2 6번). 이 기기에만 남긴다.
/// 처음 닉네임을 정한 사람(TitleManager)과, 규칙 안내 창의 "따라 하며 배우기"를 누른 사람에게만 켠다.
/// </summary>
public static class GuideProgress
{
    private const string LobbyKey = "RulesGuide.OpenOnFirstLobby"; // v1.4.1의 규칙 안내 자동 열기가 쓰던 이름을 그대로 쓴다
    private const string GameKey = "Guide.GameHints";              // 게임에서 아직 안 본 안내 (비트 하나가 안내 하나)
    private const int AllGameHints = 0xFFFF;

    private static bool loaded;
    private static bool lobbyPending;
    private static int gameHints;

    // 에디터에서 도메인 리로드 없이 플레이를 다시 시작해도 저장된 값을 다시 읽는다
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => loaded = false;

    /// <summary>로비 안내를 아직 시작하지 않았는지.</summary>
    public static bool LobbyPending { get { Load(); return lobbyPending; } }

    /// <summary>게임에서 볼 안내가 남았는지.</summary>
    public static bool AnyGameHint { get { Load(); return gameHints != 0; } }

    /// <summary>처음부터 다시 안내한다.</summary>
    public static void Restart() => Save(true, AllGameHints);

    /// <summary>로비 안내를 시작했다. 중간에 그만두어도 다시 띄우지 않는다.</summary>
    public static void LobbyStarted() => Save(false, GameHints);

    public static bool NeedsGameHint(int number) { Load(); return (gameHints & (1 << number)) != 0; }

    public static void GameHintShown(int number) => Save(LobbyPending, GameHints & ~(1 << number));

    /// <summary>게임 안내를 끈다.</summary>
    public static void StopGameHints() => Save(LobbyPending, 0);

    private static int GameHints { get { Load(); return gameHints; } }

    private static void Load()
    {
        if (loaded) return;
        loaded = true;
        lobbyPending = PlayerPrefs.GetInt(LobbyKey, 0) == 1;
        gameHints = PlayerPrefs.GetInt(GameKey, 0);
    }

    private static void Save(bool lobby, int hints)
    {
        loaded = true;
        lobbyPending = lobby;
        gameHints = hints;
        PlayerPrefs.SetInt(LobbyKey, lobby ? 1 : 0);
        PlayerPrefs.SetInt(GameKey, hints);
        PlayerPrefs.Save();
    }
}