using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using Report = ReportAdminTasks.Report;

/// <summary>
/// 신고 관리 창 (메뉴 Tools > 신고 관리, v1.4.1 1번).
/// 신고를 표로 보고, 고른 계정에 제재와 밴을 버튼으로 건다. 실제 일은 ReportAdminTasks가 하고 이 창은 보여 주고 누르는 곳이다.
/// 자동 제재는 하지 않는다. 모든 대처는 확인 창을 거쳐 운영자가 정한다.
/// "처리함" 표시는 이 PC에만 남는다.
/// </summary>
public class ReportAdminWindow : EditorWindow
{
    private const float TimeWidth = 100f, NameWidth = 120f, CategoryWidth = 110f, CountWidth = 80f, HandledWidth = 50f;

    private static readonly string[] DayNames = { "최근 2일", "최근 7일", "최근 30일" };
    private static readonly int[] DayValues = { 2, 7, 30 };
    private static readonly string[] BanNames = { "1일", "7일", "30일", "영구" };
    private static readonly int[] BanHours = { 24, 24 * 7, 24 * 30, 0 };

    private List<Report> reports = new List<Report>();
    private HashSet<string> handled;
    private Report selected;
    private ReportAdminTasks.Account account; // 고른 신고의 대상. 읽는 중이면 null

    private string keyInput = "";
    private string status = "";
    private bool busy, hideHandled;
    private int dayIndex = 1, levelIndex, banIndex;
    private Vector2 listScroll, detailScroll;

    [MenuItem("Tools/신고 관리")]
    private static void Open()
    {
        GetWindow<ReportAdminWindow>("신고 관리").minSize = new Vector2(760, 600);
    }

    private void OnEnable()
    {
        handled = ReportAdminTasks.LoadHandled();
    }

    private void OnGUI()
    {
        DrawKey();
        EditorGUILayout.Space();
        DrawLoad();
        if (status.Length > 0) EditorGUILayout.HelpBox(status, MessageType.None);
        DrawList();
        DrawDetail();
    }

    // ───────────── Secret Key, 불러오기 ─────────────

    private void DrawKey()
    {
        using (new EditorGUILayout.HorizontalScope())
        {
            if (string.IsNullOrEmpty(ReportAdminTasks.SecretKey))
            {
                keyInput = EditorGUILayout.PasswordField("Secret Key", keyInput);
                if (GUILayout.Button("저장", GUILayout.Width(60)) && keyInput.Trim().Length > 0)
                {
                    ReportAdminTasks.SecretKey = keyInput;
                    keyInput = "";
                    GUI.FocusControl(null);
                    GUIUtility.ExitGUI(); // 누른 순간에 화면 구성이 바뀌므로 이번 그리기는 여기서 끝낸다
                }
            }
            else
            {
                EditorGUILayout.LabelField("Secret Key", "이 PC에 저장돼 있어요");
                if (GUILayout.Button("지우기", GUILayout.Width(60)))
                {
                    ReportAdminTasks.SecretKey = "";
                    GUIUtility.ExitGUI();
                }
            }
        }
    }

    private void DrawLoad()
    {
        using (new EditorGUI.DisabledScope(busy))
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                string name = EditorGUILayout.TextField("보고서 이름", ReportAdminTasks.ReportName);
                if (name != ReportAdminTasks.ReportName) ReportAdminTasks.ReportName = name;
                dayIndex = EditorGUILayout.Popup(dayIndex, DayNames, GUILayout.Width(90));
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(ReportAdminTasks.SecretKey)))
                    if (GUILayout.Button("불러오기")) Later(() => Run(LoadAsync));
                if (GUILayout.Button("CSV 파일 열기")) Later(OpenCsv);
                bool hide = GUILayout.Toggle(hideHandled, "처리한 것 숨기기", GUILayout.Width(130));
                if (hide != hideHandled)
                {
                    hideHandled = hide;
                    GUIUtility.ExitGUI();
                }
            }
        }
    }

    private async Task LoadAsync()
    {
        var (loaded, skipped, reasons) = await ReportAdminTasks.LoadReportsAsync(DayValues[dayIndex], text => { status = text; Repaint(); });
        SetReports(loaded);
        status = $"신고 {loaded.Count}건";
        if (skipped > 0) status += $" (건너뛴 날 {skipped}일: {reasons})";
        if (skipped == DayValues[dayIndex]) status += "\n읽을 수 있는 보고서가 없어요. 나중에 다시 불러오거나 Data Explorer 결과를 CSV 파일로 열어 주세요.";
    }

    private void OpenCsv()
    {
        string path = EditorUtility.OpenFilePanel("신고 CSV", "", "csv");
        if (string.IsNullOrEmpty(path)) return;
        try
        {
            SetReports(ReportAdminTasks.Arrange(ReportAdminTasks.ParseCsv(ReportAdminTasks.Decode(File.ReadAllBytes(path)))));
            status = $"신고 {reports.Count}건 (파일)";
        }
        catch (Exception e) { status = e.Message; }
    }

    private void SetReports(List<Report> loaded)
    {
        reports = loaded;
        selected = null;
        account = null;
    }

    // 파일 선택 창, 확인 창, 화면 구성을 바꾸는 일은 그리기(OnGUI)가 끝난 뒤에 한다. 도중에 하면 Unity가 레이아웃 오류를 낸다
    private void Later(Action action) => EditorApplication.delayCall += () => { action(); Repaint(); };

    // 한 번에 하나만 하고, 실패는 창에 보여 준다
    private async void Run(Func<Task> work)
    {
        if (busy) return;
        busy = true;
        try { await work(); }
        catch (Exception e) { status = "실패: " + e.Message; }
        finally { busy = false; Repaint(); }
    }

    // ───────────── 목록 ─────────────

    private void DrawList()
    {
        using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
        {
            GUILayout.Label("시간", GUILayout.Width(TimeWidth));
            GUILayout.Label("신고당한 사람", GUILayout.Width(NameWidth));
            GUILayout.Label("항목", GUILayout.Width(CategoryWidth));
            GUILayout.Label("내용");
            GUILayout.FlexibleSpace();
            GUILayout.Label("누적", GUILayout.Width(CountWidth));
            GUILayout.Label("처리", GUILayout.Width(HandledWidth));
        }

        // 같은 사람이 몇 번, 몇 명에게 신고됐는지 (불러온 기간 안에서)
        var counts = reports.GroupBy(r => r.ReporteeId)
            .ToDictionary(g => g.Key, g => $"{g.Count()}건 ({g.Select(r => r.ReporterId).Distinct().Count()}명)");

        listScroll = EditorGUILayout.BeginScrollView(listScroll, GUILayout.MinHeight(180));
        foreach (Report report in reports)
        {
            bool done = handled.Contains(report.Key);
            if (done && hideHandled) continue;

            Rect row = EditorGUILayout.GetControlRect(false, 22f);
            if (report == selected) EditorGUI.DrawRect(row, new Color(0.24f, 0.49f, 0.9f, 0.35f));

            float x = row.x;
            void Cell(string text, float width)
            {
                GUI.Label(new Rect(x, row.y, width, row.height), text);
                x += width + 4f;
            }
            Cell(report.TimeUtc?.ToLocalTime().ToString("MM/dd HH:mm") ?? (report.TimeText.Length > 0 ? report.TimeText : "-"), TimeWidth);
            Cell(report.Nickname.Length > 0 ? report.Nickname : report.ReporteeId, NameWidth);
            Cell(report.Category, CategoryWidth);
            Cell(report.Detail.Replace('\n', ' '), Mathf.Max(60f, row.xMax - x - CountWidth - HandledWidth - 8f));
            Cell(counts[report.ReporteeId], CountWidth);
            Cell(done ? "✔" : "", HandledWidth);

            if (Event.current.type == EventType.MouseDown && row.Contains(Event.current.mousePosition))
            {
                Select(report);
                Event.current.Use();
            }
        }
        EditorGUILayout.EndScrollView();
    }

    private void Select(Report report)
    {
        selected = report;
        account = null;
        GUI.FocusControl(null);
        if (!string.IsNullOrEmpty(ReportAdminTasks.SecretKey)) LoadAccount(report);
        Repaint();
    }

    private async void LoadAccount(Report report)
    {
        try
        {
            ReportAdminTasks.Account loaded = await ReportAdminTasks.LoadAccountAsync(report.ReporteeId);
            if (selected != report) return; // 그사이에 다른 줄을 골랐다
            account = loaded;
            levelIndex = ReportAdminTasks.NextLevel(loaded.Sanction, DateTimeOffset.UtcNow);
        }
        catch (Exception e) { status = "계정을 읽지 못했어요: " + e.Message; }
        Repaint();
    }

    // ───────────── 고른 신고 ─────────────

    private void DrawDetail()
    {
        if (selected == null) return;
        Report report = selected;

        EditorGUILayout.Space();
        detailScroll = EditorGUILayout.BeginScrollView(detailScroll, GUI.skin.box, GUILayout.Height(270));

        EditorGUILayout.LabelField($"[{report.Category}] 방 {report.RoomId}", EditorStyles.boldLabel);
        EditorGUILayout.LabelField(report.Detail, EditorStyles.wordWrappedLabel);
        DrawId("신고당한 계정", report.ReporteeId);
        DrawId("신고한 계정", report.ReporterId);

        if (account == null)
        {
            EditorGUILayout.LabelField(string.IsNullOrEmpty(ReportAdminTasks.SecretKey)
                ? "Secret Key를 저장하면 계정 상태를 보고 대처할 수 있어요" : "계정 상태를 읽는 중");
        }
        else
        {
            EditorGUILayout.LabelField("지금 닉네임", account.DisplayName);
            EditorGUILayout.LabelField("지금 상태", Describe(account));
        }

        using (new EditorGUI.DisabledScope(busy))
        {
            bool done = handled.Contains(report.Key);
            if (GUILayout.Button(done ? "처리 표시 취소" : "처리함 표시 (제재 없이 넘기기)")) SetHandled(report, !done);

            using (new EditorGUI.DisabledScope(account == null))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    levelIndex = EditorGUILayout.Popup(levelIndex, ReportAdminTasks.LevelNames);
                    if (GUILayout.Button("제재 걸기", GUILayout.Width(100)))
                    {
                        int level = levelIndex; // 확인 창이 뜨기 전에 고른 값을 잡아 둔다
                        Act(report, ReportAdminTasks.LevelNames[level], () => ReportAdminTasks.SanctionAsync(report.ReporteeId, level), true);
                    }
                    if (GUILayout.Button("제재 해제", GUILayout.Width(100)))
                        Act(report, "제재 해제", () => ReportAdminTasks.ReleaseAsync(report.ReporteeId), false);
                }
                using (new EditorGUILayout.HorizontalScope())
                {
                    banIndex = EditorGUILayout.Popup(banIndex, BanNames);
                    if (GUILayout.Button("밴 (로그인 차단)", GUILayout.Width(100)))
                    {
                        int hours = BanHours[banIndex];
                        Act(report, $"밴 {BanNames[banIndex]}",
                            () => ReportAdminTasks.BanAsync(report.ReporteeId, hours, "신고: " + report.Category), true);
                    }
                    if (GUILayout.Button("밴 해제", GUILayout.Width(100)))
                        Act(report, "밴 해제", () => ReportAdminTasks.UnbanAsync(report.ReporteeId), false);
                }
            }
        }
        EditorGUILayout.EndScrollView();
    }

    private static void DrawId(string label, string id)
    {
        using (new EditorGUILayout.HorizontalScope())
        {
            EditorGUILayout.PrefixLabel(label);
            EditorGUILayout.SelectableLabel(id, GUILayout.Height(EditorGUIUtility.singleLineHeight));
        }
    }

    private static string Describe(ReportAdminTasks.Account account)
    {
        SanctionState state = account.Sanction;
        string text = "제재 없음";
        if (state.Level >= 0)
        {
            DateTimeOffset now = DateTimeOffset.UtcNow;
            bool active = state.IsOnlineBanned(now) || state.IsRoomBanned(now);
            text = $"{state.Level}단계 ({account.Reason})"
                + (active ? $", {state.Until.Value.ToLocalTime():MM/dd HH:mm}까지 제한 중" : ", 지금은 제한 없음");
        }
        return account.BanText.Length > 0 ? $"{text}, {account.BanText}" : text;
    }

    // 확인을 받고 실행한 뒤 계정 상태를 다시 읽는다
    private void Act(Report report, string what, Func<Task> action, bool markHandled)
    {
        string who = account.DisplayName.Length > 0 ? account.DisplayName : report.ReporteeId;
        Later(() =>
        {
            if (!EditorUtility.DisplayDialog("신고 대처", $"{who} ({report.ReporteeId})\n\n{what}\n\n실행할까요?", "실행", "취소")) return;

            Run(async () =>
            {
                await action();
                if (markHandled) SetHandled(report, true);
                status = $"{who}: {what} 완료";
                if (selected == report) LoadAccount(report);
            });
        });
    }

    private void SetHandled(Report report, bool done)
    {
        if (done) handled.Add(report.Key);
        else handled.Remove(report.Key);
        ReportAdminTasks.SaveHandled(handled);
    }
}