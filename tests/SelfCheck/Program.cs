using System.Diagnostics;
using AnticheatManager.Services.Bios;

var failures = 0;
var iommu = BiosCatalog.Get(BiosSetting.Iommu).Patterns;

var fixture = new List<string> { "// Script File Name : nvram.txt", "HIICrc32= D290A101", "" };
fixture.AddRange(Block("IOMMU", "DF", "149", "*[00]Disabled", "[01]Enabled", "[0F]Auto"));
fixture.AddRange(Block("SVM Mode", "2A", "0B1", "*[00]Disabled", "[01]Enabled"));
fixture.AddRange(Block("Bootup NumLock State", "31", "00C", "*[01]On", "[00]Off"));
fixture.AddRange(Block("IOMMU", "E7", "2F3", "[0F]Auto", "*[00]Disabled", "[01]Enabled"));
fixture.AddRange(Block("NX Mode", "3C", "0C4", "[00]Disabled", "*[01]Enabled"));
fixture.AddRange(new[] { "Setup Question\t= Setup Prompt Timeout", "Token\t=44", "Offset\t=010", "Width\t=02", "Value\t=<1>", "" });

var questions = ScewinProfile.Parse(fixture);

// 1, 2
var enabled = fixture.ToList();
var first = ScewinProfile.Apply(enabled, questions, iommu, true);
var blocks = ScewinProfile.FindQuestions(ScewinProfile.Parse(enabled), iommu);
Check("enable stars [01] once in both IOMMU blocks",
    first.Success && first.Changed && blocks.Count == 2 &&
    blocks.All(q => q.Options.Count(o => o.Selected) == 1 && q.Selected?.Hex == "01"));
var second = ScewinProfile.Apply(enabled, questions, iommu, true);
Check("second enable reports Changed=false", second.Success && !second.Changed);

// 3, 4
var trimmed = ScewinProfile.BuildTrimmedScript(enabled, questions, first.ChangedQuestions);
var kept = ScewinProfile.Parse(trimmed);
Check("trimmed script has the HIICrc32 header", trimmed.Contains("HIICrc32= D290A101"));
Check("trimmed script keeps both IOMMU blocks with Token/Offset/Width",
    new[] { "Token\t=DF", "Offset\t=149", "Token\t=E7", "Offset\t=2F3" }.All(p => trimmed.Any(l => l.StartsWith(p))) &&
    trimmed.Count(l => l.StartsWith("Width\t=01")) == 2);
Check("trimmed script has no other questions", kept.Count == 2 && kept.All(q => q.Name == "IOMMU"));
Check("trimmed script reads IOMMU as On", ScewinProfile.ReadValue(kept, iommu) == "On");

// 5
var restored = enabled.ToList();
var disable = ScewinProfile.Apply(restored, questions, iommu, false);
Check("disable restores Disabled in every block",
    disable.Success && disable.Changed &&
    ScewinProfile.FindQuestions(ScewinProfile.Parse(restored), iommu)
        .All(q => q.Options.Count(o => o.Selected) == 1 && q.Selected?.Text == "Disabled"));

// 6
var untouched = fixture.ToList();
var missing = ScewinProfile.Apply(untouched, questions, new[] { "^NoSuchSetting$" }, true);
Check("unmatched pattern fails and changes nothing", !missing.Success && untouched.SequenceEqual(fixture));

// 7: optional real export, read only
if (args.Length > 0)
{
    var lines = TextFileIo.SplitLines(TextFileIo.ReadWithEncoding(args[0]).Text);
    var timer = Stopwatch.StartNew();
    var all = ScewinProfile.Parse(lines);
    timer.Stop();
    Console.WriteLine($"Parse: {timer.Elapsed.TotalMilliseconds:F1} ms, {lines.Length} lines, {all.Count} questions");

    var work = lines.ToList();
    var matched = new List<ScewinQuestion>();
    foreach (var (setting, _, patterns) in BiosCatalog.All)
    {
        var found = ScewinProfile.FindQuestions(all, patterns);
        if (found.Count == 0)
        {
            Console.WriteLine($"SKIP {setting}: not in this export");
            continue;
        }

        matched.AddRange(found);
        foreach (var enable in new[] { true, false })
        {
            var result = ScewinProfile.Apply(work, all, patterns, enable);
            var now = ScewinProfile.Parse(work);
            Check($"{setting} {(enable ? "enable" : "disable")} round-trips on {found.Count} block(s)",
                result.Success && ScewinProfile.FindQuestions(now, patterns).All(q =>
                    ScewinProfile.SelectTarget(q, enable) is not { } target ||
                    (q.Options.Count(o => o.Selected) == 1 && q.Selected?.LineIndex == target.LineIndex)));
        }
    }

    var script = ScewinProfile.BuildTrimmedScript(work, all, matched);
    Check($"trimmed script is {script.Count} of {lines.Length} lines (under 5 percent)",
        matched.Count > 0 && script.Count < lines.Length * 0.05);
}

Console.WriteLine(failures == 0 ? "All checks passed" : $"{failures} check(s) failed");
return failures == 0 ? 0 : 1;

void Check(string name, bool ok)
{
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {name}");
    if (!ok)
    {
        failures++;
    }
}

static IEnumerable<string> Block(string name, string token, string offset, params string[] options)
{
    yield return $"Setup Question\t= {name}";
    yield return $"Help String\t= {name}";
    yield return $"Token\t={token}\t// Do NOT change this line";
    yield return $"Offset\t={offset}";
    yield return "Width\t=01";
    yield return $"Options\t={options[0]}\t// Move \"*\" to the desired Option";
    foreach (var option in options.Skip(1))
    {
        yield return $"         {option}";
    }

    yield return "";
}
