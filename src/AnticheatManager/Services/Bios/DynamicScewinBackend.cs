using System.Text;
using AnticheatManager.Models;

namespace AnticheatManager.Services.Bios;

public sealed class DynamicScewinBackend : IBiosBackend
{
    private readonly string _toolDirectory;
    private readonly string _workingDirectory;

    // Covers every SCEWIN run and _cachedExport: an export must never overlap an NVRAM write.
    private readonly SemaphoreSlim _gate = new(1, 1);
    private (bool Success, string Text, Encoding Encoding, bool HasBom, string Detail)? _cachedExport;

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

        var export = await ReadExportAsync(ct);
        return export.Success;
    }

    public Task<BiosStatus> GetStatusAsync(CancellationToken ct = default) => Task.Run(() => ReadStatusAsync(ct), ct);

    private async Task<BiosStatus> ReadStatusAsync(CancellationToken ct)
    {
        var board = FirmwareInfo.GetBoardInfo();
        var export = await ReadExportAsync(ct);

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

    public Task<BiosApplyResult> ApplyAsync(IReadOnlyDictionary<BiosSetting, bool> changes, CancellationToken ct = default) =>
        Task.Run(async () =>
        {
            if (changes.Count == 0)
            {
                return BiosApplyResult.Ok("no BIOS changes requested");
            }

            await _gate.WaitAsync(ct);
            try
            {
                return await ApplyLockedAsync(changes, ct);
            }
            finally
            {
                _gate.Release();
            }
        }, ct);

    private async Task<BiosApplyResult> ApplyLockedAsync(IReadOnlyDictionary<BiosSetting, bool> changes, CancellationToken ct)
    {
        var export = await ExportAsync(ct, forceRefresh: false);
        if (!export.Success)
        {
            return BiosApplyResult.Failed($"SCEWIN export failed: {export.Detail}");
        }

        var lines = TextFileIo.SplitLines(export.Text);
        var questions = ScewinProfile.Parse(lines);

        var messages = new List<string>();
        var changed = new List<ScewinQuestion>();
        var anyHandled = false;
        var anyUnsettable = false;

        foreach (var (setting, _, patterns) in BiosCatalog.All)
        {
            if (!changes.TryGetValue(setting, out var enable))
            {
                continue;
            }

            var edit = ScewinProfile.Apply(lines, questions, patterns, enable);
            messages.Add($"{BiosCatalog.LabelFor(setting)}: {edit.Message}");
            changed.AddRange(edit.ChangedQuestions);
            anyHandled |= edit.Success;
            anyUnsettable |= !edit.Success && ScewinProfile.FindQuestion(questions, patterns) is not null;
        }

        var summary = string.Join("; ", messages);

        BiosApplyResult Finish(string message) => anyHandled && !anyUnsettable
            ? BiosApplyResult.Ok(message)
            : BiosApplyResult.Failed(message);

        if (changed.Count == 0)
        {
            return Finish(summary);
        }

        // The trimmed script writes only the changed questions. The full profile is the fallback
        // for firmware that does not accept or does not keep a partial import.
        var trimmed = ScewinProfile.BuildTrimmedScript(lines, questions, changed);
        var failure = "";

        foreach (var script in new IReadOnlyList<string>[] { trimmed, lines })
        {
            ct.ThrowIfCancellationRequested();

            var import = await ImportAsync(script, export.Text, export.Encoding, export.HasBom);
            var reportsError = (import.StdOut + import.StdErr).Contains("ERROR", StringComparison.OrdinalIgnoreCase);

            // A killed import leaves NVRAM in an unknown state, so nothing more is written on top.
            if (import.StdErr.EndsWith("[timed out]", StringComparison.Ordinal))
            {
                return BiosApplyResult.Failed($"SCEWIN import timed out; check the values in BIOS setup [{summary}]");
            }

            // A full profile can report errors for questions nobody asked to change, so there
            // the read-back decides.
            if (!import.Success || (reportsError && script == trimmed))
            {
                failure = $"SCEWIN import failed (exit {import.ExitCode}): {Describe(import)}";
                continue;
            }

            var verify = await ExportAsync(ct);
            if (!verify.Success)
            {
                return reportsError
                    ? BiosApplyResult.Failed($"SCEWIN import reported: {Describe(import)}; read-back unavailable [{summary}]")
                    : Finish($"{summary}; read-back unavailable ({verify.Detail})");
            }

            var missed = FindMissed(changes, questions, ScewinProfile.Parse(TextFileIo.SplitLines(verify.Text)));
            if (missed.Count == 0)
            {
                return Finish($"{summary}; verified");
            }

            failure = $"BIOS did not keep: {string.Join(", ", missed)}";
        }

        return BiosApplyResult.Failed($"{failure} [{summary}]");
    }

    private static List<string> FindMissed(
        IReadOnlyDictionary<BiosSetting, bool> changes,
        List<ScewinQuestion> edited,
        List<ScewinQuestion> fresh)
    {
        var missed = new List<string>();

        foreach (var (setting, _, patterns) in BiosCatalog.All)
        {
            if (!changes.TryGetValue(setting, out var enable))
            {
                continue;
            }

            var count = ScewinProfile.FindMismatches(edited, fresh, patterns, enable).Count;
            if (count > 0)
            {
                var entries = count == 1 ? "" : $" ({count} entries)";
                missed.Add($"{BiosCatalog.LabelFor(setting)} {(enable ? "On" : "Off")}{entries}");
            }
        }

        return missed;
    }

    private async Task<ProcessResult> ImportAsync(
        IReadOnlyList<string> script,
        string originalText,
        Encoding encoding,
        bool hasBom)
    {
        var profilePath = Path.Combine(_workingDirectory, "scewin_apply.txt");
        TextFileIo.WriteText(profilePath, TextFileIo.JoinLines(script, originalText), encoding, hasBom);

        _cachedExport = null;

        // No cancellation token: cancelling would kill SCEWIN in the middle of an NVRAM write.
        return await ProcessRunner.RunAsync(
            Executable,
            $"/i /s \"{profilePath}\"",
            TimeSpan.FromSeconds(120),
            CancellationToken.None,
            _toolDirectory);
    }

    /// <summary>SCEWIN's error lines, or its whole output without the AMISCE banner.</summary>
    private static string Describe(ProcessResult result)
    {
        var lines = TextFileIo.SplitLines(result.StdOut + "\n" + result.StdErr)
            .Select(line => line.Trim(' ', '\t', '|', '-', '+'))
            .Where(line => line.Length > 0
                && !line.StartsWith("AMISCE Utility", StringComparison.Ordinal)
                && !line.StartsWith("Copyright", StringComparison.Ordinal))
            .ToList();
        var errors = lines
            .Where(line => line.Contains("ERROR", StringComparison.OrdinalIgnoreCase) || line.Contains("[timed out]"))
            .ToList();

        return ProcessRunner.Trim(string.Join(" ", errors.Count > 0 ? errors : lines), 200);
    }

    private async Task<(bool Success, string Text, Encoding Encoding, bool HasBom, string Detail)> ReadExportAsync(
        CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await ExportAsync(ct, forceRefresh: false).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    // Callers hold _gate.
    private async Task<(bool Success, string Text, Encoding Encoding, bool HasBom, string Detail)> ExportAsync(
        CancellationToken ct,
        bool forceRefresh = true)
    {
        if (!forceRefresh
            && _cachedExport is { Success: true } cached)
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
            _toolDirectory).ConfigureAwait(false);

        if (!result.Success || !File.Exists(exportPath))
        {
            return (false, "", Encoding.UTF8, false,
                $"exit {result.ExitCode}: {Describe(result)}");
        }

        try
        {
            var (text, encoding) = TextFileIo.ReadWithEncoding(exportPath);
            var hasBom = HasPreamble(exportPath, encoding);
            if (!hasBom)
            {
                // SCEWIN writes single-byte text (0xF8 for the degree sign). Latin-1 keeps every byte,
                // where UTF-8 would corrupt it in the full-profile import.
                encoding = Encoding.Latin1;
                text = encoding.GetString(File.ReadAllBytes(exportPath));
            }

            var ok = (true, text, encoding, hasBom, "ok");
            _cachedExport = ok;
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
