using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using UnityEngine;

/// <summary>
/// 예외와 연결 실패를 PlayFab 이벤트(client_error)로 모은다 (v1.4.1 4번). 스토어 리뷰에 "멈춰요"만 남아도 원인을 찾을 수 있게 한다.
///
///   모으는 것   잡지 못한 예외(Unity 로그의 Exception)는 저절로, 연결 실패는 PhotonConnection이 Connection으로 알려 준다.
///   보내는 것   종류, 오류 글, 스택, 버전. 계정 번호는 PlayFab이 이벤트에 붙인다. 개인정보는 가린다. (ErrorLogRules)
///   보내는 때   로그인돼 있을 때만 보낸다. 그 전이나 실패한 것은 PlayerPrefs에 두었다가 다음에(게임을 다시 켠 뒤에도) 보낸다.
///
/// 여기서 난 문제로 게임이 멈추면 안 되고, 여기서 난 예외를 다시 모으면 끝없이 돌 수 있어서 안의 오류는 삼킨다.
/// </summary>
public static class ErrorLog
{
    private const string PrefsKey = "ErrorLog.Queue";
    private const float SendGapSeconds = 5f;   // 한 번에 하나씩, 이 간격으로
    private const float RetryGapSeconds = 60f; // 보내지 못했으면 이만큼 쉰다

    private static readonly List<ErrorLogRules.Entry> queue = new List<ErrorLogRules.Entry>();
    private static readonly HashSet<string> seen = new HashSet<string>();
    private static float nextSendTime;
    private static bool sending;

    /// <summary>연결 실패를 남긴다. kind는 운영자가 읽는 분류라 번역하지 않는다.</summary>
    public static void Connection(string kind, string message) => Record(kind, message, "");

    /// <summary>PhotonConnection.Update가 부른다. 로그인돼 있고 모아 둔 것이 있으면 하나 보낸다.</summary>
    public static async void Tick(PlayFabIdentity identity)
    {
        if (sending || queue.Count == 0 || Time.realtimeSinceStartup < nextSendTime) return;
        if (identity == null || !identity.IsLoggedIn) return; // 오류를 보내려고 로그인을 새로 하지는 않는다

        sending = true;
        nextSendTime = Time.realtimeSinceStartup + SendGapSeconds;
        try
        {
            ErrorLogRules.Entry entry = queue[0];
            PlayFabRest.Result result = await identity.CallAsync("/Client/WritePlayerEvent", new
            {
                EventName = ErrorLogRules.EventName,
                Body = new { kind = entry.Kind, message = entry.Message, stack = entry.Stack, version = entry.Version }
            });

            if (result.Ok || !ErrorLogRules.IsRetryable(result.ErrorCode))
            {
                queue.Remove(entry);
                Save();
            }
            if (!result.Ok)
            {
                nextSendTime = Time.realtimeSinceStartup + RetryGapSeconds;
                Debug.Log($"[ErrorLog] 오류를 보내지 못했습니다 ({result.ErrorCode})");
            }
        }
        catch (Exception e)
        {
            nextSendTime = Time.realtimeSinceStartup + RetryGapSeconds;
            Debug.Log("[ErrorLog] 보내는 중 문제: " + e.Message);
        }
        finally
        {
            sending = false;
        }
    }

    // 첫 씬이 열리기 전부터 예외를 듣는다
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Start()
    {
        // 에디터에서 도메인 리로드 없이 다시 플레이해도 이전 값이 남지 않게 한다
        queue.Clear();
        seen.Clear();
        nextSendTime = 0f;
        sending = false;
        Load();

        Application.logMessageReceived -= OnLog;
        Application.logMessageReceived += OnLog;

        // 배포판에서는 일반 로그(Debug.Log)에 호출 위치를 붙이지 않는다. 메시지를 주고받을 때마다 로그를 남기는데,
        // 웹에서는 줄마다 호출 위치를 만드는 값이 커서 그 순간 끊긴다. 경고, 오류, 예외는 그대로 붙는다
        if (!Debug.isDebugBuild) Application.SetStackTraceLogType(LogType.Log, StackTraceLogType.None);
    }

    private static void OnLog(string message, string stackTrace, LogType type)
    {
        if (type == LogType.Exception) Record("예외", message, stackTrace);
    }

    private static void Record(string kind, string message, string stack)
    {
        try
        {
            var entry = new ErrorLogRules.Entry
            {
                Kind = kind,
                Message = ErrorLogRules.Clean(message, ErrorLogRules.MaxMessage),
                Stack = ErrorLogRules.Clean(stack, ErrorLogRules.MaxStack),
                // 에디터와 개발 빌드에서 난 것은 (dev)로 갈라 본다
                Version = $"{Application.version} (net {PhotonConnection.NetworkVersion}){(Debug.isDebugBuild ? " (dev)" : "")}"
            };

            if (ErrorLogRules.TryAdd(queue, seen, entry)) Save(); // 바로 저장해야 그대로 꺼져도 다음에 보낸다
        }
        catch (Exception)
        {
            // 오류를 모으다 난 문제는 버린다
        }
    }

    private static void Load()
    {
        try
        {
            var saved = JsonConvert.DeserializeObject<List<ErrorLogRules.Entry>>(PlayerPrefs.GetString(PrefsKey, ""));
            if (saved != null) queue.AddRange(saved);
        }
        catch (Exception)
        {
            PlayerPrefs.DeleteKey(PrefsKey); // 읽을 수 없는 값은 버린다
        }
    }

    private static void Save()
    {
        PlayerPrefs.SetString(PrefsKey, JsonConvert.SerializeObject(queue));
        PlayerPrefs.Save();
    }
}