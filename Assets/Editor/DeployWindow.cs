using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 배포 창 (메뉴 Tools > 배포).
/// 버튼 하나로 웹(WebGL)과 Windows를 차례로 빌드하고, butler로 itch.io 두 채널(html5, windows)에 올린다.
/// 대상마다 활성 플랫폼을 바꾸고 다시 컴파일이 끝난 뒤 빌드한다(DeployTasks "빌드 차례").
///
/// 예전에는 버전 올리기, 웹 빌드, Windows 빌드, zip 묶기, itch.io에 두 번 올리기를 손으로 해서 빠뜨리거나 틀리기 쉬웠다.
/// 게임 코드는 바꾸지 않는 도구이고, 실제 일(확인, 빌드, 올리기)은 DeployTasks가 한다. 이 창은 보여 주고 누르는 곳이다.
///
/// 처음 한 번 PC마다: butler 설치, `butler login`. itch.io 웹 채널에는 첫 업로드 뒤 "브라우저에서 실행"을 한 번 체크한다.
/// </summary>
public class DeployWindow : EditorWindow
{
    private string versionInput;
    private bool buildOnly;
    private Vector2 logScroll;

    [MenuItem("Tools/배포")]
    private static void Open()
    {
        GetWindow<DeployWindow>("배포").minSize = new Vector2(420, 480);
    }

    private void OnEnable()
    {
        versionInput = PlayerSettings.bundleVersion;
        DeployTasks.Changed += OnLogChanged;
    }

    private void OnDisable()
    {
        DeployTasks.Changed -= OnLogChanged;
    }

    private void OnLogChanged()
    {
        logScroll.y = float.MaxValue; // 새 기록이 보이게 맨 아래로
        Repaint();
    }

    // 빌드하거나 올리는 동안에는 상태가 계속 바뀌므로 자주 다시 그린다
    private void OnInspectorUpdate()
    {
        if (DeployTasks.IsPushing || DeployTasks.IsBuilding) Repaint();
    }

    private void OnGUI()
    {
        bool busy = DeployTasks.IsPushing || DeployTasks.IsBuilding;

        DrawVersion(busy);
        EditorGUILayout.Space();
        DrawChecks();
        EditorGUILayout.Space();
        DrawButler(busy);
        EditorGUILayout.Space();
        DrawBuildButtons(busy);
        EditorGUILayout.Space();
        DrawLog();
    }

    // ───────────── 버전 ─────────────

    private void DrawVersion(bool busy)
    {
        EditorGUILayout.LabelField("버전", EditorStyles.boldLabel);

        using (new EditorGUI.DisabledScope(busy))
        using (new EditorGUILayout.HorizontalScope())
        {
            versionInput = EditorGUILayout.TextField("Version", versionInput);
            if (GUILayout.Button("+1", GUILayout.Width(36))) versionInput = DeployTasks.BumpPatch(versionInput);
            using (new EditorGUI.DisabledScope(versionInput == PlayerSettings.bundleVersion))
            {
                if (GUILayout.Button("적용", GUILayout.Width(48))) ApplyVersion();
            }
        }

        if (!DeployTasks.IsValidVersion(versionInput))
            EditorGUILayout.HelpBox("버전은 숫자와 점으로 적어 주세요. (예: 1.3.3)", MessageType.Warning);
        else if (versionInput != PlayerSettings.bundleVersion)
            EditorGUILayout.HelpBox($"아직 적용하지 않았어요. 지금 Player Settings의 Version은 {PlayerSettings.bundleVersion}입니다.", MessageType.Info);

        // 네트워크 버전은 코드에 있어서 여기서 바꾸지 않는다. 올릴지는 방을 다루는 방식이 바뀌었는지 보고 사람이 정한다.
        EditorGUILayout.LabelField("네트워크 버전", PhotonConnection.NetworkVersion + "  (PhotonConnection.NetworkVersion, 코드에서만 바꿈)");
        EditorGUILayout.HelpBox(
            "네트워크 버전을 올린 배포라면, 새 빌드를 올린 뒤 PlayFab Title Data의 Maintenance에서 minNetworkVersion도 바꿔 주세요.",
            MessageType.None);
    }

    private void ApplyVersion()
    {
        if (!DeployTasks.IsValidVersion(versionInput)) return;
        PlayerSettings.bundleVersion = versionInput;
        AssetDatabase.SaveAssets();
        DeployTasks.AddLog($"Version을 {versionInput}(으)로 바꿨어요. (ProjectSettings.asset을 커밋해 주세요)");
        GUI.FocusControl(null);
    }

    // ───────────── 빌드 전 상태 ─────────────

    private void DrawChecks()
    {
        EditorGUILayout.LabelField("빌드 전 확인", EditorStyles.boldLabel);
        UnityEditor.Build.Profile.BuildProfile profile = UnityEditor.Build.Profile.BuildProfile.GetActiveBuildProfile();
        Row("활성 플랫폼", profile == null, EditorUserBuildSettings.activeBuildTarget.ToString(),
            $"빌드 프로필 \"{(profile != null ? profile.name : "")}\" (위쪽 플랫폼으로 바꿔 주세요)");
        Row("Photon AppId", DeployTasks.HasAppId, "있음", "비어 있음 (빌드하지 않아요)");
        Row("Development Build", !EditorUserBuildSettings.development, "꺼짐", "켜짐 (빌드할 때 물어봐요)");
        // Unity 6은 Development Build 값이 플랫폼마다 따로다. 여기 보이는 것은 지금 플랫폼의 값이고, 빌드할 때 정한 값을 모든 대상에 쓴다.
        Row("Name Files As Hashes", PlayerSettings.WebGL.nameFilesAsHashes, "켜짐", "꺼짐 (웹 빌드할 때 켜요)");
        Row("웹 압축", PlayerSettings.WebGL.compressionFormat == WebGLCompressionFormat.Brotli, "Brotli", "Brotli가 아님 (웹 빌드할 때 바꿔요)");
        Row("웹 코드 크기", PlayerSettings.GetIl2CppCodeGeneration(UnityEditor.Build.NamedBuildTarget.WebGL) == UnityEditor.Build.Il2CppCodeGeneration.OptimizeSize,
            "용량 우선", "속도 우선 (웹 빌드할 때 바꿔요)");
        Row("켜진 씬", DeployTasks.EnabledScenes().Length > 0, DeployTasks.EnabledScenes().Length + "개", "없음 (빌드하지 않아요)");
    }

    private static void Row(string label, bool ok, string okText, string badText)
    {
        var style = new GUIStyle(EditorStyles.label) { normal = { textColor = ok ? EditorStyles.label.normal.textColor : new Color(0.9f, 0.4f, 0.3f) } };
        EditorGUILayout.LabelField(label, (ok ? "✓ " : "✗ ") + (ok ? okText : badText), style);
    }

    // ───────────── butler ─────────────

    private void DrawButler(bool busy)
    {
        EditorGUILayout.LabelField("butler (itch.io 업로드)", EditorStyles.boldLabel);

        string butler = DeployTasks.FindButler();
        Row("위치", butler != null, butler ?? "", "찾지 못함");
        Row("로그인", DeployTasks.IsButlerLoggedIn(), "됨", "안 됨 (명령 프롬프트에서 butler login)");

        using (new EditorGUI.DisabledScope(busy))
        using (new EditorGUILayout.HorizontalScope())
        {
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("찾기...", GUILayout.Width(70)))
            {
                string picked = EditorUtility.OpenFilePanel("butler 위치", "", Application.platform == RuntimePlatform.WindowsEditor ? "exe" : "");
                if (!string.IsNullOrEmpty(picked)) DeployTasks.SavedButlerPath = picked;
            }
            using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(DeployTasks.SavedButlerPath)))
            {
                if (GUILayout.Button("고른 위치 지우기", GUILayout.Width(110))) DeployTasks.SavedButlerPath = "";
            }
        }

        EditorGUILayout.LabelField("올리는 곳",
            $"{DeployTasks.ItchGame} : {DeployTasks.WebChannel}(웹), {DeployTasks.WindowsChannel}(Windows)", EditorStyles.miniLabel);
    }

    // ───────────── 빌드 버튼 ─────────────

    private void DrawBuildButtons(bool busy)
    {
        EditorGUILayout.LabelField("빌드", EditorStyles.boldLabel);
        buildOnly = EditorGUILayout.ToggleLeft("빌드만 하고 올리지 않기 (확인용 빌드)", buildOnly);

        using (new EditorGUI.DisabledScope(busy || !DeployTasks.IsValidVersion(versionInput)))
        {
            string verb = buildOnly ? "빌드" : "빌드하고 올리기";
            if (GUILayout.Button($"웹 + Windows {verb}", GUILayout.Height(32))) Run(true, true);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button($"웹만 {verb}")) Run(true, false);
                if (GUILayout.Button($"Windows만 {verb}")) Run(false, true);
            }
        }

        if (DeployTasks.IsBuilding)
        {
            EditorGUILayout.HelpBox("빌드하는 중이에요. 플랫폼을 바꾸면 Unity가 다시 컴파일한 뒤 이어서 빌드해요. 그동안 다른 작업은 하지 말아 주세요.", MessageType.Info);
            if (GUILayout.Button("빌드 멈추기 (남은 대상은 빌드하지 않음)")) DeployTasks.CancelBuild();
        }
        else if (DeployTasks.IsPushing)
        {
            EditorGUILayout.HelpBox("itch.io에 올리는 중이에요. 창을 닫아도 계속 올라갑니다.", MessageType.Info);
        }

        using (new EditorGUILayout.HorizontalScope())
        {
            GUILayout.FlexibleSpace();
            string folder = Path.Combine(DeployTasks.ProjectRoot, "Builds", "v" + PlayerSettings.bundleVersion);
            using (new EditorGUI.DisabledScope(!Directory.Exists(folder)))
            {
                if (GUILayout.Button("빌드 폴더 열기", GUILayout.Width(110))) EditorUtility.RevealInFinder(folder);
            }
        }
    }

    private void Run(bool web, bool windows)
    {
        // 입력만 하고 적용하지 않은 버전으로 빌드하면 폴더 이름과 게임 안 버전이 달라진다
        if (versionInput != PlayerSettings.bundleVersion)
        {
            int choice = EditorUtility.DisplayDialogComplex("배포",
                $"입력한 버전 {versionInput}을(를) 아직 적용하지 않았어요. (지금 {PlayerSettings.bundleVersion})",
                "적용하고 빌드", "취소", "지금 버전으로 빌드");
            if (choice == 1) return;
            if (choice == 0) ApplyVersion();
            else versionInput = PlayerSettings.bundleVersion;
        }

        bool upload = !buildOnly;
        // 빌드는 OnGUI 안에서 바로 하면 화면 그리기가 꼬이므로(레이아웃 오류) 이번 그리기가 끝난 뒤에 한다.
        EditorApplication.delayCall += () => RunNow(web, windows, upload);
        GUIUtility.ExitGUI();
    }

    private static void RunNow(bool web, bool windows, bool upload)
    {
        if (!DeployTasks.ConfirmBeforeBuild(web, out bool development)) return;

        string version = PlayerSettings.bundleVersion;
        List<DeployTasks.Target> order = DeployTasks.OrderTargets(web, windows);

        // butler 문제는 빌드 전에 알려 두되, 빌드는 한다 (확인용으로 쓸 수 있게). 올리기 전에 멈춘다.
        string butlerProblem = upload ? DeployTasks.ButlerProblem() : null;
        if (butlerProblem != null)
        {
            bool go = EditorUtility.DisplayDialog("배포",
                butlerProblem + "\n\n빌드만 하고 올리기 전에 멈출까요?", "빌드만 하기", "취소");
            if (!go) return;
        }

        // 플랫폼 전환과 다시 컴파일을 건너 이어 가야 해서, 빌드는 DeployTasks가 차례대로 한다 (실패하면 아무것도 올리지 않는다)
        DeployTasks.StartBuild(order, version, upload, development, butlerProblem);
    }

    // ───────────── 기록 ─────────────

    private void DrawLog()
    {
        using (new EditorGUILayout.HorizontalScope())
        {
            EditorGUILayout.LabelField("기록", EditorStyles.boldLabel);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("지우기", GUILayout.Width(60))) DeployTasks.ClearLog();
        }

        logScroll = EditorGUILayout.BeginScrollView(logScroll, GUILayout.ExpandHeight(true));
        foreach (string line in DeployTasks.Log)
            EditorGUILayout.SelectableLabel(line, EditorStyles.miniLabel, GUILayout.Height(EditorGUIUtility.singleLineHeight));
        EditorGUILayout.EndScrollView();
    }
}