using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

/// <summary>
/// 오류 수집(v1.4.1 4번)의 판단만 모은 곳. 무엇을 지우고, 얼마나 보내고, 무엇을 다시 보낼지 정한다.
/// 보내고 저장하는 일은 ErrorLog가 한다.
///
///   개인정보   이메일, PC 사용자 이름이 든 폴더 경로, 긴 열쇠 모양 글자(세션 티켓 등)는 가린다.
///   양         같은 오류는 한 번 실행에 한 번만, 다 합쳐 MaxPerRun개까지. 매 프레임 나는 예외가 PlayFab을 두드리지 않게 한다.
/// </summary>
public static class ErrorLogRules
{
    public const string EventName = "client_error"; // PlayFab 이벤트 이름. Data Explorer에서 이 이름으로 찾는다
    public const int MaxPerRun = 10;
    public const int MaxQueued = 10;                 // 로그인 전이나 연결이 안 될 때 모아 두는 수
    public const int MaxMessage = 300;
    public const int MaxStack = 1000;

    public class Entry
    {
        public string Kind;
        public string Message;
        public string Stack;
        public string Version;
    }

    private static readonly Regex Email = new Regex(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}");
    private static readonly Regex UserFolder = new Regex(@"(?<=(?:[\\/]Users[\\/]|/home/))[^\\/\r\n:]+", RegexOptions.IgnoreCase);
    // 긴 함수 이름은 남기려고, 숫자가 섞인 40자 이상만 가린다
    private static readonly Regex LongKey = new Regex(@"(?=[A-Za-z_+=\-]*[0-9])[A-Za-z0-9_+=\-]{40,}");

    /// <summary>개인정보를 가리고 길이를 자른다.</summary>
    public static string Clean(string text, int maxLength)
    {
        if (string.IsNullOrEmpty(text)) return "";

        string result = Email.Replace(text, "[email]");
        result = UserFolder.Replace(result, "[user]");
        result = LongKey.Replace(result, "[key]");
        result = result.Trim();
        return result.Length <= maxLength ? result : result.Substring(0, maxLength);
    }

    /// <summary>같은 오류인지 알아보는 값: 종류, 글, 스택의 첫 줄.</summary>
    public static string Key(Entry entry)
    {
        string stack = entry.Stack ?? "";
        int end = stack.IndexOf('\n');
        return entry.Kind + "|" + entry.Message + "|" + (end < 0 ? stack : stack.Substring(0, end));
    }

    /// <summary>보낼 목록에 넣는다. 이번 실행에서 이미 넣은 오류거나 한도를 넘으면 넣지 않고 false.</summary>
    public static bool TryAdd(List<Entry> queue, HashSet<string> seen, Entry entry)
    {
        if (seen.Count >= MaxPerRun || !seen.Add(Key(entry))) return false;

        queue.Add(entry);
        while (queue.Count > MaxQueued) queue.RemoveAt(0); // 오래된 것부터 버린다
        return true;
    }

    /// <summary>연결 문제로 못 보낸 것은 남겨 두고 나중에 다시 보낸다. 내용이 거절된 것은 버린다.</summary>
    public static bool IsRetryable(string errorCode) =>
        errorCode == "NETWORK" || errorCode == "TIMEOUT" || errorCode == "NOT_LOGGED_IN" || errorCode == "BAD_RESPONSE";
}