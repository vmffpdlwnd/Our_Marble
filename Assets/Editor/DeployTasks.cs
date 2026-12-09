using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using Fusion.Photon.Realtime;
using Photon.Realtime;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;
using Debug = UnityEngine.Debug;

/// <summary>
/// 배포 창(DeployWindow)이 하는 일: 빌드 전 확인, 웹과 Windows 빌드, butler로 itch.io에 올리기.
///
/// 창(화면)과 나눈 이유: 올리기는 몇 분씩 걸려서 창을 닫아도 계속돼야 한다.
/// 그래서 올리기 진행과 기록(Log)은 창이 아니라 여기(static)에 두고, 창은 보여 주기만 한다.
/// (스크립트를 고쳐 Unity가 다시 컴파일하면 기록은 사라진다. 올리는 중이면 butler는 혼자 끝까지 간다)
///
/// 로그인 키는 butler가 PC에 보관하므로 코드와 저장소에는 두지 않는다. (`butler login`을 PC마다 한 번)
/// </summary>
public static class DeployTasks
{
    // itch.io 프로젝트와 채널. butler는 폴더를 그대로 올리므로 zip은 만들지 않는다.
    public const string ItchGame = "vmffpdlwnd35/our-marble";
    public const string WebChannel = "html5";
    public const string WindowsChannel = "windows";

    // PATH에서 butler를 못 찾을 때 창에서 고른 위치. PC마다 다르므로 프로젝트가 아니라 EditorPrefs에 둔다.
    private const string ButlerPathKey = "OurMarble.Deploy.ButlerPath";

    // 빌드에 함께 생기지만 플레이어에게는 필요 없는 폴더 (Burst 디버그 정보, IL2CPP 백업). 지금은 안 생기지만 설정이 바뀌어도 올라가지 않게 미리 뺀다.
    private static readonly string[] IgnorePatterns = { "*_DoNotShip", "*_ButDontShipItWithYourGame" };

    public enum Target { Web, Windows }

    // ───────────── 기록 ─────────────

    public static readonly List<string> Log = new List<string>();
    public static event Action Changed;

    public static void AddLog(string line)
    {
        Log.Add($"[{DateTime.Now:HH:mm:ss}] {line}");
        if (Log.Count > 500) Log.RemoveRange(0, Log.Count - 500);
        Changed?.Invoke();
    }

    // ───────────── 경로와 버전 ─────────────

    public static string ProjectRoot => Directory.GetParent(Application.dataPath).FullName;

    // 빌드 결과는 Builds/v{버전}/Web, Builds/v{버전}/Windows (Builds/는 .gitignore에 있다)
    public static string OutputDir(Target target, string version) =>
        Path.Combine(ProjectRoot, "Builds", "v" + version, target == Target.Web ? "Web" : "Windows");

    public static string ChannelOf(Target target) => target == Target.Web ? WebChannel : WindowsChannel;

    // 버전은 숫자와 점만 (예: 1.3.3). itch.io에 보이는 버전과 폴더 이름에 그대로 쓰기 때문이다.
    public static bool IsValidVersion(string version) =>
        !string.IsNullOrEmpty(version) && System.Text.RegularExpressions.Regex.IsMatch(version, @"^\d+(\.\d+){1,3}$");

    // 마지막 자리를 하나 올린다 (1.3.2 → 1.3.3). 형식이 틀리면 그대로 돌려준다.
    public static string BumpPatch(string version)
    {
        if (!IsValidVersion(version)) return version;
        string[] parts = version.Split('.');
        parts[parts.Length - 1] = (int.Parse(parts[parts.Length - 1]) + 1).ToString();
        return string.Join(".", parts);
    }

    // ───────────── 빌드 전 확인 ─────────────

    // PhotonAppSettings.asset은 저장소에 없어서(.gitignore), 새 PC에서 AppId를 넣지 않고 빌드하면 온라인이 안 되는 빌드가 올라간다.
    public static bool HasAppId =>
        PhotonAppSettings.TryGetGlobal(out PhotonAppSettings global) && !string.IsNullOrEmpty(global.AppSettings.AppIdFusion);

    public static string[] EnabledScenes()
    {
        var scenes = new List<string>();
        foreach (EditorBuildSettingsScene scene in EditorBuildSettings.scenes)
            if (scene.enabled) scenes.Add(scene.path);
        return scenes.ToArray();
    }

    /// <summary>
    /// 빌드해도 되는지 확인한다. 막을 것은 막고, 물을 것은 묻는다. false면 빌드하지 않는다.
    /// </summary>
    public static bool ConfirmBeforeBuild(bool includesWeb)
    {
        if (!HasAppId)
        {
            EditorUtility.DisplayDialog("배포",
                "Photon AppId가 비어 있어서 빌드하지 않아요.\n\n" +
                "이대로 올리면 온라인이 안 되는 빌드가 됩니다. Fusion Hub(Tools > Fusion > Realtime Settings)에서 AppId를 넣어 주세요.",
                "확인");
            return false;
        }

        if (EnabledScenes().Length == 0)
        {
            EditorUtility.DisplayDialog("배포", "Build Settings에 켜진 씬이 없어서 빌드하지 않아요.", "확인");
            return false;
        }

        // 개발 빌드면 F1, F2 개발용 창과 상태 비교 로그가 배포판에 들어간다.
        if (EditorUserBuildSettings.development)
        {
            int choice = EditorUtility.DisplayDialogComplex("배포",
                "Development Build가 켜져 있어요.\n개발용 창(F1, F2)이 배포판에 들어갑니다.",
                "끄고 빌드", "취소", "그대로 빌드");
            if (choice == 1) return false;
            if (choice == 0) EditorUserBuildSettings.development = false;
        }

        if (includesWeb) ApplyWebSettings();
        return true;
    }

    /// <summary>
    /// 웹 빌드 설정을 맞춘다.
    /// Name Files As Hashes: 빌드마다 파일 이름이 달라져서 브라우저가 옛 파일(캐시)을 쓰지 않는다.
    /// 압축 끄기(Disabled): itch.io가 압축된 파일을 제대로 내려주지 않아서 지금처럼 끈 상태로 둔다.
    /// 바꾼 값은 ProjectSettings에 저장되므로 커밋에 같이 넣는다.
    /// </summary>
    private static void ApplyWebSettings()
    {
        bool changed = false;
        if (!PlayerSettings.WebGL.nameFilesAsHashes)
        {
            PlayerSettings.WebGL.nameFilesAsHashes = true;
            AddLog("Name Files As Hashes를 켰어요. (ProjectSettings.asset을 커밋해 주세요)");
            changed = true;
        }
        if (PlayerSettings.WebGL.compressionFormat != WebGLCompressionFormat.Disabled)
        {
            PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Disabled;
            AddLog("웹 압축 방식을 Disabled로 바꿨어요. (ProjectSettings.asset을 커밋해 주세요)");
            changed = true;
        }
        if (changed) AssetDatabase.SaveAssets();
    }

    // ───────────── 빌드 ─────────────

    /// <summary>
    /// 지금 열려 있는 빌드 대상을 마지막에 빌드하도록 순서를 정한다.
    /// 빌드 대상이 바뀌면 Unity가 에셋을 다시 읽어서 오래 걸리므로, 끝났을 때 원래 대상으로 돌아와 있게 한다.
    /// </summary>
    public static List<Target> OrderTargets(bool web, bool windows)
    {
        var order = new List<Target>();
        bool webActive = EditorUserBuildSettings.activeBuildTarget == BuildTarget.WebGL;
        if (webActive)
        {
            if (windows) order.Add(Target.Windows);
            if (web) order.Add(Target.Web);
        }
        else
        {
            if (web) order.Add(Target.Web);
            if (windows) order.Add(Target.Windows);
        }
        return order;
    }

    /// <summary>
    /// 한 대상을 빌드한다. 옛 파일이 섞여 올라가지 않게 결과 폴더를 비우고 시작한다.
    /// </summary>
    public static bool Build(Target target, string version)
    {
        string dir = OutputDir(target, version);
        if (Directory.Exists(dir)) FileUtil.DeleteFileOrDirectory(dir);
        Directory.CreateDirectory(dir);

        var options = new BuildPlayerOptions
        {
            scenes = EnabledScenes(),
            target = target == Target.Web ? BuildTarget.WebGL : BuildTarget.StandaloneWindows64,
            // 웹은 폴더, Windows는 exe 파일 경로를 받는다. (exe 옆에 _Data 폴더가 생긴다)
            locationPathName = target == Target.Web ? dir : Path.Combine(dir, PlayerSettings.productName + ".exe"),
            options = EditorUserBuildSettings.development ? BuildOptions.Development : BuildOptions.None,
        };

        AddLog($"{Name(target)} 빌드 시작 (v{version})");
        BuildReport report = BuildPipeline.BuildPlayer(options);
        BuildSummary summary = report.summary;

        if (summary.result != BuildResult.Succeeded)
        {
            AddLog($"{Name(target)} 빌드 실패: {summary.result}, 오류 {summary.totalErrors}개. Console을 확인해 주세요.");
            return false;
        }

        AddLog($"{Name(target)} 빌드 완료: {summary.totalSize / (1024f * 1024f):0.0}MB, {summary.totalTime.TotalSeconds:0}초 → {dir}");
        return true;
    }

    public static string Name(Target target) => target == Target.Web ? "웹" : "Windows";

    // ───────────── butler ─────────────

    public static string SavedButlerPath
    {
        get => EditorPrefs.GetString(ButlerPathKey, "");
        set
        {
            if (string.IsNullOrEmpty(value)) EditorPrefs.DeleteKey(ButlerPathKey);
            else EditorPrefs.SetString(ButlerPathKey, value);
        }
    }

    /// <summary>
    /// butler 위치. 창에서 고른 곳이 먼저이고, 없으면 PATH에서 찾는다. 못 찾으면 null.
    /// </summary>
    public static string FindButler()
    {
        string saved = SavedButlerPath;
        if (!string.IsNullOrEmpty(saved) && File.Exists(saved)) return saved;

        string exe = Application.platform == RuntimePlatform.WindowsEditor ? "butler.exe" : "butler";
        string path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (string folder in path.Split(Path.PathSeparator))
        {
            if (string.IsNullOrWhiteSpace(folder)) continue;
            try
            {
                string candidate = Path.Combine(folder.Trim().Trim('"'), exe);
                if (File.Exists(candidate)) return candidate;
            }
            catch (ArgumentException)
            {
                // PATH에 잘못된 글자가 든 항목이 있으면 건너뛴다
            }
        }
        return null;
    }

    /// <summary>
    /// butler 로그인 여부. 로그인하지 않은 채로 올리면 butler가 브라우저 로그인을 기다리며 멈추므로, 미리 열쇠 파일이 있는지 본다.
    /// (CI처럼 BUTLER_API_KEY 환경 변수를 쓰는 경우도 로그인으로 본다)
    /// </summary>
    public static bool IsButlerLoggedIn()
    {
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("BUTLER_API_KEY"))) return true;
        return File.Exists(ButlerCredsPath());
    }

    // butler가 로그인 열쇠를 두는 곳 (itch.io butler 문서 "login")
    public static string ButlerCredsPath()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        switch (Application.platform)
        {
            case RuntimePlatform.OSXEditor:
                return Path.Combine(home, "Library", "Application Support", "itch", "butler_creds");
            default:
                // Windows: %USERPROFILE%\.config\itch\butler_creds, Linux: ~/.config/itch/butler_creds
                return Path.Combine(home, ".config", "itch", "butler_creds");
        }
    }

    /// <summary>
    /// 올릴 수 없는 이유. 올릴 수 있으면 null.
    /// </summary>
    public static string ButlerProblem()
    {
        if (FindButler() == null)
            return "butler를 찾지 못했어요. itch.io에서 butler를 설치하고 PATH에 넣거나, 배포 창의 \"찾기\"로 butler 위치를 골라 주세요.";
        if (!IsButlerLoggedIn())
            return "butler에 로그인하지 않았어요. 명령 프롬프트에서 `butler login`을 한 번 해 주세요.";
        return null;
    }

    // ───────────── 올리기 (차례대로, 창을 닫아도 계속) ─────────────

    private static readonly Queue<(Target target, string version)> pushQueue = new Queue<(Target, string)>();
    private static readonly ConcurrentQueue<string> pushOutput = new ConcurrentQueue<string>();
    private static Process pushProcess;
    private static Target pushTarget;

    public static bool IsPushing => pushProcess != null || pushQueue.Count > 0;

    /// <summary>
    /// 빌드가 끝난 대상들을 차례로 올린다. 한 번에 하나씩 올려서 기록이 섞이지 않게 한다.
    /// </summary>
    public static void StartPush(IEnumerable<Target> targets, string version)
    {
        foreach (Target target in targets) pushQueue.Enqueue((target, version));
        EditorApplication.update -= TickPush;
        EditorApplication.update += TickPush;
        StartNextPush();
    }

    private static void StartNextPush()
    {
        if (pushQueue.Count == 0)
        {
            EditorApplication.update -= TickPush;
            AddLog("올리기를 모두 마쳤어요. itch.io에서 처리(processing)가 끝나면 페이지에 반영됩니다.");
            return;
        }

        (Target target, string version) = pushQueue.Dequeue();
        string butler = FindButler();
        string dir = OutputDir(target, version);

        var args = new StringBuilder();
        args.Append($"push \"{dir}\" {ItchGame}:{ChannelOf(target)} --userversion {version}");
        foreach (string pattern in IgnorePatterns) args.Append($" --ignore \"{pattern}\"");

        var info = new ProcessStartInfo(butler, args.ToString())
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        try
        {
            pushTarget = target;
            pushProcess = new Process { StartInfo = info, EnableRaisingEvents = true };
            // butler는 다른 스레드에서 글을 내보낸다. Unity API는 메인 스레드에서만 써야 해서 줄에 모았다가 TickPush에서 옮긴다.
            pushProcess.OutputDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) pushOutput.Enqueue(e.Data); };
            pushProcess.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) pushOutput.Enqueue(e.Data); };
            pushProcess.Start();
            pushProcess.BeginOutputReadLine();
            pushProcess.BeginErrorReadLine();
            AddLog($"{Name(target)} 올리기 시작 → {ItchGame}:{ChannelOf(target)} (v{version})");
        }
        catch (Exception e)
        {
            AddLog($"butler를 실행하지 못했어요: {e.Message}");
            pushProcess = null;
            pushQueue.Clear();
            EditorApplication.update -= TickPush;
        }
    }

    private static void TickPush()
    {
        while (pushOutput.TryDequeue(out string line)) AddLog("  butler: " + line.Trim());

        if (pushProcess == null || !pushProcess.HasExited) return;

        // 남은 출력을 마저 받는다
        pushProcess.WaitForExit();
        while (pushOutput.TryDequeue(out string line)) AddLog("  butler: " + line.Trim());

        int exitCode = pushProcess.ExitCode;
        pushProcess.Dispose();
        pushProcess = null;

        if (exitCode != 0)
        {
            AddLog($"{Name(pushTarget)} 올리기 실패 (butler 종료 코드 {exitCode}). 남은 올리기는 하지 않아요.");
            pushQueue.Clear();
            EditorApplication.update -= TickPush;
            Debug.LogError($"[배포] {Name(pushTarget)} 올리기 실패 (butler 종료 코드 {exitCode})");
            return;
        }

        AddLog($"{Name(pushTarget)} 올리기 완료");
        StartNextPush();
    }
}