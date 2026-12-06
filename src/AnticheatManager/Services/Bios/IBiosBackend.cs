using AnticheatManager.Models;

namespace AnticheatManager.Services.Bios;

public interface IBiosBackend
{
    string Name { get; }

    bool IsReadOnly { get; }

    Task<bool> IsSupportedAsync(CancellationToken ct = default);

    Task<BiosStatus> GetStatusAsync(CancellationToken ct = default);

    Task<BiosApplyResult> SetSecurityAsync(bool enable, CancellationToken ct = default);

    Task<BiosApplyResult> SetOptionAsync(BiosSetting setting, bool enable, CancellationToken ct = default);
}
