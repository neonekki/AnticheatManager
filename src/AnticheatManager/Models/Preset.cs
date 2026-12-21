using AnticheatManager.Services.Bios;
using Windows.UI;

namespace AnticheatManager.Models;

/// <summary>Saved as a number in settings.json, so only append.</summary>
public enum Preset
{
    Normal,
    Faceit,
    Valorant,
    Tournament,
    Shooter,
    VirtualMachines,
    Secure,
    Offline
}

public enum ChangeAction
{
    On,
    Off,
    Keep
}

/// <param name="Others">Installed anticheats from <see cref="AnticheatTarget.Others"/>.</param>
public sealed record PresetDefinition(
    Preset Id, string Name, string Tagline, string Glyph, Color Accent,
    ChangeAction Security, ChangeAction Bios, ChangeAction Faceit, ChangeAction Vanguard, ChangeAction Others,
    bool NeedsSecureBoot = false)
{
    /// <summary>In display order. The Valorant entry's Security and Bios follow AppSettings.ValorantSecurityOn.</summary>
    public static readonly IReadOnlyList<PresetDefinition> All = new PresetDefinition[]
    {
        new(Preset.Normal, "Normal", "Max FPS · Daily", "\uE7F4", Color.FromArgb(255, 52, 211, 153),
            ChangeAction.Off, ChangeAction.Off, ChangeAction.Off, ChangeAction.Off, ChangeAction.Keep),
        new(Preset.Faceit, "FACEIT", "CS2 Competitive", "\uE945", Color.FromArgb(255, 255, 85, 0),
            ChangeAction.On, ChangeAction.On, ChangeAction.On, ChangeAction.Off, ChangeAction.Keep),
        new(Preset.Valorant, "Valorant", "Riot Vanguard", "\uE7FC", Color.FromArgb(255, 255, 70, 85),
            ChangeAction.Off, ChangeAction.Off, ChangeAction.Off, ChangeAction.On, ChangeAction.Keep),
        new(Preset.Tournament, "Tournament", "FACEIT + Vanguard", "\uE735", Color.FromArgb(255, 251, 191, 36),
            ChangeAction.On, ChangeAction.On, ChangeAction.On, ChangeAction.On, ChangeAction.Keep),
        new(Preset.Shooter, "Battlefield / CoD", "Javelin · Ricochet · EAC", "\uE81D", Color.FromArgb(255, 56, 189, 248),
            ChangeAction.Keep, ChangeAction.On, ChangeAction.Off, ChangeAction.Off, ChangeAction.On, NeedsSecureBoot: true),
        new(Preset.VirtualMachines, "Virtual machines", "WSL2 · VMware · Emulators", "\uE7C4", Color.FromArgb(255, 232, 121, 249),
            ChangeAction.Off, ChangeAction.On, ChangeAction.Off, ChangeAction.Off, ChangeAction.Keep),
        new(Preset.Secure, "Secure daily", "Browsing · Work", "\uE72E", Color.FromArgb(255, 129, 140, 248),
            ChangeAction.On, ChangeAction.On, ChangeAction.Off, ChangeAction.Off, ChangeAction.Keep),
        new(Preset.Offline, "Offline", "Single player · Mods", "\uE709", Color.FromArgb(255, 161, 161, 170),
            ChangeAction.Off, ChangeAction.Off, ChangeAction.Off, ChangeAction.Off, ChangeAction.Off)
    };

    /// <summary>NX follows the profile in both directions, by the owner's choice (see CLAUDE.md).</summary>
    public IReadOnlyDictionary<BiosSetting, bool> BiosChanges => Bios switch
    {
        ChangeAction.On => new Dictionary<BiosSetting, bool>
        {
            [BiosSetting.Iommu] = true,
            [BiosSetting.Svm] = true,
            [BiosSetting.Nx] = true
        },
        ChangeAction.Off => new Dictionary<BiosSetting, bool>
        {
            [BiosSetting.Iommu] = false,
            [BiosSetting.Svm] = false,
            [BiosSetting.Nx] = false
        },
        _ => new Dictionary<BiosSetting, bool>()
    };

    public string Summary => $"Security {Describe(Security)} · BIOS {Describe(Bios)} · FACEIT {Describe(Faceit)}"
        + $" · Vanguard {Describe(Vanguard)} · other anticheats {Describe(Others)}";

    private static string Describe(ChangeAction action) => action switch
    {
        ChangeAction.On => "on",
        ChangeAction.Off => "off",
        _ => "unchanged"
    };
}
