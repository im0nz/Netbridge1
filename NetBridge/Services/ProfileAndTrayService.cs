using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Text.Json;
using System.Windows;
using Microsoft.Win32;
using NetBridge.Models;
using Forms = System.Windows.Forms;

namespace NetBridge.Services;

public sealed class ProfileAndTrayService : IDisposable
{
    private const string StartupRunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string StartupValueName = "NetBridge_imonz";

    private static readonly string PresetsDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NetBridge_imonz");

    private static readonly string PresetsFilePath = Path.Combine(PresetsDir, "presets.json");
    private static readonly string UiSettingsFilePath = Path.Combine(PresetsDir, "ui_settings.json");

    public sealed class UserUiSettings
    {
        public string ThemeId { get; set; } = "green";
        public bool IsAdvancedMode { get; set; } = false;
    }

    private Forms.NotifyIcon? _notifyIcon;
    private Icon? _activeIcon;
    private Icon? _idleIcon;
    private Color _activeAccentColor = Color.FromArgb(0, 230, 118);
    private Forms.ToolStripMenuItem? _toggleShareMenuItem;

    public void InitializeTray(
        Action onShowWindow,
        Action onToggleSharing,
        Action onExitApp)
    {
        _activeIcon = CreateStatusIcon(Color.FromArgb(0, 230, 118));
        _idleIcon = CreateStatusIcon(Color.FromArgb(248, 81, 73));

        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Open NetBridge", null, (_, _) => Application.Current.Dispatcher.Invoke(onShowWindow));

        _toggleShareMenuItem = new Forms.ToolStripMenuItem("Start Sharing", null, (_, _) => Application.Current.Dispatcher.Invoke(onToggleSharing));
        menu.Items.Add(_toggleShareMenuItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Exit Safely (Revert Network)", null, (_, _) => Application.Current.Dispatcher.Invoke(onExitApp));

        _notifyIcon = new Forms.NotifyIcon
        {
            Icon = _idleIcon,
            Text = "NetBridge by imonz — Idle",
            Visible = true,
            ContextMenuStrip = menu
        };

        _notifyIcon.DoubleClick += (_, _) => Application.Current.Dispatcher.Invoke(onShowWindow);
    }

    public void UpdateTrayAccentColor(byte r, byte g, byte b)
    {
        _activeAccentColor = Color.FromArgb(r, g, b);
        var oldIcon = _activeIcon;
        _activeIcon = CreateStatusIcon(_activeAccentColor);
        oldIcon?.Dispose();
    }

    public UserUiSettings LoadUiSettings()
    {
        try
        {
            if (File.Exists(UiSettingsFilePath))
            {
                return JsonSerializer.Deserialize<UserUiSettings>(File.ReadAllText(UiSettingsFilePath)) ?? new UserUiSettings();
            }
        }
        catch
        {
            // Fallback to defaults
        }
        return new UserUiSettings();
    }

    public void SaveUiSettings(UserUiSettings settings)
    {
        try
        {
            Directory.CreateDirectory(PresetsDir);
            File.WriteAllText(UiSettingsFilePath, JsonSerializer.Serialize(settings));
        }
        catch
        {
            // Ignore write errors
        }
    }

    public void UpdateTrayState(SharingState state, string detail)
    {
        if (_notifyIcon is null) return;

        bool isActive = state == SharingState.Active;
        _notifyIcon.Icon = isActive ? _activeIcon : _idleIcon;
        var tooltip = $"NetBridge by imonz — {detail}";
        _notifyIcon.Text = tooltip.Length > 63 ? tooltip[..63] : tooltip;

        if (_toggleShareMenuItem is not null)
        {
            _toggleShareMenuItem.Text = isActive || state == SharingState.KillSwitchTripped
                ? "Stop Sharing"
                : "Start Sharing";
        }
    }

    public async Task<List<QuickPresetProfile>> LoadPresetsAsync()
    {
        if (!File.Exists(PresetsFilePath))
        {
            return
            [
                new QuickPresetProfile
                {
                    Id = "default-gaming",
                    ProfileName = "PS5 / Gaming Hotspot",
                    Mode = ShareMode.Hotspot,
                    HotspotSsid = "NetBridge_5G",
                    HotspotPassword = "imonz1234",
                    DnsPresetId = "radar",
                    ConsoleModeEnabled = true,
                    KillSwitchEnabled = true
                }
            ];
        }

        try
        {
            var json = await File.ReadAllTextAsync(PresetsFilePath);
            return JsonSerializer.Deserialize<List<QuickPresetProfile>>(json) ?? [];
        }
        catch
        {
            return [];
        }
    }

    public async Task SavePresetsAsync(IEnumerable<QuickPresetProfile> presets)
    {
        Directory.CreateDirectory(PresetsDir);
        var json = JsonSerializer.Serialize(presets, new JsonSerializerOptions { WriteIndented = true });
        await File.WriteAllTextAsync(PresetsFilePath, json);
    }

    public static bool IsStartWithWindowsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(StartupRunKeyPath, writable: false);
        return key?.GetValue(StartupValueName) is string val && !string.IsNullOrWhiteSpace(val);
    }

    public static void SetStartWithWindows(bool enabled)
    {
        using var key = Registry.CurrentUser.OpenSubKey(StartupRunKeyPath, writable: true)
            ?? Registry.CurrentUser.CreateSubKey(StartupRunKeyPath, writable: true);

        if (enabled)
        {
            var exePath = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(exePath))
            {
                key.SetValue(StartupValueName, $"\"{exePath}\" --minimized");
            }
        }
        else
        {
            key.DeleteValue(StartupValueName, throwOnMissingValue: false);
        }
    }

    private static Icon CreateStatusIcon(Color accentColor)
    {
        using var bmp = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);

        using var bgBrush = new SolidBrush(Color.FromArgb(13, 17, 23));
        using var borderPen = new Pen(accentColor, 2.5f);
        g.FillEllipse(bgBrush, 2, 2, 28, 28);
        g.DrawEllipse(borderPen, 2, 2, 28, 28);

        using var coreBrush = new SolidBrush(accentColor);
        g.FillEllipse(coreBrush, 10, 10, 12, 12);

        return Icon.FromHandle(bmp.GetHicon());
    }

    public void Dispose()
    {
        if (_notifyIcon is not null)
        {
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
            _notifyIcon = null;
        }
        _activeIcon?.Dispose();
        _idleIcon?.Dispose();
    }
}
