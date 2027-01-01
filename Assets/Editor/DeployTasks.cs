using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using Fusion.Photon.Realtime;
using Photon.Realtime;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Profile;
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
///
/// 웹과 Windows를 한 번에 빌드할 때는 대상마다 활성 플랫폼을 바꾸고, 다시 컴파일(도메인 리로드)이 끝난 뒤 빌드한다.
/// BuildPipeline.BuildPlayer는 대상이 달라도 지금 활성 플랫폼의 스크립트 정의(UNITY_WEBGL 등)로 컴파일하기 때문이다.
/// (v1.3.3 배포 때 Windows 상태에서 웹을 빌드해 WebIMEInput의 WebGLInput을 찾지 못하고 실패했다)
/// 리로드하면 static 값이 사라지므로, 남은 빌드(Job)와 기록(Log)은 SessionState에 두고 리로드 뒤 이어 간다.
/// </summary>
[InitializeOnLoad]
public static class DeployTasks
{
    // itch.io 프로젝트와 채널. butler는 폴더를 그대로 올리므로 zip은 만들지 않는다.
    public const string ItchGame = "vmffpdlwnd35/our-dice-trip";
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

    // 플랫폼을 바꾸면 도메인 리로드로 static 값이 사라진다. 기록과 남은 빌드는 에디터를 끌 때까지 남는 SessionState에 둔다.
    private const string LogKey = "OurMarble.Deploy.Log";
    private const string JobKey = "OurMarble.Deploy.Job";

    static DeployTasks()
    {
        string saved = SessionState.GetString(LogKey, "");
        if (saved.Length > 0) Log.AddRange(saved.Split('\n'));

        // 플랫폼 전환 뒤 리로드로 여기 왔으면, 남은 빌드를 이어 간다
        Job job = LoadJob();
        if (job != null)
        {
            job.awaitingReload = false;
            SaveJob(job);
            EditorApplication.delayCall += ContinueJobWhenReady;
        }
    }

    public static void AddLog(string line)
    {
        Log.Add($"[{DateTime.Now:HH:mm:ss}] {line}");
        if (Log.Count > 500) Log.RemoveRange(0, Log.Count - 500);
        SessionState.SetString(LogKey, string.Join("\n", Log));
        Changed?.Invoke();
    }

    public static void ClearLog()
    {
        Log.Clear();
        SessionState.EraseString(LogKey);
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
    public static bool ConfirmBeforeBuild(bool includesWeb, out bool development)
    {
        development = false;

        // 사용자가 만든 빌드 프로필이 활성이면 플랫폼을 바꿀 때 그 설정(개발 빌드 등)이 섞인다. (개발 빌드가 켜진 Windows 프로필이 있었다가 지웠다)
        // 배포는 위쪽 "플랫폼" 프로필로 한다.
        BuildProfile activeProfile = BuildProfile.GetActiveBuildProfile();
        if (activeProfile != null)
        {
            EditorUtility.DisplayDialog("배포",
                $"빌드 프로필 \"{activeProfile.name}\"이(가) 활성화돼 있어서 빌드하지 않아요.\n\n" +
                "File > Build Profiles에서 위쪽 \"플랫폼\"의 Web이나 Windows를 골라 활성화한 뒤 다시 해 주세요.",
                "확인");
            return false;
        }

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
        // Unity 6은 이 값이 플랫폼마다 따로라서, 여기서 정한 값을 모든 대상에 그대로 쓴다(Build의 development).
        if (EditorUserBuildSettings.development)
        {
            int choice = EditorUtility.DisplayDialogComplex("배포",
                "Development Build가 켜져 있어요.\n개발용 창(F1, F2)이 배포판에 들어갑니다.",
                "끄고 빌드", "취소", "그대로 빌드");
            if (choice == 1) return false;
            if (choice == 0) EditorUserBuildSettings.development = false;
            development = choice == 2;
        }

        if (includesWeb) ApplyWebSettings(development);
        return true;
    }

    /// <summary>
    /// 웹 빌드 설정을 맞춘다.
    /// Name Files As Hashes: 빌드마다 파일 이름이 달라져서 브라우저가 옛 파일(캐시)을 쓰지 않는다.
    /// 압축(Brotli): 내려받는 양을 줄인다. itch.io는 확장자가 .br인 파일을 Brotli로 내려준다. (Decompression Fallback은 끈 채로 둔다. 켜면 확장자가 바뀐다)
    /// 코드 크기(IL2CPP Optimize Size, 용량 우선 최적화): 웹에서 두 번째로 큰 파일인 wasm을 줄인다. 보드게임이라 계산 속도보다 받는 크기가 중요하다.
    /// 바꾼 값은 ProjectSettings에 저장되므로 커밋에 같이 넣는다. (코드 최적화 방식만 그 PC의 Library에 저장돼서, 빌드할 때마다 여기서 맞춘다)
    /// </summary>
    private static void ApplyWebSettings(bool development)
    {
        ApplyWebCodeOptimization(development);

        bool changed = false;
        if (PlayerSettings.GetIl2CppCodeGeneration(NamedBuildTarget.WebGL) != Il2CppCodeGeneration.OptimizeSize)
        {
            PlayerSettings.SetIl2CppCodeGeneration(NamedBuildTarget.WebGL, Il2CppCodeGeneration.OptimizeSize);
            AddLog("웹의 IL2CPP 코드 생성을 용량 우선(Optimize Size)으로 바꿨어요. (ProjectSettings.asset을 커밋해 주세요)");
            changed = true;
        }
        if (!PlayerSettings.WebGL.nameFilesAsHashes)
        {
            PlayerSettings.WebGL.nameFilesAsHashes = true;
            AddLog("Name Files As Hashes를 켰어요. (ProjectSettings.asset을 커밋해 주세요)");
            changed = true;
        }
        if (PlayerSettings.WebGL.compressionFormat != WebGLCompressionFormat.Brotli)
        {
            PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Brotli;
            AddLog("웹 압축 방식을 Brotli로 바꿨어요. (ProjectSettings.asset을 커밋해 주세요)");
            changed = true;
        }
        if (changed) AssetDatabase.SaveAssets();
    }

    // 배포 빌드의 코드 최적화 방식. 용량이 가장 작지만 빌드가 오래 걸린다. 너무 오래 걸리면 "DiskSize"로 바꾼다 (조금 커지고 빨라진다)
    private const string WebReleaseCodeOptimization = "DiskSizeLTO";

    /// <summary>
    /// 웹 배포 빌드의 코드 최적화를 용량 우선으로 맞춘다. 개발 빌드는 빨리 만드는 게 중요해서 건드리지 않는다.
    /// 이 설정은 웹 빌드 모듈(UnityEditor.WebGL) 안에만 있다. 바로 쓰면 웹 모듈이 없는 PC에서 컴파일이 안 되므로 이름으로 찾아 쓴다.
    /// </summary>
    private static void ApplyWebCodeOptimization(bool development)
    {
        if (development) return;
        try
        {
            Type settings = Type.GetType("UnityEditor.WebGL.UserBuildSettings, UnityEditor.WebGL.Extensions");
            System.Reflection.PropertyInfo property = settings?.GetProperty("codeOptimization");
            if (property == null)
            {
                AddLog("웹 코드 최적화 설정을 찾지 못해 그대로 빌드해요. Build Profiles > Web의 Code Optimization에서 Disk Size with LTO를 골라 주세요.");
                return;
            }

            object wanted = Enum.Parse(property.PropertyType, WebReleaseCodeOptimization);
            if (Equals(property.GetValue(null), wanted)) return;
            property.SetValue(null, wanted);
            AddLog($"웹 코드 최적화를 {WebReleaseCodeOptimization}로 바꿨어요. 용량이 줄고 빌드는 더 오래 걸려요.");
        }
        catch (Exception e)
        {
            AddLog("웹 코드 최적화를 바꾸지 못해 그대로 빌드해요: " + e.Message);
        }
    }

    // ───────────── 웹 용량 ─────────────

    /// <summary>
    /// 웹 빌드의 용량을 기록에 남긴다. 처음 화면이 뜨기 전에 받는 파일(Build 폴더)과, 필요할 때 받는 파일(StreamingAssets)을 나눠 적는다.
    /// 용량이 갑자기 늘었는지 버전마다 비교하려고 둔다.
    /// </summary>
    private static void LogWebSize(string dir)
    {
        string build = Path.Combine(dir, "Build");
        if (!Directory.Exists(build)) return;

        long first = 0;
        var parts = new List<string>();
        foreach (string file in Directory.GetFiles(build))
        {
            long size = new FileInfo(file).Length;
            first += size;
            // 파일 이름 앞은 내용으로 만든 값이라 알아보기 어렵다. 종류(data.br, wasm.br 등)만 적는다
            string name = Path.GetFileName(file);
            int dot = name.IndexOf('.');
            parts.Add($"{(dot >= 0 ? name.Substring(dot + 1) : name)} {Megabytes(size)}");
        }
        AddLog($"웹 첫 내려받기: {Megabytes(first)} ({string.Join(", ", parts)})");

        long later = FolderSize(Path.Combine(dir, "StreamingAssets"));
        if (later > 0) AddLog($"웹에서 필요할 때 받는 파일(배경음): {Megabytes(later)}");
    }

    private static long FolderSize(string folder)
    {
        if (!Directory.Exists(folder)) return 0;
        long size = 0;
        foreach (string file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories)) size += new FileInfo(file).Length;
        return size;
    }

    private static string Megabytes(long bytes) => $"{bytes / (1024f * 1024f):0.0}MB";

    // ───────────── 빌드 ─────────────

    public static BuildTarget BuildTargetOf(Target target) =>
        target == Target.Web ? BuildTarget.WebGL : BuildTarget.StandaloneWindows64;

    private static BuildTargetGroup GroupOf(Target target) =>
        target == Target.Web ? BuildTargetGroup.WebGL : BuildTargetGroup.Standalone;

    public static bool IsActive(Target target) => EditorUserBuildSettings.activeBuildTarget == BuildTargetOf(target);

    /// <summary>
    /// 지금 활성인 플랫폼을 먼저 빌드하도록 순서를 정한다. 플랫폼 전환은 에셋을 다시 읽고 다시 컴파일해서 몇 분씩 걸리므로,
    /// 둘을 빌드할 때 전환이 한 번만 일어나게 한다. (끝나면 마지막에 빌드한 플랫폼이 활성으로 남는다)
    /// </summary>
    public static List<Target> OrderTargets(bool web, bool windows)
    {
        var order = new List<Target>();
        if (web) order.Add(Target.Web);
        if (windows) order.Add(Target.Windows);
        if (order.Count == 2 && IsActive(Target.Windows)) order.Reverse();
        return order;
    }

    /// <summary>
    /// 한 대상을 빌드한다. 그 대상이 활성 플랫폼일 때만 한다(아니면 스크립트 정의가 틀린 채 컴파일된다).
    /// 옛 파일이 섞여 올라가지 않게 결과 폴더를 비우고 시작한다.
    /// </summary>
    public static bool Build(Target target, string version, bool development)
    {
        if (!IsActive(target))
        {
            AddLog($"{Name(target)} 빌드를 하지 않았어요: 활성 플랫폼이 {EditorUserBuildSettings.activeBuildTarget}이에요.");
            return false;
        }

        string dir = OutputDir(target, version);
        if (Directory.Exists(dir)) FileUtil.DeleteFileOrDirectory(dir);
        Directory.CreateDirectory(dir);

        var options = new BuildPlayerOptions
        {
            scenes = EnabledScenes(),
            target = BuildTargetOf(target),
            targetGroup = GroupOf(target),
            // 웹은 폴더, Windows는 exe 파일 경로를 받는다. (exe 옆에 _Data 폴더가 생긴다)
            locationPathName = target == Target.Web ? dir : Path.Combine(dir, PlayerSettings.productName + ".exe"),
            options = development ? BuildOptions.Development : BuildOptions.None,
        };

        AddLog($"{Name(target)} 빌드 시작 (v{version}{(development ? ", Development" : "")})");
        BuildReport report = BuildPipeline.BuildPlayer(options);
        BuildSummary summary = report.summary;

        if (summary.result != BuildResult.Succeeded)
        {
            AddLog($"{Name(target)} 빌드 실패: {summary.result}, 오류 {summary.totalErrors}개. Console을 확인해 주세요.");
            return false;
        }

        AddLog($"{Name(target)} 빌드 완료: {summary.totalSize / (1024f * 1024f):0.0}MB, {summary.totalTime.TotalSeconds:0}초 → {dir}");
        if (target == Target.Web) LogWebSize(dir);
        return true;
    }

    // ───────────── 빌드 차례 (플랫폼 전환을 건너 이어 하기) ─────────────

    [Serializable]
    private class Job
    {
        public List<int> remaining = new List<int>(); // 남은 대상 (Target)
        public List<int> built = new List<int>();     // 빌드가 끝난 대상
        public string version;
        public bool upload;
        public bool development;
        public string butlerProblem;                  // 비어 있지 않으면 빌드만 하고 올리지 않는다
        public int switchedTo = -1;                   // 마지막으로 전환을 요청한 대상 (같은 대상으로 두 번 실패하면 멈춘다)
        public bool awaitingReload;                   // 전환 뒤 리로드를 기다리는 중
        public long switchedAtTicks;
    }

    // 전환 뒤 이 시간 안에 컴파일이 시작되지 않으면 리로드 없이 이어 간다 (이미 컴파일된 경우)
    private static readonly TimeSpan ReloadWait = TimeSpan.FromSeconds(10);

    public static bool IsBuilding => !string.IsNullOrEmpty(SessionState.GetString(JobKey, ""));

    private static Job LoadJob()
    {
        string json = SessionState.GetString(JobKey, "");
        return string.IsNullOrEmpty(json) ? null : JsonUtility.FromJson<Job>(json);
    }

    private static void SaveJob(Job job) => SessionState.SetString(JobKey, JsonUtility.ToJson(job));

    private static void ClearJob()
    {
        SessionState.EraseString(JobKey);
        EditorApplication.update -= WaitTick;
        Changed?.Invoke();
    }

    /// <summary>
    /// 정한 순서대로 빌드를 시작한다. 플랫폼이 바뀌면 리로드 뒤 이어 가고, 다 끝나면 올린다.
    /// </summary>
    public static void StartBuild(List<Target> order, string version, bool upload, bool development, string butlerProblem)
    {
        var job = new Job { version = version, upload = upload, development = development, butlerProblem = butlerProblem ?? "" };
        foreach (Target target in order) job.remaining.Add((int)target);
        SaveJob(job);
        Changed?.Invoke();
        StepJob();
    }

    /// <summary>
    /// 창의 "빌드 멈추기". 지금 하는 빌드는 끝까지 가지만 다음 대상으로 넘어가지 않는다.
    /// </summary>
    public static void CancelBuild()
    {
        if (!IsBuilding) return;
        ClearJob();
        AddLog("남은 빌드를 멈췄어요.");
    }

    private static void ContinueJobWhenReady()
    {
        EditorApplication.update -= WaitTick;
        EditorApplication.update += WaitTick;
    }

    // 컴파일과 에셋 읽기가 끝날 때까지 기다렸다가 다음 단계를 한다
    private static void WaitTick()
    {
        if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;

        Job job = LoadJob();
        if (job == null)
        {
            EditorApplication.update -= WaitTick;
            return;
        }

        if (job.awaitingReload)
        {
            // 리로드가 오면 이 도메인은 사라지고 static 생성자에서 이어 간다. 오지 않으면 잠깐 기다린 뒤 여기서 이어 간다.
            if (DateTime.UtcNow.Ticks - job.switchedAtTicks < ReloadWait.Ticks) return;
            job.awaitingReload = false;
            SaveJob(job);
        }

        EditorApplication.update -= WaitTick;
        StepJob();
    }

    private static void StepJob()
    {
        Job job = LoadJob();
        if (job == null) return;

        if (job.remaining.Count == 0)
        {
            FinishJob(job);
            return;
        }

        var target = (Target)job.remaining[0];

        if (!IsActive(target))
        {
            if (job.switchedTo == (int)target)
            {
                FailJob($"플랫폼을 {Name(target)}(으)로 바꾸지 못했어요. File > Build Profiles에서 바꾼 뒤 다시 해 주세요.");
                return;
            }

            job.switchedTo = (int)target;
            job.awaitingReload = true;
            job.switchedAtTicks = DateTime.UtcNow.Ticks;
            SaveJob(job);
            AddLog($"플랫폼을 {Name(target)}(으)로 바꿔요. 다시 컴파일이 끝나면 이어서 빌드해요. (몇 분 걸릴 수 있어요)");

            if (!EditorUserBuildSettings.SwitchActiveBuildTarget(GroupOf(target), BuildTargetOf(target)))
            {
                FailJob($"플랫폼을 {Name(target)}(으)로 바꾸지 못했어요. 그 플랫폼의 빌드 지원 모듈이 설치돼 있는지 Unity Hub에서 확인해 주세요.");
                return;
            }

            ContinueJobWhenReady();
            return;
        }

        job.switchedTo = -1;
        SaveJob(job);

        if (!Build(target, job.version, job.development))
        {
            FailJob($"{Name(target)} 빌드가 실패해서 멈췄어요. Console을 확인해 주세요.");
            return;
        }

        job.remaining.RemoveAt(0);
        job.built.Add((int)target);
        SaveJob(job);

        // 다음 대상은 이번 빌드가 끝난 뒤 한 번 쉬고 한다 (빌드 직후 남은 일을 Unity가 먼저 마치게)
        ContinueJobWhenReady();
    }

    // 하나라도 실패하면 아무것도 올리지 않는다 (웹과 Windows 버전이 엇갈리지 않게)
    private static void FailJob(string message)
    {
        ClearJob();
        AddLog(message + " 아무것도 올리지 않았어요.");
        EditorUtility.DisplayDialog("배포", message, "확인");
    }

    private static void FinishJob(Job job)
    {
        ClearJob();
        var built = new List<Target>();
        foreach (int t in job.built) built.Add((Target)t);
        AddLog($"빌드를 모두 마쳤어요. 지금 활성 플랫폼은 {EditorUserBuildSettings.activeBuildTarget}이에요.");

        if (!job.upload)
        {
            AddLog("빌드만 하고 올리지 않았어요.");
            return;
        }

        if (!string.IsNullOrEmpty(job.butlerProblem))
        {
            AddLog("빌드는 끝났고 올리지 않았어요: " + job.butlerProblem);
            return;
        }

        StartPush(built, job.version);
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