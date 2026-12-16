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

/// <summary>
/// An anticheat found by its service names under HKLM\SYSTEM\CurrentControlSet\Services.
/// Prefixes match case-insensitively. DefaultStart is used on restore when no backup exists.
/// </summary>
public sealed class AnticheatTarget
{
    private AnticheatTarget(string id, string name, string[] prefixes, int defaultStart = 3,
        IReadOnlyDictionary<string, int>? starts = null)
    {
        Id = id;
        Name = name;
        Prefixes = prefixes;
        DefaultStart = defaultStart;
        Starts = starts ?? new Dictionary<string, int>();
    }

    public string Id { get; }
    public string Name { get; }
    public string[] Prefixes { get; }
    public int DefaultStart { get; }
    public IReadOnlyDictionary<string, int> Starts { get; }

    public int StartFor(string service) =>
        Starts.TryGetValue(service.ToLowerInvariant(), out var start) ? start : DefaultStart;

    public static readonly AnticheatTarget Faceit = new("faceit", "FACEIT AC", new[] { "FACEIT" }, defaultStart: 2);

    public static readonly AnticheatTarget Vanguard = new("vanguard", "Riot Vanguard", new[] { "vgc", "vgk" },
        starts: new Dictionary<string, int> { ["vgc"] = 3, ["vgk"] = 0 });

    // Extra anticheats: game-launched (manual start) unless noted. Not touched by profiles.
    public static readonly AnticheatTarget[] Others =
    {
        new("eac", "Easy Anti-Cheat", new[] { "EasyAntiCheat" }),
        new("battleye", "BattlEye", new[] { "BEService", "BEDaisy" }),
        new("eaac", "EA Javelin", new[] { "EAAntiCheat" }),
        new("esea", "ESEA", new[] { "ESEADriver" }),
        new("punkbuster", "PunkBuster", new[] { "PnkBstrA", "PnkBstrB" }, defaultStart: 2),
        new("gameguard", "nProtect GameGuard", new[] { "npggsvc", "GameMon" }),
        new("xigncode", "XIGNCODE3", new[] { "xhunter" }),
        new("mhyprot", "HoYoverse anticheat", new[] { "mhyprot", "HoYoKProtect" }),
        new("ace", "Tencent ACE", new[] { "ACE-BASE", "ACE-GAME", "AntiCheatExpert" }),
        new("equ8", "EQU8", new[] { "EQU8_HELPER" }),
        new("neac", "NetEase Anti-Cheat", new[] { "NeacSafe" }),
        new("denuvo", "Denuvo Anti-Cheat", new[] { "denuvo-anticheat" }),
        new("ricochet", "Ricochet (Call of Duty)", new[] { "atvi-randgrid" }),
        new("tenprotect", "Tencent TenProtect", new[] { "TesSafe", "TP3Helper" })
    };

    public static IEnumerable<AnticheatTarget> All => new[] { Faceit, Vanguard }.Concat(Others);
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
