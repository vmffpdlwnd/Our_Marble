using System;
using System.Globalization;
using UnityEngine;

/// <summary>
/// 이메일 연결 안내를 언제 띄울지 (v1.4.1 3번).
///
/// v1.4.1이 itch.io exe의 마지막 버전이다. 스토어 빌드는 다른 프로그램이라 이 PC에 저장한 익명 계정이 따라온다고 장담할 수 없고,
/// 이메일 계정은 어디서든 같은 계정이다. 그래서 Windows의 익명 계정이 지킬 전적이 생기면 알려 준다.
/// 웹은 itch.io에 그대로 남아서 띄우지 않는다.
/// </summary>
public static class EmailNoticeRules
{
    private const string OffKey = "EmailNotice.Off";   // "다시 보지 않기"를 눌렀다
    private const string DateKey = "EmailNotice.Date"; // 마지막으로 띄운 날

    // 에디터는 빌드 대상이 Windows일 때 같이 켜져서 에디터에서 확인할 수 있다
#if UNITY_STANDALONE_WIN
    private static readonly bool Supported = true;
#else
    private static readonly bool Supported = false;
#endif

    /// <summary>
    /// 지금 안내를 띄울지. accountInfoKnown과 recordKnown은 서버에서 이메일과 전적을 확인했는지다.
    /// (확인하기 전에는 hasEmail이 false여도 이메일이 없다는 뜻이 아니다)
    /// 가입 메일을 기다리는 계정은 이메일이 이미 붙어 있어서 hasEmail에 걸린다.
    /// </summary>
    public static bool ShouldShow(bool accountInfoKnown, bool hasEmail, bool recordKnown, int games)
    {
        if (!Supported || !accountInfoKnown || hasEmail) return false;
        if (!recordKnown || games <= 0) return false; // 전적이 남는 판(사람 2명 이상)을 한 번은 한 뒤에
        if (PlayerPrefs.GetInt(OffKey, 0) == 1) return false;
#if UNITY_EDITOR
        return true; // 에디터에서는 확인하기 쉽게 플레이할 때마다 다시 띄운다
#else
        return PlayerPrefs.GetString(DateKey, "") != Today(); // 하루 한 번
#endif
    }

    public static void MarkShown()
    {
        PlayerPrefs.SetString(DateKey, Today());
        PlayerPrefs.Save();
    }

    public static void TurnOff()
    {
        PlayerPrefs.SetInt(OffKey, 1);
        PlayerPrefs.Save();
    }

    private static string Today() => DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}