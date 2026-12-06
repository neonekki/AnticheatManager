namespace AnticheatManager.Models;

public sealed record StepResult(string Name, bool Success, string Detail)
{
    public static StepResult Ok(string name, string detail = "ok") => new(name, true, detail);
    public static StepResult Fail(string name, string detail) => new(name, false, detail);
}

public sealed record WindowsSecurityStatus
{
    public int? VbsLiveStatus { get; init; }
    public bool HvciRunning { get; init; }
    public bool? VbsRegistryEnabled { get; init; }
    public bool? HvciRegistryEnabled { get; init; }
    public bool PendingReboot { get; init; }

    public string VbsText => VbsLiveStatus switch
    {
        2 => "On",
        1 => "Enabled, not running",
        null => "Unknown",
        _ => "Off"
    };
}

public enum AnticheatTarget
{
    Faceit,
    Vanguard
}

public sealed record AnticheatStatus
{
    public string Name { get; init; } = "";
    public bool Installed { get; init; }
    public bool Disabled { get; init; }
    public bool Running { get; init; }
    public IReadOnlyList<string> Services { get; init; } = Array.Empty<string>();
    public string Detail { get; init; } = "";

    public bool Enabled => Installed && !Disabled;

    public string Display => !Installed ? "Not installed"
        : Disabled ? "Disabled"
        : Running ? "Running" : "Enabled, not running";
}

public sealed record BiosStatus
{
    public string Backend { get; init; } = "";
    public string Vendor { get; init; } = "";
    public string Board { get; init; } = "";
    public string BiosVersion { get; init; } = "";
    public string Iommu { get; init; } = "Unknown";
    public string Svm { get; init; } = "Unknown";
    public string Nx { get; init; } = "Unknown";
    public string SecureBoot { get; init; } = "Unknown";
    public bool ReadOnly { get; init; }
    public string? Notice { get; init; }
    public IReadOnlyList<string> ManualActions { get; init; } = Array.Empty<string>();
}

public sealed record BiosApplyResult(bool Success, bool Unsupported, string Message)
{
    public static BiosApplyResult Ok(string message) => new(true, false, message);
    public static BiosApplyResult Failed(string message) => new(false, false, message);
    public static BiosApplyResult NotSupported(string message) => new(false, true, message);
}
