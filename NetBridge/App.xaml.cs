using System.Windows;
using Microsoft.Win32;
using NetBridge.Services;
using NetBridge.ViewModels;
using NetBridge.Views;
using WpfApp = System.Windows.Application;

namespace NetBridge;

public partial class App : WpfApp
{
    private TunBridgeService? _tunBridge;
    private HotspotAndIcsService? _sharingService;
    private ProfileAndTrayService? _profileTrayService;
    private MainViewModel? _viewModel;
    private MainWindow? _mainWindow;
    private bool _isExiting;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _tunBridge = new TunBridgeService();
        _sharingService = new HotspotAndIcsService(_tunBridge);
        var detector = new VpnDetectorService();
        var updater = new GitHubUpdaterService();
        _profileTrayService = new ProfileAndTrayService();

        _viewModel = new MainViewModel(detector, _sharingService, updater, _profileTrayService);
        _mainWindow = new MainWindow(_viewModel, HideToTray);

        _profileTrayService.InitializeTray(
            onShowWindow: ShowFromTray,
            onToggleSharing: () => _ = _viewModel.ToggleSharingAsync(),
            onExitApp: () => _ = ExitSafelyAsync());

        // Crash-Proof Auto-Cleanup Watchdog Hooks
        AppDomain.CurrentDomain.ProcessExit += (_, _) => _sharingService?.EmergencyCleanupSync();
        Console.CancelKeyPress += (_, args) =>
        {
            args.Cancel = true;
            _sharingService?.EmergencyCleanupSync();
        };
        SystemEvents.SessionEnding += (_, _) => _sharingService?.EmergencyCleanupSync();
        DispatcherUnhandledException += (_, exArgs) =>
        {
            _sharingService?.EmergencyCleanupSync();
            exArgs.Handled = false;
        };

        bool startMinimized = e.Args.Any(a => string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase));
        if (!startMinimized)
        {
            _mainWindow.Show();
        }

        await _viewModel.InitializeAsync();
    }

    private void ShowFromTray()
    {
        if (_mainWindow is null) return;
        _mainWindow.Show();
        if (_mainWindow.WindowState == WindowState.Minimized)
        {
            _mainWindow.WindowState = WindowState.Normal;
        }
        _mainWindow.Activate();
    }

    private void HideToTray()
    {
        _mainWindow?.Hide();
    }

    public async Task ExitSafelyAsync()
    {
        if (_isExiting) return;
        _isExiting = true;

        if (_viewModel is not null)
        {
            await _viewModel.StopSharingInternalAsync();
        }
        _sharingService?.EmergencyCleanupSync();
        _profileTrayService?.Dispose();
        Shutdown();
    }
}
