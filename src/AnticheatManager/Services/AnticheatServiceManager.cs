using System.ServiceProcess;
using System.Text.Json;
using AnticheatManager.Models;
using Microsoft.Win32;

namespace AnticheatManager.Services;

public sealed class AnticheatServiceManager
{
    private const string ServicesRoot = @"SYSTEM\CurrentControlSet\Services";
    private static readonly Dictionary<string, int> DefaultStarts = new(StringComparer.OrdinalIgnoreCase)
    {
        ["vgc"] = 3, // Manual
        ["vgk"] = 0  // Boot
    };

    private readonly string _dataDirectory;

    public AnticheatServiceManager(string dataDirectory)
    {
        _dataDirectory = dataDirectory;
        Directory.CreateDirectory(_dataDirectory);
    }

    public static string DisplayName(AnticheatTarget target) => target == AnticheatTarget.Faceit ? "FACEIT AC" : "Vanguard";

    public IReadOnlyList<string> GetTargetServices(AnticheatTarget target)
    {
        try
        {
            using var services = OpenServices();
            if (services is null)
            {
                return Array.Empty<string>();
            }

            if (target == AnticheatTarget.Faceit)
            {
                return services.GetSubKeyNames()
                    .Where(name => name.Contains("faceit", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }

            var found = new List<string>();
            foreach (var name in new[] { "vgc", "vgk" })
            {
                using var probe = services.OpenSubKey(name);
                if (probe is not null)
                {
                    found.Add(name);
                }
            }

            return found;
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    public async Task<AnticheatStatus> GetStatusAsync(AnticheatTarget target)
    {
        var names = GetTargetServices(target);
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

    public async Task<IReadOnlyList<StepResult>> SetEnabledAsync(AnticheatTarget target, bool enable)
    {
        var names = GetTargetServices(target);
        if (names.Count == 0)
        {
            return new[] { StepResult.Ok($"{DisplayName(target)}: not installed, nothing to do") };
        }

        var label = target == AnticheatTarget.Faceit ? "faceit" : "vanguard";
        var backupPath = Path.Combine(_dataDirectory, $"backup_{label}.json");
        var steps = new List<StepResult>();

        if (!enable)
        {
            if (!File.Exists(backupPath) && !TryWriteBackup(backupPath, names))
            {
                // Without a snapshot the original Start values would be lost for good,
                // so leave every service untouched and report the failure.
                return new[]
                {
                    StepResult.Fail("backup",
                        $"could not write {backupPath}; no services were changed")
                };
            }

            foreach (var name in names)
            {
                await TryStopServiceAsync(name);

                try
                {
                    using var key = OpenServiceKey(name, writable: true);
                    if (key is null)
                    {
                        steps.Add(StepResult.Fail($"disable {name}", "could not open service key"));
                        continue;
                    }

                    key.SetValue("Start", 4, RegistryValueKind.DWord);
                    steps.Add(StepResult.Ok($"disabled {name} (Start=4)"));
                }
                catch (Exception ex)
                {
                    steps.Add(StepResult.Fail($"disable {name}", ex.Message));
                }
            }

            return steps;
        }

        var backup = LoadBackup(backupPath);
        var allOk = true;

        foreach (var name in names)
        {
            var value = DefaultStarts.TryGetValue(name, out var fallback) ? fallback : 2;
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
                steps.Add(StepResult.Ok($"restored {name} (Start={value})"));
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

    private static async Task TryStopServiceAsync(string name)
    {
        try
        {
            using var controller = new ServiceController(name);
            if (controller.Status != ServiceControllerStatus.Stopped)
            {
                controller.Stop();
                controller.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(10));
            }

            return;
        }
        catch
        {
            // Drivers and protected services reject ServiceController.Stop; fall back to sc.exe.
        }

        try
        {
            await ProcessRunner.RunAsync("sc.exe", $"stop \"{name}\"", TimeSpan.FromSeconds(15));
        }
        catch
        {
            // A service that cannot stop now will still be disabled after the reboot.
        }
    }

    private static bool TryWriteBackup(string path, IReadOnlyList<string> names)
    {
        try
        {
            var entries = names
                .Select(name => new ServiceBackupEntry { Name = name, Start = GetStartValue(name) })
                .ToList();

            File.WriteAllText(path, JsonSerializer.Serialize(entries, new JsonSerializerOptions { WriteIndented = true }));
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static List<ServiceBackupEntry> LoadBackup(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return new List<ServiceBackupEntry>();
            }

            var json = File.ReadAllText(path);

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
