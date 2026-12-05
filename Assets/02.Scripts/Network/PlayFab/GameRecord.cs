using System.Collections.Generic;

/// <summary>
/// 전적을 화면에 반영하고 보여 주는 글자를 만드는 짧은 도우미. 화면(UIManager, LobbyManager)이 부른다.
/// </summary>
public static class GameRecord
{
    /// <summary>전적을 남기는 데 필요한 사람 수 (v1.3.3 5번). 사람이 1명이면 봇전이라 기록하지 않는다</summary>
    public const int MinHumans = 2;

    /// <summary>
    /// 접속 중 AFK의 봇 취급 기준 (v1.3.3 6번). 기다린 입력 중 접속 중에 대신 진행된 비율이 이 값을 넘으면 그 판에서 봇 취급(기록 없음)이다.
    /// 끊긴 동안 대신 진행된 것은 세지 않는다. 판이 끝날 때 연결이 없는 사람은 비율과 상관없이 탈주로 패배다.
    /// </summary>
    public const float BotTreatedAutoRatio = 0.5f;

    /// <summary>
    /// 이 판이 전적을 남기는 판인지. 사람(봇이 아닌 참가자)이 MinHumans명 이상이어야 한다.
    /// 참가자는 게임을 시작할 때 정해지고 나가도 빠지지 않으므로, 끝날 때 세어도 시작할 때의 사람 수와 같다.
    /// 방장의 보고(GameReport)와 내 화면(UIManager 결과 창)이 같은 기준을 쓴다.
    /// </summary>
    public static bool IsRecorded(IEnumerable<PlayerState> players)
    {
        int humans = 0;
        foreach (PlayerState player in players)
            if (!player.IsBot) humans++;
        return humans >= MinHumans;
    }

    /// <summary>
    /// 게임 결과를 내 전적 화면에 먼저 반영한다. 결과 창이 뜰 때 한 번 부른다.
    /// 서버 기록은 방장이 참가자 모두의 결과를 보고해서 남긴다 (v1.3.3, GameReport). 혼자 하기에서는 아무것도 하지 않는다.
    /// </summary>
    public static void Report(bool won)
    {
        PhotonConnection photon = PhotonConnection.Instance;
        if (!photon.LobbyBridge.IsActive) return;

        photon.Profile.ShowResult(won, photon.GameBridge.GameSerial);
    }

    /// <summary>
    /// 로비에 보여 줄 전적 글자. 옛 로비와 같은 모양이다. 예: 28승 20패 (58%)
    /// 패는 플레이 횟수에서 승리 횟수를 뺀 값이다.
    /// </summary>
    public static string Describe(int games, int wins)
    {
        if (games < 0) games = 0;
        if (wins < 0) wins = 0;
        if (wins > games) wins = games;

        int losses = games - wins;
        int rate = games == 0 ? 0 : (int)System.Math.Round(wins * 100.0 / games, System.MidpointRounding.AwayFromZero);
        return Loc.T("{0}승 {1}패 <size=80%><color=#8C90A8>({2}%)</color></size>", wins, losses, rate);
    }
}