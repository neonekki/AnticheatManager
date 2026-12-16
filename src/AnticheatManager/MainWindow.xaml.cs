using System.Collections.Specialized;
using System.Diagnostics;
using System.Numerics;
using AnticheatManager.Models;
using AnticheatManager.Services.Bios;
using AnticheatManager.ViewModels;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.ApplicationModel.DataTransfer;
using Windows.UI;

namespace AnticheatManager;

public sealed partial class MainWindow : Window
{
    private readonly bool _ready;
    private readonly SolidColorBrush _navActiveBg = new(Color.FromArgb(22, 244, 244, 245));
    private readonly SolidColorBrush _navInactiveBg = new(Colors.Transparent);
    private readonly SolidColorBrush _navActiveBar = new(Color.FromArgb(255, 244, 244, 245));
    private readonly SolidColorBrush _navInactiveBar = new(Colors.Transparent);
    private readonly SolidColorBrush _tabActiveFg = new(Color.FromArgb(255, 250, 250, 250));
    private readonly SolidColorBrush _tabInactiveFg = new(Color.FromArgb(255, 161, 161, 170));

    private readonly SolidColorBrush _presetDefaultBg = new(Color.FromArgb(230, 11, 11, 15));
    private readonly SolidColorBrush _presetHoverBg = new(Color.FromArgb(245, 20, 20, 27));
    private readonly SolidColorBrush _presetDefaultBorder = new(Color.FromArgb(255, 35, 35, 44));
    private readonly SolidColorBrush _normalActiveBorder = new(Color.FromArgb(145, 52, 211, 153));
    private readonly SolidColorBrush _faceitActiveBorder = new(Color.FromArgb(145, 255, 85, 0));
    private readonly SolidColorBrush _valorantActiveBorder = new(Color.FromArgb(145, 255, 70, 85));
    private readonly SolidColorBrush _normalGlowBorder = new(Color.FromArgb(210, 52, 211, 153));
    private readonly SolidColorBrush _faceitGlowBorder = new(Color.FromArgb(210, 255, 85, 0));
    private readonly SolidColorBrush _valorantGlowBorder = new(Color.FromArgb(210, 255, 70, 85));


    public MainViewModel ViewModel { get; }

    public MainWindow()
    {
        ViewModel = new MainViewModel();
        InitializeComponent();

        Title = "Anticheat Manager";
        ConfigureWindowChrome();

        ViewModel.FilteredLog.CollectionChanged += OnLogChanged;
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        SelectTab(0);
        UpdatePresetBorders();
        _ready = true;

        _ = ViewModel.InitializeAsync();
    }

    private void RootGrid_Loaded(object sender, RoutedEventArgs e)
    {
        if (RootGrid.Resources.TryGetValue("PulseStoryboard", out var resource) && resource is Storyboard storyboard)
        {
            storyboard.Begin();
        }
    }

    private void ConfigureWindowChrome()
    {
        try
        {
            ExtendsContentIntoTitleBar = true;
            SetTitleBar(AppTitleBar);

            AppWindow.Resize(new Windows.Graphics.SizeInt32(1180, 800));

            if (AppWindowTitleBar.IsCustomizationSupported())
            {
                var titleBar = AppWindow.TitleBar;
                titleBar.ButtonBackgroundColor = Colors.Transparent;
                titleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
                titleBar.ButtonForegroundColor = Color.FromArgb(255, 228, 228, 231);
                titleBar.ButtonInactiveForegroundColor = Color.FromArgb(255, 113, 113, 122);
                titleBar.ButtonHoverBackgroundColor = Color.FromArgb(26, 255, 255, 255);
                titleBar.ButtonHoverForegroundColor = Colors.White;
                titleBar.ButtonPressedBackgroundColor = Color.FromArgb(44, 255, 255, 255);
            }
        }
        catch
        {
            // Keep default window chrome/size on older hosts.
        }
    }

    private void SelectTab(int index)
    {
        ViewDashboard.Visibility = index == 0 ? Visibility.Visible : Visibility.Collapsed;
        ViewLogs.Visibility = index == 1 ? Visibility.Visible : Visibility.Collapsed;

        TabDashboard.Background = index == 0 ? _navActiveBg : _navInactiveBg;
        TabActivity.Background = index == 1 ? _navActiveBg : _navInactiveBg;

        TabBar0.Background = index == 0 ? _navActiveBar : _navInactiveBar;
        TabBar1.Background = index == 1 ? _navActiveBar : _navInactiveBar;

        TabText0.Foreground = index == 0 ? _tabActiveFg : _tabInactiveFg;
        TabIcon0.Foreground = index == 0 ? _tabActiveFg : _tabInactiveFg;
        TabText1.Foreground = index == 1 ? _tabActiveFg : _tabInactiveFg;
        TabIcon1.Foreground = index == 1 ? _tabActiveFg : _tabInactiveFg;
    }

    private void Nav_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag } && int.TryParse(tag, out var index))
        {
            SelectTab(index);
        }
    }

    private void InteractiveCard_Loaded(object sender, RoutedEventArgs e) => UpdateCenterPoint(sender as UIElement);

    private void InteractiveCard_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateCenterPoint(sender as UIElement);



    private static void UpdateCenterPoint(UIElement? element)
    {
        if (element is FrameworkElement fe && fe.ActualWidth > 0 && fe.ActualHeight > 0)
        {
            element.CenterPoint = new Vector3((float)(fe.ActualWidth / 2.0), (float)(fe.ActualHeight / 2.0), 0f);
        }
    }

    private void PresetCard_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (sender is not Button button || !button.IsEnabled)
        {
            return;
        }

        UpdateCenterPoint(button);
        button.Scale = new Vector3(1.016f, 1.016f, 1f);
        button.Background = _presetHoverBg;
        button.BorderBrush = (button.Tag as string) switch
        {
            "Normal" => _normalGlowBorder,
            "Faceit" => _faceitGlowBorder,
            "Valorant" => _valorantGlowBorder,
            _ => _presetDefaultBorder
        };
    }

    private void PresetCard_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (sender is not Button button)
        {
            return;
        }

        button.Scale = Vector3.One;
        button.Background = _presetDefaultBg;
        button.BorderBrush = GetRestingPresetBorder(button.Tag as string);
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.IsNormalPresetActive)
            or nameof(MainViewModel.IsFaceitPresetActive)
            or nameof(MainViewModel.IsValorantPresetActive)
            or nameof(MainViewModel.ActivePresetLabel))
        {
            UpdatePresetBorders();
        }
    }

    private void UpdatePresetBorders()
    {
        PresetNormalCard.BorderBrush = GetRestingPresetBorder("Normal");
        PresetFaceitCard.BorderBrush = GetRestingPresetBorder("Faceit");
        PresetValorantCard.BorderBrush = GetRestingPresetBorder("Valorant");
    }

    private SolidColorBrush GetRestingPresetBorder(string? tag) => tag switch
    {
        "Normal" when ViewModel.IsNormalPresetActive => _normalActiveBorder,
        "Faceit" when ViewModel.IsFaceitPresetActive => _faceitActiveBorder,
        "Valorant" when ViewModel.IsValorantPresetActive => _valorantActiveBorder,
        _ => _presetDefaultBorder
    };

    private void PresetCard_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (sender is Button button && button.IsEnabled)
        {
            button.Scale = new Vector3(0.985f, 0.985f, 1f);
        }
    }

    private void PresetCard_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (sender is Button button && button.IsEnabled)
        {
            button.Scale = new Vector3(1.016f, 1.016f, 1f);
        }
    }



    private void OnLogChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Add && ViewModel.FilteredLog.Count > 0)
        {
            try
            {
                LogList.ScrollIntoView(ViewModel.FilteredLog[^1]);
            }
            catch
            {
                // The log tab may not be realized yet.
            }
        }
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await ViewModel.RefreshAsync();

    private async void SecurityOn_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            Title = "Turn Windows security on?",
            Content = "Enables VBS and Memory Integrity (HVCI). Requires a reboot.",
            PrimaryButtonText = "Turn On",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
            RequestedTheme = ElementTheme.Dark,
            XamlRoot = Content.XamlRoot
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            await ViewModel.SetSecurityAsync(true);
        }
    }

    private async void SecurityOff_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            Title = "Turn Windows security off?",
            Content = "Disables VBS and Memory Integrity (HVCI) for lower overhead. Requires a reboot.",
            PrimaryButtonText = "Turn Off",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
            RequestedTheme = ElementTheme.Dark,
            XamlRoot = Content.XamlRoot
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            await ViewModel.SetSecurityAsync(false);
        }
    }

    private async void VbsToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_ready || sender is not ToggleSwitch toggle || toggle.IsOn == ViewModel.VbsOn)
        {
            return;
        }

        await ViewModel.SetVbsAsync(toggle.IsOn);
    }

    private async void HvciToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_ready || sender is not ToggleSwitch toggle || toggle.IsOn == ViewModel.HvciOn)
        {
            return;
        }

        await ViewModel.SetHvciAsync(toggle.IsOn);
    }

    private async void BiosIommuToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_ready || sender is not ToggleSwitch toggle || toggle.IsOn == ViewModel.BiosIommuOn)
        {
            return;
        }

        await ViewModel.SetBiosSettingAsync(BiosSetting.Iommu, toggle.IsOn);
    }

    private async void BiosSvmToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_ready || sender is not ToggleSwitch toggle || toggle.IsOn == ViewModel.BiosSvmOn)
        {
            return;
        }

        await ViewModel.SetBiosSettingAsync(BiosSetting.Svm, toggle.IsOn);
    }

    private async void BiosAllOn_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            Title = "Turn all BIOS security on?",
            Content = $"Enables {ViewModel.IommuLabel} and {ViewModel.VirtualizationLabel} in BIOS ({ViewModel.NxLabel} is never touched). Requires a full power cycle (shut down, then power on).",
            PrimaryButtonText = "All On",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
            RequestedTheme = ElementTheme.Dark,
            XamlRoot = Content.XamlRoot
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            await ViewModel.SetAllBiosAsync(true);
        }
    }

    private async void BiosAllOff_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            Title = "Turn all BIOS security off?",
            Content = $"Disables {ViewModel.IommuLabel} and {ViewModel.VirtualizationLabel} in BIOS ({ViewModel.NxLabel} is never touched). Requires a full power cycle (shut down, then power on).",
            PrimaryButtonText = "All Off",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
            RequestedTheme = ElementTheme.Dark,
            XamlRoot = Content.XamlRoot
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            await ViewModel.SetAllBiosAsync(false);
        }
    }

    private async void BiosNxToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_ready || sender is not ToggleSwitch toggle || toggle.IsOn == ViewModel.BiosNxOn)
        {
            return;
        }

        if (!toggle.IsOn)
        {
            var dialog = new ContentDialog
            {
                Title = $"Turn {ViewModel.NxLabel} off in BIOS?",
                Content = "64-bit Windows needs NX / XD. On many boards, mostly Intel, Windows will not boot with it off until you turn it back on in BIOS setup.",
                PrimaryButtonText = "Turn off",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Close,
                RequestedTheme = ElementTheme.Dark,
                XamlRoot = Content.XamlRoot
            };

            if (await dialog.ShowAsync() != ContentDialogResult.Primary)
            {
                toggle.IsOn = true;
                return;
            }
        }

        await ViewModel.SetBiosSettingAsync(BiosSetting.Nx, toggle.IsOn);
    }

    private async void FaceitToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_ready || sender is not ToggleSwitch toggle || toggle.IsOn == ViewModel.FaceitOn)
        {
            return;
        }

        await ViewModel.SetAnticheatAsync(AnticheatTarget.Faceit, toggle.IsOn);
    }

    private async void VanguardToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_ready || sender is not ToggleSwitch toggle || toggle.IsOn == ViewModel.VanguardOn)
        {
            return;
        }

        await ViewModel.SetAnticheatAsync(AnticheatTarget.Vanguard, toggle.IsOn);
    }

    private async void Preset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag } || !Enum.TryParse<Preset>(tag, out var preset))
        {
            return;
        }

        var definition = ViewModel.GetDefinition(preset);
        var dialog = new ContentDialog
        {
            Title = $"Switch to {definition.Name}?",
            Content = $"{char.ToUpper(definition.Summary[0])}{definition.Summary[1..]}.\n\nThe changes take effect after a restart.",
            PrimaryButtonText = "Apply and restart",
            SecondaryButtonText = "Apply",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            RequestedTheme = ElementTheme.Dark,
            XamlRoot = Content.XamlRoot
        };

        var choice = await dialog.ShowAsync();
        if (choice == ContentDialogResult.None)
        {
            return;
        }

        var ok = await ViewModel.ApplyPresetAsync(preset);
        if (choice == ContentDialogResult.Primary && ok)
        {
            await ViewModel.RebootAsync(toFirmware: false);
        }
    }

    private void CopyLog_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var package = new DataPackage();
            package.SetText(ViewModel.GetLogText());
            Clipboard.SetContent(package);
            ViewModel.StatusLine = "Log copied to clipboard";
        }
        catch (Exception ex)
        {
            ViewModel.AddLog($"Clipboard copy failed: {ex.Message}", LogLevel.Warning);
        }
    }

    private void ClearLog_Click(object sender, RoutedEventArgs e) => ViewModel.ClearLog();

    private void OpenDataFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(ViewModel.DataDirectory);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{ViewModel.DataDirectory}\"")
            {
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            ViewModel.AddLog($"Could not open folder: {ex.Message}", LogLevel.Warning);
        }
    }

    private async void Reboot_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            Title = "Restart Windows?",
            Content = "Your PC will restart in 5 seconds. Save any open work first.",
            PrimaryButtonText = "Restart",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
            RequestedTheme = ElementTheme.Dark,
            XamlRoot = Content.XamlRoot
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            await ViewModel.RebootAsync(toFirmware: false);
        }
    }

    private async void RebootToBios_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            Title = "Restart to BIOS?",
            Content = "Your PC will restart immediately into UEFI/BIOS setup. Save any open work first.",
            PrimaryButtonText = "Restart to BIOS",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
            RequestedTheme = ElementTheme.Dark,
            XamlRoot = Content.XamlRoot
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            await ViewModel.RebootAsync(toFirmware: true);
        }
    }
}
