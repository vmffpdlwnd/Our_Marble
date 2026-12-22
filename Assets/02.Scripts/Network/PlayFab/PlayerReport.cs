using System.Collections.Generic;
using System.Threading.Tasks;

/// <summary>
/// 다른 플레이어 신고 (v1.4.0 7번). PlayFab의 Client/ReportPlayer로 보내고, 운영자가 Game Manager에서 보고 처리한다.
/// 자동으로 제재하지 않는다.
///
///   대상    같은 방이나 판에 있던 사람만. 자기 자신과 봇은 버튼이 없다. (버튼을 만드는 화면에서 거른다)
///   계정    방장이 방 사람 모두에게 나눠 주는 사람 기록(PlayerRegistry)에서 게임 번호로 찾는다. 나간 사람도 남아 있다.
///   제한    한 사람당 하루 5번(PlayFab), 같은 판에서 같은 사람은 한 번만(여기서).
/// </summary>
public static class PlayerReport
{
    public const int DetailLimit = 100; // 신고 내용 글자 수

    /// <summary>신고 항목. 화면에는 번역해서 보여 주고, 코멘트에는 운영자가 읽도록 한국어 그대로 넣는다.</summary>
    public static readonly string[] Categories = { "결과 조작", "비매너", "일부러 잠수", "부적절한 닉네임", "기타" };

    public enum Outcome
    {
        Sent,
        LimitReached, // 오늘 보낼 수 있는 횟수를 다 썼다
        Failed
    }

    public struct Target
    {
        public string AccountId;
        public string Nickname;
        public string RoomId;
        public string Key => RoomId + "|" + AccountId; // 같은 방의 같은 판에서 한 번만
    }

    // 이번 판에 이미 신고한 사람. 게임 씬과 로비 씬을 오가도 남아야 해서 static이다
    private static readonly HashSet<string> reported = new HashSet<string>();

    /// <summary>이 게임 번호의 사람을 신고할 대상으로 만든다. 계정을 알 수 없거나(혼자 하기 등) 나 자신이면 false</summary>
    public static bool TryGetTarget(long playerId, string nickname, out Target target)
    {
        target = default;

        PhotonConnection photon = PhotonConnection.Instance;
        if (photon == null || photon.OfflineMode || playerId == LocalPlayer.Id) return false;

        string account = photon.LobbyBridge.AccountIdOf(playerId);
        if (string.IsNullOrEmpty(account) || account == photon.Identity.PlayFabId) return false;

        target = new Target { AccountId = account, Nickname = nickname, RoomId = photon.LobbyBridge.CurrentRoomId };
        return true;
    }

    /// <summary>방 밖(로비 채팅)에서 계정 번호로 신고할 대상을 만든다 (v1.4.1 9번 플레이어 정보). 혼자 하기이거나 나 자신이면 false</summary>
    public static bool TryGetAccountTarget(string accountId, string nickname, out Target target)
    {
        target = default;

        PhotonConnection photon = PhotonConnection.Instance;
        if (photon == null || photon.OfflineMode || string.IsNullOrEmpty(accountId) || accountId == photon.Identity.PlayFabId) return false;

        target = new Target { AccountId = accountId, Nickname = nickname, RoomId = LobbyChatRoom };
        return true;
    }

    /// <summary>로비 채팅에서 한 신고의 "방" 자리에 남기는 이름</summary>
    public const string LobbyChatRoom = "로비 채팅";

    public static bool HasReported(Target target) => reported.Contains(target.Key);

    /// <summary>새 게임이 시작되면 같은 사람을 다시 신고할 수 있다.</summary>
    public static void ResetForNewGame() => reported.Clear();

    public static async Task<Outcome> SendAsync(Target target, string category, string detail)
    {
        PhotonConnection photon = PhotonConnection.Instance;
        if (photon == null) return Outcome.Failed;

        // 닉네임은 나중에 바뀔 수 있어서 신고할 때의 이름을 같이 남긴다
        string comment = $"[{category}] {(detail ?? "").Trim()} (닉네임: {target.Nickname}, 방: {target.RoomId})";

        PlayFabRest.Result result = await photon.Identity.CallAsync("/Client/ReportPlayer",
            new { ReporteeId = target.AccountId, Comment = comment });

        if (!result.Ok)
        {
            photon.WriteLog($"신고를 보내지 못했습니다 ({result.ErrorCode} {result.ErrorMessage})");
            return Outcome.Failed;
        }

        // 하루 5번을 넘기면 호출은 성공하고 Updated가 false로 온다
        if ((bool?)result.Data?["Updated"] == false) return Outcome.LimitReached;

        reported.Add(target.Key);
        photon.WriteLog($"신고를 보냈습니다 (대상 {target.AccountId}, 오늘 남은 횟수 {(int?)result.Data?["SubmissionsRemaining"]})");
        return Outcome.Sent;
    }

    // 에디터에서 도메인 리로드 없이 플레이를 다시 시작해도 이전 플레이의 값이 남지 않게 한다
    [UnityEngine.RuntimeInitializeOnLoadMethod(UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => reported.Clear();
}