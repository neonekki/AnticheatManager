using AnticheatManager.Services.Bios;
using Windows.UI;

namespace AnticheatManager.Models;

/// <summary>Saved as a number in settings.json, so only append.</summary>
public enum Preset
{
    Normal,
    Faceit,
    Valorant
}

public enum ChangeAction
{
    On,
    Off,
    Keep
}

public sealed record PresetDefinition(
    Preset Id, string Name, string Tagline, string Glyph, Color Accent,
    ChangeAction Security, ChangeAction Bios, ChangeAction Faceit, ChangeAction Vanguard)
{
    /// <summary>In display order. The Valorant entry's Security and Bios follow AppSettings.ValorantSecurityOn.</summary>
    public static readonly IReadOnlyList<PresetDefinition> All = new PresetDefinition[]
    {
        new(Preset.Normal, "Normal", "Max FPS · Daily", "\uE7F4", Color.FromArgb(255, 52, 211, 153),
            ChangeAction.Off, ChangeAction.Off, ChangeAction.Off, ChangeAction.Off),
        new(Preset.Faceit, "FACEIT", "CS2 Competitive", "\uE945", Color.FromArgb(255, 255, 85, 0),
            ChangeAction.On, ChangeAction.On, ChangeAction.On, ChangeAction.Off),
        new(Preset.Valorant, "Valorant", "Riot Vanguard", "\uE7FC", Color.FromArgb(255, 255, 70, 85),
            ChangeAction.Off, ChangeAction.Off, ChangeAction.Off, ChangeAction.On)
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
        + $" · Vanguard {Describe(Vanguard)}";

    private static string Describe(ChangeAction action) => action switch
    {
        ChangeAction.On => "on",
        ChangeAction.Off => "off",
        _ => "unchanged"
    };
}
