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
    public string Token { get; set; } = "";
    public string Offset { get; set; } = "";
    public int HeaderIndex { get; init; }
    public List<ScewinOption> Options { get; } = new();

    public ScewinOption? Selected => Options.FirstOrDefault(option => option.Selected);
}

public sealed record ScewinEditResult(bool Success, bool Changed, string Message, IReadOnlyList<ScewinQuestion> ChangedQuestions);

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

            // Most lines of a 20,000-line export are neither, so skip the regexes by prefix.
            var body = line.AsSpan().TrimStart();
            if (body.StartsWith("Setup Question", StringComparison.Ordinal))
            {
                var header = HeaderRegex.Match(line);
                if (header.Success)
                {
                    current = new ScewinQuestion { Name = header.Groups[1].Value.Trim(), HeaderIndex = index };
                    questions.Add(current);
                }

                continue;
            }

            if (current is null || body.IsEmpty)
            {
                continue;
            }

            if (body.StartsWith("Token", StringComparison.Ordinal))
            {
                current.Token = FieldValue(line);
                continue;
            }

            if (body.StartsWith("Offset", StringComparison.Ordinal))
            {
                current.Offset = FieldValue(line);
                continue;
            }

            if (body[0] is not ('*' or '[') && !body.StartsWith("Options", StringComparison.Ordinal))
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
            return new ScewinEditResult(false, false, "matching setup question not found", Array.Empty<ScewinQuestion>());
        }

        var messages = new List<string>();
        var changed = new List<ScewinQuestion>();
        var handled = 0;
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
                messages.Add($"already {desired.Text}");
                continue;
            }

            foreach (var option in question.Options)
            {
                lines[option.LineIndex] = ClearStar(lines[option.LineIndex]);
            }

            lines[desired.LineIndex] = SetStar(lines[desired.LineIndex]);
            messages.Add($"{current?.Text ?? "unset"} -> {desired.Text}");
            changed.Add(question);
        }

        var summary = messages
            .GroupBy(message => message)
            .Select(group => group.Count() == 1 ? group.Key : $"{group.Key} ({group.Count()} entries)");

        return new ScewinEditResult(handled > 0, changed.Count > 0, string.Join("; ", summary), changed);
    }

    /// <summary>
    /// The export header (SCEWIN checks its HIICrc32 against the BIOS) plus the full blocks of
    /// the changed questions, so an import only touches those.
    /// </summary>
    public static List<string> BuildTrimmedScript(
        IReadOnlyList<string> lines,
        IReadOnlyList<ScewinQuestion> allQuestions,
        IReadOnlyCollection<ScewinQuestion> changed)
    {
        var wanted = changed.Select(question => question.HeaderIndex).ToHashSet();
        var script = lines.Take(allQuestions.Count > 0 ? allQuestions[0].HeaderIndex : lines.Count).ToList();

        for (var index = 0; index < allQuestions.Count; index++)
        {
            var start = allQuestions[index].HeaderIndex;
            if (!wanted.Contains(start))
            {
                continue;
            }

            var end = index + 1 < allQuestions.Count ? allQuestions[index + 1].HeaderIndex : lines.Count;
            for (var line = start; line < end; line++)
            {
                script.Add(lines[line]);
            }
        }

        return script;
    }

    /// <summary>
    /// The matching questions of the edited export that a fresh export does not show at their
    /// target. Token and Offset tell questions with the same name apart.
    /// </summary>
    public static List<ScewinQuestion> FindMismatches(
        IEnumerable<ScewinQuestion> edited,
        IEnumerable<ScewinQuestion> fresh,
        string[] patterns,
        bool enable)
    {
        var actual = FindQuestions(fresh, patterns).ToLookup(question => (question.Name, question.Token, question.Offset));

        return FindQuestions(edited, patterns)
            .Where(question => SelectTarget(question, enable) is not null)
            .Where(question =>
            {
                var found = actual[(question.Name, question.Token, question.Offset)].ToList();
                return found.Count == 0 || found.Any(item =>
                    item.Selected is null || item.Selected != SelectTarget(item, enable));
            })
            .ToList();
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

    private static string FieldValue(string line) => StripComment(line[(line.IndexOf('=') + 1)..]);

    private static string StripComment(string text)
    {
        var index = text.IndexOf("//", StringComparison.Ordinal);
        return (index >= 0 ? text[..index] : text).Trim();
    }
}
