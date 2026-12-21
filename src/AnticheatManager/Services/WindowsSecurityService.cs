using AnticheatManager.Models;
using Microsoft.Management.Infrastructure;
using Microsoft.Win32;

namespace AnticheatManager.Services;

/// <summary>
/// Ports the DeviceGuard / HVCI registry toggles from ACManager.bat and the live status
/// query from acsvc.ps1 (Win32_DeviceGuard). Boot configuration (BCD) is never modified.
/// </summary>
public sealed class WindowsSecurityService
{
    private const string DeviceGuardKey = @"SYSTEM\CurrentControlSet\Control\DeviceGuard";
    private const string HvciKey = @"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity";
    // Group Policy values here override the Control keys, so an existing policy is kept in step.
    private const string PolicyKey = @"SOFTWARE\Policies\Microsoft\Windows\DeviceGuard";
    private const string DeviceGuardClass = "Win32_DeviceGuard";
    private const string DeviceGuardNamespace = @"root\Microsoft\Windows\DeviceGuard";

    public Task<WindowsSecurityStatus> GetStatusAsync() => Task.Run(QueryStatus);

    private static WindowsSecurityStatus QueryStatus()
    {
        var (vbs, hvci) = QueryLiveDeviceGuard();
        var vbsReg = ReadDword(DeviceGuardKey, "EnableVirtualizationBasedSecurity");
        var hvciReg = ReadDword(HvciKey, "Enabled");

        var vbsRegistryOn = vbsReg.HasValue && vbsReg.Value != 0;
        var hvciRegistryOn = hvciReg.HasValue && hvciReg.Value != 0;
        var liveVbsOn = vbs == 2;

        // HVCI on forces VBS on, so VBS is wanted when either key asks for it.
        // Missing keys or an unreadable live state mean "no change requested", never "reboot needed".
        var pending = vbs is not null
            && ((vbsReg.HasValue || hvciReg.HasValue) && (vbsRegistryOn || hvciRegistryOn) != liveVbsOn
                || hvciReg.HasValue && hvciRegistryOn != hvci);

        return new WindowsSecurityStatus
        {
            VbsLiveStatus = vbs,
            HvciRunning = hvci,
            VbsRegistryEnabled = vbsReg.HasValue ? vbsRegistryOn : null,
            HvciRegistryEnabled = hvciReg.HasValue ? hvciRegistryOn : null,
            PendingReboot = pending
        };
    }

    public Task<IReadOnlyList<StepResult>> ApplyAsync(bool enable) =>
        Task.Run<IReadOnlyList<StepResult>>(() => new[] { SetVbs(enable), SetHvci(enable) });

    public Task<StepResult> SetVbsAsync(bool enable) => Task.Run(() => SetVbs(enable));

    public Task<StepResult> SetHvciAsync(bool enable) => Task.Run(() => SetHvci(enable));

    private static StepResult SetVbs(bool enable)
    {
        var policyFailure = MirrorPolicy("EnableVirtualizationBasedSecurity", enable ? 1 : 0);
        var step = WriteDword(DeviceGuardKey, "EnableVirtualizationBasedSecurity", enable ? 1 : 0,
            "DeviceGuard.EnableVirtualizationBasedSecurity");
        return policyFailure ?? step;
    }

    private static StepResult SetHvci(bool enable)
    {
        // Policy value 2 = on without UEFI lock, so the app can turn it off again later.
        var policyFailure = MirrorPolicy("HypervisorEnforcedCodeIntegrity", enable ? 2 : 0);
        var step = WriteDword(HvciKey, "Enabled", enable ? 1 : 0, "HypervisorEnforcedCodeIntegrity.Enabled");
        return policyFailure ?? step;
    }

    private static StepResult? MirrorPolicy(string name, int value)
    {
        if (!ReadDword(PolicyKey, name).HasValue)
        {
            return null;
        }

        var step = WriteDword(PolicyKey, name, value, "Policy." + name);
        return step.Success ? null : step;
    }

    private static (int? Vbs, bool Hvci) QueryLiveDeviceGuard()
    {
        try
        {
            using var session = CimSession.Create(null);
            var instance = session
                .QueryInstances(DeviceGuardNamespace, "WQL", $"SELECT VirtualizationBasedSecurityStatus, SecurityServicesRunning FROM {DeviceGuardClass}")
                .FirstOrDefault();

            if (instance is null)
            {
                return (null, false);
            }

            var vbsValue = instance.CimInstanceProperties["VirtualizationBasedSecurityStatus"]?.Value;
            int? vbs = vbsValue is null ? null : Convert.ToInt32(vbsValue);

            var services = instance.CimInstanceProperties["SecurityServicesRunning"]?.Value as uint[]
                ?? Array.Empty<uint>();

            return (vbs, services.Contains(2u));
        }
        catch
        {
            return (null, false);
        }
    }

    private static int? ReadDword(string subKey, string name)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = baseKey.OpenSubKey(subKey);
            return key?.GetValue(name) is int value ? value : null;
        }
        catch
        {
            return null;
        }
    }

    private static StepResult WriteDword(string subKey, string name, int value, string label)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = baseKey.CreateSubKey(subKey, writable: true);
            if (key is null)
            {
                return StepResult.Fail(label, "could not open registry key");
            }

            key.SetValue(name, value, RegistryValueKind.DWord);
            return StepResult.Ok(label, value.ToString());
        }
        catch (Exception ex)
        {
            return StepResult.Fail(label, ex.Message);
        }
    }
}
