using System.Text;
using AnticheatManager.Models;

namespace AnticheatManager.Services.Bios;

public sealed class DynamicScewinBackend : IBiosBackend
{
    private readonly string _toolDirectory;
    private readonly string _workingDirectory;
    private (bool Success, string Text, Encoding Encoding, bool HasBom, string Detail)? _cachedExport;
    private DateTime _cachedAtUtc;

    public DynamicScewinBackend(string toolDirectory, string workingDirectory)
    {
        _toolDirectory = toolDirectory;
        _workingDirectory = workingDirectory;
    }

    public string Name => "AMI SCEWIN (dynamic)";

    public bool IsReadOnly => false;

    private string Executable => Path.Combine(_toolDirectory, "SCEWIN_64.exe");

    public string ExportPath => Path.Combine(_workingDirectory, "scewin_export.txt");

    public async Task<bool> IsSupportedAsync(CancellationToken ct = default)
    {
        if (!File.Exists(Executable))
        {
            return false;
        }

        var export = await ExportAsync(ct, forceRefresh: false);
        return export.Success;
    }

    public async Task<BiosStatus> GetStatusAsync(CancellationToken ct = default)
    {
        var board = FirmwareInfo.GetBoardInfo();
        var export = await ExportAsync(ct, forceRefresh: false);

        if (!export.Success)
        {
            return new BiosStatus
            {
                Backend = Name,
                Vendor = board.Vendor,
                Board = board.Board,
                BiosVersion = board.BiosVersion,
                SecureBoot = FirmwareInfo.GetSecureBootText() ?? "Unknown",
                ReadOnly = true,
                Notice = $"SCEWIN export failed: {export.Detail}",
                ManualActions = ManualSteps()
            };
        }

        var lines = TextFileIo.SplitLines(export.Text);
        var questions = ScewinProfile.Parse(lines);

        return new BiosStatus
        {
            Backend = Name,
            Vendor = board.Vendor,
            Board = board.Board,
            BiosVersion = board.BiosVersion,
            Iommu = ScewinProfile.ReadValue(questions, BiosCatalog.Get(BiosSetting.Iommu).Patterns),
            Svm = ScewinProfile.ReadValue(questions, BiosCatalog.Get(BiosSetting.Svm).Patterns),
            Nx = ScewinProfile.ReadValue(questions, BiosCatalog.Get(BiosSetting.Nx).Patterns),
            SecureBoot = FirmwareInfo.GetSecureBootText() ?? "Unknown",
            ReadOnly = false,
            Notice = questions.Count == 0
                ? $"SCEWIN export parsed 0 setup questions from {ExportPath}."
                : null
        };
    }

    public async Task<BiosApplyResult> SetSecurityAsync(bool enable, CancellationToken ct = default)
    {
        var export = await ExportAsync(ct, forceRefresh: false);
        if (!export.Success)
        {
            return BiosApplyResult.Failed($"SCEWIN export failed: {export.Detail}");
        }

        var originalText = export.Text;
        var lines = TextFileIo.SplitLines(originalText).ToList();
        var questions = ScewinProfile.Parse(lines);

        var messages = new List<string>();
        var diffs = new List<string>();
        var changed = false;

        foreach (var (setting, _, patterns) in BiosCatalog.All)
        {
            var label = BiosCatalog.LabelFor(setting);
            var result = ScewinProfile.Apply(lines, questions, patterns, enable);
            messages.Add($"{label}: {result.Message}");
            if (result.Changed)
            {
                changed = true;
                diffs.AddRange(result.Diff);
            }
        }

        return await ImportAsync(lines, originalText, export.Encoding, export.HasBom, messages, diffs, changed, null, enable, ct);
    }

    public async Task<BiosApplyResult> SetOptionAsync(BiosSetting setting, bool enable, CancellationToken ct = default)
    {
        var export = await ExportAsync(ct, forceRefresh: false);
        if (!export.Success)
        {
            return BiosApplyResult.Failed($"SCEWIN export failed: {export.Detail}");
        }

        var originalText = export.Text;
        var lines = TextFileIo.SplitLines(originalText).ToList();
        var questions = ScewinProfile.Parse(lines);

        var (label, patterns) = BiosCatalog.Get(setting);

        // A question that appears exactly once can be written by name with /i /ms /qv, the
        // precise AMISCE path, which reports its own result and verifies with /o /ms. Names
        // that repeat (MSI exposes "IOMMU" seven times) can only be written as a full profile
        // import. Both paths end up in the same NVRAM variable.
        var matches = ScewinProfile.FindQuestions(questions, patterns);
        if (matches.Count == 1 && !matches[0].Name.Contains('"'))
        {
            var single = await SetSingleQuestionAsync(label, matches[0], enable, ct);
            if (single is not null)
            {
                return single;
            }
        }

        var result = ScewinProfile.Apply(lines, questions, patterns, enable);
        var messages = new List<string> { $"{label}: {result.Message}" };

        if (!result.Success)
        {
            return BiosApplyResult.Failed(messages[0]);
        }

        return await ImportAsync(
            lines,
            originalText,
            export.Encoding,
            export.HasBom,
            messages,
            result.Diff.ToList(),
            result.Changed,
            setting,
            enable,
            ct);
    }

    /// <summary>
    /// Writes one uniquely named setup question through SCEWIN's single-question mode and reads
    /// it back. Returns null when this path cannot be used, so the caller falls back to the
    /// whole-profile import.
    /// </summary>
    private async Task<BiosApplyResult?> SetSingleQuestionAsync(
        string label,
        ScewinQuestion question,
        bool enable,
        CancellationToken ct)
    {
        var desired = ScewinProfile.SelectTarget(question, enable);
        if (desired is null)
        {
            return null;
        }

        var write = await ProcessRunner.RunAsync(
            Executable,
            $"/i /lang en-US /ms \"{question.Name}\" /qv 0x{desired.Hex} /hb",
            TimeSpan.FromSeconds(120),
            ct,
            _toolDirectory);

        var output = ProcessRunner.Trim(write.Output, 200);
        if (!write.Success || output.Contains("ERROR", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var read = await ProcessRunner.RunAsync(
            Executable,
            $"/o /lang en-US /ms \"{question.Name}\" /hb",
            TimeSpan.FromSeconds(120),
            ct,
            _toolDirectory);

        var actual = read.Success ? FindStarredHex(read.Output) : null;
        var verified = actual is not null && HexEquals(actual, desired.Hex);

        var detail = $"'{question.Name}': {question.Selected?.Text ?? "unset"} -> {desired.Text}; "
            + (actual is null
                ? "read-back unavailable"
                : verified ? $"verified {desired.Text}" : $"still reports {actual}");

        _cachedExport = null;

        if (!string.IsNullOrWhiteSpace(output))
        {
            detail += $" ({output})";
        }

        return BiosApplyResult.Ok(detail);
    }

    private static bool HexEquals(string left, string right)
    {
        return int.TryParse(left, System.Globalization.NumberStyles.HexNumber, null, out var a)
            && int.TryParse(right, System.Globalization.NumberStyles.HexNumber, null, out var b)
            && a == b;
    }

    private static string? FindStarredHex(string output)
    {
        foreach (var raw in TextFileIo.SplitLines(output))
        {
            var line = raw.Trim();
            var star = line.IndexOf('*');
            if (star < 0)
            {
                continue;
            }

            var open = line.IndexOf('[', star);
            var close = open < 0 ? -1 : line.IndexOf(']', open + 1);
            if (open >= 0 && close > open)
            {
                return line[(open + 1)..close];
            }
        }

        return null;
    }

    private async Task<BiosApplyResult> ImportAsync(
        List<string> lines,
        string originalText,
        Encoding encoding,
        bool hasBom,
        List<string> messages,
        List<string> diffs,
        bool changed,
        BiosSetting? verifySetting,
        bool enable,
        CancellationToken ct)
    {
        if (!changed)
        {
            return BiosApplyResult.Ok(string.Join("; ", messages));
        }

        var profilePath = Path.Combine(_workingDirectory, "scewin_apply.txt");
        TextFileIo.WriteText(profilePath, TextFileIo.JoinLines(lines, originalText), encoding, hasBom);

        var import = await ProcessRunner.RunAsync(
            Executable,
            $"/i /s \"{profilePath}\"",
            TimeSpan.FromSeconds(120),
            ct,
            _toolDirectory);

        if (!import.Success)
        {
            _cachedExport = null;
            return BiosApplyResult.Failed(
                $"SCEWIN import failed (exit {import.ExitCode}): {ProcessRunner.Trim(import.Output)}");
        }

        _cachedExport = null;

        var summary = string.Join("; ", messages);
        var detail = $"{summary} [{string.Join(" | ", diffs)}]";

        // SCEWIN's own report ("Question value imported successfully", "Power cycle reset
        // required for some of the updated controls") is the most useful hint when a change
        // does not show up, so it is no longer discarded on success.
        var scewinOutput = ProcessRunner.Trim(import.Output, 200);
        if (!string.IsNullOrWhiteSpace(scewinOutput))
        {
            detail += $" ({scewinOutput})";
        }

        if (verifySetting is { } setting)
        {
            var verify = await ExportAsync(ct, forceRefresh: true);
            if (verify.Success)
            {
                var (_, patterns) = BiosCatalog.Get(setting);
                var questions = ScewinProfile.Parse(TextFileIo.SplitLines(verify.Text));
                var actual = ScewinProfile.ReadValue(questions, patterns);
                var expected = enable ? "On" : "Off";
                detail += actual == expected
                    ? $"; verified {actual}"
                    : $"; imported but export still reports {actual}";
            }
            else
            {
                detail += "; verification export failed";
            }
        }

        return BiosApplyResult.Ok(detail);
    }

    private async Task<(bool Success, string Text, Encoding Encoding, bool HasBom, string Detail)> ExportAsync(
        CancellationToken ct,
        bool forceRefresh = true)
    {
        if (!forceRefresh
            && _cachedExport is { Success: true } cached
            && DateTime.UtcNow - _cachedAtUtc < TimeSpan.FromSeconds(5))
        {
            return cached;
        }

        if (!File.Exists(Executable))
        {
            return (false, "", Encoding.UTF8, false, "SCEWIN_64.exe not found");
        }

        Directory.CreateDirectory(_workingDirectory);
        var exportPath = ExportPath;

        try
        {
            if (File.Exists(exportPath))
            {
                File.Delete(exportPath);
            }
        }
        catch
        {
            // A locked stale export just gets overwritten by SCEWIN.
        }

        // The original batch did `cd /d "%~dp0"`: SCEWIN resolves its driver relative
        // to the process directory, so the working directory must be the tools folder.
        var result = await ProcessRunner.RunAsync(
            Executable,
            $"/o /s \"{exportPath}\"",
            TimeSpan.FromSeconds(120),
            ct,
            _toolDirectory);

        if (!result.Success || !File.Exists(exportPath))
        {
            return (false, "", Encoding.UTF8, false,
                $"exit {result.ExitCode}: {ProcessRunner.Trim(result.Output)}");
        }

        try
        {
            var (text, encoding) = TextFileIo.ReadWithEncoding(exportPath);
            var hasBom = HasPreamble(exportPath, encoding);
            var ok = (true, text, encoding, hasBom, "ok");
            _cachedExport = ok;
            _cachedAtUtc = DateTime.UtcNow;
            return ok;
        }
        catch (Exception ex)
        {
            return (false, "", Encoding.UTF8, false, ex.Message);
        }
    }

    private static bool HasPreamble(string path, Encoding encoding)
    {
        var preamble = encoding.GetPreamble();
        if (preamble.Length == 0)
        {
            return false;
        }

        using var stream = File.OpenRead(path);
        var buffer = new byte[preamble.Length];
        var read = stream.Read(buffer, 0, buffer.Length);
        return read == preamble.Length && buffer.SequenceEqual(preamble);
    }

    private static IReadOnlyList<string> ManualSteps() => new[]
    {
        $"Enable {FirmwareInfo.VirtualizationLabel} in firmware.",
        $"Enable {FirmwareInfo.IommuLabel} in firmware.",
        $"Enable {FirmwareInfo.NxLabel} / Execute Disable in firmware.",
        "If HVCI blocks the AMI driver, turn Memory Integrity off, reboot, and retry."
    };
}
