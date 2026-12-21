using AnticheatManager.Models;

namespace AnticheatManager.Services.Bios;

public interface IBiosBackend
{
    string Name { get; }

    bool IsReadOnly { get; }

    Task<bool> IsSupportedAsync(CancellationToken ct = default);

    Task<BiosStatus> GetStatusAsync(CancellationToken ct = default);

    /// <summary>Applies all requested settings in one pass; true turns a setting on.</summary>
    Task<BiosApplyResult> ApplyAsync(IReadOnlyDictionary<BiosSetting, bool> changes, CancellationToken ct = default);
}
