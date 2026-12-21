using System.Collections.ObjectModel;
using System.Diagnostics;
using AnticheatManager.Models;
using AnticheatManager.Services;
using AnticheatManager.Services.Bios;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace AnticheatManager.ViewModels;

public partial class MainViewModel : ObservableObject
{
    private readonly SettingsService _settingsService = new();
    private readonly WindowsSecurityService _windows = new();
    private readonly AnticheatServiceManager _anticheat;
    private readonly string _toolDirectory;
    private readonly string _workingDirectory;
    private readonly AppSettings _settings;

    private readonly SolidColorBrush _greenFg = new(Color.FromArgb(255, 52, 211, 153));
    private readonly SolidColorBrush _greenBg = new(Color.FromArgb(34, 52, 211, 153));
    private readonly SolidColorBrush _cyanFg = new(Color.FromArgb(255, 56, 189, 248));
    private readonly SolidColorBrush _cyanBg = new(Color.FromArgb(34, 56, 189, 248));
    private readonly SolidColorBrush _amberFg = new(Color.FromArgb(255, 251, 191, 36));
    private readonly SolidColorBrush _amberBg = new(Color.FromArgb(34, 251, 191, 36));
    private readonly SolidColorBrush _roseFg = new(Color.FromArgb(255, 251, 113, 133));
    private readonly SolidColorBrush _roseBg = new(Color.FromArgb(34, 251, 113, 133));
    private readonly SolidColorBrush _mutedFg = new(Color.FromArgb(255, 161, 161, 170));
    private readonly SolidColorBrush _mutedBg = new(Color.FromArgb(26, 161, 161, 170));

    private IBiosBackend? _bios;
    private string _biosSignature = "";
    private string? _liveSvm;
    private readonly SemaphoreSlim _biosGate = new(1, 1);
    private bool _initializing = true;

    public MainViewModel()
    {
        _settings = _settingsService.Load();
        SettingsService.EnsureDataDirectory();

        _workingDirectory = SettingsService.DataDirectory;
        _toolDirectory = ResolveToolDirectory();
        _anticheat = new AnticheatServiceManager(_workingDirectory);

        ValorantSecurityOn = _settings.ValorantSecurityOn;
        AttemptBiosWrites = _settings.AttemptBiosWrites;

        foreach (var definition in PresetDefinition.All)
        {
            Presets.Add(new PresetItem(definition));
        }

        SyncValorantPreset();
        ActivePresetLabel = "Checking…";

        BiosBackendBrush = _mutedFg;
        BiosBackendBgBrush = _mutedBg;
        BiosIommuBrush = _mutedFg;
        BiosIommuBgBrush = _mutedBg;
        BiosSvmBrush = _mutedFg;
        BiosSvmBgBrush = _mutedBg;
        BiosNxBrush = _mutedFg;
        BiosNxBgBrush = _mutedBg;
        SecureBootBrush = _mutedFg;
        SecureBootBgBrush = _mutedBg;
        VbsBrush = _mutedFg;
        VbsBgBrush = _mutedBg;
        HvciBrush = _mutedFg;
        HvciBgBrush = _mutedBg;
        PendingRebootBrush = _mutedFg;
        PendingRebootBgBrush = _mutedBg;
        FaceitBrush = _mutedFg;
        FaceitBgBrush = _mutedBg;
        VanguardBrush = _mutedFg;
        VanguardBgBrush = _mutedBg;
        SecuritySuiteBrush = _mutedFg;
        SecuritySuiteBgBrush = _mutedBg;

        StatusLine = "Starting…";
        LastLogMessage = "Starting system scan…";
        BiosBackendText = "Detecting…";
        BiosBackendBadgeText = "SCANNING";
        BoardInfo = "—";
        BiosVersion = "—";
        CpuPlatform = "Detecting…";
        CpuName = "";
        VirtualizationLabel = "SVM / Intel VT-x";
        IommuLabel = "IOMMU / Intel VT-d";
        NxLabel = "NX / XD";
        BiosIommu = "—";
        BiosSvm = "—";
        BiosNx = "—";
        SecureBoot = "—";
        BiosNotice = "";
        ManualActions = "";
        VbsText = "—";
        HvciText = "—";
        PendingRebootText = "Checking…";
        PendingRebootBadgeText = "CHECKING";
        FaceitStatus = "—";
        FaceitDetail = "Checking…";
        VanguardStatus = "—";
        VanguardDetail = "Checking…";
        SecuritySuiteBadgeText = "SCANNING";
        SecuritySuiteSummary = "Checking Windows security…";
        BiosCapabilitySummary = "Detecting BIOS interface…";

        _initializing = false;
    }

    public ObservableCollection<LogEntry> Log { get; } = new();
    public ObservableCollection<LogEntry> FilteredLog { get; } = new();
    public ObservableCollection<string> ManualActionItems { get; } = new();
    public ObservableCollection<AnticheatItem> OtherAnticheats { get; } = new();
    public ObservableCollection<PresetItem> Presets { get; } = new();

    [ObservableProperty]
    public partial string ActivePresetLabel { get; set; }

    [ObservableProperty]
    public partial bool HasOtherAnticheats { get; set; }

    /// <summary>True when any installed anticheat is disabled, so "Restore all" has work to do.</summary>
    [ObservableProperty]
    public partial bool CanRestoreAnticheats { get; set; }

    [ObservableProperty]
    public partial string StatusLine { get; set; }
    [ObservableProperty]
    public partial string LastLogMessage { get; set; }
    [ObservableProperty]
    public partial bool IsBusy { get; set; }
    [ObservableProperty]
    public partial bool IsBiosBusy { get; set; }

    [ObservableProperty]
    public partial string BiosBackendText { get; set; }
    [ObservableProperty]
    public partial string BiosBackendBadgeText { get; set; }
    [ObservableProperty]
    public partial SolidColorBrush BiosBackendBrush { get; set; }
    [ObservableProperty]
    public partial SolidColorBrush BiosBackendBgBrush { get; set; }

    [ObservableProperty]
    public partial string BoardInfo { get; set; }
    [ObservableProperty]
    public partial string BiosVersion { get; set; }
    [ObservableProperty]
    public partial string CpuPlatform { get; set; }
    [ObservableProperty]
    public partial string CpuName { get; set; }
    [ObservableProperty]
    public partial string VirtualizationLabel { get; set; }
    [ObservableProperty]
    public partial string IommuLabel { get; set; }
    [ObservableProperty]
    public partial string NxLabel { get; set; }

    [ObservableProperty]
    public partial string BiosIommu { get; set; }
    [ObservableProperty]
    public partial SolidColorBrush BiosIommuBrush { get; set; }
    [ObservableProperty]
    public partial SolidColorBrush BiosIommuBgBrush { get; set; }

    [ObservableProperty]
    public partial string BiosSvm { get; set; }
    [ObservableProperty]
    public partial SolidColorBrush BiosSvmBrush { get; set; }
    [ObservableProperty]
    public partial SolidColorBrush BiosSvmBgBrush { get; set; }

    [ObservableProperty]
    public partial string BiosNx { get; set; }
    [ObservableProperty]
    public partial SolidColorBrush BiosNxBrush { get; set; }
    [ObservableProperty]
    public partial SolidColorBrush BiosNxBgBrush { get; set; }

    [ObservableProperty]
    public partial string SecureBoot { get; set; }
    [ObservableProperty]
    public partial SolidColorBrush SecureBootBrush { get; set; }
    [ObservableProperty]
    public partial SolidColorBrush SecureBootBgBrush { get; set; }

    [ObservableProperty]
    public partial string BiosNotice { get; set; }
    [ObservableProperty]
    public partial bool HasBiosNotice { get; set; }
    [ObservableProperty]
    public partial string ManualActions { get; set; }
    [ObservableProperty]
    public partial bool HasManualActions { get; set; }

    [ObservableProperty]
    public partial string VbsText { get; set; }
    [ObservableProperty]
    public partial SolidColorBrush VbsBrush { get; set; }
    [ObservableProperty]
    public partial SolidColorBrush VbsBgBrush { get; set; }

    [ObservableProperty]
    public partial string HvciText { get; set; }
    [ObservableProperty]
    public partial SolidColorBrush HvciBrush { get; set; }
    [ObservableProperty]
    public partial SolidColorBrush HvciBgBrush { get; set; }

    [ObservableProperty]
    public partial string PendingRebootText { get; set; }
    [ObservableProperty]
    public partial string PendingRebootBadgeText { get; set; }
    [ObservableProperty]
    public partial bool PendingReboot { get; set; }
    [ObservableProperty]
    public partial SolidColorBrush PendingRebootBrush { get; set; }
    [ObservableProperty]
    public partial SolidColorBrush PendingRebootBgBrush { get; set; }

    [ObservableProperty]
    public partial string FaceitStatus { get; set; }
    [ObservableProperty]
    public partial string FaceitDetail { get; set; }
    [ObservableProperty]
    public partial bool FaceitInstalled { get; set; }
    [ObservableProperty]
    public partial SolidColorBrush FaceitBrush { get; set; }
    [ObservableProperty]
    public partial SolidColorBrush FaceitBgBrush { get; set; }

    [ObservableProperty]
    public partial string VanguardStatus { get; set; }
    [ObservableProperty]
    public partial string VanguardDetail { get; set; }
    [ObservableProperty]
    public partial bool VanguardInstalled { get; set; }
    [ObservableProperty]
    public partial SolidColorBrush VanguardBrush { get; set; }
    [ObservableProperty]
    public partial SolidColorBrush VanguardBgBrush { get; set; }

    [ObservableProperty]
    public partial string SecuritySuiteBadgeText { get; set; }
    [ObservableProperty]
    public partial string SecuritySuiteSummary { get; set; }
    [ObservableProperty]
    public partial SolidColorBrush SecuritySuiteBrush { get; set; }
    [ObservableProperty]
    public partial SolidColorBrush SecuritySuiteBgBrush { get; set; }
    [ObservableProperty]
    public partial string BiosCapabilitySummary { get; set; }

    [ObservableProperty]
    public partial bool SecurityOn { get; set; }
    [ObservableProperty]
    public partial bool FaceitOn { get; set; }
    [ObservableProperty]
    public partial bool VanguardOn { get; set; }

    [ObservableProperty]
    public partial bool VbsOn { get; set; }
    [ObservableProperty]
    public partial bool HvciOn { get; set; }
    [ObservableProperty]
    public partial bool BiosIommuOn { get; set; }
    [ObservableProperty]
    public partial bool BiosSvmOn { get; set; }
    [ObservableProperty]
    public partial bool BiosNxOn { get; set; }

    [ObservableProperty]
    public partial bool ValorantSecurityOn { get; set; }
    [ObservableProperty]
    public partial bool AttemptBiosWrites { get; set; }
    [ObservableProperty]
    public partial bool ShowWarningsErrorsOnly { get; set; }

    [ObservableProperty]
    public partial int IssueCount { get; set; }
    [ObservableProperty]
    public partial bool HasIssues { get; set; }

    public bool IsIdle => !IsBusy;

    public bool IsAnyBusy => IsBusy || IsBiosBusy;

    public bool CanWriteBios => AttemptBiosWrites && _bios is { IsReadOnly: false };

    public bool CanToggleBios => CanWriteBios && !IsBiosBusy;

    public string DataDirectory => _workingDirectory;

    public string BiosExportPath => Path.Combine(_workingDirectory, "scewin_export.txt");

    public async Task InitializeAsync()
    {
        AddLog("Anticheat Manager started with administrator rights.");
        AddLog($"State folder: {_workingDirectory}");
        AddLog($"BIOS export file: {BiosExportPath}");

        _anticheat.MigrateLegacyBackups(AppContext.BaseDirectory);
        await RefreshAsync();
    }

    public async Task RefreshAsync(bool includeBios = true)
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        StatusLine = "Reading system state…";
        var biosRefresh = includeBios && !IsBiosBusy ? RefreshBiosAsync() : Task.CompletedTask;

        try
        {
            var windowsQuery = _windows.GetStatusAsync();
            var boardQuery = Task.Run(FirmwareInfo.GetBoardInfo);
            var anticheatQuery = _anticheat.GetStatusesAsync();
            await Task.WhenAll(windowsQuery, boardQuery, anticheatQuery);

            var ws = await windowsQuery;
            var board = await boardQuery;
            var statuses = await anticheatQuery;

            VbsText = ws.VbsText;
            (VbsBrush, VbsBgBrush) = ws.VbsLiveStatus switch
            {
                2 => (_greenFg, _greenBg),
                1 => (_amberFg, _amberBg),
                null => (_mutedFg, _mutedBg),
                _ => (_roseFg, _roseBg)
            };

            HvciText = ws.HvciRunning ? "On" : "Off";
            (HvciBrush, HvciBgBrush) = ws.HvciRunning ? (_greenFg, _greenBg) : (_roseFg, _roseBg);

            PendingReboot = ws.PendingReboot;
            PendingRebootText = ws.PendingReboot ? "Reboot needed to apply changes" : "Everything in sync";
            PendingRebootBadgeText = ws.PendingReboot ? "REBOOT NEEDED" : "IN SYNC";
            (PendingRebootBrush, PendingRebootBgBrush) = ws.PendingReboot ? (_amberFg, _amberBg) : (_greenFg, _greenBg);

            BoardInfo = string.IsNullOrWhiteSpace(board.Board)
                ? (string.IsNullOrWhiteSpace(board.Vendor) ? "Unknown board" : board.Vendor)
                : $"{board.Vendor} · {board.Board}";
            BiosVersion = string.IsNullOrWhiteSpace(board.BiosVersion) ? "unknown" : board.BiosVersion;
            CpuPlatform = FirmwareInfo.PlatformName;
            CpuName = string.IsNullOrWhiteSpace(board.CpuName) ? "CPU not reported" : board.CpuName;
            VirtualizationLabel = FirmwareInfo.VirtualizationLabel;
            IommuLabel = FirmwareInfo.IommuLabel;
            NxLabel = FirmwareInfo.NxLabel;

            var faceit = statuses[AnticheatTarget.Faceit];
            FaceitInstalled = faceit.Installed;
            FaceitStatus = !faceit.Installed ? "NOT INSTALLED" : faceit.Disabled ? "OFF" : "ON";
            FaceitDetail = !faceit.Installed
                ? "Not installed"
                : $"{(faceit.Disabled ? "Disabled" : faceit.Running ? "Running" : "Enabled")} · {faceit.Detail}";
            FaceitOn = faceit.Enabled;
            (FaceitBrush, FaceitBgBrush) = BadgeForAnticheat(faceit);

            var vanguard = statuses[AnticheatTarget.Vanguard];
            VanguardInstalled = vanguard.Installed;
            VanguardStatus = !vanguard.Installed ? "NOT INSTALLED" : vanguard.Disabled ? "OFF" : "ON";
            VanguardDetail = !vanguard.Installed
                ? "Not installed"
                : $"{(vanguard.Disabled ? "Disabled" : vanguard.Running ? "Running" : "Enabled")} · {vanguard.Detail}";
            VanguardOn = vanguard.Enabled;
            (VanguardBrush, VanguardBgBrush) = BadgeForAnticheat(vanguard);

            var others = AnticheatTarget.Others
                .Select(target => (Target: target, Status: statuses[target]))
                .Where(item => item.Status.Installed)
                .ToList();

            SyncOtherAnticheats(others);
            CanRestoreAnticheats = faceit.Disabled || vanguard.Disabled || others.Any(item => item.Status.Disabled);

            SecurityOn = ws.VbsLiveStatus == 2 && ws.HvciRunning;
            VbsOn = ws.VbsRegistryEnabled ?? (ws.VbsLiveStatus == 2);
            HvciOn = ws.HvciRegistryEnabled ?? ws.HvciRunning;

            if (ws.PendingReboot)
            {
                SecuritySuiteBadgeText = "REBOOT NEEDED";
                SecuritySuiteSummary = "Settings updated — restart your PC to apply.";
                (SecuritySuiteBrush, SecuritySuiteBgBrush) = (_amberFg, _amberBg);
            }
            else if (VbsOn && HvciOn)
            {
                SecuritySuiteBadgeText = "ON";
                SecuritySuiteSummary = "VBS and Memory Integrity (HVCI) are active.";
                (SecuritySuiteBrush, SecuritySuiteBgBrush) = (_greenFg, _greenBg);
            }
            else if (!VbsOn && !HvciOn)
            {
                SecuritySuiteBadgeText = "OFF";
                SecuritySuiteSummary = "Virtualization security is off (max FPS).";
                (SecuritySuiteBrush, SecuritySuiteBgBrush) = (_roseFg, _roseBg);
            }
            else
            {
                SecuritySuiteBadgeText = "PARTIAL";
                SecuritySuiteSummary = "Only one security toggle is on. Use All On or All Off to sync.";
                (SecuritySuiteBrush, SecuritySuiteBgBrush) = (_amberFg, _amberBg);
            }

            UpdateActivePreset();
            // A toggle the user flipped keeps its flipped look unless the bound value is raised again.
            foreach (var name in new[] { nameof(VbsOn), nameof(HvciOn), nameof(FaceitOn), nameof(VanguardOn) })
            {
                OnPropertyChanged(name);
            }
            StatusLine = ws.PendingReboot ? "Ready · Reboot needed" : "Ready";
        }
        catch (Exception ex)
        {
            StatusLine = "Refresh failed";
            AddLog($"Refresh failed: {ex.Message}", LogLevel.Error);
        }
        finally
        {
            IsBusy = false;
        }

        await biosRefresh;
    }

    /// <summary>
    /// Lightweight refresh that only re-reads BIOS/firmware status under <see cref="IsBiosBusy"/>,
    /// leaving the rest of the UI responsive.
    /// </summary>
    public async Task RefreshBiosAsync()
    {
        await _biosGate.WaitAsync();
        IsBiosBusy = true;

        try
        {
            await RefreshBiosCoreAsync();
        }
        finally
        {
            IsBiosBusy = false;
            _biosGate.Release();
        }
    }

    // Backends do WMI, file and process work before their first await, so they are started off the UI thread.
    private async Task<IBiosBackend> GetBiosBackendAsync() =>
        _bios ??= await Task.Run(() => BiosBackendResolver.ResolveAsync(_toolDirectory, _workingDirectory));

    private async Task RefreshBiosCoreAsync()
    {
        try
        {
            var backend = await GetBiosBackendAsync();
            var bios = await Task.Run(() => backend.GetStatusAsync());
            OnPropertyChanged(nameof(CanWriteBios));
            OnPropertyChanged(nameof(CanToggleBios));

            BiosBackendText = bios.Backend;
            BiosBackendBadgeText = bios.ReadOnly ? "READ-ONLY" : "WRITABLE";
            (BiosBackendBrush, BiosBackendBgBrush) = bios.ReadOnly ? (_amberFg, _amberBg) : (_cyanFg, _cyanBg);

            BiosIommu = bios.Iommu;
            (BiosIommuBrush, BiosIommuBgBrush) = BadgeForToggle(bios.Iommu);
            BiosSvm = bios.Svm;
            (BiosSvmBrush, BiosSvmBgBrush) = BadgeForToggle(bios.Svm);
            BiosNx = bios.Nx;
            (BiosNxBrush, BiosNxBgBrush) = BadgeForToggle(bios.Nx);
            SecureBoot = bios.SecureBoot;
            (SecureBootBrush, SecureBootBgBrush) = BadgeForToggle(bios.SecureBoot);

            BiosIommuOn = bios.Iommu == "On";
            BiosSvmOn = bios.Svm == "On";
            BiosNxOn = bios.Nx == "On";
            OnPropertyChanged(nameof(BiosIommuOn));
            OnPropertyChanged(nameof(BiosSvmOn));
            OnPropertyChanged(nameof(BiosNxOn));

            // The live value cannot change before a reboot, so one WMI query is enough.
            if (bios.Svm == "On")
            {
                _liveSvm ??= await Task.Run(FirmwareInfo.QueryProcessorVirtualizationFirmwareEnabled);
            }

            var rebootNotice = bios.Svm == "On" && _liveSvm == "Off"
                ? "CPU virtualization is saved in BIOS, but Windows still sees it as off. Shut down and power back on (full power cycle) to apply."
                : null;

            var notice = string.Join(" ", new[] { bios.Notice, rebootNotice }.Where(text => !string.IsNullOrWhiteSpace(text)));
            BiosNotice = notice;
            HasBiosNotice = !string.IsNullOrWhiteSpace(notice);

            ManualActionItems.Clear();
            foreach (var action in bios.ManualActions)
            {
                ManualActionItems.Add(action);
            }

            HasManualActions = ManualActionItems.Count > 0;
            ManualActions = bios.ManualActions.Count == 0
                ? ""
                : string.Join("\n", bios.ManualActions.Select(action => "• " + action));

            var biosSignature = $"{bios.Backend}|{bios.Iommu}|{bios.Svm}|{bios.Nx}";
            if (biosSignature != _biosSignature)
            {
                _biosSignature = biosSignature;
                AddLog($"BIOS ({bios.Backend}): IOMMU={bios.Iommu}, SVM={bios.Svm}, NX={bios.Nx}");
                if (!string.IsNullOrWhiteSpace(bios.Notice))
                {
                    AddLog(bios.Notice, LogLevel.Warning);
                }

                if (rebootNotice is not null)
                {
                    AddLog(rebootNotice, LogLevel.Warning);
                }
            }

            UpdateBiosCapabilitySummary(bios.ReadOnly, bios.Backend);

            // While busy the Windows and anticheat values are stale; RefreshAsync updates the active profile afterwards.
            if (!IsBusy)
            {
                UpdateActivePreset();
            }
        }
        catch (Exception ex)
        {
            AddLog($"BIOS refresh failed: {ex.Message}", LogLevel.Error);
        }
    }

    public async Task SetSecurityAsync(bool enable, bool refresh = true)
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        var failures = 0;

        try
        {
            failures = await SetSecurityCoreAsync(enable);
        }
        finally
        {
            IsBusy = false;
        }

        if (refresh)
        {
            await RefreshAsync(includeBios: false);
        }
        StatusLine = failures == 0
            ? "Security applied — reboot required"
            : "Security applied with errors — see log";
    }

    private async Task<int> SetSecurityCoreAsync(bool enable)
    {
        StatusLine = enable ? "Turning security on…" : "Turning security off…";
        AddLog($"Security → {(enable ? "On" : "Off")}");
        var failures = 0;

        try
        {
            var steps = await _windows.ApplyAsync(enable);
            foreach (var step in steps)
            {
                if (step.Success)
                {
                    AddLog($"{step.Name} → {step.Detail}", LogLevel.Success);
                }
                else
                {
                    AddLog($"{step.Name} failed: {step.Detail}", LogLevel.Error);
                    failures++;
                }
            }
        }
        catch (Exception ex)
        {
            failures++;
            AddLog($"Security change failed: {ex.Message}", LogLevel.Error);
        }

        return failures;
    }

    public async Task SetAnticheatAsync(AnticheatTarget target, bool enable, bool refresh = true)
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        var name = AnticheatServiceManager.DisplayName(target);
        var failures = 0;

        try
        {
            failures = await SetAnticheatCoreAsync(target, enable);
        }
        finally
        {
            IsBusy = false;
        }

        if (refresh)
        {
            await RefreshAsync(includeBios: false);
        }
        StatusLine = failures == 0
            ? $"{name} updated — reboot required"
            : $"{name}: completed with errors — see log";
    }

    private async Task<int> SetAnticheatCoreAsync(AnticheatTarget target, bool enable)
    {
        var name = AnticheatServiceManager.DisplayName(target);
        StatusLine = $"{name} → {(enable ? "enable" : "disable")}";
        AddLog($"{name} → {(enable ? "Enable" : "Disable")}");
        var failures = 0;

        try
        {
            var steps = await _anticheat.SetEnabledAsync(target, enable);
            foreach (var step in steps)
            {
                if (step.Success)
                {
                    AddLog(step.Detail, LogLevel.Success);
                }
                else
                {
                    AddLog($"{step.Name} failed: {step.Detail}", LogLevel.Error);
                    failures++;
                }
            }
        }
        catch (Exception ex)
        {
            failures++;
            AddLog($"{name} change failed: {ex.Message}", LogLevel.Error);
        }

        return failures;
    }

    /// <summary>Re-enables every installed anticheat that is disabled, using the saved Start values.</summary>
    public async Task RestoreAllAnticheatsAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        var restored = 0;
        var failures = 0;
        AddLog("Restoring all disabled anticheats");

        try
        {
            var statuses = await _anticheat.GetStatusesAsync();
            var results = await Task.WhenAll(AnticheatTarget.All
                .Where(target => statuses[target] is { Installed: true, Disabled: true })
                .Select(target => SetAnticheatCoreAsync(target, true)));
            restored = results.Length;
            failures = results.Sum();
        }
        finally
        {
            IsBusy = false;
        }

        await RefreshAsync(includeBios: false);
        StatusLine = failures == 0
            ? $"Restored {restored} anticheat(s) — reboot required"
            : "Restore finished with errors — see log";
    }

    private void SyncOtherAnticheats(List<(AnticheatTarget Target, AnticheatStatus Status)> found)
    {
        // Rebuild only when the set changes, so existing switches are not recreated on every refresh.
        if (!OtherAnticheats.Select(item => item.Target).SequenceEqual(found.Select(item => item.Target)))
        {
            OtherAnticheats.Clear();
            foreach (var (target, _) in found)
            {
                OtherAnticheats.Add(new AnticheatItem(target));
            }
        }

        for (var i = 0; i < found.Count; i++)
        {
            var (_, status) = found[i];
            var item = OtherAnticheats[i];
            item.Status = status.Disabled ? "OFF" : "ON";
            item.Detail = $"{(status.Disabled ? "Disabled" : status.Running ? "Running" : "Enabled")} · {status.Detail}";
            item.IsOn = status.Enabled;
            (item.Brush, item.BgBrush) = BadgeForAnticheat(status);
        }

        HasOtherAnticheats = OtherAnticheats.Count > 0;
    }

    /// <summary>Bullet list of what a profile will do on this PC, plus its warnings.</summary>
    public string DescribeChanges(PresetDefinition definition)
    {
        var lines = new List<string>();

        void Add(string name, ChangeAction action)
        {
            if (action != ChangeAction.Keep)
            {
                lines.Add($"• {name}: {(action == ChangeAction.On ? "on" : "off")}");
            }
        }

        Add("VBS and Memory Integrity (HVCI)", definition.Security);

        if (!AttemptBiosWrites)
        {
            lines.Add("• BIOS: not changed, BIOS writes are off in Settings");
        }
        else if (_bios is { IsReadOnly: true })
        {
            lines.Add("• BIOS: not changed, this board blocks writes from Windows");
        }
        else
        {
            Add("BIOS " + string.Join(", ", definition.BiosChanges.Keys.Select(BiosCatalog.LabelFor)), definition.Bios);
        }

        if (FaceitInstalled)
        {
            Add("FACEIT AC", definition.Faceit);
        }

        if (VanguardInstalled)
        {
            Add("Riot Vanguard", definition.Vanguard);
        }

        var others = OtherAnticheats.Where(item => !Matches(definition.Others, item.IsOn)).Select(item => item.Name).ToList();
        if (others.Count > 0)
        {
            Add(string.Join(", ", others), definition.Others);
        }

        var text = string.Join("\n", lines);
        if (definition.Others == ChangeAction.Off)
        {
            text += "\n\nOnline games that use these anticheats will not start until \"Restore all\" or a profile that uses them turns them back on.";
        }

        if (SecureBootWarning(definition) is { } warning)
        {
            text += $"\n\n{warning}";
        }

        return text + "\n\nThe changes take effect after a restart.";
    }

    private static string? SecureBootWarning(PresetDefinition definition) =>
        definition.NeedsSecureBoot && FirmwareInfo.GetSecureBootText() != "On"
            ? "Secure Boot is not on. These games need it, and Battlefield 6 will not start without it. Turn it on in BIOS setup."
            : null;

    /// <returns>True when every step succeeded, so the caller may restart.</returns>
    public async Task<bool> ApplyPresetAsync(PresetDefinition definition)
    {
        if (IsBusy)
        {
            return false;
        }

        IsBusy = true;
        var timer = Stopwatch.StartNew();
        AddLog($"Preset {definition.Name}: {definition.Summary}");
        if (SecureBootWarning(definition) is { } warning)
        {
            AddLog(warning, LogLevel.Warning);
        }

        var failures = 0;

        try
        {
            // BIOS, Windows and each anticheat are independent, so they run at the same time.
            var bios = definition.Bios != ChangeAction.Keep && AttemptBiosWrites
                ? ApplyBiosAsync(definition.BiosChanges)
                : null;

            var steps = new List<Task<int>>();
            if (definition.Security != ChangeAction.Keep)
            {
                steps.Add(SetSecurityCoreAsync(definition.Security == ChangeAction.On));
            }

            if (definition.Faceit != ChangeAction.Keep)
            {
                steps.Add(SetAnticheatCoreAsync(AnticheatTarget.Faceit, definition.Faceit == ChangeAction.On));
            }

            if (definition.Vanguard != ChangeAction.Keep)
            {
                steps.Add(SetAnticheatCoreAsync(AnticheatTarget.Vanguard, definition.Vanguard == ChangeAction.On));
            }

            if (definition.Others != ChangeAction.Keep)
            {
                steps.Add(SetOtherAnticheatsCoreAsync(definition.Others == ChangeAction.On));
            }

            StatusLine = $"Applying {definition.Name}…";
            failures = (await Task.WhenAll(steps)).Sum();

            if (bios is not null && await bios is { Success: false, Unsupported: false })
            {
                failures++;
            }

            _settings.LastPreset = definition.Id;
            _settingsService.Save(_settings);
        }
        finally
        {
            IsBusy = false;
        }

        await RefreshAsync(includeBios: false);
        AddLog($"Preset {definition.Name} finished in {timer.Elapsed.TotalSeconds:0.0} s",
            failures == 0 ? LogLevel.Success : LogLevel.Warning);
        StatusLine = failures == 0
            ? $"Preset {definition.Name} applied — reboot required"
            : $"Preset {definition.Name} applied with errors — see log";
        return failures == 0;
    }

    /// <summary>On restores the disabled ones, off disables every installed one.</summary>
    private async Task<int> SetOtherAnticheatsCoreAsync(bool enable)
    {
        try
        {
            var statuses = await _anticheat.GetStatusesAsync();
            var results = await Task.WhenAll(AnticheatTarget.Others
                .Where(target => statuses[target].Installed && (!enable || statuses[target].Disabled))
                .Select(target => SetAnticheatCoreAsync(target, enable)));
            return results.Sum();
        }
        catch (Exception ex)
        {
            AddLog($"Other anticheats change failed: {ex.Message}", LogLevel.Error);
            return 1;
        }
    }

    public async Task SetBiosSettingAsync(BiosSetting setting, bool enable)
    {
        if (IsBiosBusy)
        {
            return;
        }

        var label = BiosCatalog.LabelFor(setting);
        StatusLine = $"Saving {label} to BIOS…";
        AddLog($"BIOS {label} → {(enable ? "On" : "Off")}");

        var result = await ApplyBiosAsync(new Dictionary<BiosSetting, bool> { [setting] = enable });
        StatusLine = result.Success
            ? $"{label} saved — shut down & power on to apply"
            : $"{label} failed — see Activity log";
    }

    /// <summary>
    /// Turns IOMMU, SVM/VT-x and NX/XD on or off in BIOS in a single pass. Windows settings are not touched.
    /// </summary>
    public async Task SetAllBiosAsync(bool enable)
    {
        if (IsBiosBusy)
        {
            return;
        }

        StatusLine = enable ? "Saving all BIOS security on…" : "Saving all BIOS security off…";
        AddLog($"BIOS → {(enable ? "All On" : "All Off")}");

        var result = await ApplyBiosAsync(BiosCatalog.All.ToDictionary(item => item.Setting, _ => enable));
        StatusLine = result.Success
            ? $"BIOS security {(enable ? "on" : "off")} — shut down & power on to apply"
            : "BIOS update failed — see Activity log";
    }

    /// <summary>Writes and re-reads BIOS settings. Waits for a running scan or write to finish first.</summary>
    private async Task<BiosApplyResult> ApplyBiosAsync(IReadOnlyDictionary<BiosSetting, bool> changes)
    {
        await _biosGate.WaitAsync();
        IsBiosBusy = true;

        try
        {
            var backend = await GetBiosBackendAsync();
            var result = backend.IsReadOnly
                ? BiosApplyResult.NotSupported("skipped, this board blocks writes from Windows. Use Reboot to BIOS to set "
                    + string.Join(", ", changes.Select(change => $"{BiosCatalog.LabelFor(change.Key)} {(change.Value ? "on" : "off")}"))
                    + " by hand.")
                : await Task.Run(() => backend.ApplyAsync(changes));

            AddLog($"BIOS: {result.Message}",
                result.Success ? LogLevel.Success : result.Unsupported ? LogLevel.Warning : LogLevel.Error);
            return result;
        }
        catch (Exception ex)
        {
            AddLog($"BIOS update failed: {ex.Message}", LogLevel.Error);
            return BiosApplyResult.Failed(ex.Message);
        }
        finally
        {
            await RefreshBiosCoreAsync();
            IsBiosBusy = false;
            _biosGate.Release();
        }
    }

    public async Task SetVbsAsync(bool enable)
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        StatusLine = $"VBS → {(enable ? "On" : "Off")}";
        AddLog($"VBS registry → {(enable ? "1" : "0")}");

        try
        {
            var step = await _windows.SetVbsAsync(enable);
            AddLog(step.Success ? $"{step.Name} → {step.Detail}" : $"{step.Name} failed: {step.Detail}",
                step.Success ? LogLevel.Success : LogLevel.Error);
            StatusLine = step.Success ? "VBS updated — reboot required" : "VBS change failed — see log";
        }
        catch (Exception ex)
        {
            AddLog($"VBS change failed: {ex.Message}", LogLevel.Error);
        }
        finally
        {
            IsBusy = false;
        }

        await RefreshAsync(includeBios: false);
    }

    public async Task SetHvciAsync(bool enable)
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        StatusLine = $"HVCI → {(enable ? "On" : "Off")}";
        AddLog($"HVCI registry → {(enable ? "1" : "0")}");

        try
        {
            var step = await _windows.SetHvciAsync(enable);
            AddLog(step.Success ? $"{step.Name} → {step.Detail}" : $"{step.Name} failed: {step.Detail}",
                step.Success ? LogLevel.Success : LogLevel.Error);
            StatusLine = step.Success ? "HVCI updated — reboot required" : "HVCI change failed — see log";
        }
        catch (Exception ex)
        {
            AddLog($"HVCI change failed: {ex.Message}", LogLevel.Error);
        }
        finally
        {
            IsBusy = false;
        }

        await RefreshAsync(includeBios: false);
    }

    public async Task RebootAsync(bool toFirmware)
    {
        AddLog(toFirmware ? "Rebooting to firmware setup…" : "Rebooting…", LogLevel.Warning);

        // /fw requires a zero timeout to hand off to firmware setup.
        var arguments = toFirmware ? "/r /fw /t 0 /c \"Anticheat Manager\"" : "/r /t 5 /c \"Anticheat Manager\"";
        var result = await ProcessRunner.RunAsync("shutdown.exe", arguments, TimeSpan.FromSeconds(15));

        if (!result.Success)
        {
            AddLog($"Reboot failed: {ProcessRunner.Trim(result.Output)}", LogLevel.Error);
        }
    }

    public void AddLog(string message, LogLevel level = LogLevel.Info)
    {
        var entry = new LogEntry(DateTime.Now, message, level);
        Log.Add(entry);
        LastLogMessage = $"[{entry.Time}] {message}";

        if (!ShowWarningsErrorsOnly || level is LogLevel.Warning or LogLevel.Error)
        {
            FilteredLog.Add(entry);
        }

        while (Log.Count > 400)
        {
            var removed = Log[0];
            Log.RemoveAt(0);
            FilteredLog.Remove(removed);
        }

        UpdateIssueCount();

        // Persisted so a failed BIOS write can be diagnosed without the UI.
        try
        {
            File.AppendAllText(
                Path.Combine(_workingDirectory, "action.log"),
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{level}] {message}{Environment.NewLine}");
        }
        catch
        {
            // Logging is best effort.
        }
    }

    public void ClearLog()
    {
        Log.Clear();
        FilteredLog.Clear();
        IssueCount = 0;
        HasIssues = false;
        LastLogMessage = "Log cleared.";
    }

    public string GetLogText() => string.Join(Environment.NewLine,
        FilteredLog.Select(entry => $"{entry.Time} [{entry.LevelTag}] {entry.Message}"));

    private void RebuildFilteredLog()
    {
        FilteredLog.Clear();
        foreach (var entry in Log)
        {
            if (!ShowWarningsErrorsOnly || entry.Level is LogLevel.Warning or LogLevel.Error)
            {
                FilteredLog.Add(entry);
            }
        }
    }

    private void UpdateIssueCount()
    {
        var count = Log.Count(entry => entry.Level is LogLevel.Warning or LogLevel.Error);
        IssueCount = count;
        HasIssues = count > 0;
    }

    private (SolidColorBrush Fg, SolidColorBrush Bg) BadgeForToggle(string value)
    {
        if (value == "On") return (_greenFg, _greenBg);
        if (value == "Off") return (_roseFg, _roseBg);
        if (value.Contains("Unknown", StringComparison.OrdinalIgnoreCase) || value.Contains("Not found", StringComparison.OrdinalIgnoreCase) || value == "Unavailable")
        {
            return (_mutedFg, _mutedBg);
        }

        return (_amberFg, _amberBg);
    }

    private (SolidColorBrush Fg, SolidColorBrush Bg) BadgeForAnticheat(AnticheatStatus status)
    {
        if (!status.Installed) return (_mutedFg, _mutedBg);
        return status.Disabled ? (_roseFg, _roseBg) : (_greenFg, _greenBg);
    }

    /// <summary>
    /// Several profiles can match the same state, so the last applied one wins while it still matches.
    /// </summary>
    private void UpdateActivePreset()
    {
        var active = Presets.FirstOrDefault(item => item.Definition.Id == _settings.LastPreset && MatchesState(item.Definition))
            ?? Presets.FirstOrDefault(item => MatchesState(item.Definition));

        foreach (var item in Presets)
        {
            item.IsActive = item == active;
        }

        ActivePresetLabel = active?.Name ?? "Custom";
    }

    // BIOS values count only when the app can write them. Otherwise a profile it just applied would show as Custom.
    private bool MatchesState(PresetDefinition definition) =>
        Matches(definition.Security, VbsOn)
        && Matches(definition.Security, HvciOn)
        && (!FaceitInstalled || Matches(definition.Faceit, FaceitOn))
        && (!VanguardInstalled || Matches(definition.Vanguard, VanguardOn))
        && OtherAnticheats.All(item => Matches(definition.Others, item.IsOn))
        && (!CanWriteBios || (MatchesBios(definition.Bios, BiosIommu) && MatchesBios(definition.Bios, BiosSvm)));

    private static bool Matches(ChangeAction action, bool isOn) =>
        action == ChangeAction.Keep || isOn == (action == ChangeAction.On);

    private static bool MatchesBios(ChangeAction action, string value) =>
        value is not ("On" or "Off") || Matches(action, value == "On");

    private void SyncValorantPreset()
    {
        var item = Presets.Single(preset => preset.Definition.Id == Preset.Valorant);
        var security = ValorantSecurityOn ? ChangeAction.On : ChangeAction.Off;
        item.Definition = item.Definition with { Security = security, Bios = security };
    }

    partial void OnIsBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(IsIdle));
        OnPropertyChanged(nameof(IsAnyBusy));
        foreach (var item in Presets)
        {
            item.IsEnabled = !value;
        }
    }

    partial void OnIsBiosBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(IsAnyBusy));
        OnPropertyChanged(nameof(CanToggleBios));
    }

    partial void OnShowWarningsErrorsOnlyChanged(bool value)
    {
        RebuildFilteredLog();
    }

    partial void OnValorantSecurityOnChanged(bool value)
    {
        if (_initializing)
        {
            return;
        }
        _settings.ValorantSecurityOn = value;
        _settingsService.Save(_settings);
        SyncValorantPreset();
        UpdateActivePreset();
        AddLog($"Setting: Valorant preset security = {(value ? "On" : "Off")}");
    }

    partial void OnAttemptBiosWritesChanged(bool value)
    {
        if (_initializing)
        {
            return;
        }
        _settings.AttemptBiosWrites = value;
        _settingsService.Save(_settings);
        OnPropertyChanged(nameof(CanWriteBios));
        OnPropertyChanged(nameof(CanToggleBios));
        if (_bios is not null)
        {
            UpdateBiosCapabilitySummary(_bios.IsReadOnly, _bios.Name);
            UpdateActivePreset();
        }
        AddLog($"Setting: BIOS writes {(value ? "enabled" : "disabled")}");
    }

    private void UpdateBiosCapabilitySummary(bool readOnly, string backendName)
    {
        BiosCapabilitySummary = !AttemptBiosWrites
            ? "Off. Profiles change Windows and anticheats only."
            : readOnly
                ? "Your board blocks BIOS writes from Windows. Use Reboot to BIOS to change them by hand."
                : $"IOMMU and CPU virtualization follow the profile. NX is only turned on. Written with {backendName}.";
    }

    private static string ResolveToolDirectory()
    {
        var baseDirectory = AppContext.BaseDirectory;
        var tools = Path.Combine(baseDirectory, "tools");

        return File.Exists(Path.Combine(tools, "SCEWIN_64.exe")) ? tools : baseDirectory;
    }
}
