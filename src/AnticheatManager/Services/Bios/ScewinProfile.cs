using System.Text.RegularExpressions;

namespace AnticheatManager.Services.Bios;

public enum BiosSetting
{
    Iommu,
    Svm,
    Nx
}

public sealed class ScewinOption
{
    public int LineIndex { get; init; }
    public string Hex { get; init; } = "";
    public string Text { get; init; } = "";
    public bool Selected { get; init; }
}

public sealed class ScewinQuestion
{
    public string Name { get; init; } = "";
    public int HeaderIndex { get; init; }
    public List<ScewinOption> Options { get; } = new();

    public ScewinOption? Selected => Options.FirstOrDefault(option => option.Selected);
}

public sealed record ScewinEditResult(bool Success, bool Changed, string Message, IReadOnlyList<string> Diff);

public static class BiosCatalog
{
    private static readonly string[] IommuPatterns =
    {
        @"^IOMMU.*",
        @"^Intel.*VT-d.*",
        @"^VT-d.*"
    };

    private static readonly string[] SvmPatterns =
    {
        @"^SVM(\s+Mode)?$",
        @"^AMD\s+SVM.*",
        @"^Secure\s+Virtual\s+Machine.*",
        @"Intel.*Virtualization\s+Technology(?!\s+for\s+Directed).*",
        @"^VMX.*"
    };

    private static readonly string[] NxPatterns =
    {
        @"^(NX|No-Execute|Execute\s+Disable).*"
    };

    public static readonly (BiosSetting Setting, string Label, string[] Patterns)[] All =
    {
        (BiosSetting.Iommu, "IOMMU / VT-d", IommuPatterns),
        (BiosSetting.Svm, "SVM / VT-x", SvmPatterns),
        (BiosSetting.Nx, "NX / XD", NxPatterns)
    };

    // NX/XD is read-only: 64-bit Windows refuses to boot when it is disabled in firmware.
    public static readonly (BiosSetting Setting, string Label, string[] Patterns)[] Writable =
        All.Where(item => item.Setting != BiosSetting.Nx).ToArray();

    public static (string Label, string[] Patterns) Get(BiosSetting setting) =>
        (LabelFor(setting), All.First(item => item.Setting == setting).Patterns);

    /// <summary>
    /// The setting name as the user's platform spells it: SVM / NX on AMD, Intel VT-x / XD on Intel.
    /// </summary>
    public static string LabelFor(BiosSetting setting) => setting switch
    {
        BiosSetting.Svm => FirmwareInfo.VirtualizationLabel,
        BiosSetting.Iommu => FirmwareInfo.IommuLabel,
        _ => FirmwareInfo.NxLabel
    };
}

public static class ScewinProfile
{
    private static readonly Regex HeaderRegex = new(@"^\s*Setup Question\s*=\s*(.+?)\s*$", RegexOptions.Compiled);

    // Real AMI exports put the first option on the "Options = ..." line and the rest on
    // indented continuation lines, e.g.:
    //   Options	=*[00]Disabled	// Move "*" to the desired Option
    //            [01]Enabled
    private static readonly Regex OptionRegex = new(
        @"^(?<lead>\s*)(?<assign>Options\s*=\s*)?(?<star>\*?)(?<bracket>\[(?<hex>[0-9A-Fa-f]+)\])(?<text>.*)$",
        RegexOptions.Compiled);

    public static List<ScewinQuestion> Parse(IReadOnlyList<string> lines)
    {
        var questions = new List<ScewinQuestion>();
        ScewinQuestion? current = null;

        for (var index = 0; index < lines.Count; index++)
        {
            var line = lines[index];

            var header = HeaderRegex.Match(line);
            if (header.Success)
            {
                current = new ScewinQuestion { Name = header.Groups[1].Value.Trim(), HeaderIndex = index };
                questions.Add(current);
                continue;
            }

            if (current is null)
            {
                continue;
            }

            var option = OptionRegex.Match(line);
            if (!option.Success)
            {
                continue;
            }

            current.Options.Add(new ScewinOption
            {
                LineIndex = index,
                Hex = option.Groups["hex"].Value,
                Selected = option.Groups["star"].Value == "*",
                Text = StripComment(option.Groups["text"].Value)
            });
        }

        return questions;
    }

    public static string ReadValue(IEnumerable<ScewinQuestion> questions, string[] patterns)
    {
        var question = FindQuestion(questions, patterns);
        var selected = question?.Selected?.Text;

        if (string.IsNullOrWhiteSpace(selected))
        {
            return "Not found";
        }

        return FirmwareInfo.NormalizeToggle(selected);
    }

    public static ScewinQuestion? FindQuestion(IEnumerable<ScewinQuestion> questions, string[] patterns)
    {
        return FindQuestions(questions, patterns).FirstOrDefault();
    }

    public static List<ScewinQuestion> FindQuestions(IEnumerable<ScewinQuestion> questions, string[] patterns)
    {
        return questions
            .Where(question =>
                question.Options.Count > 0 &&
                patterns.Any(pattern => Regex.IsMatch(question.Name, pattern, RegexOptions.IgnoreCase)))
            .ToList();
    }

    /// <summary>
    /// Flips the selected option marker for every matching setup question, preserving the
    /// surrounding text, indentation and comments of the freshly exported profile. Boards can
    /// expose the same setting several times (MSI B450 has seven "IOMMU" questions), so all
    /// matches are updated together.
    /// </summary>
    public static ScewinEditResult Apply(IList<string> lines, IEnumerable<ScewinQuestion> questions, string[] patterns, bool enable)
    {
        var matches = FindQuestions(questions, patterns);
        if (matches.Count == 0)
        {
            return new ScewinEditResult(false, false, "matching setup question not found", Array.Empty<string>());
        }

        var messages = new List<string>();
        var diffs = new List<string>();
        var handled = 0;
        var changed = false;
        var wanted = enable ? "Enabled" : "Disabled";

        foreach (var question in matches)
        {
            var desired = SelectTarget(question, enable);

            if (desired is null)
            {
                var choices = string.Join(" / ", question.Options.Select(option => option.Text));
                messages.Add($"'{question.Name}' has no clear {wanted} choice ({choices})");
                continue;
            }

            handled++;

            // Read the selection from the current lines, not the parse-time snapshot, so repeated
            // applies (or an edited buffer) stay idempotent.
            var current = question.Options.FirstOrDefault(option => IsStarred(lines[option.LineIndex]));
            if (current is not null && current.LineIndex == desired.LineIndex)
            {
                messages.Add($"'{question.Name}' already {desired.Text}");
                continue;
            }

            foreach (var option in question.Options)
            {
                lines[option.LineIndex] = ClearStar(lines[option.LineIndex]);
            }

            var before = lines[desired.LineIndex];
            lines[desired.LineIndex] = SetStar(lines[desired.LineIndex]);
            diffs.Add($"- {before.TrimEnd()}");
            diffs.Add($"+ {lines[desired.LineIndex].TrimEnd()}");
            messages.Add($"'{question.Name}': {current?.Text ?? "unset"} -> {desired.Text}");
            changed = true;
        }

        return new ScewinEditResult(handled > 0, changed, string.Join("; ", messages), diffs);
    }

    /// <summary>
    /// The option this question should select for the requested state: the explicit
    /// Enabled/Disabled choice is preferred over Auto when both are offered.
    /// </summary>
    public static ScewinOption? SelectTarget(ScewinQuestion question, bool enable)
    {
        return enable
            ? question.Options.FirstOrDefault(option => Regex.IsMatch(option.Text, @"^(Enabled|On)$", RegexOptions.IgnoreCase))
              ?? question.Options.FirstOrDefault(option => Regex.IsMatch(option.Text, @"^Auto$", RegexOptions.IgnoreCase))
            : question.Options.FirstOrDefault(option => Regex.IsMatch(option.Text, @"^(Disabled|Off)$", RegexOptions.IgnoreCase));
    }

    private static bool IsStarred(string line)
    {
        var match = OptionRegex.Match(line);
        return match.Success && match.Groups["star"].Value == "*";
    }

    private static string ClearStar(string line)
    {
        var match = OptionRegex.Match(line);
        if (!match.Success)
        {
            return line;
        }

        return match.Groups["lead"].Value + match.Groups["assign"].Value
            + match.Groups["bracket"].Value + match.Groups["text"].Value;
    }

    private static string SetStar(string line)
    {
        var match = OptionRegex.Match(line);
        if (!match.Success)
        {
            return line;
        }

        return match.Groups["lead"].Value + match.Groups["assign"].Value + "*"
            + match.Groups["bracket"].Value + match.Groups["text"].Value;
    }

    private static string StripComment(string text)
    {
        var index = text.IndexOf("//", StringComparison.Ordinal);
        return (index >= 0 ? text[..index] : text).Trim();
    }
}
