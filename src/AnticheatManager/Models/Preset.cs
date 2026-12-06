namespace AnticheatManager.Models;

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

public sealed record PresetDefinition(Preset Id, string Name, ChangeAction Security, ChangeAction Faceit, ChangeAction Vanguard)
{
    public string Summary => $"security {Describe(Security)} · FACEIT {Describe(Faceit)} · Vanguard {Describe(Vanguard)}";

    private static string Describe(ChangeAction action) => action switch
    {
        ChangeAction.On => "on",
        ChangeAction.Off => "off",
        _ => "unchanged"
    };
}
