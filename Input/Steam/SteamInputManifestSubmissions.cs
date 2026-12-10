using HarmonyLib;
using Steamworks;

namespace JmcModLib.Input;

/// <summary>
/// 观察游戏内托管 Steam Input 清单提交。只合并可证明是追加的动作，提交结果以 Steam 为准。
/// </summary>
[HarmonyPatch(typeof(SteamInput), nameof(SteamInput.SetInputActionManifestFilePath))]
internal static class SteamInputManifestSubmissions
{
    private static readonly object Gate = new();
    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private static readonly Dictionary<string, SteamInputManifestDelta> ActiveSources = new(PathComparer);
    private static string? jmlBasePath;
    private static string? exclusiveSource;
    private static volatile bool jmlActive;
    private static int revision;

    // JML 自己提交的参数已经合并好，外部提交则始终经过相同的 Steamworks.NET 入口。
    [ThreadStatic] private static JmlCall? currentJmlCall;

    private sealed class JmlCall(string path)
    {
        internal string Path { get; } = path;
        internal bool Accepted { get; set; }
    }

    internal static bool JmlActive => jmlActive;
    internal static int Revision => Volatile.Read(ref revision);

    internal static bool InstallJml(string basePath)
    {
        lock (Gate)
        {
            jmlBasePath = basePath;
            if (exclusiveSource != null)
            {
                ModLogger.Warn($"已生效的外部 Steam Input 清单无法安全合并，本次保留其配置：{exclusiveSource}");
                return false;
            }

            string path = BuildCombinedPath(ActiveSources.Values);
            var call = new JmlCall(path);
            currentJmlCall = call;
            try
            {
                if (!SteamInput.SetInputActionManifestFilePath(path) || !call.Accepted)
                {
                    ModLogger.Warn($"未确认 Steam 接受 JML 动作清单：{path}");
                    return false;
                }

                SetJmlActive(true);
                ModLogger.Info($"JML Steam Input 动作清单已安装：{path}");
                return true;
            }
            finally
            {
                currentJmlCall = null;
            }
        }
    }

    private sealed class Submission(string? sourcePath)
    {
        internal string SourcePath { get; set; } = sourcePath ?? string.Empty;
        internal string? ExpectedPath { get; set; } = sourcePath;
        internal bool RestoresOriginal { get; set; }
        internal SteamInputManifestDelta? Delta { get; set; }
        internal bool IncludesJml { get; set; }
        internal bool LockHeld { get; set; }
    }

    [HarmonyPrefix, HarmonyPriority(Priority.Last)]
    private static void Prefix(ref string __0, out Submission? __state)
    {
        __state = null;
        if (currentJmlCall != null)
        {
            return;
        }

        var submission = new Submission(__0);
        __state = submission;
        Monitor.Enter(Gate);
        submission.LockHeld = true;
        try
        {
            // 在调用时取快照。外部 MOD 可在下次提交前重写同一路径的文件。
            if (string.IsNullOrEmpty(__0) || !Path.IsPathFullyQualified(__0)
                || !JmcSteamInputManifestInstaller.TryFindOriginalManifest(out string original))
            {
                throw new InvalidDataException("无法确定 Steam Input 清单的绝对路径或原版布局。");
            }

            submission.SourcePath = Path.GetFullPath(__0);
            submission.RestoresOriginal = PathComparer.Equals(submission.SourcePath, Path.GetFullPath(original));
            if (submission.RestoresOriginal)
            {
                return;
            }

            submission.Delta = ReadExternalDelta(original, submission.SourcePath);
            if (jmlBasePath == null)
            {
                return;
            }

            var otherSources = ActiveSources
                .Where(entry => !PathComparer.Equals(entry.Key, submission.SourcePath))
                .Select(entry => entry.Value);
            __0 = BuildCombinedPath(otherSources.Append(submission.Delta));
            submission.ExpectedPath = __0;
            submission.IncludesJml = true;
        }
        catch (Exception ex)
        {
            // 保持调用方的原参数，尤其不能用原版布局盖掉调用方主动修改过的绑定。
            ModLogger.Debug($"外部 Steam Input 清单按原路径提交：{submission.SourcePath}。{ex.Message}");
        }
    }

    [HarmonyFinalizer, HarmonyPriority(Priority.Last)]
    private static void Finalizer(string __0, Submission? __state, bool __result, Exception? __exception, bool __runOriginal)
    {
        bool accepted = __runOriginal && __exception == null && __result;
        if (__state is not { LockHeld: true })
        {
            if (accepted && currentJmlCall is { } call)
            {
                call.Accepted = PathComparer.Equals(call.Path, __0);
                if (!call.Accepted)
                {
                    AcceptUnknownPath(__0);
                }
            }
            return;
        }

        try
        {
            if (!accepted)
            {
                return;
            }

            if (!PathComparer.Equals(__state.ExpectedPath, __0))
            {
                // 其他 Harmony 补丁最终使用了不同路径。只能确认其提交成功。
                AcceptUnknownPath(__0);
                return;
            }

            if (__state.RestoresOriginal || __state.Delta == null || (!__state.IncludesJml && jmlBasePath != null))
            {
                ActiveSources.Clear();
            }

            // 第一次安装 JML 以前可能已有多个库提交过动作；同一来源重提时只保留最新快照。
            if (__state.Delta is { } delta && (delta.Buttons.Count > 0 || delta.Localization.Count > 0))
            {
                ActiveSources[__state.SourcePath] = delta;
            }
            else if (__state.Delta != null)
            {
                ActiveSources.Remove(__state.SourcePath);
            }

            exclusiveSource = __state.Delta == null && !__state.RestoresOriginal ? __state.SourcePath : null;
            if (jmlActive && !__state.IncludesJml)
            {
                ModLogger.Warn($"已保留调用方的 Steam Input 清单，暂停 JML 手柄动作：{__state.SourcePath}");
            }
            SetJmlActive(__state.IncludesJml);
            if (__state.IncludesJml)
            {
                ModLogger.Info($"Steam 已接收包含 JML 与外部动作的清单：{__state.SourcePath}");
            }
        }
        finally
        {
            __state.LockHeld = false;
            Monitor.Exit(Gate);
        }
    }

    private static void AcceptUnknownPath(string path)
    {
        ActiveSources.Clear();
        exclusiveSource = path ?? string.Empty;
        SetJmlActive(false);
    }

    private static SteamInputManifestDelta ReadExternalDelta(string original, string path)
    {
        string originalText = File.ReadAllText(original);
        var delta = SteamInputManifestMerger.ExtractDelta(originalText, File.ReadAllText(path));
        SteamInputConfigurationProvider.VerifyExternalLayouts(original, path,
            SteamInputManifestMerger.GetBundledConfigurations(originalText), delta);
        return delta;
    }

    private static string BuildCombinedPath(IEnumerable<SteamInputManifestDelta> deltas) =>
        JmcSteamInputManifestInstaller.WithExternalActions(jmlBasePath!, SteamInputManifestMerger.Combine(deltas));

    private static void SetJmlActive(bool active)
    {
        if (active || jmlActive)
        {
            Interlocked.Increment(ref revision);
        }
        jmlActive = active;
    }
}
