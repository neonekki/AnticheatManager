using System.Text.RegularExpressions;
using AnticheatManager.Models;
using Microsoft.Management.Infrastructure;

namespace AnticheatManager.Services.Bios;

/// <summary>
/// Driverless OEM firmware access. Lenovo and HP expose write methods through their
/// instrumented BIOS WMI providers; Dell's provider is read-only here and falls back to manual steps.
/// </summary>
public sealed class OemWmiBackend : IBiosBackend
{
    private readonly string _vendor;

    public OemWmiBackend(string vendor)
    {
        _vendor = vendor;
    }

    public string Name => $"OEM WMI ({_vendor})";

    public bool IsReadOnly => _vendor == "Dell";

    public Task<bool> IsSupportedAsync(CancellationToken ct = default) => Task.FromResult(_vendor is "Lenovo" or "HP" or "Dell");

    public Task<BiosStatus> GetStatusAsync(CancellationToken ct = default) => Task.Run(() => ReadStatus(), ct);

    private BiosStatus ReadStatus()
    {
        var board = FirmwareInfo.GetBoardInfo();
        var settings = ReadSettings();

        return new BiosStatus
        {
            Backend = Name,
            Vendor = board.Vendor,
            Board = board.Board,
            BiosVersion = board.BiosVersion,
            Iommu = Resolve(settings, BiosCatalog.Get(BiosSetting.Iommu).Patterns),
            Svm = Resolve(settings, BiosCatalog.Get(BiosSetting.Svm).Patterns),
            Nx = Resolve(settings, BiosCatalog.Get(BiosSetting.Nx).Patterns),
            SecureBoot = FirmwareInfo.GetSecureBootText() ?? "Unknown",
            ReadOnly = IsReadOnly,
            Notice = IsReadOnly
                ? "This OEM firmware provider is read-only. Use the manual steps (Reboot to BIOS) to change firmware settings."
                : null,
            ManualActions = IsReadOnly ? ManualSteps() : Array.Empty<string>()
        };
    }

    public Task<BiosApplyResult> ApplyAsync(IReadOnlyDictionary<BiosSetting, bool> changes, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            if (IsReadOnly)
            {
                return BiosApplyResult.NotSupported(
                    $"{_vendor} firmware writes are not supported by this backend. Change the settings manually in firmware setup.");
            }

            if (changes.Count == 0)
            {
                return BiosApplyResult.Ok("no BIOS changes requested");
            }

            try
            {
                var settings = ReadSettings();
                var messages = new List<string>();
                var anyOk = false;
                var anyChanged = false;
                var anyRejected = false;

                using var session = CimSession.Create(null);

                foreach (var (setting, _, patterns) in BiosCatalog.All)
                {
                    if (!changes.TryGetValue(setting, out var enable))
                    {
                        continue;
                    }

                    var (found, ok, changed) = ApplySetting(
                        session, settings, BiosCatalog.LabelFor(setting), patterns, enable, messages);
                    anyOk |= ok;
                    anyChanged |= changed;
                    anyRejected |= found && !ok;
                }

                var saved = true;
                if (anyChanged && _vendor == "Lenovo")
                {
                    saved = SaveLenovo(session);
                    if (!saved)
                    {
                        messages.Add("Lenovo firmware did not save the changes");
                    }
                }

                var summary = string.Join("; ", messages);
                return anyOk && !anyRejected && saved
                    ? BiosApplyResult.Ok(summary + (anyChanged ? " (reboot required)" : ""))
                    : BiosApplyResult.Failed(summary);
            }
            catch (Exception ex)
            {
                return BiosApplyResult.Failed($"{_vendor} WMI write failed: {ex.Message}");
            }
        }, ct);
    }

    private (bool Found, bool Ok, bool Changed) ApplySetting(
        CimSession session,
        IReadOnlyList<(string Name, string Value)> settings,
        string label,
        string[] patterns,
        bool enable,
        List<string> messages)
    {
        var match = settings.FirstOrDefault(setting =>
            patterns.Any(pattern => Regex.IsMatch(setting.Name, pattern, RegexOptions.IgnoreCase)));

        if (match.Name is null)
        {
            messages.Add($"{label}: setting not exposed by firmware");
            return (false, false, false);
        }

        var target = enable ? "Enabled" : "Disabled";
        if (FirmwareInfo.NormalizeToggle(match.Value) == (enable ? "On" : "Off"))
        {
            messages.Add($"{label}: already {target}");
            return (true, true, false);
        }

        var written = _vendor switch
        {
            "Lenovo" => InvokeLenovo(session, match.Name, target),
            "HP" => InvokeHp(session, match.Name, target),
            _ => false
        };

        if (!written)
        {
            messages.Add($"{label}: firmware rejected {match.Name}");
            return (true, false, false);
        }

        messages.Add($"{label}: {match.Name} -> {target}");
        return (true, true, true);
    }

    private List<(string Name, string Value)> ReadSettings()
    {
        var settings = new List<(string Name, string Value)>();

        try
        {
            using var session = CimSession.Create(null);

            switch (_vendor)
            {
                case "Lenovo":
                    foreach (var instance in session.QueryInstances(@"root\wmi", "WQL", "SELECT * FROM Lenovo_BiosSetting"))
                    {
                        var raw = instance.CimInstanceProperties["CurrentSetting"]?.Value?.ToString() ?? "";
                        var comma = raw.IndexOf(',');
                        if (comma > 0)
                        {
                            settings.Add((raw[..comma].Trim(), raw[(comma + 1)..].Trim()));
                        }
                    }

                    break;

                case "HP":
                    foreach (var instance in session.QueryInstances(@"root\HP\InstrumentedBIOS", "WQL", "SELECT * FROM HP_BIOSSetting"))
                    {
                        var name = instance.CimInstanceProperties["Name"]?.Value?.ToString();
                        var value = instance.CimInstanceProperties["Value"]?.Value?.ToString();
                        if (!string.IsNullOrWhiteSpace(name))
                        {
                            settings.Add((name.Trim(), value?.Trim() ?? ""));
                        }
                    }

                    break;

                case "Dell":
                    foreach (var instance in session.QueryInstances(@"root\dell\sysman", "WQL", "SELECT * FROM Dell_SMBIOSEnumeration"))
                    {
                        var name = instance.CimInstanceProperties["AttributeName"]?.Value?.ToString()
                            ?? instance.CimInstanceProperties["Name"]?.Value?.ToString();
                        var value = instance.CimInstanceProperties["CurrentValue"]?.Value?.ToString()
                            ?? instance.CimInstanceProperties["Value"]?.Value?.ToString();
                        if (!string.IsNullOrWhiteSpace(name))
                        {
                            settings.Add((name.Trim(), value?.Trim() ?? ""));
                        }
                    }

                    break;
            }
        }
        catch
        {
            // Unsupported provider or access denied; the caller shows the manual fallback.
        }

        return settings;
    }

    private static bool InvokeLenovo(CimSession session, string name, string value)
    {
        var instance = session
            .QueryInstances(@"root\wmi", "WQL", "SELECT * FROM Lenovo_SetBiosSetting")
            .FirstOrDefault();

        if (instance is null)
        {
            return false;
        }

        var parameters = new CimMethodParametersCollection
        {
            CimMethodParameter.Create("parameter", $"{name},{value}", CimType.String, CimFlags.In)
        };

        var result = session.InvokeMethod(@"root\wmi", instance, "SetBiosSetting", parameters);
        return IsSuccess(result);
    }

    private static bool SaveLenovo(CimSession session)
    {
        var instance = session
            .QueryInstances(@"root\wmi", "WQL", "SELECT * FROM Lenovo_SaveBiosSettings")
            .FirstOrDefault();

        if (instance is null)
        {
            return false;
        }

        var parameters = new CimMethodParametersCollection
        {
            CimMethodParameter.Create("parameter", "x,ACPI", CimType.String, CimFlags.In)
        };

        var result = session.InvokeMethod(@"root\wmi", instance, "SaveBiosSettings", parameters);
        return IsSuccess(result);
    }

    private static bool InvokeHp(CimSession session, string name, string value)
    {
        var instance = session
            .QueryInstances(@"root\HP\InstrumentedBIOS", "WQL", "SELECT * FROM HP_BIOSSettingInterface")
            .FirstOrDefault();

        if (instance is null)
        {
            return false;
        }

        var parameters = new CimMethodParametersCollection
        {
            CimMethodParameter.Create("Name", name, CimType.String, CimFlags.In),
            CimMethodParameter.Create("Value", value, CimType.String, CimFlags.In),
            CimMethodParameter.Create("Password", "", CimType.String, CimFlags.In)
        };

        var result = session.InvokeMethod(@"root\HP\InstrumentedBIOS", instance, "SetBIOSSetting", parameters);
        return IsSuccess(result);
    }

    private static bool IsSuccess(CimMethodResult result)
    {
        // Both vendors report through an out parameter named "return": HP a number, Lenovo a
        // text such as "Success" or "Access Denied".
        var value = (result.OutParameters["return"] ?? result.ReturnValue)?.Value;
        return value switch
        {
            null => true,
            string text => text.Trim() is "0" || text.Trim().Equals("Success", StringComparison.OrdinalIgnoreCase),
            _ => Convert.ToInt32(value) == 0
        };
    }

    private static string Resolve(IReadOnlyList<(string Name, string Value)> settings, string[] patterns)
    {
        if (settings.Count == 0)
        {
            return "Unavailable";
        }

        var match = settings.FirstOrDefault(setting =>
            patterns.Any(pattern => Regex.IsMatch(setting.Name, pattern, RegexOptions.IgnoreCase)));

        return string.IsNullOrWhiteSpace(match.Name)
            ? "Not found"
            : FirmwareInfo.NormalizeToggle(match.Value);
    }

    private static IReadOnlyList<string> ManualSteps() => new[]
    {
        "Enter firmware setup (Reboot to BIOS) and open virtualization/security settings.",
        $"Enable/disable {FirmwareInfo.VirtualizationLabel}.",
        $"Enable/disable {FirmwareInfo.IommuLabel}.",
        $"Enable/disable {FirmwareInfo.NxLabel} / Execute Disable."
    };
}
