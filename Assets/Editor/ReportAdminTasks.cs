using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;

/// <summary>
/// 신고 관리 창(ReportAdminWindow)이 하는 일: 신고 읽기, 계정 확인, 제재와 밴 (v1.4.1 1번).
///
/// PlayFab의 Admin API를 써서 Title Secret Key가 필요하다. 이 키는 무엇이든 할 수 있으므로
/// 코드와 저장소에 두지 않고 그 PC의 EditorPrefs에만 둔다. Editor 폴더의 코드라 게임 빌드에는 들어가지 않는다.
///
/// 신고는 두 곳에서 읽는다.
///   1) PlayFab의 일일 보고서(Daily Abuse Reports History Report). 하루 단위라 방금 들어온 신고는 바로 안 보인다
///   2) CSV 파일 (보고서를 내려받은 것, 또는 Data Explorer의 조회 결과를 내보낸 것)
/// </summary>
public static class ReportAdminTasks
{
    public const string DefaultReportName = "Daily Abuse Reports History Report";

    private const string SecretKeyKey = "OurMarble.ReportAdmin.SecretKey";
    private const string ReportNameKey = "OurMarble.ReportAdmin.ReportName";
    private const string HandledKey = "OurMarble.ReportAdmin.Handled";

    // 단계별 제재 시간. 서버 함수(cloudscript/cloudscript.js의 BAN_MS)와 같아야 한다
    private static readonly TimeSpan[] LevelDurations =
    {
        TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(15),
        TimeSpan.FromHours(24), TimeSpan.FromDays(3), TimeSpan.FromDays(7), TimeSpan.FromDays(14),
    };

    public static readonly string[] LevelNames =
    {
        "0단계: 방 생성 제한 1분", "1단계: 방 생성 제한 5분", "2단계: 방 생성 제한 10분", "3단계: 방 생성 제한 15분",
        "4단계: 온라인 차단 24시간", "5단계: 온라인 차단 3일", "6단계: 온라인 차단 7일", "7단계: 온라인 차단 2주",
    };

    public class Report
    {
        public DateTime? TimeUtc;
        public string TimeText = ""; // 시간을 날짜로 읽지 못했을 때 화면에 대신 보이는 원래 글
        public string ReporteeId = "", ReporterId = "", Comment = "";
        public string Category = "", Detail = "", Nickname = "", RoomId = "";

        /// <summary>"처리함"을 기억하는 이름. 같은 신고를 다시 읽어도 같아야 해서 내용으로 만든다</summary>
        public string Key
        {
            get
            {
                // 보고서와 Data Explorer는 시각의 자릿수가 다를 수 있어 분까지만 쓴다
                string source = $"{TimeUtc:yyyyMMddHHmm}|{ReporteeId}|{ReporterId}|{Comment}";
                using var sha = SHA1.Create();
                return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(source)));
            }
        }
    }

    public class Account
    {
        public string DisplayName = "";
        public SanctionState Sanction = SanctionState.None;
        public string Reason = "";
        public string BanText = ""; // 걸린 밴이 없으면 빈 글
    }

    public class AdminException : Exception
    {
        public readonly string Error;
        public AdminException(string error, string message) : base($"{error}: {message}") => Error = error;
    }

    // ───────────── 설정 (이 PC에만 저장) ─────────────

    public static string SecretKey
    {
        get => EditorPrefs.GetString(SecretKeyKey, "");
        set
        {
            if (string.IsNullOrEmpty(value)) EditorPrefs.DeleteKey(SecretKeyKey);
            else EditorPrefs.SetString(SecretKeyKey, value.Trim());
        }
    }

    public static string ReportName
    {
        get => EditorPrefs.GetString(ReportNameKey, DefaultReportName);
        set => EditorPrefs.SetString(ReportNameKey, value);
    }

    public static HashSet<string> LoadHandled() =>
        new HashSet<string>(EditorPrefs.GetString(HandledKey, "").Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries));

    public static void SaveHandled(HashSet<string> handled) => EditorPrefs.SetString(HandledKey, string.Join("\n", handled));

    // ───────────── PlayFab 호출 ─────────────

    private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };

    private static async Task<JObject> CallAsync(string api, object body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"https://{PlayFabConfig.TitleId}.playfabapi.com/Admin/{api}");
        request.Headers.Add("X-SecretKey", SecretKey);
        request.Content = new StringContent(JsonConvert.SerializeObject(body), Encoding.UTF8, "application/json");

        using HttpResponseMessage response = await Http.SendAsync(request);
        string text = await response.Content.ReadAsStringAsync();

        JObject json;
        try { json = JObject.Parse(text); }
        catch (Exception) { throw new AdminException("HttpError", $"{(int)response.StatusCode} 응답을 읽지 못했어요"); }

        if (!response.IsSuccessStatusCode) throw new AdminException((string)json["error"], (string)json["errorMessage"]);
        return json["data"] as JObject ?? new JObject();
    }

    /// <summary>
    /// 오늘부터 days일 전까지의 일일 보고서를 읽는다. (날짜는 UTC)
    /// 신고가 없는 날, 집계 전인 날 등 PlayFab이 오류를 주는 날은 건너뛰고, 그 날 수와 오류 이름을 돌려준다.
    /// 오류 이름이 날마다 달라서 하나씩 고르지 않는다. 키나 보고서 이름이 틀리면 모든 날이 건너뛰어지고 이유에 남는다
    /// </summary>
    public static async Task<(List<Report> reports, int skippedDays, string reasons)> LoadReportsAsync(int days, Action<string> progress)
    {
        var reports = new List<Report>();
        int skipped = 0;
        var reasons = new SortedSet<string>();
        DateTime today = DateTime.UtcNow.Date;

        for (int i = 0; i < days; i++)
        {
            DateTime day = today.AddDays(-i);
            progress($"{day:yyyy-MM-dd} 보고서를 읽는 중 ({i + 1}/{days})");
            try
            {
                JObject data = await CallAsync("GetDataReport",
                    new { ReportName = ReportName, Year = day.Year, Month = day.Month, Day = day.Day });
                string url = (string)data["DownloadUrl"];
                if (string.IsNullOrEmpty(url)) { skipped++; reasons.Add("NoDownloadUrl"); continue; }
                reports.AddRange(ParseCsv(Decode(await Http.GetByteArrayAsync(url)), day));
            }
            catch (AdminException e) { skipped++; reasons.Add(e.Error ?? "Unknown"); }
        }
        return (Arrange(reports), skipped, string.Join(", ", reasons));
    }

    // ───────────── CSV 읽기 ─────────────

    /// <summary>파일 내용을 글로 바꾼다. 내려받은 보고서는 gzip으로 압축돼 있어 먼저 푼다</summary>
    public static string Decode(byte[] bytes)
    {
        if (bytes.Length > 2 && bytes[0] == 0x1F && bytes[1] == 0x8B)
        {
            using var zip = new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress);
            using var plain = new MemoryStream();
            zip.CopyTo(plain);
            bytes = plain.ToArray();
        }
        return Encoding.UTF8.GetString(bytes);
    }

    /// <summary>최근 것이 위로 오게 하고, 같은 신고는 하나만 남긴다</summary>
    public static List<Report> Arrange(List<Report> reports)
    {
        var seen = new HashSet<string>();
        var result = reports.FindAll(r => seen.Add(r.Key));
        result.Sort((a, b) => Nullable.Compare(b.TimeUtc, a.TimeUtc));
        return result;
    }

    /// <summary>
    /// CSV 글에서 신고를 읽는다. 열 순서와 이름이 곳마다 달라서 첫 줄의 이름으로 찾는다.
    /// 신고당한 계정과 내용 열을 찾지 못하면 FormatException (메시지에 열 이름을 담는다)
    /// </summary>
    public static List<Report> ParseCsv(string csv, DateTime? day = null)
    {
        var result = new List<Report>();
        List<List<string>> rows = SplitCsv(csv);
        if (rows.Count == 0) return result;

        List<string> header = rows[0];
        var used = new HashSet<int>();
        int Find(params string[] names)
        {
            foreach (string name in names)
                for (int i = 0; i < header.Count; i++)
                {
                    string column = header[i].Replace(" ", "").Replace("_", "").ToLowerInvariant();
                    if (column.Contains(name) && used.Add(i)) return i;
                }
            return -1;
        }

        int eventData = Find("eventdata"); // Data Explorer의 원본 결과는 내용이 이 열의 JSON 안에 있다
        int reportee = Find("reportee", "reportedplayer", "신고당한", "entityid");
        int reporter = Find("reporter", "reportingplayer", "reportedby", "신고한");
        int comment = Find("comment", "reason", "내용");
        int time = Find("timestamp", "time", "date", "시간");

        if (reportee < 0 || (comment < 0 && eventData < 0))
            throw new FormatException("신고 열을 찾지 못했어요. 첫 줄: " + string.Join(", ", header));

        for (int r = 1; r < rows.Count; r++)
        {
            List<string> row = rows[r];
            string Cell(int i) => i >= 0 && i < row.Count ? row[i].Trim() : "";

            var report = new Report { ReporteeId = Cell(reportee), ReporterId = Cell(reporter), Comment = Cell(comment) };

            JObject data = ParseJson(Cell(eventData));
            if (data != null)
            {
                if (report.ReporterId.Length == 0) report.ReporterId = (string)data["ReportedByPlayer"] ?? "";
                if (report.Comment.Length == 0) report.Comment = (string)data["Comment"] ?? "";
            }
            if (report.ReporteeId.Length == 0) continue;

            if (DateTime.TryParse(Cell(time), CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal | DateTimeStyles.NoCurrentDateDefault, out DateTime parsed))
            {
                // 시각만 적혀 있으면 그 보고서의 날짜를 붙인다
                if (day.HasValue && parsed.Year == 1) parsed = DateTime.SpecifyKind(day.Value.Date + parsed.TimeOfDay, DateTimeKind.Utc);

                // "시간" 열은 안내한 조회문에서 9시간을 더해 한국 시간으로 만든 것이다
                report.TimeUtc = header[time].Trim() == "시간" ? parsed.AddHours(-9) : parsed;
            }
            else
            {
                // 읽지 못한 형식이어도 "-"로 두지 않고 원래 글(없으면 보고서 날짜)을 보여 준다
                report.TimeText = Cell(time).Length > 0 ? Cell(time) : day.HasValue ? $"{day.Value:MM/dd} (UTC)" : "";
            }

            SplitComment(report);
            result.Add(report);
        }
        return result;
    }

    // 게임이 만든 모양 "[항목] 내용 (닉네임: 이름, 방: 코드)"를 나눈다 (PlayerReport.SendAsync)
    private static void SplitComment(Report report)
    {
        Match match = Regex.Match(report.Comment,
            @"^\[(?<category>[^\]]*)\]\s*(?<detail>.*?)\s*\(닉네임: (?<nickname>.*), 방: (?<room>[^,()]*)\)$", RegexOptions.Singleline);
        if (!match.Success) { report.Detail = report.Comment; return; }

        report.Category = match.Groups["category"].Value;
        report.Detail = match.Groups["detail"].Value;
        report.Nickname = match.Groups["nickname"].Value;
        report.RoomId = match.Groups["room"].Value;
    }

    // 큰따옴표로 감싼 칸 안의 쉼표, 줄바꿈, 두 번 쓴 따옴표를 처리한다
    private static List<List<string>> SplitCsv(string text)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var cell = new StringBuilder();
        bool quoted = false;
        text = (text ?? "").TrimStart('﻿');

        void EndCell() { row.Add(cell.ToString()); cell.Clear(); }
        void EndRow()
        {
            EndCell();
            if (row.Count > 1 || row[0].Length > 0) rows.Add(row);
            row = new List<string>();
        }

        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (quoted)
            {
                if (c != '"') cell.Append(c);
                else if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                else quoted = false;
            }
            else if (c == '"' && cell.Length == 0) quoted = true;
            else if (c == ',') EndCell();
            else if (c == '\n') EndRow();
            else if (c != '\r') cell.Append(c);
        }
        if (cell.Length > 0 || row.Count > 0) EndRow();
        return rows;
    }

    private static JObject ParseJson(string text)
    {
        if (string.IsNullOrEmpty(text) || text[0] != '{') return null;
        try { return JObject.Parse(text); }
        catch (Exception) { return null; }
    }

    // ───────────── 계정 ─────────────

    public static async Task<Account> LoadAccountAsync(string id)
    {
        var account = new Account();

        JObject info = await CallAsync("GetUserAccountInfo", new { PlayFabId = id });
        account.DisplayName = (string)info["UserInfo"]?["TitleInfo"]?["DisplayName"] ?? "";

        string json = await ReadSanctionAsync(id);
        account.Sanction = SanctionRules.Parse(json);
        account.Reason = (string)ParseJson(json)?["reason"] ?? "";

        JObject bans = await CallAsync("GetUserBans", new { PlayFabId = id });
        foreach (JToken ban in bans["BanData"] as JArray ?? new JArray())
        {
            if ((bool?)ban["Active"] != true) continue;
            DateTime? expires = (DateTime?)ban["Expires"];
            account.BanText = expires.HasValue ? $"밴 ({expires.Value.ToLocalTime():MM/dd HH:mm}까지)" : "밴 (영구)";
        }
        return account;
    }

    private static async Task<string> ReadSanctionAsync(string id)
    {
        JObject data = await CallAsync("GetUserReadOnlyData", new { PlayFabId = id, Keys = new[] { SanctionRules.UserDataKey } });
        return (string)data["Data"]?[SanctionRules.UserDataKey]?["Value"];
    }

    /// <summary>다음에 걸 단계. 4~7단계 차단이 끝난 계정은 서버 함수처럼 3단계로 본다</summary>
    public static int NextLevel(SanctionState state, DateTimeOffset now)
    {
        int level = state.Level;
        if (level >= SanctionRules.FirstOnlineBanLevel && !state.IsOnlineBanned(now)) level = SanctionRules.FirstOnlineBanLevel - 1;
        return Math.Min(level + 1, SanctionRules.MaxLevel);
    }

    /// <summary>경고 단계를 걸고 그 단계의 제재를 지금부터 시작한다. 서버 함수가 적어 둔 무효 기록(voids)은 그대로 둔다</summary>
    public static async Task SanctionAsync(string id, int level)
    {
        var value = new JObject
        {
            ["level"] = level,
            ["until"] = DateTimeOffset.UtcNow.Add(LevelDurations[level]).ToUnixTimeMilliseconds(),
            ["progress"] = 0,
            ["reason"] = SanctionRules.ReportReason,
            ["voids"] = ParseJson(await ReadSanctionAsync(id))?["voids"] as JArray ?? new JArray(),
        };
        await WriteSanctionAsync(id, value);
    }

    /// <summary>단계와 제재를 없앤다. 무효 기록이 있으면 그것만 남긴다</summary>
    public static async Task ReleaseAsync(string id)
    {
        var voids = ParseJson(await ReadSanctionAsync(id))?["voids"] as JArray;
        if (voids == null || voids.Count == 0)
        {
            await CallAsync("UpdateUserReadOnlyData", new { PlayFabId = id, KeysToRemove = new[] { SanctionRules.UserDataKey } });
            return;
        }
        await WriteSanctionAsync(id, new JObject
        {
            ["level"] = -1, ["until"] = 0, ["progress"] = 0, ["reason"] = "", ["voids"] = voids,
        });
    }

    private static Task WriteSanctionAsync(string id, JObject value) =>
        CallAsync("UpdateUserReadOnlyData", new
        {
            PlayFabId = id,
            Data = new Dictionary<string, string> { { SanctionRules.UserDataKey, value.ToString(Formatting.None) } },
            Permission = "Private",
        });

    /// <summary>PlayFab 밴: 로그인 자체가 안 된다. hours가 0이면 영구</summary>
    public static Task BanAsync(string id, int hours, string reason)
    {
        var ban = new Dictionary<string, object> { { "PlayFabId", id }, { "Reason", reason } };
        if (hours > 0) ban["DurationInHours"] = hours;
        return CallAsync("BanUsers", new { Bans = new[] { ban } });
    }

    public static Task UnbanAsync(string id) => CallAsync("RevokeAllBansForUser", new { PlayFabId = id });
}