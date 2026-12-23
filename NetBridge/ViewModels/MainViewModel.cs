using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NetBridge.Models;
using NetBridge.Services;
using QRCoder;
using WpfApp = System.Windows.Application;
using WpfColor = System.Windows.Media.Color;
using WpfColorConverter = System.Windows.Media.ColorConverter;
using WpfSolidColorBrush = System.Windows.Media.SolidColorBrush;

namespace NetBridge.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    private readonly VpnDetectorService _detector;
    private readonly HotspotAndIcsService _sharingService;
    private readonly GitHubUpdaterService _updaterService;
    private readonly ProfileAndTrayService _profileTrayService;

    private CancellationTokenSource? _monitorCts;
    private GitHubReleaseInfo? _availableRelease;

    public MainViewModel(
        VpnDetectorService detector,
        HotspotAndIcsService sharingService,
        GitHubUpdaterService updaterService,
        ProfileAndTrayService profileTrayService)
    {
        _detector = detector;
        _sharingService = sharingService;
        _updaterService = updaterService;
        _profileTrayService = profileTrayService;

        DnsPresets = new ObservableCollection<SmartDnsPreset>(HotspotAndIcsService.BuiltInDnsPresets);
        SelectedDnsPreset = DnsPresets.First();
        StartWithWindows = ProfileAndTrayService.IsStartWithWindowsEnabled();

        var uiSettings = _profileTrayService.LoadUiSettings();
        _isAdvancedMode = uiSettings.IsAdvancedMode;
        _selectedThemeAccent = ThemeAccents.FirstOrDefault(t => t.Id == uiSettings.ThemeId) ?? ThemeAccents[0];
        ApplyThemeAccent(_selectedThemeAccent, persist: false);

        RegenerateQrCode();
    }

    public IReadOnlyList<ThemeAccentOption> ThemeAccents { get; } =
    [
        new() { Id = "green", NameEn = "Terminal Green", NameFa = "سبز ترمینال", HexColor = "#00E676", DimBackgroundHex = "#132A1F", R = 0, G = 230, B = 118 },
        new() { Id = "blue", NameEn = "Cyber Blue", NameFa = "آبی سایبری", HexColor = "#38BDF8", DimBackgroundHex = "#10283A", R = 56, G = 189, B = 248 },
        new() { Id = "amber", NameEn = "Amber Gold", NameFa = "طلایی کهربایی", HexColor = "#F59E0B", DimBackgroundHex = "#2E220D", R = 245, G = 158, B = 11 },
        new() { Id = "rose", NameEn = "Crimson Rose", NameFa = "سرخ رز", HexColor = "#FB7185", DimBackgroundHex = "#31151E", R = 251, G = 113, B = 133 },
        new() { Id = "violet", NameEn = "Violet Pulse", NameFa = "بنفش نئون", HexColor = "#A78BFA", DimBackgroundHex = "#211A38", R = 167, G = 139, B = 250 }
    ];

    public ObservableCollection<DetectedSource> DetectedSources { get; } = [];
    public ObservableCollection<EthernetAdapterOption> EthernetAdapters { get; } = [];
    public ObservableCollection<SmartDnsPreset> DnsPresets { get; }
    public ObservableCollection<ConnectedClientInfo> ConnectedClients { get; } = [];
    public ObservableCollection<QuickPresetProfile> SavedPresets { get; } = [];

    [ObservableProperty] private DetectedSource? _selectedSource;
    [ObservableProperty] private EthernetAdapterOption? _selectedEthernetAdapter;
    [ObservableProperty] private SmartDnsPreset _selectedDnsPreset;
    [ObservableProperty] private QuickPresetProfile? _selectedPreset;

    [ObservableProperty] private ShareMode _shareMode = ShareMode.Hotspot;
    [ObservableProperty] private HotspotBand _hotspotBand = HotspotBand.Auto;
    [ObservableProperty] private bool _isAdvancedMode;
    [ObservableProperty] private ThemeAccentOption _selectedThemeAccent;
    [ObservableProperty] private string _hotspotSsid = "NetBridge_5G";
    [ObservableProperty] private string _hotspotPassword = "imonz1234";
    [ObservableProperty] private string _customPrimaryDns = "1.1.1.1";
    [ObservableProperty] private string _customSecondaryDns = "1.0.0.1";
    [ObservableProperty] private bool _showAllAdapters;
    [ObservableProperty] private string _manualProxyPortText = "";
    [ObservableProperty] private bool _consoleModeEnabled = true;
    [ObservableProperty] private bool _killSwitchEnabled = true;
    [ObservableProperty] private bool _ipv6LeakGuardEnabled = true;
    [ObservableProperty] private bool _startWithWindows;

    [ObservableProperty] private SharingState _sharingState = SharingState.Idle;
    [ObservableProperty] private bool _isScanning;
    [ObservableProperty] private string _statusBannerText = "Ready to bridge VPN or Proxy";
    [ObservableProperty] private string _primaryButtonText = "START SHARING";
    [ObservableProperty] private double _downloadMbps;
    [ObservableProperty] private double _uploadMbps;
    [ObservableProperty] private ImageSource? _hotspotQrImage;

    [ObservableProperty] private bool _isUpdateAvailable;
    [ObservableProperty] private string _updateBadgeText = "";
    [ObservableProperty] private bool _isDownloadingUpdate;
    [ObservableProperty] private double _updateProgressPercent;

    public LocalizationService Loc => LocalizationService.Instance;
    public bool IsSimpleMode => !IsAdvancedMode;
    public bool IsHotspotMode => ShareMode == ShareMode.Hotspot;
    public bool IsLanMode => ShareMode == ShareMode.LanEthernet;
    public bool IsCustomDnsSelected => SelectedDnsPreset.IsCustom;
    public bool IsSharingOrBusy => SharingState is SharingState.Active or SharingState.Starting or SharingState.KillSwitchTripped or SharingState.Stopping;
    public bool IsErrorState => SharingState is SharingState.Error or SharingState.KillSwitchTripped;
    public bool IsIcsErrorState => IsErrorState && StatusBannerText.Contains("[ICS]", StringComparison.OrdinalIgnoreCase);
    public bool CanEditConfig => SharingState is SharingState.Idle or SharingState.Error;
    public IReadOnlyList<HotspotBand> HotspotBands { get; } = [HotspotBand.Auto, HotspotBand.FiveGhz, HotspotBand.TwoPointFourGhz];
    public string AppVersionLabel => $"v{GitHubUpdaterService.CurrentVersion.ToString(3)}";
    public string DestCardTitle => IsAdvancedMode ? Loc["DestTitle"] : Loc["DestTitleSimple"];

    partial void OnIsAdvancedModeChanged(bool value)
    {
        OnPropertyChanged(nameof(IsSimpleMode));
        OnPropertyChanged(nameof(DestCardTitle));
        PersistUiSettings();
    }

    [RelayCommand]
    private void SetUiMode(string mode)
    {
        IsAdvancedMode = string.Equals(mode, "Advanced", StringComparison.OrdinalIgnoreCase);
    }

    [RelayCommand]
    private void SelectThemeAccent(ThemeAccentOption? accent)
    {
        if (accent is null) return;
        SelectedThemeAccent = accent;
        ApplyThemeAccent(accent, persist: true);
        RegenerateQrCode();
    }

    private void ApplyThemeAccent(ThemeAccentOption accent, bool persist)
    {
        if (WpfApp.Current is not null)
        {
            var mainColor = (WpfColor)WpfColorConverter.ConvertFromString(accent.HexColor);
            var dimColor = (WpfColor)WpfColorConverter.ConvertFromString(accent.DimBackgroundHex);
            WpfApp.Current.Resources["NeonGreenColor"] = mainColor;
            WpfApp.Current.Resources["AccentDimColor"] = dimColor;
            WpfApp.Current.Resources["NeonGreenBrush"] = new WpfSolidColorBrush(mainColor);
            WpfApp.Current.Resources["AccentDimBrush"] = new WpfSolidColorBrush(dimColor);
        }

        _profileTrayService.UpdateTrayAccentColor(accent.R, accent.G, accent.B);
        _profileTrayService.UpdateTrayState(SharingState, StatusBannerText);

        if (persist)
        {
            PersistUiSettings();
        }
    }

    private void PersistUiSettings()
    {
        _profileTrayService.SaveUiSettings(new ProfileAndTrayService.UserUiSettings
        {
            ThemeId = SelectedThemeAccent?.Id ?? "green",
            IsAdvancedMode = IsAdvancedMode
        });
    }

    [RelayCommand]
    private void ToggleLanguage()
    {
        Loc.ToggleLanguage();
        OnPropertyChanged(nameof(DestCardTitle));
        UpdatePrimaryButtonText(SharingState);
        if (SharingState == SharingState.Idle)
        {
            StatusBannerText = DetectedSources.Count == 0 ? Loc["NoVpnFound"] : Loc["ReadyStatus"];
        }
    }

    partial void OnShareModeChanged(ShareMode value)
    {
        OnPropertyChanged(nameof(IsHotspotMode));
        OnPropertyChanged(nameof(IsLanMode));
    }

    partial void OnSelectedDnsPresetChanged(SmartDnsPreset value)
    {
        OnPropertyChanged(nameof(IsCustomDnsSelected));
    }

    partial void OnHotspotSsidChanged(string value) => RegenerateQrCode();
    partial void OnHotspotPasswordChanged(string value) => RegenerateQrCode();

    partial void OnSharingStateChanged(SharingState value)
    {
        OnPropertyChanged(nameof(IsSharingOrBusy));
        OnPropertyChanged(nameof(IsErrorState));
        OnPropertyChanged(nameof(IsIcsErrorState));
        OnPropertyChanged(nameof(CanEditConfig));

        UpdatePrimaryButtonText(value);
        _profileTrayService.UpdateTrayState(value, StatusBannerText);
    }

    partial void OnStatusBannerTextChanged(string value)
    {
        OnPropertyChanged(nameof(IsIcsErrorState));
    }

    private void UpdatePrimaryButtonText(SharingState state)
    {
        PrimaryButtonText = state switch
        {
            SharingState.Starting => Loc["StartingBridge"],
            SharingState.Active => Loc["StopSharing"],
            SharingState.KillSwitchTripped => Loc["KillSwitchStop"],
            SharingState.Stopping => Loc["RevertingNetwork"],
            _ => Loc["StartSharing"]
        };
    }

    partial void OnStartWithWindowsChanged(bool value)
    {
        try
        {
            ProfileAndTrayService.SetStartWithWindows(value);
        }
        catch (Exception ex)
        {
            StatusBannerText = $"Startup setting failed: {ex.Message}";
        }
    }

    partial void OnSelectedPresetChanged(QuickPresetProfile? value)
    {
        if (value is null || !CanEditConfig) return;

        ShareMode = value.Mode;
        HotspotBand = value.Band;
        HotspotSsid = value.HotspotSsid;
        HotspotPassword = value.HotspotPassword;
        ConsoleModeEnabled = value.ConsoleModeEnabled;
        KillSwitchEnabled = value.KillSwitchEnabled;
        Ipv6LeakGuardEnabled = value.Ipv6LeakGuardEnabled;

        var dns = DnsPresets.FirstOrDefault(d => d.Id == value.DnsPresetId);
        if (dns is not null) SelectedDnsPreset = dns;
        if (!string.IsNullOrWhiteSpace(value.CustomPrimaryDns)) CustomPrimaryDns = value.CustomPrimaryDns;
        if (!string.IsNullOrWhiteSpace(value.CustomSecondaryDns)) CustomSecondaryDns = value.CustomSecondaryDns;

        if (!string.IsNullOrWhiteSpace(value.PreferredSourceHint))
        {
            var matched = DetectedSources.FirstOrDefault(s =>
                s.FriendlyName.Contains(value.PreferredSourceHint, StringComparison.OrdinalIgnoreCase));
            if (matched is not null) SelectedSource = matched;
        }

        if (!string.IsNullOrWhiteSpace(value.PreferredLanAdapterId))
        {
            var lan = EthernetAdapters.FirstOrDefault(a => a.Id == value.PreferredLanAdapterId);
            if (lan is not null) SelectedEthernetAdapter = lan;
        }
    }

    public async Task InitializeAsync()
    {
        await _sharingService.RecoverFromUncleanShutdownAsync();

        var presets = await _profileTrayService.LoadPresetsAsync();
        SavedPresets.Clear();
        foreach (var p in presets) SavedPresets.Add(p);

        // Pre-fill Hotspot SSID/Password with Windows' actual saved configuration so UI & QR always match
        var (winSsid, winPass) = HotspotAndIcsService.TryReadCurrentHotspotConfig();
        if (!string.IsNullOrWhiteSpace(winSsid)) HotspotSsid = winSsid;
        if (!string.IsNullOrWhiteSpace(winPass)) HotspotPassword = winPass;

        await RefreshSourcesAsync();
        _ = CheckGitHubUpdatesSilentAsync();
        StartIdleAutoScanLoop();
    }

    partial void OnShowAllAdaptersChanged(bool value)
    {
        if (CanEditConfig)
        {
            _ = RefreshSourcesAsync();
        }
    }

    private void StartIdleAutoScanLoop()
    {
        _ = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
            while (await timer.WaitForNextTickAsync())
            {
                if (SharingState == SharingState.Idle && !IsScanning && DetectedSources.Count == 0)
                {
                    await WpfApp.Current.Dispatcher.InvokeAsync(async () =>
                    {
                        if (SharingState == SharingState.Idle && !IsScanning && DetectedSources.Count == 0)
                        {
                            await RefreshSourcesAsync();
                        }
                    });
                }
            }
        });
    }

    [RelayCommand]
    private async Task AddManualProxyAsync()
    {
        if (!CanEditConfig) return;
        if (!int.TryParse(ManualProxyPortText.Trim(), out int port) || port is <= 0 or > 65535)
        {
            StatusBannerText = "Enter a valid local proxy port (1 - 65535).";
            return;
        }

        IsScanning = true;
        try
        {
            var source = await _detector.CreateAndVerifyManualProxyAsync(port);
            var existing = DetectedSources.FirstOrDefault(s => s.ProxyPort == port && s.Kind == SourceKind.LocalProxy);
            if (existing is not null) DetectedSources.Remove(existing);
            DetectedSources.Insert(0, source);
            SelectedSource = source;
            ManualProxyPortText = "";
            StatusBannerText = source.IsVerified
                ? $"{source.FriendlyName} verified ({source.LatencyMs} ms) — ready to share."
                : $"{source.FriendlyName} added (probe failed: {source.VerificationDetail}).";
        }
        finally
        {
            IsScanning = false;
        }
    }

    [RelayCommand]
    private async Task RefreshSourcesAsync()
    {
        if (IsScanning) return;
        IsScanning = true;
        try
        {
            var prevSourceId = SelectedSource?.Id;
            var sources = await _detector.DetectSourcesAsync(ShowAllAdapters);

            DetectedSources.Clear();
            foreach (var s in sources) DetectedSources.Add(s);

            SelectedSource = DetectedSources.FirstOrDefault(s => s.Id == prevSourceId)
                          ?? DetectedSources.FirstOrDefault(s => s.IsVerified)
                          ?? DetectedSources.FirstOrDefault();

            var prevLanId = SelectedEthernetAdapter?.Id;
            var adapters = VpnDetectorService.GetPhysicalEthernetAdapters();
            EthernetAdapters.Clear();
            foreach (var a in adapters) EthernetAdapters.Add(a);
            SelectedEthernetAdapter = EthernetAdapters.FirstOrDefault(a => a.Id == prevLanId)
                                   ?? EthernetAdapters.FirstOrDefault();

            if (DetectedSources.Count == 0)
            {
                StatusBannerText = "No active VPN or local proxy detected. Connect your VPN/V2Ray and click Refresh.";
            }
            else if (SelectedSource is { IsVerified: true })
            {
                StatusBannerText = $"{SelectedSource.FriendlyName} verified ({SelectedSource.LatencyMs} ms) — ready to share.";
            }
            else
            {
                StatusBannerText = "Detected tunnel failed connectivity check. Verify VPN internet before sharing.";
            }
        }
        finally
        {
            IsScanning = false;
        }
    }

    [RelayCommand]
    private void SetShareMode(string mode)
    {
        if (!CanEditConfig) return;
        ShareMode = string.Equals(mode, "LAN", StringComparison.OrdinalIgnoreCase)
            ? ShareMode.LanEthernet
            : ShareMode.Hotspot;
    }

    [RelayCommand]
    public async Task ToggleSharingAsync()
    {
        if (SharingState is SharingState.Active or SharingState.KillSwitchTripped)
        {
            await StopSharingInternalAsync();
            return;
        }

        if (SharingState != SharingState.Idle && SharingState != SharingState.Error)
        {
            return;
        }

        if (SelectedSource is null)
        {
            StatusBannerText = "Select an active VPN or Proxy source first.";
            return;
        }

        if (!SelectedSource.IsVerified)
        {
            var ok = await _detector.VerifySourceConnectivityAsync(SelectedSource);
            if (!ok)
            {
                StatusBannerText = $"Cannot share '{SelectedSource.FriendlyName}': connectivity verification failed.";
                return;
            }
        }

        if (ShareMode == ShareMode.LanEthernet && SelectedEthernetAdapter is null)
        {
            StatusBannerText = "Select a physical LAN/Ethernet adapter.";
            return;
        }

        SharingState = SharingState.Starting;
        StatusBannerText = SelectedSource.Kind == SourceKind.LocalProxy
            ? $"Creating NetBridge-TUN for {SelectedSource.FriendlyName}..."
            : $"Bridging {SelectedSource.FriendlyName} to {ShareMode}...";

        try
        {
            var startResult = await _sharingService.StartSharingAsync(
                SelectedSource,
                ShareMode,
                HotspotBand,
                HotspotSsid,
                HotspotPassword,
                SelectedEthernetAdapter,
                SelectedDnsPreset,
                CustomPrimaryDns,
                CustomSecondaryDns,
                ConsoleModeEnabled,
                Ipv6LeakGuardEnabled);

            bool syncedToWindows = false;
            if (ShareMode == ShareMode.Hotspot)
            {
                if (!string.IsNullOrWhiteSpace(startResult.ActualSsid)
                    && !string.Equals(HotspotSsid, startResult.ActualSsid, StringComparison.Ordinal))
                {
                    HotspotSsid = startResult.ActualSsid;
                    syncedToWindows = true;
                }
                if (!string.IsNullOrWhiteSpace(startResult.ActualPassword)
                    && !string.Equals(HotspotPassword, startResult.ActualPassword, StringComparison.Ordinal))
                {
                    HotspotPassword = startResult.ActualPassword;
                    syncedToWindows = true;
                }
            }

            SharingState = SharingState.Active;
            var modeSuffix = string.IsNullOrWhiteSpace(startResult.FallbackNote) ? "" : $" [{startResult.FallbackNote}]";
            var syncNote = !string.IsNullOrWhiteSpace(startResult.HotspotConfigNote)
                ? $" ({startResult.HotspotConfigNote})"
                : syncedToWindows ? " (synced with Windows)" : "";
            StatusBannerText = ShareMode == ShareMode.Hotspot
                ? $"Sharing {SelectedSource.FriendlyName} via Wi-Fi '{HotspotSsid}'{syncNote}{modeSuffix}"
                : $"Sharing {SelectedSource.FriendlyName} via LAN ({SelectedEthernetAdapter!.Name}){modeSuffix}";

            StartBackgroundMonitor(SelectedSource);
        }
        catch (Exception ex)
        {
            await _sharingService.StopSharingAsync();
            SharingState = SharingState.Error;
            StatusBannerText = $"Bridge failed: {ex.Message}";
        }
    }

    public async Task StopSharingInternalAsync()
    {
        _monitorCts?.Cancel();
        _monitorCts?.Dispose();
        _monitorCts = null;

        SharingState = SharingState.Stopping;
        StatusBannerText = "Stopping bridge and restoring original network configuration...";

        await _sharingService.StopSharingAsync();

        ConnectedClients.Clear();
        DownloadMbps = 0;
        UploadMbps = 0;
        SharingState = SharingState.Idle;
        StatusBannerText = Loc["StoppedCleanly"];
    }

    [RelayCommand]
    private async Task SaveCurrentAsPresetAsync()
    {
        var presetName = ShareMode == ShareMode.Hotspot
            ? $"{HotspotSsid} ({SelectedDnsPreset.Name})"
            : $"LAN · {SelectedEthernetAdapter?.Name ?? "Ethernet"}";

        var profile = new QuickPresetProfile
        {
            Id = Guid.NewGuid().ToString("N")[..8],
            ProfileName = presetName,
            Mode = ShareMode,
            Band = HotspotBand,
            HotspotSsid = HotspotSsid,
            HotspotPassword = HotspotPassword,
            PreferredSourceHint = SelectedSource?.FriendlyName,
            PreferredLanAdapterId = SelectedEthernetAdapter?.Id,
            DnsPresetId = SelectedDnsPreset.Id,
            CustomPrimaryDns = CustomPrimaryDns,
            CustomSecondaryDns = CustomSecondaryDns,
            ConsoleModeEnabled = ConsoleModeEnabled,
            KillSwitchEnabled = KillSwitchEnabled,
            Ipv6LeakGuardEnabled = Ipv6LeakGuardEnabled
        };

        SavedPresets.Insert(0, profile);
        SelectedPreset = profile;
        await _profileTrayService.SavePresetsAsync(SavedPresets);
        StatusBannerText = $"Saved preset '{presetName}'.";
    }

    [RelayCommand]
    private async Task CheckOrApplyUpdateAsync()
    {
        if (IsDownloadingUpdate) return;

        var repo = GitHubUpdaterService.ResolveRepository();
        if (_availableRelease is null)
        {
            StatusBannerText = $"{Loc["CheckingUpdates"]} ({repo})";
            var result = await _updaterService.CheckForUpdateDetailedAsync();
            if (result.ErrorMessage is not null)
            {
                StatusBannerText = $"Update check failed: {result.ErrorMessage}";
                return;
            }

            if (result.Release is null)
            {
                var remoteInfo = string.IsNullOrWhiteSpace(result.LatestFoundTag)
                    ? ""
                    : $" / remote: {result.LatestFoundTag}";
                StatusBannerText = $"{Loc["UpToDate"]} ({AppVersionLabel}{remoteInfo} · {result.CheckedRepo})";
                return;
            }

            _availableRelease = result.Release;
            UpdateBadgeText = $"Update {result.Release.TagName}";
            IsUpdateAvailable = true;
        }

        try
        {
            IsDownloadingUpdate = true;
            UpdateProgressPercent = 0;
            StatusBannerText = $"{Loc["DownloadingUpdate"]} {_availableRelease.TagName}...";
            var progress = new Progress<double>(pct =>
            {
                UpdateProgressPercent = pct;
                StatusBannerText = $"{Loc["DownloadingUpdate"]} {_availableRelease.TagName}... {pct:F0}%";
            });
            await _updaterService.DownloadAndApplyUpdateAsync(_availableRelease, progress);

            if (SharingState is SharingState.Active or SharingState.KillSwitchTripped)
            {
                await StopSharingInternalAsync();
            }
            WpfApp.Current.Shutdown();
        }
        catch (Exception ex)
        {
            IsDownloadingUpdate = false;
            StatusBannerText = $"Update failed: {ex.Message}";
        }
    }

    [RelayCommand]
    private void CopyStatus()
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(StatusBannerText))
            {
                System.Windows.Clipboard.SetText(StatusBannerText);
            }
        }
        catch
        {
            // Ignore clipboard contention errors
        }
    }

    [RelayCommand]
    private void OpenNcpa()
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "ncpa.cpl",
                UseShellExecute = true
            });
        }
        catch
        {
            // Ignore shell launch error
        }
    }

    [RelayCommand]
    private void OpenAuthorWebsite()
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = "https://imonz.ir",
            UseShellExecute = true
        });
    }

    private async Task CheckGitHubUpdatesSilentAsync()
    {
        try
        {
            var result = await _updaterService.CheckForUpdateDetailedAsync();
            if (result.Release is not null)
            {
                _availableRelease = result.Release;
                UpdateBadgeText = $"Update {result.Release.TagName}";
                IsUpdateAvailable = true;
            }
        }
        catch
        {
            // Ignore offline update check failures
        }
    }

    private void StartBackgroundMonitor(DetectedSource activeSource)
    {
        _monitorCts?.Cancel();
        _monitorCts?.Dispose();
        _monitorCts = new CancellationTokenSource();
        var token = _monitorCts.Token;

        _ = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(1500));
            bool killSwitchTripped = false;

            while (await timer.WaitForNextTickAsync(token))
            {
                // 1. Kill-Switch VPN Watchdog
                if (KillSwitchEnabled)
                {
                    bool alive = VpnDetectorService.IsSourceAlive(activeSource);
                    if (!alive && !killSwitchTripped)
                    {
                        killSwitchTripped = true;
                        await _sharingService.SetKillSwitchBlockAsync(true);
                        WpfApp.Current.Dispatcher.Invoke(() =>
                        {
                            SharingState = SharingState.KillSwitchTripped;
                            StatusBannerText = $"KILL-SWITCH ENGAGED: {activeSource.FriendlyName} dropped. Real IP blocked!";
                        });
                    }
                    else if (alive && killSwitchTripped)
                    {
                        killSwitchTripped = false;
                        await _sharingService.SetKillSwitchBlockAsync(false);
                        WpfApp.Current.Dispatcher.Invoke(() =>
                        {
                            SharingState = SharingState.Active;
                            StatusBannerText = $"{activeSource.FriendlyName} reconnected — sharing automatically resumed.";
                        });
                    }
                }

                // 2. Refresh Connected Clients & Live Bandwidth
                var clients = _sharingService.GetConnectedClientsAndSpeed(out var downMbps, out var upMbps);
                WpfApp.Current.Dispatcher.Invoke(() =>
                {
                    DownloadMbps = downMbps;
                    UploadMbps = upMbps;
                    ConnectedClients.Clear();
                    foreach (var c in clients) ConnectedClients.Add(c);
                });
            }
        }, token);
    }

    private void RegenerateQrCode()
    {
        try
        {
            var escapedSsid = EscapeWifiQrField(HotspotSsid);
            var escapedPass = EscapeWifiQrField(HotspotPassword);
            var payload = $"WIFI:T:WPA;S:{escapedSsid};P:{escapedPass};;";

            using var qrGen = new QRCodeGenerator();
            using var qrData = qrGen.CreateQrCode(payload, QRCodeGenerator.ECCLevel.M);
            using var pngQr = new PngByteQRCode(qrData);
            var accent = SelectedThemeAccent;
            byte r = accent?.R ?? 0;
            byte g = accent?.G ?? 230;
            byte b = accent?.B ?? 118;
            var bytes = pngQr.GetGraphic(16, [r, g, b], [22, 27, 34]);

            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = new MemoryStream(bytes);
            bmp.EndInit();
            bmp.Freeze();
            HotspotQrImage = bmp;
        }
        catch
        {
            HotspotQrImage = null;
        }
    }

    private static string EscapeWifiQrField(string value)
        => value.Replace("\\", "\\\\").Replace(";", "\\;").Replace(",", "\\,").Replace(":", "\\:");
}
