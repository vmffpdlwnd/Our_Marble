using System.Linq;
using System.Text.RegularExpressions;

/// <summary>
/// 방 채팅(대기방, 인게임) 욕설 필터 (v1.4.2 4번). 막지 않고 *로 가린다.
/// 방 채팅은 서버를 거치지 않아서 받는 쪽이 가린다(RoomChatBridge). 로비 채팅은 서버(server/lobby-chat/src/filter.js)가 가린다.
/// 두 곳의 목록과 규칙은 같아야 한다. 한쪽에 말을 더하면 다른 쪽에도 더한다.
/// "씨 발", "씨.발", "씨1발"처럼 글자 사이에 공백, 문장부호, 숫자를 끼워 넣는 것도 가린다.
/// Unity 기능을 쓰지 않는 클래스다.
/// </summary>
public static class ChatFilter
{
    private static readonly string[] BadWords =
    {
        // 한국어
        "씨발", "시발", "씨빨", "시빨", "씨팔", "시팔", "ㅅㅂ", "ㅆㅂ",
        "병신", "븅신", "ㅂㅅ",
        "개새끼", "개새기", "개색기", "개색끼", "새끼",
        "좆", "존나", "졸라", "ㅈㄴ",
        "지랄", "ㅈㄹ",
        "미친놈", "미친년", "미친새끼",
        "엿먹어", "꺼져",
        "느금마", "니애미", "니미", "애미", "애비",
        // 영어
        "fuck", "shit", "bitch", "asshole", "bastard", "motherfucker", "cunt",
    };

    // 글자 사이에 끼워 넣을 수 있는 것: 공백, 문장부호, 숫자
    private const string Gap = @"[\s.,!?~*_\-·ㆍ'""`^0-9]*";

    private static readonly Regex Pattern = new Regex(
        string.Join("|", BadWords
            .OrderByDescending(word => word.Length) // 긴 말을 먼저 맞춰 본다 (미친새끼 > 새끼)
            .Select(word => string.Join(Gap, word.Select(c => Regex.Escape(c.ToString()))))),
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>욕설을 같은 길이의 *로 가린다. 끼워 넣은 공백과 숫자도 같이 가린다.</summary>
    public static string Mask(string text) =>
        string.IsNullOrEmpty(text) ? text : Pattern.Replace(text, match => new string('*', match.Length));
}