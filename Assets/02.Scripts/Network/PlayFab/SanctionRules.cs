using System;
using Newtonsoft.Json.Linq;

/// <summary>지금 걸린 제재. Level이 -1이면 단계가 없다.</summary>
public struct SanctionState
{
    public int Level;               // 경고 단계 0~7 (-1: 없음)
    public DateTimeOffset? Until;   // 제재가 끝나는 시각. 없으면 null
    public string Reason;            // 왜 걸렸는지: "mismatch", "void", "report"

    public static SanctionState None => new SanctionState { Level = -1 };

    /// <summary>방 생성 불가 중인지 (0~3단계). 다른 사람의 방에는 들어갈 수 있다</summary>
    public bool IsRoomBanned(DateTimeOffset now) =>
        Level >= 0 && Level < SanctionRules.FirstOnlineBanLevel && Until.HasValue && now < Until.Value;

    /// <summary>온라인 차단 중인지 (4~7단계). 로그인과 혼자 하기는 된다</summary>
    public bool IsOnlineBanned(DateTimeOffset now) =>
        Level >= SanctionRules.FirstOnlineBanLevel && Until.HasValue && now < Until.Value;

    /// <summary>제재가 끝날 때까지 남은 시간. 제재가 없으면 0</summary>
    public TimeSpan Remaining(DateTimeOffset now) =>
        Until.HasValue && Until.Value > now ? Until.Value - now : TimeSpan.Zero;
}

/// <summary>
/// 경고와 제재 단계 (v1.3.3 11번, 기획서 "경고와 제재 단계").
/// 단계를 올리고 내리는 일은 서버 함수(cloudscript/cloudscript.js의 "경고와 제재 단계")가 맞대조를 확정할 때 한다.
/// 이 PC는 PlayFab 읽기 전용 데이터 "Sanction"을 읽어서, 지금 제재 중인지만 판단한다. (막기와 안내는 PhotonConnection, PhotonLobbyBridge)
///   0~3단계  방 생성 불가 (1분, 5분, 10분, 15분). 다른 사람의 방에는 들어갈 수 있다
///   4~7단계  온라인 차단 (24시간, 3일, 7일, 2주). 로그인과 혼자 하기는 된다. 차단이 끝나면 3단계로 본다
///
/// 막기는 이 PC가 한다(전용 서버가 없어서). 고친 클라이언트는 막기를 피할 수 있지만, 단계는 서버가 정해서 고칠 수 없다.
/// 읽는 일(PlayFab 호출)은 PhotonConnection이 하고, 여기는 받은 글을 판단만 한다. Unity 기능을 쓰지 않는 순수 클래스다.
/// </summary>
public static class SanctionRules
{
    /// <summary>PlayFab 읽기 전용 데이터의 키 (서버 함수의 SANCTION_KEY와 같다)</summary>
    public const string UserDataKey = "Sanction";

    public const int MaxLevel = 7;
    public const int FirstOnlineBanLevel = 4;

    /// <summary>운영자가 신고를 보고 건 제재 (신고 관리 창). 안내 글이 맞대조 제재와 다르다</summary>
    public const string ReportReason = "report";

    /// <summary>
    /// 저장된 값(JSON)을 읽는다. 예: { "level": 2, "until": 1765262400000, "progress": 1, "reason": "mismatch", "voids": [] }
    /// 값이 없거나 깨졌으면 제재가 없는 것으로 본다. (운영자가 손으로 고친 값이 깨져도 게임을 못 하게 만들지 않으려고)
    /// </summary>
    public static SanctionState Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return SanctionState.None;

        JObject value;
        try { value = JObject.Parse(json); }
        catch (Exception) { return SanctionState.None; }

        int level = ReadInt(value["level"]) ?? -1;
        if (level < 0) return SanctionState.None;
        if (level > MaxLevel) level = MaxLevel;

        long until = ReadLong(value["until"]) ?? 0;
        return new SanctionState
        {
            Level = level,
            Until = until > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(until) : (DateTimeOffset?)null,
            Reason = value["reason"]?.ToString() ?? "",
        };
    }

    /// <summary>방 생성 불가의 남은 분 (올림). 1분이 안 남아도 1분으로 보인다</summary>
    public static int RemainingMinutes(SanctionState state, DateTimeOffset now)
    {
        return Math.Max(1, (int)Math.Ceiling(state.Remaining(now).TotalMinutes));
    }

    // 숫자(2)와 글("2") 모두 받는다. 운영자가 Game Manager에서 손으로 고치는 값이라 따옴표를 붙이기 쉽다
    private static int? ReadInt(JToken token)
    {
        if (token == null || token.Type == JTokenType.Null) return null;
        return double.TryParse(token.ToString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double number)
            ? (int)Math.Floor(number) : (int?)null;
    }

    private static long? ReadLong(JToken token)
    {
        if (token == null || token.Type == JTokenType.Null) return null;
        return double.TryParse(token.ToString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double number)
            ? (long)number : (long?)null;
    }
}