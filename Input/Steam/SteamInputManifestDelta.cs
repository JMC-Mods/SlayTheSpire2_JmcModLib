namespace JmcModLib.Input;

/// <summary>从其他 Steam Input 清单提取的新增数字动作与各语言文本。</summary>
internal sealed record SteamInputManifestDelta(
    IReadOnlyDictionary<string, string> Buttons,
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Localization);

internal static partial class SteamInputManifestMerger
{
    internal static string Merge(string originalText, SteamInputManifestDelta delta, IReadOnlyList<SteamInputConfigurationEntry> configurations)
        => MergeFields(originalText, delta.Buttons, delta.Localization, configurations, requireMatchingValues: true);

    internal static string MergeControllerConfiguration(string originalText, SteamInputManifestDelta delta)
        => MergeFields(originalText, delta.Buttons, delta.Localization, null, requireMatchingValues: true);

    // 导入时只接受真正的追加。原字段（包括布局优先级与重复键）必须以相同顺序、相同值完整保留。
    internal static SteamInputManifestDelta ExtractDelta(string originalText, string candidateText)
    {
        VdfField original = ParseRoot(originalText);
        VdfField other = ParseRoot(candidateText);
        ValidateManifestRoot(original);
        ValidateManifestRoot(other);
        VdfField? button = original.FindBlock("actions")?.FindBlock("Controls")?.FindBlock("Button");
        VdfField? localization = original.FindBlock("localization");
        if (button == null || localization == null)
        {
            throw new InvalidDataException("Steam Input 基础清单缺少数字动作或本地化块。");
        }

        var additions = new DeltaBuilder();
        CompareChildren(original, other, null);
        return additions.Build();

        void CompareChildren(VdfField baseline, VdfField candidate, string? language)
        {
            int index = 0;
            foreach (VdfField field in candidate.Children)
            {
                VdfField? expected = index < baseline.Children.Count ? baseline.Children[index] : null;
                if (expected != null && expected.Name == field.Name && expected.Value == field.Value)
                {
                    index++;
                    if (field.Value == null)
                    {
                        CompareChildren(expected, field, ReferenceEquals(baseline, localization) ? expected.Name : null);
                    }
                    continue;
                }

                // 同名原字段出现在别处，意味着它被改值、移动或复制，不能当作新增字段。
                if (baseline.Children.Any(existing => existing.HasName(field.Name)))
                {
                    throw new InvalidDataException($"Steam Input 外部清单更改了原字段或顺序：{baseline.Name}/{field.Name}。");
                }
                if (ReferenceEquals(baseline, button))
                {
                    AddNewValue(additions.Buttons, field);
                }
                else if (language != null && localization.Children.Count(existing => existing.HasName(language)) == 1)
                {
                    AddNewValue(additions.GetLanguage(language), field);
                }
                else if (ReferenceEquals(baseline, localization) && field.Value == null && !additions.HasLanguage(field.Name))
                {
                    var values = additions.GetLanguage(field.Name);
                    foreach (VdfField text in field.Children)
                    {
                        AddNewValue(values, text);
                    }
                }
                else
                {
                    throw new InvalidDataException($"Steam Input 外部清单包含不支持的改动：{baseline.Name}/{field.Name}。");
                }
            }
            if (index != baseline.Children.Count)
            {
                throw new InvalidDataException($"Steam Input 外部清单缺少原字段：{baseline.Name}/{baseline.Children[index].Name}。");
            }
        }
    }

    internal static SteamInputManifestDelta Combine(IEnumerable<SteamInputManifestDelta> deltas)
    {
        var combined = new DeltaBuilder();
        foreach (SteamInputManifestDelta delta in deltas)
        {
            CombineValues(combined.Buttons, delta.Buttons);
            foreach ((string language, IReadOnlyDictionary<string, string> values) in delta.Localization)
            {
                CombineValues(combined.GetLanguage(language), values);
            }
        }
        return combined.Build();

        static void CombineValues(Dictionary<string, string> destination, IReadOnlyDictionary<string, string> source)
        {
            foreach ((string key, string value) in source)
            {
                if (!destination.TryAdd(key, value) && destination[key] != value)
                {
                    throw new InvalidDataException($"多个 Steam Input 清单为同一字段指定了不同值：{key}。");
                }
            }
        }
    }

    internal static bool HaveSameFields(string leftText, string rightText)
    {
        return Equal(ParseRoot(leftText), ParseRoot(rightText));

        static bool Equal(VdfField left, VdfField right)
        {
            return left.Name == right.Name && left.Value == right.Value && left.Children.Count == right.Children.Count
                && left.Children.Zip(right.Children).All(pair => Equal(pair.First, pair.Second));
        }
    }

    private static void ValidateManifestRoot(VdfField root)
    {
        if (!root.HasName("In Game Actions") && !root.HasName("Action Manifest"))
        {
            throw new InvalidDataException($"无法识别 Steam Input 清单根节点：{root.Name}。");
        }
    }

    private static void AddNewValue(Dictionary<string, string> values, VdfField field)
    {
        ValidateKey(field.Name);
        if (field.Value == null || field.Value.IndexOfAny(['\r', '\n', '\0']) >= 0 || !values.TryAdd(field.Name, field.Value))
        {
            throw new InvalidDataException($"Steam Input 新增字段重复或不是单行文本：{field.Name}。");
        }
    }

    private static void ValidateKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key) || key.IndexOfAny(['\r', '\n', '\0']) >= 0)
        {
            throw new InvalidDataException("Steam Input 新增字段缺少有效的名称。");
        }
    }

    private sealed class DeltaBuilder
    {
        internal Dictionary<string, string> Buttons { get; } = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Dictionary<string, string>> languages = new(StringComparer.OrdinalIgnoreCase);

        internal bool HasLanguage(string language) => languages.ContainsKey(language);

        internal Dictionary<string, string> GetLanguage(string language)
        {
            ValidateKey(language);
            if (!languages.TryGetValue(language, out var values))
            {
                values = new(StringComparer.OrdinalIgnoreCase);
                languages.Add(language, values);
            }
            return values;
        }

        internal SteamInputManifestDelta Build() => new(Buttons, languages.ToDictionary(
            pair => pair.Key, pair => (IReadOnlyDictionary<string, string>)pair.Value, StringComparer.OrdinalIgnoreCase));
    }
}
