using AnticheatManager.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI;

namespace AnticheatManager.ViewModels;

/// <summary>One profile card on the dashboard.</summary>
public partial class PresetItem : ObservableObject
{
    private static readonly SolidColorBrush RestingBorderBrush = new(Color.FromArgb(255, 35, 35, 44));

    private readonly SolidColorBrush _activeBorderBrush;

    public PresetItem(PresetDefinition definition)
    {
        Definition = definition;

        var accent = definition.Accent;
        AccentBrush = new SolidColorBrush(accent);
        AccentFillBrush = Tint(accent, 32);
        AccentLineBrush = Tint(accent, 72);
        HoverBorderBrush = Tint(accent, 210);
        _activeBorderBrush = Tint(accent, 145);

        var glow = new RadialGradientBrush { Center = new Point(0.9, 0.1), RadiusX = 0.9, RadiusY = 0.9 };
        glow.GradientStops.Add(new GradientStop { Color = Color.FromArgb(34, accent.R, accent.G, accent.B), Offset = 0 });
        glow.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0, 0, 0, 0), Offset = 1 });
        GlowBrush = glow;
    }

    public string Name => Definition.Name;
    public string Tagline => Definition.Tagline;
    public string Glyph => Definition.Glyph;
    public string Summary => Definition.Summary;
    public string AccessibleName => IsActive ? $"{Name} profile, active" : $"{Name} profile";

    public SolidColorBrush AccentBrush { get; }
    public SolidColorBrush AccentFillBrush { get; }
    public SolidColorBrush AccentLineBrush { get; }
    public SolidColorBrush HoverBorderBrush { get; }
    public Brush GlowBrush { get; }
    public SolidColorBrush BorderBrush => IsActive ? _activeBorderBrush : RestingBorderBrush;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Summary))]
    [NotifyPropertyChangedFor(nameof(Chips))]
    public partial PresetDefinition Definition { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BorderBrush))]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial bool IsActive { get; set; }

    [ObservableProperty]
    public partial bool IsEnabled { get; set; } = true;

    public List<PresetChip> Chips
    {
        get
        {
            var chips = new List<PresetChip>();
            Add("SEC", Definition.Security, Color.FromArgb(255, 52, 211, 153));
            Add("FACEIT", Definition.Faceit, Color.FromArgb(255, 251, 146, 60));
            Add("VGK", Definition.Vanguard, Color.FromArgb(255, 251, 113, 133));
            Add("OTHER", Definition.Others, Color.FromArgb(255, 56, 189, 248));
            return chips;

            void Add(string label, ChangeAction action, Color onColor)
            {
                if (action != ChangeAction.Keep)
                {
                    chips.Add(new PresetChip(label, action == ChangeAction.On, onColor));
                }
            }
        }
    }

    private static SolidColorBrush Tint(Color color, byte alpha) =>
        new(Color.FromArgb(alpha, color.R, color.G, color.B));
}

public sealed class PresetChip
{
    public PresetChip(string label, bool isOn, Color onColor)
    {
        Text = $"{label} {(isOn ? "ON" : "OFF")}";
        Foreground = new SolidColorBrush(isOn ? onColor : Color.FromArgb(255, 161, 161, 170));
        Background = new SolidColorBrush(isOn
            ? Color.FromArgb(36, onColor.R, onColor.G, onColor.B)
            : Color.FromArgb(255, 24, 24, 31));
        BorderBrush = isOn ? Background : new SolidColorBrush(Color.FromArgb(255, 38, 38, 48));
    }

    public string Text { get; }
    public SolidColorBrush Foreground { get; }
    public SolidColorBrush Background { get; }
    public SolidColorBrush BorderBrush { get; }
}
