using System.IO;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using WpfFlowDirection = System.Windows.FlowDirection;

namespace NetBridge.Services;

public sealed class LocalizationService : ObservableObject
{
    public static LocalizationService Instance { get; } = new();

    private static readonly string SettingsDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NetBridge_imonz");

    private static readonly string SettingsPath = Path.Combine(SettingsDir, "language.json");

    private string _language = "en";

    private static readonly Dictionary<string, (string En, string Fa)> Strings = new(StringComparer.Ordinal)
    {
        ["AppSubtitle"] = ("by imonz", "ساخته شده توسط imonz"),
        ["ModeSimple"] = ("Simple", "ساده"),
        ["ModeAdvanced"] = ("Advanced", "پیشرفته"),
        ["ThemeColor"] = ("Theme", "رنگ تم"),
        ["SimpleBannerHint"] = ("Simple Mode: Pick your VPN/Proxy, choose Wi-Fi or LAN, and click Start Sharing.", "حالت ساده: فقط VPN/پروکسی و روش اشتراک را انتخاب کرده و دکمه شروع را بزنید."),
        ["ConsoleMode"] = ("Console Mode", "حالت کنسول"),
        ["KillSwitch"] = ("Kill-Switch", "کیل‌سوئیچ"),
        ["Updates"] = ("Updates", "به‌روزرسانی"),
        ["QuickPreset"] = ("Quick Preset:", "پروفایل سریع:"),
        ["SavePreset"] = ("Save Preset", "ذخیره پروفایل"),
        ["StartWithWindows"] = ("Start with Windows", "اجرا با ویندوز"),
        ["SourceTitle"] = ("1. VPN / Proxy Source", "۱. منبع VPN یا پروکسی"),
        ["SourceSubtitle"] = ("Select active tunnel or local SOCKS5/HTTP proxy", "تونل فعال یا پروکسی محلی SOCKS5/HTTP را انتخاب کنید"),
        ["Refresh"] = ("Refresh", "بروزرسانی"),
        ["DestTitle"] = ("2. Destination & Smart DNS", "۲. خروجی اشتراک و DNS هوشمند"),
        ["DestTitleSimple"] = ("2. Destination", "۲. خروجی اشتراک"),
        ["DestSubtitle"] = ("Bridge via Wi-Fi Hotspot or Ethernet LAN cable", "اشتراک از طریق هات‌اسپات وای‌فای یا کابل شبکه LAN"),
        ["HotspotMode"] = ("Wi-Fi Hotspot", "هات‌اسپات وای‌فای"),
        ["LanMode"] = ("LAN Cable", "کابل شبکه (LAN)"),
        ["HotspotSsid"] = ("Hotspot SSID", "نام وای‌فای (SSID)"),
        ["HotspotPass"] = ("Hotspot Password (min 8 chars)", "رمز عبور (حداقل ۸ کاراکتر)"),
        ["HotspotBandLabel"] = ("Wi-Fi Band", "باند فرکانسی وای‌فای"),
        ["BandAuto"] = ("Auto", "خودکار"),
        ["Band5Ghz"] = ("5 GHz (Fast / PS5)", "۵ گیگاهرتز (سریع / PS5)"),
        ["Band24Ghz"] = ("2.4 GHz (Range)", "۲.۴ گیگاهرتز (برد بالا)"),
        ["Ipv6Guard"] = ("IPv6 Leak Guard", "ضد نشت IPv6"),
        ["ScanToConnect"] = ("Scan to Connect", "اسکن برای اتصال"),
        ["TargetEthernet"] = ("Target Physical Ethernet Port", "پورت شبکه (Ethernet) مقصد"),
        ["LanHint"] = ("Connect your PS5, Xbox, or Router via Ethernet cable to this PC port.", "کنسول PS5، Xbox یا روتر را با کابل شبکه به این پورت متصل کنید."),
        ["SmartDns"] = ("Smart DNS Preset (Applied to Shared Interface)", "انتخابگر Smart DNS (اعمال روی کارت شبکه اشتراکی)"),
        ["PrimaryDnsPlaceholder"] = ("Primary DNS (e.g. 1.1.1.1)", "DNS اول (مثلا 1.1.1.1)"),
        ["SecondaryDnsPlaceholder"] = ("Secondary DNS (e.g. 1.0.0.1)", "DNS دوم (مثلا 1.0.0.1)"),
        ["StartSharing"] = ("START SHARING", "شروع اشتراک‌گذاری"),
        ["StopSharing"] = ("STOP SHARING", "توقف اشتراک‌گذاری"),
        ["StartingBridge"] = ("STARTING BRIDGE...", "در حال راه‌اندازی پل شبکه..."),
        ["RevertingNetwork"] = ("REVERTING NETWORK...", "در حال بازگردانی تنظیمات شبکه..."),
        ["KillSwitchStop"] = ("VPN DROPPED (KILL-SWITCH) — STOP", "VPN قطع شد (کیل‌سوئیچ فعال) — توقف"),
        ["ConnectedDevices"] = ("Connected Devices", "دستگاه‌های متصل"),
        ["ColDevice"] = ("Device", "نام دستگاه"),
        ["ColIp"] = ("IP Address", "آدرس IP"),
        ["ColMac"] = ("MAC Address", "آدرس MAC"),
        ["ColDown"] = ("Down (Mbps)", "دانلود (Mbps)"),
        ["ColUp"] = ("Up (Mbps)", "آپلود (Mbps)"),
        ["FooterTech"] = ("Windows 10/11 Portable Bridge · Wintun + tun2socks + WinRT + ICS", "پل پرتابل ویندوز ۱۰/۱۱ · Wintun + tun2socks + WinRT + ICS"),
        ["FooterBrand"] = ("Developed by imonz | imonz.ir", "توسعه توسط imonz | imonz.ir"),
        ["ReadyStatus"] = ("Ready to bridge VPN or Proxy", "آماده اشتراک‌گذاری VPN یا پروکسی"),
        ["NoVpnFound"] = ("No active VPN or local proxy detected. Connect your VPN/V2Ray and click Refresh.", "هیچ VPN یا پروکسی فعالی یافت نشد. ابتدا فیلترشکن را وصل کرده و بروزرسانی بزنید."),
        ["StoppedCleanly"] = ("Sharing stopped cleanly. Windows network restored.", "اشتراک‌گذاری متوقف شد و تنظیمات شبکه ویندوز به حالت اولیه بازگشت."),
        ["ShowAllAdapters"] = ("Show all network adapters", "نمایش همه کارت‌های شبکه"),
        ["ManualProxyPlaceholder"] = ("Manual port, e.g. 10808", "پورت دستی، مثلا 10808"),
        ["AddProxy"] = ("Add", "افزودن"),
        ["CopyError"] = ("Copy Error", "کپی خطا"),
        ["OpenNcpa"] = ("Open ncpa.cpl", "باز کردن ncpa.cpl"),
        ["Copied"] = ("Copied!", "کپی شد!"),
        ["CheckingUpdates"] = ("Checking GitHub Releases...", "در حال بررسی نسخه‌های جدید..."),
        ["UpToDate"] = ("Latest version installed", "آخرین نسخه نصب شده است"),
        ["DownloadingUpdate"] = ("Downloading update", "در حال دانلود نسخه جدید"),
        ["LangToggle"] = ("FA", "EN")
    };

    private LocalizationService()
    {
        LoadSavedLanguage();
    }

    public string CurrentLanguage
    {
        get => _language;
        private set
        {
            if (SetProperty(ref _language, value))
            {
                OnPropertyChanged(nameof(IsPersian));
                OnPropertyChanged(nameof(CurrentFlowDirection));
                OnPropertyChanged("Item[]");
            }
        }
    }

    public bool IsPersian => string.Equals(_language, "fa", StringComparison.OrdinalIgnoreCase);

    public WpfFlowDirection CurrentFlowDirection =>
        IsPersian ? WpfFlowDirection.RightToLeft : WpfFlowDirection.LeftToRight;

    public string this[string key]
    {
        get
        {
            if (Strings.TryGetValue(key, out var pair))
            {
                return IsPersian ? pair.Fa : pair.En;
            }
            return key;
        }
    }

    public void ToggleLanguage()
    {
        CurrentLanguage = IsPersian ? "en" : "fa";
        SaveLanguage();
    }

    private void LoadSavedLanguage()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var lang = JsonSerializer.Deserialize<string>(File.ReadAllText(SettingsPath));
                if (lang is "fa" or "en")
                {
                    _language = lang;
                }
            }
        }
        catch
        {
            _language = "en";
        }
    }

    private void SaveLanguage()
    {
        try
        {
            Directory.CreateDirectory(SettingsDir);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(_language));
        }
        catch
        {
            // Ignore persistence errors
        }
    }
}
