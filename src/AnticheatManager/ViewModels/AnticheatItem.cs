using AnticheatManager.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml.Media;

namespace AnticheatManager.ViewModels;

/// <summary>One row in the "other anticheats" list: any supported anticheat besides FACEIT and Vanguard.</summary>
public partial class AnticheatItem : ObservableObject
{
    public AnticheatItem(AnticheatTarget target) => Target = target;

    public AnticheatTarget Target { get; }

    public string Name => Target.Name;

    [ObservableProperty]
    public partial string Status { get; set; } = "";

    [ObservableProperty]
    public partial string Detail { get; set; } = "";

    [ObservableProperty]
    public partial bool IsInstalled { get; set; }

    [ObservableProperty]
    public partial bool IsOn { get; set; }

    [ObservableProperty]
    public partial SolidColorBrush? Brush { get; set; }

    [ObservableProperty]
    public partial SolidColorBrush? BgBrush { get; set; }
}
