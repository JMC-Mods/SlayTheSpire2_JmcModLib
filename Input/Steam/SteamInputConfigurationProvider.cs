using Microsoft.Win32;
using Steamworks;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace JmcModLib.Input;

internal readonly record struct SteamInputConfigurationEntry(string ControllerType, string Path);

internal static partial class SteamInputConfigurationProvider
{
    private const uint Sts2AppId = 2868840;
    private const string ConfigSetPrefix = "configset_";
    private const string VdfExtension = ".vdf";
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    internal static IReadOnlyList<SteamInputConfigurationEntry> PrepareConfigurations(
        string originalManifestPath,
        string originalText,
        string outputDirectory,
        IReadOnlyList<JmcInputActionDescriptor> actions,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> localization)
    {
        string MergeLayout(string sourceText) =>
            SteamInputManifestMerger.MergeControllerConfiguration(sourceText, actions, localization);

        Directory.CreateDirectory(outputDirectory);
        if (SteamInputManifestMerger.GetBundledConfigurations(originalText) is { } bundled)
        {
            CopyBundledLayouts(originalManifestPath, outputDirectory, bundled, MergeLayout);
            return bundled;
        }

        string accountId = SteamUser.GetSteamID().GetAccountID().m_AccountID.ToString(CultureInfo.InvariantCulture);
        string[] appConfigIds = ResolveAppConfigIds();
        var entries = new List<SteamInputConfigurationEntry>();
        var usedControllerTypes = new HashSet<string>(StringComparer.Ordinal);

        foreach (string steamRoot in EnumerateSteamRoots())
        {
            string configRoot = Path.Combine(
                steamRoot,
                "steamapps",
                "common",
                "Steam Controller Configs",
                accountId,
                "config");
            if (!Directory.Exists(configRoot))
            {
                continue;
            }

            foreach (string configSetPath in Directory.EnumerateFiles(configRoot, $"{ConfigSetPrefix}*{VdfExtension}"))
            {
                string fileName = Path.GetFileNameWithoutExtension(configSetPath);
                string controllerType = fileName[ConfigSetPrefix.Length..];
                if (usedControllerTypes.Contains(controllerType))
                {
                    continue;
                }

                if (!TryFindAutosaveConfiguration(configSetPath, configRoot, controllerType, appConfigIds, out string sourcePath))
                {
                    continue;
                }

                string outputFileName = $"{controllerType}{VdfExtension}";
                WriteMergedLayout(sourcePath, Path.Combine(outputDirectory, outputFileName), MergeLayout);
                usedControllerTypes.Add(controllerType);
                entries.Add(new SteamInputConfigurationEntry(controllerType, outputFileName));
                ModLogger.Debug($"JML Steam Input 使用当前 Steam 布局：{controllerType} => {sourcePath}");
            }
        }

        return entries;
    }

    internal static void CopyBundledLayouts(
        string sourceManifestPath,
        string outputDirectory,
        IReadOnlyList<SteamInputConfigurationEntry> configurations,
        Func<string, string> mergeLayoutText)
    {
        string sourceDirectory = Path.GetDirectoryName(Path.GetFullPath(sourceManifestPath))!;
        foreach (string relativePath in EnumerateLayoutPaths(sourceDirectory, configurations))
        {
            WriteMergedLayout(Path.Combine(sourceDirectory, relativePath), Path.Combine(outputDirectory, relativePath), mergeLayoutText);
        }
    }

    // 调用方已确认两个清单声明的布局等价。单独核对实际文件，保留第三方对实体按键的修改。
    internal static void VerifyExternalLayouts(
        string originalManifestPath,
        string externalManifestPath,
        IReadOnlyList<SteamInputConfigurationEntry>? bundledConfigurations,
        SteamInputManifestDelta delta)
    {
        if (bundledConfigurations == null)
        {
            return;
        }

        string sourceDirectory = Path.GetDirectoryName(Path.GetFullPath(originalManifestPath))!;
        string externalDirectory = Path.GetDirectoryName(Path.GetFullPath(externalManifestPath))!;
        foreach (string relativePath in EnumerateLayoutPaths(sourceDirectory, bundledConfigurations))
        {
            byte[] original = File.ReadAllBytes(Path.Combine(sourceDirectory, relativePath));
            byte[] external;
            try
            {
                external = File.ReadAllBytes(Path.Combine(externalDirectory, relativePath));
            }
            catch (IOException ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                // 有些提交只移动了清单，此时可以使用已确认存在的游戏原版布局。
                continue;
            }

            if (original.AsSpan().SequenceEqual(external))
            {
                continue;
            }

            string originalText = DecodeLayout(original);
            string externalText = DecodeLayout(external);
            if (!SteamInputManifestMerger.HaveSameFields(originalText, externalText)
                && !SteamInputManifestMerger.HaveSameFields(
                    SteamInputManifestMerger.MergeControllerConfiguration(originalText, delta), externalText))
            {
                throw new InvalidDataException($"第三方 Steam Input 清单使用独立的手柄布局：{relativePath}");
            }
        }
    }

    private static string DecodeLayout(ReadOnlySpan<byte> bytes)
    {
        ReadOnlySpan<byte> preamble = Encoding.UTF8.Preamble;
        return StrictUtf8.GetString(bytes.StartsWith(preamble) ? bytes[preamble.Length..] : bytes);
    }

    private static void WriteMergedLayout(string sourcePath, string outputPath, Func<string, string> mergeLayoutText)
    {
        string sourceText = File.ReadAllText(sourcePath, Encoding.UTF8);
        string mergedText = mergeLayoutText(sourceText);
        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
        using var file = new FileStream(outputPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var writer = new StreamWriter(file, new UTF8Encoding(false));
        writer.Write(mergedText.ReplaceLineEndings("\r\n"));
    }

    private static IEnumerable<string> EnumerateLayoutPaths(string sourceDirectory, IReadOnlyList<SteamInputConfigurationEntry> configurations)
    {
        return configurations.Select(entry => GetRelativeLayoutPath(sourceDirectory, entry.Path))
            .Distinct(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    }

    private static string GetRelativeLayoutPath(string directory, string reference)
    {
        string path = reference.Replace('\\', '/');
        if (Path.IsPathRooted(path) || path.StartsWith('/') || path.Contains(':'))
        {
            throw new InvalidDataException($"Steam Input 布局路径必须相对于清单：{reference}");
        }

        string relativePath = Path.GetRelativePath(directory, Path.GetFullPath(path, directory));
        if (relativePath == ".." || relativePath.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new InvalidDataException($"Steam Input 布局路径超出清单目录：{reference}");
        }
        return relativePath;
    }

    private static string[] ResolveAppConfigIds()
    {
        var ids = new List<string>();
        try
        {
            if (SteamApps.GetCurrentBetaName(out string betaName, 256)
                && !string.IsNullOrWhiteSpace(betaName))
            {
                ids.Add($"{Sts2AppId}-{betaName.TrimEnd('\0')}");
            }
        }
        catch (Exception ex)
        {
            ModLogger.Debug($"读取 Steam 当前分支失败，将仅使用默认 AppID 配置：{ex.Message}");
        }

        ids.Add(Sts2AppId.ToString(CultureInfo.InvariantCulture));
        return ids.Distinct(StringComparer.Ordinal).ToArray();
    }

    private static bool TryFindAutosaveConfiguration(
        string configSetPath,
        string configRoot,
        string controllerType,
        IReadOnlyList<string> appConfigIds,
        out string sourcePath)
    {
        string text = File.ReadAllText(configSetPath, Encoding.UTF8);
        foreach (string appConfigId in appConfigIds)
        {
            Match match = AppConfigBlockRegex(appConfigId).Match(text);
            if (!match.Success
                || !match.Groups["body"].Value.Contains("\"autosave\"", StringComparison.Ordinal))
            {
                continue;
            }

            string candidate = Path.Combine(configRoot, appConfigId, $"{controllerType}{VdfExtension}");
            if (File.Exists(candidate))
            {
                sourcePath = candidate;
                return true;
            }

            ModLogger.Warn($"Steam 标记 {appConfigId}/{controllerType} 为 autosave，但布局文件不存在：{candidate}");
        }

        sourcePath = string.Empty;
        return false;
    }

    private static IEnumerable<string> EnumerateSteamRoots()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string? candidate in EnumerateSteamRootCandidates())
        {
            if (string.IsNullOrWhiteSpace(candidate))
            {
                continue;
            }

            string normalized = candidate.Replace('/', Path.DirectorySeparatorChar).Trim();
            if (!Directory.Exists(normalized))
            {
                continue;
            }

            string fullPath = Path.GetFullPath(normalized);
            if (seen.Add(fullPath))
            {
                yield return fullPath;
            }
        }
    }

    private static IEnumerable<string?> EnumerateSteamRootCandidates()
    {
        yield return ReadRegistryString(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath");
        yield return ReadRegistryString(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath");
        yield return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            "Steam");

        foreach (string root in EnumerateAppInstallRoots())
        {
            yield return root;
        }
    }

    private static IEnumerable<string> EnumerateAppInstallRoots()
    {
        if (TryGetAppInstallDir(out string appInstallDir))
        {
            foreach (string root in WalkUpForSteamRoots(appInstallDir))
            {
                yield return root;
            }
        }

        foreach (string root in WalkUpForSteamRoots(AppContext.BaseDirectory))
        {
            yield return root;
        }
    }

    private static bool TryGetAppInstallDir(out string appInstallDir)
    {
        appInstallDir = string.Empty;
        try
        {
            if (SteamApps.GetAppInstallDir(new AppId_t(Sts2AppId), out string path, 1024) > 0
                && !string.IsNullOrWhiteSpace(path))
            {
                appInstallDir = path;
                return true;
            }
        }
        catch (Exception ex)
        {
            ModLogger.Debug($"读取 Steam 游戏安装目录失败：{ex.Message}");
        }

        return false;
    }

    private static IEnumerable<string> WalkUpForSteamRoots(string root)
    {
        DirectoryInfo? directory = Directory.Exists(root)
            ? new DirectoryInfo(root)
            : new DirectoryInfo(Path.GetDirectoryName(root) ?? root);

        while (directory != null)
        {
            if (directory.Name.Equals("steamapps", StringComparison.OrdinalIgnoreCase)
                && directory.Parent != null)
            {
                yield return directory.Parent.FullName;
            }

            if (Directory.Exists(Path.Combine(directory.FullName, "steamapps")))
            {
                yield return directory.FullName;
            }

            directory = directory.Parent;
        }
    }

    private static string? ReadRegistryString(string keyName, string valueName)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        try
        {
            return Registry.GetValue(keyName, valueName, null) as string;
        }
        catch (Exception ex)
        {
            ModLogger.Debug($"读取 Steam 注册表路径失败：{keyName}\\{valueName}。{ex.Message}");
            return null;
        }
    }

    private static Regex AppConfigBlockRegex(string appConfigId)
    {
        return new Regex(
            $"\"{Regex.Escape(appConfigId)}\"\\s*\\{{(?<body>.*?)\\}}",
            RegexOptions.Singleline | RegexOptions.CultureInvariant);
    }
}
