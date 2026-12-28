using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

/// <summary>
/// 게임 안 업데이트로 받은 값 (v1.4.1 6번). 공지 한 줄과, 코드를 바꾸지 않고 고칠 수 있는 숫자들이다.
/// 없는 항목은 비어 있고, 빈 값은 "빌드에 든 기본값 그대로"를 뜻한다.
/// </summary>
public sealed class GameLiveData
{
    public int NoticeId;                // 공지 번호. 번호를 바꾸면 이미 닫은 사람에게도 다시 보인다. 0이면 공지 없음
    public string NoticeKo = "";
    public string NoticeEn = "";

    public bool VoiceOff;               // 음성 채팅을 끈다 (v1.4.2 4번). 값이 없으면 켜짐

    /// <summary>순위 보정과 황금열쇠 점수 숫자 (BalanceRules). 이름은 BalanceRules.ApplyNumbers가 아는 것만 쓴다</summary>
    public readonly Dictionary<string, double> Balance = new Dictionary<string, double>();

    /// <summary>봇 성향별 판단 기준 숫자 (BotSettings). 성향 이름은 BotPersonality와 같다</summary>
    public readonly Dictionary<BotPersonality, Dictionary<string, double>> Bot = new Dictionary<BotPersonality, Dictionary<string, double>>();

    public bool HasNotice => NoticeId > 0 && !string.IsNullOrWhiteSpace(NoticeKo);

    /// <summary>영어 글이 있으면 영어로, 없으면 한국어로 (번역표에 없는 서버 글이라 코드로 고르지 않고 값에서 고른다)</summary>
    public string NoticeText(bool english) => english && !string.IsNullOrWhiteSpace(NoticeEn) ? NoticeEn : NoticeKo;

    public static GameLiveData Empty => new GameLiveData();
}

/// <summary>
/// 게임 안 업데이트 (v1.4.1 6번, 기획서 "게임 안 업데이트 (계획)").
/// PlayFab Title Data의 GameLive 키에 값을 넣어 두면 게임이 켜질 때(로비 연결) 받아서 쓴다. 배포와 스토어 심사가 필요 없다.
/// 읽는 일(PlayFab 호출)은 PhotonConnection이 하고, 여기는 받은 글을 읽고 적용만 한다. 값이 없거나 깨졌으면 기본값이다.
///   예: { "notice": { "id": 1, "ko": "오늘 밤 점검이 있어요", "en": "Maintenance tonight" },
///         "voice": false,
///         "balance": { "ActivePercent": 65, "WorldTravelScore": 40 },
///         "bot": { "RealEstate": { "SafeCashReserve": 150000 } } }
/// voice가 false면 음성 버튼을 숨기고 연결하지 않는다. (옛 빌드는 이 값을 몰라서 중계만 Worker의 VOICE_OFF로 멈춘다)
/// 숫자는 봇과 순위 보정처럼 호스트만 계산하는 것만 받는다. 모두가 같이 계산해야 하는 규칙 숫자는 방 메시지를 바꿔야 해서 넣지 않았다.
/// Unity 기능을 쓰지 않는 클래스다.
/// </summary>
public static class GameLiveRules
{
    /// <summary>PlayFab Title Data의 키</summary>
    public const string TitleDataKey = "GameLive";

    /// <summary>
    /// Title Data 값(JSON)을 읽는다. 값이 없거나 깨졌으면 빈 값(기본값)이다.
    /// 항목 하나가 깨져도 나머지는 살린다. (숫자 하나를 잘못 적어서 공지까지 사라지지 않게)
    /// </summary>
    public static GameLiveData Parse(string json)
    {
        var data = new GameLiveData();
        if (string.IsNullOrWhiteSpace(json)) return data;

        JObject root;
        try
        {
            using (var reader = new JsonTextReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None })
                root = JObject.Load(reader);
        }
        catch (Exception) { return data; }

        if (root["notice"] is JObject notice)
        {
            data.NoticeId = ReadInt(notice["id"]);
            data.NoticeKo = ReadText(notice["ko"]);
            data.NoticeEn = ReadText(notice["en"]);
        }

        data.VoiceOff = IsOff(root["voice"]);

        if (root["balance"] is JObject balance) ReadNumbers(balance, data.Balance);

        if (root["bot"] is JObject bot)
        {
            foreach (JProperty property in bot.Properties())
            {
                if (!Enum.TryParse(property.Name, true, out BotPersonality personality)) continue;
                if (!(property.Value is JObject values)) continue;

                var numbers = new Dictionary<string, double>();
                ReadNumbers(values, numbers);
                data.Bot[personality] = numbers;
            }
        }

        return data;
    }

    /// <summary>받은 값을 규칙에 건다. 빈 값을 넣으면 기본값으로 돌아간다. (키를 지우면 원래대로 된다)</summary>
    public static void Apply(GameLiveData data)
    {
        data = data ?? GameLiveData.Empty;
        BalanceRules.ApplyNumbers(data.Balance);
        BotSettings.SetOverrides(data.Bot);
    }

    // 숫자(5)와 글("5") 모두 받는다. Title Data는 사람이 손으로 적는 값이라 따옴표를 붙이기 쉽다
    private static void ReadNumbers(JObject source, Dictionary<string, double> target)
    {
        foreach (JProperty property in source.Properties())
        {
            if (!TryReadNumber(property.Value, out double number)) continue;
            target[property.Name] = number;
        }
    }

    private static bool TryReadNumber(JToken token, out double number)
    {
        number = 0;
        if (token == null || token.Type == JTokenType.Null) return false;
        if (!double.TryParse(token.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out number)) return false;
        return !double.IsNaN(number) && !double.IsInfinity(number);
    }

    // 분명히 끈 값(false, "false", "off", 0)일 때만 끈다. 없거나 잘못 적은 값이면 켜 둔다
    private static bool IsOff(JToken token)
    {
        string text = ReadText(token).ToLowerInvariant();
        return text == "false" || text == "off" || text == "0";
    }

    private static int ReadInt(JToken token)
    {
        return TryReadNumber(token, out double number) && number >= 0 && number <= int.MaxValue ? (int)number : 0;
    }

    private static string ReadText(JToken token)
    {
        if (token == null || token.Type == JTokenType.Null) return "";
        return (token.ToString() ?? "").Trim();
    }
}