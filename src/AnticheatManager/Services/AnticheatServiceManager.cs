using System.Diagnostics;
using System.ServiceProcess;
using System.Text.Json;
using AnticheatManager.Models;
using Microsoft.Win32;

namespace AnticheatManager.Services;

public sealed class AnticheatServiceManager
{
    private const string ServicesRoot = @"SYSTEM\CurrentControlSet\Services";
    private static readonly TimeSpan StopDeadline = TimeSpan.FromSeconds(2);

    private readonly string _dataDirectory;

    public AnticheatServiceManager(string dataDirectory)
    {
        _dataDirectory = dataDirectory;
        Directory.CreateDirectory(_dataDirectory);
    }

    public static string DisplayName(AnticheatTarget target) => target.Name;

    public string BackupPath(AnticheatTarget target) => Path.Combine(_dataDirectory, $"backup_{target.Id}.json");

    public IReadOnlyList<string> GetTargetServices(AnticheatTarget target)
    {
        try
        {
            using var services = OpenServices();
            if (services is null)
            {
                return Array.Empty<string>();
            }

            return MatchServices(services.GetSubKeyNames(), target);
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    public Task<AnticheatStatus> GetStatusAsync(AnticheatTarget target) =>
        Task.Run(() => BuildStatusAsync(target, GetTargetServices(target)));

    public Task<IReadOnlyDictionary<AnticheatTarget, AnticheatStatus>> GetStatusesAsync() =>
        Task.Run<IReadOnlyDictionary<AnticheatTarget, AnticheatStatus>>(async () =>
        {
            var all = Array.Empty<string>();
            try
            {
                using var services = OpenServices();
                all = services?.GetSubKeyNames() ?? all;
            }
            catch
            {
                // Same as GetTargetServices: an unreadable key reads as nothing installed.
            }

            var statuses = new Dictionary<AnticheatTarget, AnticheatStatus>();
            foreach (var target in AnticheatTarget.All)
            {
                statuses[target] = await BuildStatusAsync(target, MatchServices(all, target));
            }

            return statuses;
        });

    private static IReadOnlyList<string> MatchServices(string[] all, AnticheatTarget target) =>
        all.Where(name => target.Prefixes.Any(prefix => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static async Task<AnticheatStatus> BuildStatusAsync(AnticheatTarget target, IReadOnlyList<string> names)
    {
        if (names.Count == 0)
        {
            return new AnticheatStatus { Name = DisplayName(target), Installed = false };
        }

        var starts = names.ToDictionary(name => name, GetStartValue, StringComparer.OrdinalIgnoreCase);
        var disabled = starts.Values.Any(value => value == 4);

        var running = false;
        foreach (var name in names)
        {
            if (await IsRunningAsync(name))
            {
                running = true;
            }
        }

        var detail = string.Join("  ·  ", names.Select(name =>
        {
            var start = starts.TryGetValue(name, out var value) ? value : -1;
            return $"{name} (Start={start}{DescribeStart(start)})";
        }));

        if (!running && !disabled)
        {
            detail += "  —  no service currently running";
        }

        return new AnticheatStatus
        {
            Name = DisplayName(target),
            Installed = true,
            Disabled = disabled,
            Running = running,
            Services = names,
            Detail = detail
        };
    }

    public Task<IReadOnlyList<StepResult>> SetEnabledAsync(AnticheatTarget target, bool enable) =>
        Task.Run(() => enable ? Task.FromResult(Enable(target)) : DisableAsync(target));

    private async Task<IReadOnlyList<StepResult>> DisableAsync(AnticheatTarget target)
    {
        var names = GetTargetServices(target);
        if (names.Count == 0)
        {
            return NotInstalled(target);
        }

        var backupPath = BackupPath(target);
        if (!TryUpdateBackup(backupPath, target, names))
        {
            // Without a snapshot the original Start values would be lost for good,
            // so leave every service untouched and report the failure.
            return new[]
            {
                StepResult.Fail("backup",
                    $"could not write {backupPath}; no services were changed")
            };
        }

        // Every Start=4 write comes before any stop, so a slow stop cannot delay the setting that survives the reboot.
        var writes = names.Select(SetDisabled).ToList();

        var running = names.Where(name => !IsStopped(name)).ToList();
        if (running.Count > 0)
        {
            var clock = Stopwatch.StartNew();
            var stops = running.Select(name => Task.Run(() => StopServiceAsync(name, clock))).ToList();
            await Task.WhenAny(Task.WhenAll(stops), Task.Delay(StopDeadline));
        }

        return names.Select((name, i) =>
        {
            var step = writes[i];
            return step.Success && running.Contains(name) && !IsStopped(name)
                ? step with { Detail = step.Detail + ", still running until reboot" }
                : step;
        }).ToList();
    }

    private static StepResult SetDisabled(string name)
    {
        var label = $"disable {name}";
        try
        {
            if (GetStartValue(name) == 4)
            {
                return StepResult.Ok(label, $"{name} already disabled (Start=4)");
            }

            using var key = OpenServiceKey(name, writable: true);
            if (key is null)
            {
                return StepResult.Fail(label, "could not open service key");
            }

            key.SetValue("Start", 4, RegistryValueKind.DWord);
            return StepResult.Ok(label, $"disabled {name} (Start=4)");
        }
        catch (Exception ex)
        {
            return StepResult.Fail(label, ex.Message);
        }
    }

    private static IReadOnlyList<StepResult> NotInstalled(AnticheatTarget target) =>
        new[] { StepResult.Ok(DisplayName(target), $"{DisplayName(target)}: not installed, nothing to do") };

    private IReadOnlyList<StepResult> Enable(AnticheatTarget target)
    {
        var names = GetTargetServices(target);
        if (names.Count == 0)
        {
            return NotInstalled(target);
        }

        var backupPath = BackupPath(target);
        var steps = new List<StepResult>();
        var backup = LoadBackup(backupPath);
        var allOk = true;

        foreach (var name in names)
        {
            var value = target.StartFor(name);
            var entry = backup.FirstOrDefault(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase));
            if (entry is not null && entry.Start != 4)
            {
                value = entry.Start;
            }

            try
            {
                using var key = OpenServiceKey(name, writable: true);
                if (key is null)
                {
                    steps.Add(StepResult.Fail($"enable {name}", "could not open service key"));
                    allOk = false;
                    continue;
                }

                key.SetValue("Start", value, RegistryValueKind.DWord);
                steps.Add(StepResult.Ok($"enable {name}", $"restored {name} (Start={value})"));
            }
            catch (Exception ex)
            {
                allOk = false;
                steps.Add(StepResult.Fail($"enable {name}", ex.Message));
            }
        }

        if (allOk)
        {
            try { File.Delete(backupPath); }
            catch { /* backup cleanup is best effort */ }
        }

        return steps;
    }

    public void MigrateLegacyBackups(string legacyDirectory)
    {
        try
        {
            foreach (var target in new[] { "faceit", "vanguard" })
            {
                var source = Path.Combine(legacyDirectory, $"backup_{target}.json");
                var destination = Path.Combine(_dataDirectory, $"backup_{target}.json");
                if (File.Exists(source) && !File.Exists(destination))
                {
                    File.Copy(source, destination);
                }
            }
        }
        catch
        {
            // Migration is optional.
        }
    }

    private static RegistryKey? OpenServices()
    {
        using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        return baseKey.OpenSubKey(ServicesRoot);
    }

    private static RegistryKey? OpenServiceKey(string name, bool writable)
    {
        using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        return baseKey.OpenSubKey($@"{ServicesRoot}\{name}", writable);
    }

    private static int GetStartValue(string name)
    {
        try
        {
            using var services = OpenServices();
            using var key = services?.OpenSubKey(name);
            return key?.GetValue("Start") is int value ? value : 2;
        }
        catch
        {
            return 2;
        }
    }

    private static async Task<bool> IsRunningAsync(string name)
    {
        try
        {
            using var controller = new ServiceController(name);
            return controller.Status == ServiceControllerStatus.Running;
        }
        catch
        {
            try
            {
                var result = await ProcessRunner.RunAsync("sc.exe", $"query \"{name}\"", TimeSpan.FromSeconds(10));
                return result.Success && result.StdOut.Contains("RUNNING", StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }
    }

    private static bool IsStopped(string name)
    {
        try
        {
            using var controller = new ServiceController(name);
            return controller.Status == ServiceControllerStatus.Stopped;
        }
        catch
        {
            return false;
        }
    }

    // May outlive the caller's deadline, so it owns its ServiceController and never throws.
    private static async Task StopServiceAsync(string name, Stopwatch clock)
    {
        var triedSc = false;
        do
        {
            try
            {
                using var controller = new ServiceController(name);
                if (controller.Status == ServiceControllerStatus.Stopped)
                {
                    return;
                }

                if (controller.Status != ServiceControllerStatus.StopPending)
                {
                    controller.Stop(); // also stops dependent services
                }

                var left = StopDeadline - clock.Elapsed;
                controller.WaitForStatus(ServiceControllerStatus.Stopped, left > TimeSpan.Zero ? left : TimeSpan.Zero);
                return;
            }
            catch
            {
                // Drivers and protected services reject ServiceController.Stop; fall back to sc.exe.
                if (!triedSc)
                {
                    triedSc = true;
                    try
                    {
                        await ProcessRunner.RunAsync("sc.exe", $"stop \"{name}\"", TimeSpan.FromSeconds(15));
                    }
                    catch
                    {
                        // A service that cannot stop now will still be disabled after the reboot.
                    }
                }
            }

            // Retried because a parallel stop of a dependent can make this one fail at first.
            await Task.Delay(100);
        }
        while (clock.Elapsed < StopDeadline);
    }

    /// <summary>Adds any service missing from the backup. Existing entries are never changed.</summary>
    private static bool TryUpdateBackup(string path, AnticheatTarget target, IReadOnlyList<string> names)
    {
        try
        {
            var exists = File.Exists(path);
            var entries = new List<ServiceBackupEntry>();
            if (exists)
            {
                try
                {
                    entries = ParseBackup(File.ReadAllText(path));
                }
                catch (JsonException)
                {
                    // A truncated file is kept aside for manual recovery and rebuilt.
                    File.Copy(path, path + ".corrupt", overwrite: true);
                    exists = false;
                }
            }

            var missing = names
                .Where(name => !entries.Any(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase)))
                .ToList();
            if (exists && missing.Count == 0)
            {
                return true;
            }

            foreach (var name in missing)
            {
                var start = GetStartValue(name);
                entries.Add(new ServiceBackupEntry { Name = name, Start = start == 4 ? target.StartFor(name) : start });
            }

            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(entries, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, path, overwrite: true);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static List<ServiceBackupEntry> ParseBackup(string json)
    {
        try
        {
            var list = JsonSerializer.Deserialize<List<ServiceBackupEntry>>(json);
            if (list is not null)
            {
                return list;
            }
        }
        catch (JsonException)
        {
            // Legacy prototype wrote a single object per file.
        }

        var single = JsonSerializer.Deserialize<ServiceBackupEntry>(json);
        return single is null ? new List<ServiceBackupEntry>() : new List<ServiceBackupEntry> { single };
    }

    private static List<ServiceBackupEntry> LoadBackup(string path)
    {
        try
        {
            return File.Exists(path) ? ParseBackup(File.ReadAllText(path)) : new List<ServiceBackupEntry>();
        }
        catch
        {
            return new List<ServiceBackupEntry>();
        }
    }

    private static string DescribeStart(int start) => start switch
    {
        0 => " boot",
        1 => " system",
        2 => " auto",
        3 => " manual",
        4 => " disabled",
        _ => ""
    };

    private sealed class ServiceBackupEntry
    {
        public string Name { get; set; } = "";
        public int Start { get; set; }
    }
}
