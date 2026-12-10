using System.Text;
using System.Text.RegularExpressions;

namespace JmcModLib.Input;

/// <summary>
/// 在原始 Steam Input VDF 的对应块中补充动作和本地化，保留布局顺序、绑定及其他元数据。
/// </summary>
internal static partial class SteamInputManifestMerger
{
    // 以清单中的布局声明为准。同一种手柄可能有多个按顺序排列的布局。
    internal static IReadOnlyList<SteamInputConfigurationEntry>? GetBundledConfigurations(string text)
    {
        VdfField root = ParseRoot(text);
        VdfField? configurations = root.FindBlock("configurations");
        if (configurations == null)
        {
            return null;
        }

        var entries = new List<SteamInputConfigurationEntry>();
        foreach (VdfField controller in configurations.Children)
        {
            foreach (VdfField layout in controller.Children)
            {
                foreach (VdfField field in layout.Children)
                {
                    if (field.Name.Equals("path", StringComparison.OrdinalIgnoreCase))
                    {
                        if (string.IsNullOrWhiteSpace(field.Value))
                        {
                            throw new InvalidDataException($"Steam Input 布局路径为空：{controller.Name}/{layout.Name}。");
                        }

                        entries.Add(new(controller.Name, field.Value));
                    }
                }
            }
        }

        return entries;
    }

    internal static string Merge(
        string originalText,
        IReadOnlyList<JmcInputActionDescriptor> actions,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> localization,
        IReadOnlyList<SteamInputConfigurationEntry> configurations)
    {
        return actions.Count == 0 ? originalText : MergeFields(originalText,
            actions.Select(action => KeyValuePair.Create(action.ActionId, "#" + action.LocalizationKey)),
            localization, configurations, requireMatchingValues: false);
    }

    internal static string MergeControllerConfiguration(
        string originalText,
        IReadOnlyList<JmcInputActionDescriptor> actions,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> localization)
    {
        return actions.Count == 0 ? originalText : MergeFields(originalText,
            actions.Select(action => KeyValuePair.Create(action.ActionId, "#" + action.LocalizationKey)),
            localization, null, requireMatchingValues: false);
    }

    private static string MergeFields(
        string originalText,
        IEnumerable<KeyValuePair<string, string>> buttons,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> localization,
        IReadOnlyList<SteamInputConfigurationEntry>? manifestConfigurations,
        bool requireMatchingValues)
    {
        VdfField root = ParseRoot(originalText);
        if (manifestConfigurations != null)
        {
            ValidateManifestRoot(root);
        }
        VdfField button = root.FindBlock("actions")?.FindBlock("Controls")?.FindBlock("Button")
            ?? throw new InvalidDataException("Steam Input 文件缺少 actions/Controls/Button。");
        VdfField translations = root.FindBlock("localization")
            ?? throw new InvalidDataException("Steam Input 文件缺少 localization。");

        var insertions = new List<(int Position, string Text)>();
        var actionLines = new StringBuilder();
        foreach ((string key, string value) in buttons)
        {
            if (!button.HasValue(key, value, requireMatchingValues))
            {
                AppendValue(actionLines, key, value, "\t\t\t\t");
            }
        }
        AddInsertion(button.CloseBrace, actionLines);

        var newLanguages = new StringBuilder();
        foreach ((string language, IReadOnlyDictionary<string, string> entries) in localization)
        {
            VdfField? existing = translations.FindBlock(language);
            if (requireMatchingValues && translations.Children.Count(field => field.HasName(language)) != (existing == null ? 0 : 1))
            {
                throw new InvalidDataException($"Steam Input 本地化语言结构冲突：{language}。");
            }
            var values = new StringBuilder();
            foreach ((string key, string value) in entries)
            {
                if (existing == null || !existing.HasValue(key, value, requireMatchingValues))
                {
                    AppendValue(values, key, value, "\t\t\t");
                }
            }

            if (existing != null)
            {
                AddInsertion(existing.CloseBrace, values);
            }
            else
            {
                newLanguages.Append("\t\t\"").Append(EscapeVdf(language)).AppendLine("\"")
                    .AppendLine("\t\t{").Append(values).AppendLine("\t\t}");
            }
        }
        AddInsertion(translations.CloseBrace, newLanguages);

        if (manifestConfigurations != null && root.FindBlock("configurations") == null)
        {
            var block = new StringBuilder();
            block.AppendLine("\t\"configurations\"").AppendLine("\t{");
            foreach (SteamInputConfigurationEntry configuration in manifestConfigurations)
            {
                block.Append("\t\t\"").Append(EscapeVdf(configuration.ControllerType)).AppendLine("\"")
                    .AppendLine("\t\t{").AppendLine("\t\t\t\"0\"").AppendLine("\t\t\t{");
                AppendValue(block, "path", configuration.Path, "\t\t\t\t");
                block.AppendLine("\t\t\t}").AppendLine("\t\t}");
            }
            block.AppendLine("\t}");
            AddInsertion(root.CloseBrace, block);
        }

        var merged = new StringBuilder(originalText);
        foreach ((int position, string addition) in insertions.OrderByDescending(item => item.Position))
        {
            merged.Insert(position, addition);
        }
        if (manifestConfigurations != null)
        {
            merged.Remove(root.KeyStart, root.KeyLength).Insert(root.KeyStart, "\"Action Manifest\"");
        }
        return merged.ToString();

        void AddInsertion(int closeBrace, StringBuilder lines)
        {
            if (lines.Length == 0)
            {
                return;
            }

            // 单行 VDF 也允许在闭括号前插入；多行文件沿用闭括号原本的缩进。
            int position = closeBrace;
            while (position > 0 && originalText[position - 1] is ' ' or '\t')
            {
                position--;
            }
            string addition = lines.ToString();
            if (position > 0 && originalText[position - 1] is not ('\n' or '\r'))
            {
                addition = "\n" + addition;
            }
            insertions.Add((position, addition));
        }
    }

    private static void AppendValue(StringBuilder builder, string key, string value, string indentation)
    {
        builder.Append(indentation).Append('"').Append(EscapeVdf(key))
            .Append("\"\t\t\"").Append(EscapeVdf(value)).AppendLine("\"");
    }

    private static string EscapeVdf(string value) => value
        .Replace("\\", "\\\\", StringComparison.Ordinal)
        .Replace("\"", "\\\"", StringComparison.Ordinal)
        .Replace("\r", " ", StringComparison.Ordinal)
        .Replace("\n", " ", StringComparison.Ordinal);

    // 只记录字段和括号位置，修改时仍使用原文，避免重新序列化改变重复字段和布局内容。
    private sealed record VdfField(string Name, string? Value, int KeyStart, int KeyLength, int CloseBrace, List<VdfField> Children)
    {
        internal VdfField? FindBlock(string name) => Children.FirstOrDefault(
            field => field.Value == null && field.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

        internal bool HasName(string key) => Name.Equals(key, StringComparison.OrdinalIgnoreCase);

        internal bool HasValue(string key, string value, bool requireMatchingValues)
        {
            bool found = false;
            foreach (VdfField field in Children.Where(field => field.HasName(key)))
            {
                if (requireMatchingValues && field.Value != value)
                {
                    throw new InvalidDataException($"Steam Input 字段值冲突：{Name}/{key}。");
                }
                found = true;
            }
            return found;
        }
    }

    [GeneratedRegex("""\G(?:\A\uFEFF|\s+|//[^\r\n]*|(?<token>"(?:\\.|[^"\\])*"|[{}]|[^\s"{}]+))""", RegexOptions.CultureInvariant)]
    private static partial Regex VdfTokenRegex();

    private static VdfField ParseRoot(string text)
    {
        Match match = VdfTokenRegex().Match(text);
        int position = 0;
        Group? key = NextToken();
        VdfField root = ReadField(key, 0);
        if (root.Value != null || NextToken() != null || position != text.Length)
        {
            throw new InvalidDataException("Steam Input VDF 根节点格式错误。");
        }
        return root;

        Group? NextToken()
        {
            while (match.Success)
            {
                Group token = match.Groups["token"];
                position = match.Index + match.Length;
                match = match.NextMatch();
                if (token.Success)
                {
                    return token;
                }
            }
            return null;
        }

        VdfField ReadField(Group? name, int depth)
        {
            if (depth > 64)
            {
                throw new InvalidDataException("Steam Input VDF 块嵌套过深。");
            }
            Group? data = NextToken();
            if (name == null || name.Value is "{" or "}" || data == null || data.Value == "}")
            {
                throw new InvalidDataException("Steam Input VDF 字段格式错误。");
            }

            if (data.Value != "{")
            {
                return new(DecodeToken(name), DecodeToken(data), name.Index, name.Length, -1, []);
            }

            var children = new List<VdfField>();
            Group? child = NextToken();
            while (child != null && child.Value != "}")
            {
                children.Add(ReadField(child, depth + 1));
                child = NextToken();
            }
            if (child == null)
            {
                throw new InvalidDataException($"Steam Input VDF 块缺少闭括号：{name.Value}。");
            }
            return new(DecodeToken(name), null, name.Index, name.Length, child.Index, children);
        }
    }

    private static string DecodeToken(Group token)
    {
        string value = token.Value;
        return value[0] == '"'
            ? value[1..^1].Replace("\\\"", "\"", StringComparison.Ordinal).Replace("\\\\", "\\", StringComparison.Ordinal)
            : value;
    }
}
