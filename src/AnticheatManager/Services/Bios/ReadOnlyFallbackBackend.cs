using AnticheatManager.Models;

namespace AnticheatManager.Services.Bios;

public sealed class ReadOnlyFallbackBackend : IBiosBackend
{
    private readonly string? _reason;

    public ReadOnlyFallbackBackend(string? reason = null)
    {
        _reason = reason;
    }

    public string Name => "Read-only inspection";

    public bool IsReadOnly => true;

    public Task<bool> IsSupportedAsync(CancellationToken ct = default) => Task.FromResult(true);

    public Task<BiosStatus> GetStatusAsync(CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
        var board = FirmwareInfo.GetBoardInfo();

        var status = new BiosStatus
        {
            Backend = Name,
            Vendor = board.Vendor,
            Board = board.Board,
            BiosVersion = board.BiosVersion,
            Svm = FirmwareInfo.QueryProcessorVirtualizationFirmwareEnabled() ?? "Unknown",
            Iommu = "Unknown (firmware)",
            Nx = FirmwareInfo.QueryDataExecutionPrevention() ?? "Unknown",
            SecureBoot = FirmwareInfo.GetSecureBootText() ?? "Unknown",
            ReadOnly = true,
            Notice = string.IsNullOrWhiteSpace(_reason)
                ? "Automatic BIOS writes are unavailable on this hardware. Apply the firmware settings below manually."
                : $"{_reason} Apply the firmware settings below manually.",
            ManualActions = ManualSteps()
        };

        return status;
        });
    }

    public Task<BiosApplyResult> SetSecurityAsync(bool enable, CancellationToken ct = default)
    {
        return Task.FromResult(BiosApplyResult.NotSupported(
            "No automatic BIOS backend is available. Use the manual steps and Reboot to BIOS."));
    }

    public Task<BiosApplyResult> SetOptionAsync(BiosSetting setting, bool enable, CancellationToken ct = default)
    {
        return Task.FromResult(BiosApplyResult.NotSupported(
            "No automatic BIOS backend is available. Use the manual steps and Reboot to BIOS."));
    }

    private static IReadOnlyList<string> ManualSteps() => new[]
    {
        $"Enter firmware setup (Reboot to BIOS button) and enable/disable CPU virtualization ({FirmwareInfo.VirtualizationLabel}).",
        $"Enable/disable {FirmwareInfo.IommuLabel}.",
        $"Enable/disable {FirmwareInfo.NxLabel} / Execute Disable.",
        "Secure Boot: enable it only if your anticheat requires it."
    };
}
