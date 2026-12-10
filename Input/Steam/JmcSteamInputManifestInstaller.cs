using OS = Godot.OS;
using MegaCrit.Sts2.Core.ControllerInput;
using MegaCrit.Sts2.Core.Platform.Steam;
using System.Security.Cryptography;
using System.Text;

namespace JmcModLib.Input;

/// <summary>
/// 子 MOD 注册完成后，生成并安装包含其手柄动作的 Steam Input 清单。
/// </summary>
internal static class JmcSteamInputManifestInstaller
{
    private const string OriginalManifestFileName = "game_actions_2868840.vdf";
    private const string GeneratedManifestFileName = "steam_input_manifest.jml.vdf";

    private static readonly IReadOnlyDictionary<string, string> SteamLanguageToJml = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["english"] = "eng",
        ["schinese"] = "zhs",
        ["french"] = "fra",
        ["italian"] = "ita",
        ["german"] = "deu",
        ["spanish"] = "spa",
        ["japanese"] = "jpn",
        ["koreana"] = "kor",
        ["polish"] = "pol",
        ["brazilian"] = "ptb",
        ["russian"] = "rus",
        ["latam"] = "esp",
        ["thai"] = "tha",
        ["turkish"] = "tur"
    };

    private static readonly IReadOnlyDictionary<string, string> SetTitles = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["english"] = "All Controls",
        ["schinese"] = "全部操作",
        ["french"] = "Toutes les commandes",
        ["italian"] = "Tutti i controlli",
        ["german"] = "Alle Steuerungen",
        ["spanish"] = "Todos los controles",
        ["japanese"] = "すべての操作",
        ["koreana"] = "전체 조작",
        ["polish"] = "Wszystkie sterowania",
        ["brazilian"] = "Todos os controles",
        ["russian"] = "Все элементы управления",
        ["latam"] = "Todos los controles",
        ["thai"] = "การควบคุมทั้งหมด",
        ["turkish"] = "Tüm Kontroller"
    };

    private static int installAttempted;
    private static int restartWarningLogged;

    static JmcSteamInputManifestInstaller()
    {
        JmcInputActionRegistry.ActionsChanged += OnActionsChanged;
    }

    internal static bool IsManifestInstalled => SteamInputManifestSubmissions.JmlActive;

    internal static void InstallRegisteredActions()
    {
        if (Interlocked.Exchange(ref installAttempted, 1) == 1)
        {
            return;
        }

        if (!SteamInitializer.Initialized)
        {
            ModLogger.Debug("Steamworks 尚未初始化，跳过 JML Steam Input manifest 安装。");
            return;
        }

        try
        {
            IReadOnlyList<JmcInputActionDescriptor> actions = JmcInputActionRegistry.GetActions();
            if (actions.Count == 0)
            {
                ModLogger.Debug("当前没有可暴露给 Steam Input 的 JML 热键动作，保持游戏原始清单。");
                return;
            }

            if (!TryFindOriginalManifest(out string originalPath))
            {
                ModLogger.Warn("未找到游戏原始 Steam Input manifest，跳过 JML Steam Input 接入。");
                return;
            }

            ModLogger.Debug($"找到游戏原始 Steam Input manifest：{originalPath}");

            string? generatedPath = PrepareManifest(originalPath, actions);
            if (generatedPath == null)
            {
                return;
            }

            if (!SteamInputManifestSubmissions.InstallJml(generatedPath))
            {
                return;
            }

            ModLogger.Debug($"JML Steam Input 已注册 {actions.Count} 个手柄动作。");
            foreach (JmcInputActionDescriptor action in actions)
            {
                ModLogger.Debug($"JML Steam Input 动作：{action.ActionId} => {action.Entry.DisplayName}", action.Assembly);
            }
        }
        catch (Exception ex)
        {
            ModLogger.Error("生成或安装 JML Steam Input manifest 失败，保留游戏原始输入配置。", ex);
        }
    }

    private static string? PrepareManifest(string originalPath, IReadOnlyList<JmcInputActionDescriptor> actions)
    {
        return WriteBundle(ResolveCacheDirectory(), staging =>
        {
            string originalText = File.ReadAllText(originalPath);
            var localization = BuildLocalization(actions);
            var configurations = SteamInputConfigurationProvider.PrepareConfigurations(
                originalPath, originalText, staging, actions, localization);
            if (configurations.Count == 0)
            {
                ModLogger.Warn("未找到可用的 Steam 手柄布局，本次启动跳过 JML 动作清单安装。");
                return null;
            }

            return SteamInputManifestMerger.Merge(originalText, actions, localization, configurations);
        });
    }

    internal static string WithExternalActions(string jmlManifestPath, SteamInputManifestDelta delta)
    {
        if (delta.Buttons.Count == 0 && delta.Localization.Count == 0)
        {
            return jmlManifestPath;
        }

        string text = File.ReadAllText(jmlManifestPath);
        var configurations = SteamInputManifestMerger.GetBundledConfigurations(text)
            ?? throw new InvalidDataException("JML 基础清单缺少手柄布局。");
        string cacheDirectory = Directory.GetParent(Path.GetDirectoryName(jmlManifestPath)!)!.FullName;
        return WriteBundle(cacheDirectory, staging =>
        {
            SteamInputConfigurationProvider.CopyBundledLayouts(jmlManifestPath, staging, configurations,
                layout => SteamInputManifestMerger.MergeControllerConfiguration(layout, delta));
            return SteamInputManifestMerger.Merge(text, delta, configurations);
        })!;
    }

    private static string? WriteBundle(string cacheDirectory, Func<string, string?> prepare)
    {
        string staging = Path.Combine(cacheDirectory, $".tmp-{Guid.NewGuid():N}");
        Directory.CreateDirectory(staging);
        try
        {
            string? manifest = prepare(staging);
            if (manifest == null)
            {
                return null;
            }

            string manifestPath = Path.Combine(staging, GeneratedManifestFileName);
            using (var writer = new StreamWriter(new FileStream(manifestPath, FileMode.CreateNew, FileAccess.Write)))
            {
                writer.Write(manifest.ReplaceLineEndings("\r\n"));
            }

            // Steam 可能仍在使用上一次的清单。整套文件就绪后再发布，同一套内容可跨启动复用。
            string hash = GetBundleHash(staging);
            for (int index = 0; ; index++)
            {
                string destination = Path.Combine(cacheDirectory, index == 0 ? hash : $"{hash}-{index}");
                try
                {
                    Directory.Move(staging, destination);
                }
                catch (IOException) when (Directory.Exists(destination))
                {
                    // 上次启动可能生成过相同的文件；若缓存已损坏，则换一个目录发布。
                    if (GetBundleHash(destination) != hash)
                    {
                        continue;
                    }
                }

                return Path.Combine(destination, GeneratedManifestFileName);
            }
        }
        finally
        {
            if (Directory.Exists(staging))
            {
                Directory.Delete(staging, recursive: true);
            }
        }
    }

    private static string GetBundleHash(string directory)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (string path in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            hash.AppendData(Encoding.UTF8.GetBytes(Path.GetRelativePath(directory, path)));
            hash.AppendData([0]);
            using var file = File.OpenRead(path);
            hash.AppendData(SHA256.HashData(file));
        }

        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private static IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> BuildLocalization(
        IReadOnlyList<JmcInputActionDescriptor> actions)
    {
        var result = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal);
        foreach ((string steamLanguage, string jmlLanguage) in SteamLanguageToJml)
        {
            var entries = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["Set_Title"] = SetTitles.TryGetValue(steamLanguage, out string? setTitle)
                    ? setTitle
                    : "All Controls"
            };

            foreach (JmcInputActionDescriptor action in actions)
            {
                string title = action.GetDisplayName(jmlLanguage);
                if (string.IsNullOrWhiteSpace(title))
                {
                    title = action.Entry.DisplayName;
                }

                entries[action.LocalizationKey] = title;
            }

            result[steamLanguage] = entries;
        }

        return result;
    }

    internal static bool TryFindOriginalManifest(out string path)
    {
        foreach (string root in EnumerateSearchRoots())
        {
            foreach (string directory in WalkUp(root, maxDepth: 6))
            {
                string candidate = Path.Combine(directory, "controller_config", OriginalManifestFileName);
                if (File.Exists(candidate))
                {
                    path = candidate;
                    return true;
                }
            }
        }

        path = string.Empty;
        return false;
    }

    private static IEnumerable<string> EnumerateSearchRoots()
    {
        yield return AppContext.BaseDirectory;

        string? gameAssemblyDirectory = Path.GetDirectoryName(typeof(SteamControllerInputStrategy).Assembly.Location);
        if (!string.IsNullOrWhiteSpace(gameAssemblyDirectory))
        {
            yield return gameAssemblyDirectory;
        }

        string currentDirectory = Directory.GetCurrentDirectory();
        if (!string.IsNullOrWhiteSpace(currentDirectory))
        {
            yield return currentDirectory;
        }
    }

    private static IEnumerable<string> WalkUp(string root, int maxDepth)
    {
        DirectoryInfo? directory = Directory.Exists(root)
            ? new DirectoryInfo(root)
            : new DirectoryInfo(Path.GetDirectoryName(root) ?? root);

        for (int i = 0; directory != null && i <= maxDepth; i++)
        {
            yield return directory.FullName;
            directory = directory.Parent;
        }
    }

    private static string ResolveCacheDirectory()
    {
        string userDataDir = OS.GetUserDataDir();
        if (string.IsNullOrWhiteSpace(userDataDir))
        {
            userDataDir = Path.Combine(
                System.Environment.GetFolderPath(System.Environment.SpecialFolder.ApplicationData),
                "SlayTheSpire2");
        }

        return Path.GetFullPath(Path.Combine(userDataDir, "mods", "JmcModLib", "steam_input"));
    }

    private static void OnActionsChanged()
    {
        if (!IsManifestInstalled || Interlocked.Exchange(ref restartWarningLogged, 1) == 1)
        {
            return;
        }

        ModLogger.Warn("JML Steam Input 动作在 manifest 安装后发生变化；新的手柄动作需要重启游戏后才会出现在 Steam 输入中。");
    }
}
