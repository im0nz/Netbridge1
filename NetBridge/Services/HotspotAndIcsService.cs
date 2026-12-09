using System.Diagnostics;
using System.IO;
using System.Management;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using NetBridge.Models;
using Windows.Networking.Connectivity;
using Windows.Networking.NetworkOperators;

namespace NetBridge.Services;

public sealed class HotspotAndIcsService
{
    private const string KillSwitchFirewallRuleName = "NetBridge_KillSwitch_Block";
    private const string UpnpFirewallRuleName = "NetBridge_Console_UPnP";
    private const string Ipv6GuardFirewallRuleName = "NetBridge_IPv6_LeakGuard";
    private const int ConsoleOptimalMtu = 1450;

    private static readonly string StateDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NetBridge_imonz");

    private static readonly string StateFilePath = Path.Combine(StateDir, "active_state.json");

    private readonly TunBridgeService _tunBridge;
    private NetworkOperatorTetheringManager? _tetheringManager;
    private ActiveCleanupState? _currentState;
    private string? _lastPrivateAdapterName;
    private long _lastRxBytes;
    private long _lastTxBytes;
    private DateTime _lastSampleUtc = DateTime.UtcNow;

    public HotspotAndIcsService(TunBridgeService tunBridge)
    {
        _tunBridge = tunBridge;
    }

    public static IReadOnlyList<SmartDnsPreset> BuiltInDnsPresets { get; } =
    [
        new SmartDnsPreset
        {
            Id = "radar",
            Name = "Radar Game",
            PrimaryDns = "10.202.10.10",
            SecondaryDns = "10.202.10.11",
            Description = "Anti-sanction & low-ping gaming DNS"
        },
        new SmartDnsPreset
        {
            Id = "electro",
            Name = "Electro",
            PrimaryDns = "78.157.42.100",
            SecondaryDns = "78.157.42.101",
            Description = "Gaming & anti-sanction resolver"
        },
        new SmartDnsPreset
        {
            Id = "shecan",
            Name = "Shecan",
            PrimaryDns = "178.22.122.100",
            SecondaryDns = "185.51.200.2",
            Description = "Developer & sanction-bypass DNS"
        },
        new SmartDnsPreset
        {
            Id = "cloudflare",
            Name = "Cloudflare",
            PrimaryDns = "1.1.1.1",
            SecondaryDns = "1.0.0.1",
            Description = "Fast global privacy DNS"
        },
        new SmartDnsPreset
        {
            Id = "google",
            Name = "Google Public DNS",
            PrimaryDns = "8.8.8.8",
            SecondaryDns = "8.8.4.4",
            Description = "Global reliable DNS"
        },
        new SmartDnsPreset
        {
            Id = "custom",
            Name = "Custom DNS",
            PrimaryDns = "",
            SecondaryDns = "",
            Description = "Specify custom IPv4 DNS servers",
            IsCustom = true
        }
    ];

    public async Task StartSharingAsync(
        DetectedSource source,
        ShareMode mode,
        HotspotBand hotspotBand,
        string ssid,
        string password,
        EthernetAdapterOption? lanAdapter,
        SmartDnsPreset dnsPreset,
        string customPrimaryDns,
        string customSecondaryDns,
        bool consoleModeEnabled,
        bool ipv6LeakGuardEnabled,
        CancellationToken ct = default)
    {
        await StopSharingAsync();

        string publicAdapterName;
        bool createdTun = false;

        if (source.Kind == SourceKind.LocalProxy)
        {
            publicAdapterName = await _tunBridge.StartBridgeAsync(source, ct);
            createdTun = true;
        }
        else
        {
            publicAdapterName = source.AdapterName
                ?? throw new InvalidOperationException("Selected VPN adapter has no interface name.");
        }

        string privateAdapterName;
        if (mode == ShareMode.Hotspot)
        {
            await StartWinRtHotspotAsync(ssid, password, hotspotBand);
            privateAdapterName = await WaitForHotspotVirtualAdapterAsync(ct);
        }
        else
        {
            if (lanAdapter is null)
            {
                throw new InvalidOperationException("Select a physical Ethernet/LAN adapter first.");
            }
            privateAdapterName = lanAdapter.Name;
        }

        var (origDns1, origDns2, wasDhcp) = ReadCurrentIpv4Dns(privateAdapterName);
        var origPrivateMtu = ReadInterfaceMtu(privateAdapterName);
        var origPublicMtu = ReadInterfaceMtu(publicAdapterName);

        _currentState = new ActiveCleanupState
        {
            StartedUtc = DateTime.UtcNow,
            PublicAdapterName = publicAdapterName,
            PrivateAdapterName = privateAdapterName,
            OriginalPrivateDnsPrimary = origDns1,
            OriginalPrivateDnsSecondary = origDns2,
            PrivateDnsWasDhcp = wasDhcp,
            OriginalPrivateMtu = origPrivateMtu,
            OriginalPublicMtu = origPublicMtu,
            TunBridgeWasCreated = createdTun,
            KillSwitchFirewallApplied = false,
            Ipv6LeakGuardApplied = ipv6LeakGuardEnabled
        };
        SaveCleanupState(_currentState);
        _lastPrivateAdapterName = privateAdapterName;

        // Enable Windows ICS between Public (VPN/TUN) and Private (Hotspot/LAN)
        EnableIcsSharing(publicAdapterName, privateAdapterName);

        // Apply Smart DNS to Private interface
        var (dns1, dns2) = ResolveDnsPair(dnsPreset, customPrimaryDns, customSecondaryDns);
        if (!string.IsNullOrWhiteSpace(dns1))
        {
            await ApplyDnsAsync(privateAdapterName, dns1, dns2, ct);
        }

        // Apply IPv6 Leak Guard so client IPv6 never bypasses IPv4 VPN/TUN
        if (ipv6LeakGuardEnabled)
        {
            await EnableIpv6LeakGuardAsync(privateAdapterName, ct);
        }

        // Apply Console Mode (UPnP + MTU optimization + NAT friendliness)
        if (consoleModeEnabled)
        {
            await EnableConsoleModeAsync(publicAdapterName, privateAdapterName, ct);
        }

        await RunCommandAsync("ipconfig.exe", "/flushdns", ct);
    }

    public async Task StopSharingAsync()
    {
        try
        {
            await SetKillSwitchBlockAsync(false);
        }
        catch
        {
            // Ignore firewall cleanup error
        }

        DisableAllIcsSharing();

        if (_tetheringManager is not null)
        {
            try
            {
                if (_tetheringManager.TetheringOperationalState == TetheringOperationalState.On)
                {
                    await _tetheringManager.StopTetheringAsync().AsTask();
                }
            }
            catch
            {
                // Ignore WinRT stop errors
            }
            _tetheringManager = null;
        }

        await RevertInterfaceOverridesAsync(_currentState);
        await _tunBridge.StopBridgeAsync();
        RemoveConsoleFirewallRules();
        DisableIpv6LeakGuardSync(_currentState?.PrivateAdapterName);

        _currentState = null;
        _lastPrivateAdapterName = null;
        DeleteCleanupStateFile();
    }

    public async Task SetKillSwitchBlockAsync(bool block)
    {
        if (_currentState is null)
        {
            return;
        }

        if (block)
        {
            DisableAllIcsSharing();
            if (!string.IsNullOrWhiteSpace(_currentState.PrivateAdapterName))
            {
                var cmd = $"advfirewall firewall add rule name=\"{KillSwitchFirewallRuleName}\" dir=out action=block enable=yes profile=any";
                await RunCommandAsync("netsh.exe", cmd);
                _currentState = new ActiveCleanupState
                {
                    StartedUtc = _currentState.StartedUtc,
                    PublicAdapterName = _currentState.PublicAdapterName,
                    PrivateAdapterName = _currentState.PrivateAdapterName,
                    OriginalPrivateDnsPrimary = _currentState.OriginalPrivateDnsPrimary,
                    OriginalPrivateDnsSecondary = _currentState.OriginalPrivateDnsSecondary,
                    PrivateDnsWasDhcp = _currentState.PrivateDnsWasDhcp,
                    OriginalPrivateMtu = _currentState.OriginalPrivateMtu,
                    OriginalPublicMtu = _currentState.OriginalPublicMtu,
                    TunBridgeWasCreated = _currentState.TunBridgeWasCreated,
                    KillSwitchFirewallApplied = true,
                    Ipv6LeakGuardApplied = _currentState.Ipv6LeakGuardApplied
                };
                SaveCleanupState(_currentState);
            }
        }
        else
        {
            await RunCommandAsync("netsh.exe", $"advfirewall firewall delete rule name=\"{KillSwitchFirewallRuleName}\"");
            if (!string.IsNullOrWhiteSpace(_currentState.PublicAdapterName)
                && !string.IsNullOrWhiteSpace(_currentState.PrivateAdapterName))
            {
                EnableIcsSharing(_currentState.PublicAdapterName, _currentState.PrivateAdapterName);
            }
        }
    }

    public async Task RecoverFromUncleanShutdownAsync()
    {
        TunBridgeService.KillOrphanTun2SocksProcesses();
        await RunCommandAsync("netsh.exe", $"advfirewall firewall delete rule name=\"{KillSwitchFirewallRuleName}\"");
        await RunCommandAsync("netsh.exe", $"advfirewall firewall delete rule name=\"{UpnpFirewallRuleName}\"");
        await RunCommandAsync("netsh.exe", $"advfirewall firewall delete rule name=\"{Ipv6GuardFirewallRuleName}\"");

        if (!File.Exists(StateFilePath))
        {
            return;
        }

        try
        {
            var json = await File.ReadAllTextAsync(StateFilePath);
            var staleState = JsonSerializer.Deserialize<ActiveCleanupState>(json);
            DisableAllIcsSharing();
            DisableIpv6LeakGuardSync(staleState?.PrivateAdapterName);
            await RevertInterfaceOverridesAsync(staleState);
        }
        catch
        {
            DisableAllIcsSharing();
        }
        finally
        {
            DeleteCleanupStateFile();
        }
    }

    public void EmergencyCleanupSync()
    {
        try
        {
            RunCommandSync("netsh.exe", $"advfirewall firewall delete rule name=\"{KillSwitchFirewallRuleName}\"");
            RunCommandSync("netsh.exe", $"advfirewall firewall delete rule name=\"{UpnpFirewallRuleName}\"");
            DisableIpv6LeakGuardSync(_currentState?.PrivateAdapterName);
            DisableAllIcsSharing();

            if (_tetheringManager is { TetheringOperationalState: TetheringOperationalState.On })
            {
                _tetheringManager.StopTetheringAsync().AsTask().GetAwaiter().GetResult();
            }

            if (_currentState is not null)
            {
                if (!string.IsNullOrWhiteSpace(_currentState.PrivateAdapterName))
                {
                    if (_currentState.PrivateDnsWasDhcp)
                    {
                        RunCommandSync("netsh.exe", $"interface ipv4 set dnsservers name=\"{_currentState.PrivateAdapterName}\" source=dhcp");
                    }
                    if (_currentState.OriginalPrivateMtu is int mtu)
                    {
                        RunCommandSync("netsh.exe", $"interface ipv4 set subinterface \"{_currentState.PrivateAdapterName}\" mtu={mtu} store=active");
                    }
                }
                if (!string.IsNullOrWhiteSpace(_currentState.PublicAdapterName) && _currentState.OriginalPublicMtu is int pubMtu)
                {
                    RunCommandSync("netsh.exe", $"interface ipv4 set subinterface \"{_currentState.PublicAdapterName}\" mtu={pubMtu} store=active");
                }
            }

            TunBridgeService.KillOrphanTun2SocksProcesses();
            DeleteCleanupStateFile();
        }
        catch
        {
            // Never throw inside ProcessExit
        }
    }

    public IReadOnlyList<ConnectedClientInfo> GetConnectedClientsAndSpeed(out double totalDownMbps, out double totalUpMbps)
    {
        totalDownMbps = 0;
        totalUpMbps = 0;

        if (!string.IsNullOrWhiteSpace(_lastPrivateAdapterName))
        {
            var nic = NetworkInterface.GetAllNetworkInterfaces()
                .FirstOrDefault(n => string.Equals(n.Name, _lastPrivateAdapterName, StringComparison.OrdinalIgnoreCase));
            if (nic is not null)
            {
                var stats = nic.GetIPv4Statistics();
                var now = DateTime.UtcNow;
                var elapsed = Math.Max(0.25, (now - _lastSampleUtc).TotalSeconds);

                if (_lastRxBytes > 0 && _lastTxBytes > 0)
                {
                    // On the shared Private interface, BytesSent = download to client, BytesReceived = upload from client
                    var downBytes = Math.Max(0, stats.BytesSent - _lastTxBytes);
                    var upBytes = Math.Max(0, stats.BytesReceived - _lastRxBytes);
                    totalDownMbps = Math.Round((downBytes * 8.0) / (elapsed * 1_000_000.0), 2);
                    totalUpMbps = Math.Round((upBytes * 8.0) / (elapsed * 1_000_000.0), 2);
                }

                _lastRxBytes = stats.BytesReceived;
                _lastTxBytes = stats.BytesSent;
                _lastSampleUtc = now;
            }
        }

        var clients = new List<ConnectedClientInfo>();
        var seenMacs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (_tetheringManager is not null)
        {
            try
            {
                foreach (var tClient in _tetheringManager.GetTetheringClients())
                {
                    var mac = tClient.MacAddress ?? "Unknown";
                    seenMacs.Add(mac);
                    var host = tClient.HostNames.FirstOrDefault()?.DisplayName ?? "Wi-Fi Device";
                    var ip = LookupIpByMacFromArp(mac) ?? "192.168.137.x";
                    clients.Add(new ConnectedClientInfo
                    {
                        HostName = host,
                        IpAddress = ip,
                        MacAddress = mac.ToUpperInvariant(),
                        DownloadMbps = totalDownMbps,
                        UploadMbps = totalUpMbps
                    });
                }
            }
            catch
            {
                // WinRT client query fallback to ARP
            }
        }

        // Supplement with ICS subnet ARP entries (192.168.137.2 - 192.168.137.254)
        foreach (var (ip, mac) in ReadIcsSubnetArpEntries())
        {
            if (seenMacs.Contains(mac))
            {
                continue;
            }
            seenMacs.Add(mac);
            clients.Add(new ConnectedClientInfo
            {
                HostName = TryResolveHostName(ip),
                IpAddress = ip,
                MacAddress = mac.ToUpperInvariant(),
                DownloadMbps = clients.Count == 0 ? totalDownMbps : 0,
                UploadMbps = clients.Count == 0 ? totalUpMbps : 0
            });
        }

        return clients;
    }

    private async Task StartWinRtHotspotAsync(string ssid, string password, HotspotBand band)
    {
        if (string.IsNullOrWhiteSpace(ssid))
        {
            throw new ArgumentException("Hotspot SSID cannot be empty.");
        }
        if (password.Length < 8)
        {
            throw new ArgumentException("Hotspot password must be at least 8 characters.");
        }

        var profile = NetworkInformation.GetInternetConnectionProfile()
            ?? NetworkInformation.GetConnectionProfiles().FirstOrDefault(p => p.GetNetworkConnectivityLevel() != NetworkConnectivityLevel.None)
            ?? throw new InvalidOperationException("No active internet connection profile found for Windows Mobile Hotspot.");

        _tetheringManager = NetworkOperatorTetheringManager.CreateFromConnectionProfile(profile);

        var config = new NetworkOperatorTetheringAccessPointConfiguration
        {
            Ssid = ssid.Trim(),
            Passphrase = password
        };

        var targetBand = band switch
        {
            HotspotBand.FiveGhz => TetheringWiFiBand.FiveGigahertz,
            HotspotBand.TwoPointFourGhz => TetheringWiFiBand.TwoPointFourGigahertz,
            _ => TetheringWiFiBand.Auto
        };

        if (config.IsBandSupported(targetBand))
        {
            config.Band = targetBand;
        }

        await _tetheringManager.ConfigureAccessPointAsync(config).AsTask();

        if (_tetheringManager.TetheringOperationalState != TetheringOperationalState.On)
        {
            var result = await _tetheringManager.StartTetheringAsync().AsTask();
            if (result.Status != TetheringOperationStatus.Success)
            {
                throw new InvalidOperationException($"Windows Mobile Hotspot failed to start: {result.Status} ({result.AdditionalErrorMessage})");
            }
        }
    }

    private static async Task EnableIpv6LeakGuardAsync(string privateAdapterName, CancellationToken ct)
    {
        await RunCommandAsync("netsh.exe", $"interface ipv6 set interface \"{privateAdapterName}\" routerdiscovery=disabled advertise=disabled", ct);
        await RunCommandAsync("netsh.exe",
            $"advfirewall firewall add rule name=\"{Ipv6GuardFirewallRuleName}\" dir=out action=block protocol=ipv6 enable=yes profile=any",
            ct);
    }

    private static void DisableIpv6LeakGuardSync(string? privateAdapterName)
    {
        RunCommandSync("netsh.exe", $"advfirewall firewall delete rule name=\"{Ipv6GuardFirewallRuleName}\"");
        if (!string.IsNullOrWhiteSpace(privateAdapterName))
        {
            RunCommandSync("netsh.exe", $"interface ipv6 set interface \"{privateAdapterName}\" routerdiscovery=enabled advertise=default");
        }
    }

    private static async Task<string> WaitForHotspotVirtualAdapterAsync(CancellationToken ct)
    {
        var deadline = DateTime.UtcNow.AddSeconds(8);
        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            var nic = NetworkInterface.GetAllNetworkInterfaces()
                .FirstOrDefault(n => n.OperationalStatus == OperationalStatus.Up
                    && (n.Description.Contains("Wi-Fi Direct Virtual Adapter", StringComparison.OrdinalIgnoreCase)
                        || n.Name.Contains("Local Area Connection*", StringComparison.OrdinalIgnoreCase)));

            if (nic is not null)
            {
                return nic.Name;
            }

            await Task.Delay(300, ct);
        }

        throw new System.TimeoutException("Microsoft Wi-Fi Direct Virtual Adapter did not come online after starting Hotspot.");
    }

    private static void EnableIcsSharing(string publicAdapterName, string privateAdapterName)
    {
        var sharingType = Type.GetTypeFromProgID("HNetCfg.HNetShare")
            ?? throw new PlatformNotSupportedException("Windows ICS (HNetCfg.HNetShare) COM component is unavailable.");

        dynamic manager = Activator.CreateInstance(sharingType)!;
        try
        {
            DisableAllIcsSharingInternal(manager);

            dynamic? publicConfig = null;
            dynamic? privateConfig = null;

            foreach (dynamic conn in manager.EnumEveryConnection)
            {
                dynamic props = manager.NetConnectionProps[conn];
                string connName = props.Name;

                if (string.Equals(connName, publicAdapterName, StringComparison.OrdinalIgnoreCase))
                {
                    publicConfig = manager.INetSharingConfigurationForINetConnection[conn];
                }
                else if (string.Equals(connName, privateAdapterName, StringComparison.OrdinalIgnoreCase))
                {
                    privateConfig = manager.INetSharingConfigurationForINetConnection[conn];
                }
            }

            if (publicConfig is null)
            {
                throw new InvalidOperationException($"ICS could not locate source adapter '{publicAdapterName}'.");
            }
            if (privateConfig is null)
            {
                throw new InvalidOperationException($"ICS could not locate destination adapter '{privateAdapterName}'.");
            }

            // 0 = ICSSHARINGTYPE_PUBLIC, 1 = ICSSHARINGTYPE_PRIVATE
            publicConfig.EnableSharing(0);
            privateConfig.EnableSharing(1);
        }
        finally
        {
            if (Marshal.IsComObject(manager))
            {
                Marshal.ReleaseComObject(manager);
            }
        }
    }

    private static void DisableAllIcsSharing()
    {
        var sharingType = Type.GetTypeFromProgID("HNetCfg.HNetShare");
        if (sharingType is null) return;

        dynamic manager = Activator.CreateInstance(sharingType)!;
        try
        {
            DisableAllIcsSharingInternal(manager);
        }
        finally
        {
            if (Marshal.IsComObject(manager))
            {
                Marshal.ReleaseComObject(manager);
            }
        }
    }

    private static void DisableAllIcsSharingInternal(dynamic manager)
    {
        foreach (dynamic conn in manager.EnumEveryConnection)
        {
            try
            {
                dynamic cfg = manager.INetSharingConfigurationForINetConnection[conn];
                if (cfg.SharingEnabled)
                {
                    cfg.DisableSharing();
                }
            }
            catch
            {
                // Continue disabling remaining interfaces
            }
        }
    }

    private static async Task EnableConsoleModeAsync(string publicAdapterName, string privateAdapterName, CancellationToken ct)
    {
        EnsureWindowsServiceRunning("SSDPSRV");
        EnsureWindowsServiceRunning("upnphost");

        await RunCommandAsync("netsh.exe",
            $"advfirewall firewall add rule name=\"{UpnpFirewallRuleName}\" dir=in action=allow protocol=UDP localport=1900 enable=yes profile=any",
            ct);
        await RunCommandAsync("netsh.exe",
            $"advfirewall firewall add rule name=\"{UpnpFirewallRuleName}\" dir=in action=allow protocol=TCP localport=2869 enable=yes profile=any",
            ct);

        await RunCommandAsync("netsh.exe", $"interface ipv4 set subinterface \"{privateAdapterName}\" mtu={ConsoleOptimalMtu} store=active", ct);
        await RunCommandAsync("netsh.exe", $"interface ipv4 set subinterface \"{publicAdapterName}\" mtu={ConsoleOptimalMtu} store=active", ct);
    }

    private static void RemoveConsoleFirewallRules()
    {
        RunCommandSync("netsh.exe", $"advfirewall firewall delete rule name=\"{UpnpFirewallRuleName}\"");
    }

    private static void EnsureWindowsServiceRunning(string serviceName)
    {
        try
        {
            using var sc = new System.ServiceProcess.ServiceController(serviceName);
            if (sc.Status != System.ServiceProcess.ServiceControllerStatus.Running
                && sc.Status != System.ServiceProcess.ServiceControllerStatus.StartPending)
            {
                sc.Start();
                sc.WaitForStatus(System.ServiceProcess.ServiceControllerStatus.Running, TimeSpan.FromSeconds(4));
            }
        }
        catch
        {
            // Non-fatal if policy restricts service start
        }
    }

    private static async Task ApplyDnsAsync(string adapterName, string primaryDns, string secondaryDns, CancellationToken ct)
    {
        if (!IPAddress.TryParse(primaryDns, out _))
        {
            return;
        }

        await RunCommandAsync("netsh.exe", $"interface ipv4 set dnsservers name=\"{adapterName}\" static {primaryDns} primary validate=no", ct);
        if (!string.IsNullOrWhiteSpace(secondaryDns) && IPAddress.TryParse(secondaryDns, out _))
        {
            await RunCommandAsync("netsh.exe", $"interface ipv4 add dnsservers name=\"{adapterName}\" {secondaryDns} index=2 validate=no", ct);
        }

        // Reinforce via WMI for immediate ICS DHCP DNS propagation
        try
        {
            var nic = NetworkInterface.GetAllNetworkInterfaces()
                .FirstOrDefault(n => string.Equals(n.Name, adapterName, StringComparison.OrdinalIgnoreCase));
            if (nic is not null)
            {
                using var mc = new ManagementClass("Win32_NetworkAdapterConfiguration");
                foreach (ManagementObject mo in mc.GetInstances())
                {
                    if (string.Equals(mo["SettingID"]?.ToString(), nic.Id, StringComparison.OrdinalIgnoreCase))
                    {
                        var dnsList = string.IsNullOrWhiteSpace(secondaryDns) ? new[] { primaryDns } : new[] { primaryDns, secondaryDns };
                        var param = mo.GetMethodParameters("SetDNSServerSearchOrder");
                        param["DNSServerSearchOrder"] = dnsList;
                        mo.InvokeMethod("SetDNSServerSearchOrder", param, null);
                    }
                }
            }
        }
        catch
        {
            // netsh already applied DNS
        }
    }

    private static async Task RevertInterfaceOverridesAsync(ActiveCleanupState? state)
    {
        if (state is null)
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(state.PrivateAdapterName))
        {
            if (state.PrivateDnsWasDhcp)
            {
                await RunCommandAsync("netsh.exe", $"interface ipv4 set dnsservers name=\"{state.PrivateAdapterName}\" source=dhcp");
            }
            else if (!string.IsNullOrWhiteSpace(state.OriginalPrivateDnsPrimary))
            {
                await ApplyDnsAsync(state.PrivateAdapterName, state.OriginalPrivateDnsPrimary, state.OriginalPrivateDnsSecondary ?? "", CancellationToken.None);
            }

            if (state.OriginalPrivateMtu is int origMtu)
            {
                await RunCommandAsync("netsh.exe", $"interface ipv4 set subinterface \"{state.PrivateAdapterName}\" mtu={origMtu} store=active");
            }
        }

        if (!string.IsNullOrWhiteSpace(state.PublicAdapterName) && state.OriginalPublicMtu is int origPubMtu)
        {
            await RunCommandAsync("netsh.exe", $"interface ipv4 set subinterface \"{state.PublicAdapterName}\" mtu={origPubMtu} store=active");
        }
    }

    private static (string? Primary, string? Secondary, bool IsDhcp) ReadCurrentIpv4Dns(string adapterName)
    {
        var nic = NetworkInterface.GetAllNetworkInterfaces()
            .FirstOrDefault(n => string.Equals(n.Name, adapterName, StringComparison.OrdinalIgnoreCase));
        if (nic is null) return (null, null, true);

        var props = nic.GetIPProperties();
        var dns = props.DnsAddresses.Where(a => a.AddressFamily == AddressFamily.InterNetwork).Select(a => a.ToString()).ToList();
        bool isDhcp = props.GetIPv4Properties()?.IsDhcpEnabled ?? true;
        return (dns.ElementAtOrDefault(0), dns.ElementAtOrDefault(1), isDhcp);
    }

    private static int? ReadInterfaceMtu(string adapterName)
    {
        var nic = NetworkInterface.GetAllNetworkInterfaces()
            .FirstOrDefault(n => string.Equals(n.Name, adapterName, StringComparison.OrdinalIgnoreCase));
        return nic?.GetIPProperties().GetIPv4Properties()?.Mtu;
    }

    private static (string Primary, string Secondary) ResolveDnsPair(SmartDnsPreset preset, string customPrimary, string customSecondary)
    {
        return preset.IsCustom
            ? (customPrimary.Trim(), customSecondary.Trim())
            : (preset.PrimaryDns, preset.SecondaryDns);
    }

    private static List<(string Ip, string Mac)> ReadIcsSubnetArpEntries()
    {
        var list = new List<(string, string)>();
        try
        {
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = "arp.exe",
                Arguments = "-a",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true
            });
            if (proc is null) return list;

            var output = proc.StandardOutput.ReadToEnd();
            proc.WaitForExit(1500);

            var regex = new Regex(@"(192\.168\.137\.(\d+))\s+([0-9a-fA-F\-]{17})\s+dynamic", RegexOptions.Compiled);
            foreach (Match m in regex.Matches(output))
            {
                if (int.TryParse(m.Groups[2].Value, out int lastOctet) && lastOctet is > 1 and < 255)
                {
                    list.Add((m.Groups[1].Value, m.Groups[3].Value.Replace('-', ':')));
                }
            }
        }
        catch
        {
            // Ignore ARP parse failures
        }
        return list;
    }

    private static string? LookupIpByMacFromArp(string mac)
    {
        var normalized = mac.Replace(":", "-");
        return ReadIcsSubnetArpEntries()
            .FirstOrDefault(x => string.Equals(x.Mac.Replace(":", "-"), normalized, StringComparison.OrdinalIgnoreCase))
            .Ip;
    }

    private static string TryResolveHostName(string ip)
    {
        try
        {
            var entry = Dns.GetHostEntry(ip);
            return string.IsNullOrWhiteSpace(entry.HostName) ? "Connected Device" : entry.HostName;
        }
        catch
        {
            return "Connected Device";
        }
    }

    private static void SaveCleanupState(ActiveCleanupState state)
    {
        Directory.CreateDirectory(StateDir);
        File.WriteAllText(StateFilePath, JsonSerializer.Serialize(state));
    }

    private static void DeleteCleanupStateFile()
    {
        try
        {
            if (File.Exists(StateFilePath)) File.Delete(StateFilePath);
        }
        catch
        {
            // Ignore
        }
    }

    private static async Task RunCommandAsync(string exe, string args, CancellationToken ct = default)
    {
        using var proc = Process.Start(new ProcessStartInfo
        {
            FileName = exe,
            Arguments = args,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        });
        if (proc is not null)
        {
            await proc.WaitForExitAsync(ct);
        }
    }

    private static void RunCommandSync(string exe, string args)
    {
        using var proc = Process.Start(new ProcessStartInfo
        {
            FileName = exe,
            Arguments = args,
            UseShellExecute = false,
            CreateNoWindow = true
        });
        proc?.WaitForExit(2000);
    }
}
