using System.Diagnostics;
using System.IO;
using System.Management;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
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
    private const string LegacyIpv6GuardFirewallRuleName = "NetBridge_IPv6_LeakGuard";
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
            Id = "electro",
            Name = "Electro",
            PrimaryDns = "78.157.42.100",
            SecondaryDns = "78.157.42.101",
            Description = "Active gaming & anti-sanction DNS"
        },
        new SmartDnsPreset
        {
            Id = "403",
            Name = "403.online",
            PrimaryDns = "10.202.10.202",
            SecondaryDns = "10.202.10.102",
            Description = "Developer & anti-sanction resolver"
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
            Id = "begzar",
            Name = "Begzar",
            PrimaryDns = "185.55.225.25",
            SecondaryDns = "185.55.226.26",
            Description = "Anti-sanction DNS resolver"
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

    public sealed record StartSharingResult(
        string? ActualSsid,
        string? ActualPassword,
        string? HotspotConfigNote,
        string? FallbackNote);

    public static (string? Ssid, string? Passphrase) TryReadCurrentHotspotConfig()
    {
        try
        {
            foreach (var profile in GetCandidateConnectionProfilesForHotspot())
            {
                try
                {
                    var mgr = NetworkOperatorTetheringManager.CreateFromConnectionProfile(profile);
                    var cfg = mgr.GetCurrentAccessPointConfiguration();
                    if (!string.IsNullOrWhiteSpace(cfg.Ssid))
                    {
                        return (cfg.Ssid, cfg.Passphrase);
                    }
                }
                catch
                {
                    // Try next profile
                }
            }
        }
        catch
        {
            // Non-fatal
        }

        return (null, null);
    }

    public async Task<StartSharingResult> StartSharingAsync(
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

        EnsureAllIcsDependenciesRunning(mode);

        string publicAdapterName;
        string? publicAdapterId;
        bool createdTun = false;

        if (source.Kind == SourceKind.LocalProxy)
        {
            (publicAdapterName, publicAdapterId) = await _tunBridge.StartBridgeAsync(source, ct);
            createdTun = true;
        }
        else
        {
            publicAdapterName = source.AdapterName
                ?? throw new InvalidOperationException("[Source] Selected VPN adapter has no interface name.");
            publicAdapterId = source.AdapterId
                ?? FindAdapterIdByName(publicAdapterName);
        }

        string privateAdapterName;
        string? privateAdapterId;
        string? actualSsid = null;
        string? actualPassword = null;
        string? hotspotConfigNote = null;

        if (mode == ShareMode.Hotspot)
        {
            (actualSsid, actualPassword, hotspotConfigNote) = await StartWinRtHotspotAsync(ssid, password, hotspotBand, ct);
            (privateAdapterName, privateAdapterId) = await WaitForHotspotVirtualAdapterAsync(ct);
        }
        else
        {
            if (lanAdapter is null)
            {
                throw new InvalidOperationException("[LAN] Select a physical Ethernet/LAN adapter first.");
            }
            privateAdapterName = lanAdapter.Name;
            privateAdapterId = lanAdapter.Id;
        }

        var (origPrivDns1, origPrivDns2, privWasDhcp) = ReadCurrentIpv4Dns(privateAdapterName);
        var (origPubDns1, origPubDns2, pubWasDhcp) = ReadCurrentIpv4Dns(publicAdapterName);
        var origPrivateMtu = ReadInterfaceMtu(privateAdapterName);
        var origPublicMtu = ReadInterfaceMtu(publicAdapterName);

        _currentState = new ActiveCleanupState
        {
            StartedUtc = DateTime.UtcNow,
            PublicAdapterName = publicAdapterName,
            PrivateAdapterName = privateAdapterName,
            OriginalPrivateDnsPrimary = origPrivDns1,
            OriginalPrivateDnsSecondary = origPrivDns2,
            PrivateDnsWasDhcp = privWasDhcp,
            OriginalPublicDnsPrimary = origPubDns1,
            OriginalPublicDnsSecondary = origPubDns2,
            PublicDnsWasDhcp = pubWasDhcp,
            OriginalPrivateMtu = origPrivateMtu,
            OriginalPublicMtu = origPublicMtu,
            TunBridgeWasCreated = createdTun,
            KillSwitchFirewallApplied = false,
            Ipv6LeakGuardApplied = ipv6LeakGuardEnabled
        };
        SaveCleanupState(_currentState);
        _lastPrivateAdapterName = privateAdapterName;

        // Enable Windows ICS between Public (VPN/TUN) and Private (Hotspot/LAN) via STA IDispatch
        Func<Task<(string, string)>>? restartHotspot = mode == ShareMode.Hotspot
            ? async () =>
            {
                await StartWinRtHotspotAsync(ssid, password, hotspotBand, ct);
                return await WaitForHotspotVirtualAdapterAsync(ct);
            }
            : null;

        var icsResult = await EnableIcsSharingWithRetryAsync(
            publicAdapterName,
            publicAdapterId,
            privateAdapterName,
            privateAdapterId,
            mode,
            restartHotspot,
            ct);

        privateAdapterName = icsResult.PrivateAdapterName;
        if (!string.Equals(_currentState.PrivateAdapterName, privateAdapterName, StringComparison.OrdinalIgnoreCase))
        {
            _currentState = new ActiveCleanupState
            {
                StartedUtc = _currentState.StartedUtc,
                PublicAdapterName = _currentState.PublicAdapterName,
                PrivateAdapterName = privateAdapterName,
                OriginalPrivateDnsPrimary = _currentState.OriginalPrivateDnsPrimary,
                OriginalPrivateDnsSecondary = _currentState.OriginalPrivateDnsSecondary,
                PrivateDnsWasDhcp = _currentState.PrivateDnsWasDhcp,
                OriginalPublicDnsPrimary = _currentState.OriginalPublicDnsPrimary,
                OriginalPublicDnsSecondary = _currentState.OriginalPublicDnsSecondary,
                PublicDnsWasDhcp = _currentState.PublicDnsWasDhcp,
                OriginalPrivateMtu = _currentState.OriginalPrivateMtu,
                OriginalPublicMtu = _currentState.OriginalPublicMtu,
                TunBridgeWasCreated = _currentState.TunBridgeWasCreated,
                KillSwitchFirewallApplied = _currentState.KillSwitchFirewallApplied,
                Ipv6LeakGuardApplied = _currentState.Ipv6LeakGuardApplied
            };
        }
        _lastPrivateAdapterName = privateAdapterName;
        SaveCleanupState(_currentState);

        // Apply Smart DNS to the PUBLIC (VPN/TUN) adapter — non-fatal if a VPN driver blocks DNS edits
        try
        {
            var (dns1, dns2) = ResolveDnsPair(dnsPreset, customPrimaryDns, customSecondaryDns);
            if (!string.IsNullOrWhiteSpace(dns1))
            {
                await ApplyDnsAsync(publicAdapterName, dns1, dns2, ct);
            }
        }
        catch
        {
            // Keep working ICS bridge even if VPN adapter rejects DNS override
        }

        // Disable IPv6 router discovery/advertising on the Private adapter — non-fatal
        if (ipv6LeakGuardEnabled)
        {
            try
            {
                await EnableIpv6LeakGuardAsync(privateAdapterName, ct);
            }
            catch
            {
                // Non-fatal
            }
        }

        // Apply Console Mode (UPnP + MTU optimization) — non-fatal
        if (consoleModeEnabled)
        {
            try
            {
                await EnableConsoleModeAsync(publicAdapterName, privateAdapterName, ct);
            }
            catch
            {
                // Non-fatal
            }
        }

        try
        {
            await RunCommandAsync("ipconfig.exe", "/flushdns", ct);
        }
        catch
        {
            // Non-fatal
        }

        return new StartSharingResult(actualSsid, actualPassword, hotspotConfigNote, icsResult.FallbackNote);
    }

    public async Task StopSharingAsync()
    {
        try
        {
            RunCommandSync("netsh.exe", $"advfirewall firewall delete rule name=\"{KillSwitchFirewallRuleName}\"");
        }
        catch
        {
            // Ignore firewall cleanup error
        }

        if (_tetheringManager is not null)
        {
            try
            {
                await WaitWhileInTransitionAsync(_tetheringManager, TimeSpan.FromSeconds(5), CancellationToken.None);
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

        DisableAllIcsSharingSafe();

        await RevertInterfaceOverridesAsync(_currentState);
        await _tunBridge.StopBridgeAsync();
        RemoveConsoleFirewallRules();
        DisableIpv6LeakGuardSync(_currentState?.PrivateAdapterName);

        _currentState = null;
        _lastPrivateAdapterName = null;
        _lastRxBytes = 0;
        _lastTxBytes = 0;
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
            // Immediately stop ICS NAT forwarding so connected clients lose access instead of leaking real IP.
            DisableAllIcsSharingSafe();

            // Block forwarded traffic from the ICS client subnet ONLY — never block host PC internet
            // so the VPN client itself can automatically reconnect.
            await RunCommandAsync("netsh.exe", $"advfirewall firewall delete rule name=\"{KillSwitchFirewallRuleName}\"");
            await RunCommandAsync("netsh.exe",
                $"advfirewall firewall add rule name=\"{KillSwitchFirewallRuleName}\" dir=in action=block localip=192.168.137.1 remoteip=192.168.137.2-192.168.137.254 enable=yes profile=any");

            _currentState = new ActiveCleanupState
            {
                StartedUtc = _currentState.StartedUtc,
                PublicAdapterName = _currentState.PublicAdapterName,
                PrivateAdapterName = _currentState.PrivateAdapterName,
                OriginalPrivateDnsPrimary = _currentState.OriginalPrivateDnsPrimary,
                OriginalPrivateDnsSecondary = _currentState.OriginalPrivateDnsSecondary,
                PrivateDnsWasDhcp = _currentState.PrivateDnsWasDhcp,
                OriginalPublicDnsPrimary = _currentState.OriginalPublicDnsPrimary,
                OriginalPublicDnsSecondary = _currentState.OriginalPublicDnsSecondary,
                PublicDnsWasDhcp = _currentState.PublicDnsWasDhcp,
                OriginalPrivateMtu = _currentState.OriginalPrivateMtu,
                OriginalPublicMtu = _currentState.OriginalPublicMtu,
                TunBridgeWasCreated = _currentState.TunBridgeWasCreated,
                KillSwitchFirewallApplied = true,
                Ipv6LeakGuardApplied = _currentState.Ipv6LeakGuardApplied
            };
            SaveCleanupState(_currentState);
        }
        else
        {
            await RunCommandAsync("netsh.exe", $"advfirewall firewall delete rule name=\"{KillSwitchFirewallRuleName}\"");
            if (!string.IsNullOrWhiteSpace(_currentState.PublicAdapterName)
                && !string.IsNullOrWhiteSpace(_currentState.PrivateAdapterName))
            {
                var pubId = FindAdapterIdByName(_currentState.PublicAdapterName);
                var privId = FindAdapterIdByName(_currentState.PrivateAdapterName);
                var resumeMode = _tetheringManager is not null ? ShareMode.Hotspot : ShareMode.LanEthernet;
                await EnableIcsSharingWithRetryAsync(_currentState.PublicAdapterName, pubId, _currentState.PrivateAdapterName, privId, resumeMode, null, CancellationToken.None);
            }
        }
    }

    public async Task RecoverFromUncleanShutdownAsync()
    {
        TunBridgeService.KillOrphanTun2SocksProcesses();
        await RunCommandAsync("netsh.exe", $"advfirewall firewall delete rule name=\"{KillSwitchFirewallRuleName}\"");
        await RunCommandAsync("netsh.exe", $"advfirewall firewall delete rule name=\"{UpnpFirewallRuleName}\"");
        await RunCommandAsync("netsh.exe", $"advfirewall firewall delete rule name=\"{LegacyIpv6GuardFirewallRuleName}\"");

        if (!File.Exists(StateFilePath))
        {
            return;
        }

        try
        {
            var json = await File.ReadAllTextAsync(StateFilePath);
            var staleState = JsonSerializer.Deserialize<ActiveCleanupState>(json);
            DisableAllIcsSharingSafe();
            DisableIpv6LeakGuardSync(staleState?.PrivateAdapterName);
            await RevertInterfaceOverridesAsync(staleState);
        }
        catch
        {
            DisableAllIcsSharingSafe();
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
            RunCommandSync("netsh.exe", $"advfirewall firewall delete rule name=\"{LegacyIpv6GuardFirewallRuleName}\"");
            DisableIpv6LeakGuardSync(_currentState?.PrivateAdapterName);

            if (_tetheringManager is { TetheringOperationalState: TetheringOperationalState.On })
            {
                _tetheringManager.StopTetheringAsync().AsTask().GetAwaiter().GetResult();
            }

            DisableAllIcsSharingSafe();

            if (_currentState is not null)
            {
                if (!string.IsNullOrWhiteSpace(_currentState.PrivateAdapterName) && _currentState.OriginalPrivateMtu is int mtu)
                {
                    RunCommandSync("netsh.exe", $"interface ipv4 set subinterface \"{_currentState.PrivateAdapterName}\" mtu={mtu} store=active");
                }
                if (!string.IsNullOrWhiteSpace(_currentState.PublicAdapterName))
                {
                    if (!_currentState.TunBridgeWasCreated)
                    {
                        if (_currentState.PublicDnsWasDhcp)
                        {
                            RunCommandSync("netsh.exe", $"interface ipv4 set dnsservers name=\"{_currentState.PublicAdapterName}\" source=dhcp");
                        }
                        else if (!string.IsNullOrWhiteSpace(_currentState.OriginalPublicDnsPrimary))
                        {
                            RunCommandSync("netsh.exe", $"interface ipv4 set dnsservers name=\"{_currentState.PublicAdapterName}\" static {_currentState.OriginalPublicDnsPrimary} primary validate=no");
                        }
                    }

                    if (_currentState.OriginalPublicMtu is int pubMtu)
                    {
                        RunCommandSync("netsh.exe", $"interface ipv4 set subinterface \"{_currentState.PublicAdapterName}\" mtu={pubMtu} store=active");
                    }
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

    private async Task<(string? ActualSsid, string? ActualPassword, string? ConfigNote)> StartWinRtHotspotAsync(
        string ssid,
        string password,
        HotspotBand band,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(ssid))
        {
            throw new ArgumentException("[Hotspot] Hotspot SSID cannot be empty.");
        }
        if (password.Length < 8)
        {
            throw new ArgumentException("[Hotspot] Hotspot password must be at least 8 characters.");
        }

        var candidates = GetCandidateConnectionProfilesForHotspot();
        if (candidates.Count == 0)
        {
            throw new InvalidOperationException("[Hotspot:Profile] No active network adapter profile found for Windows Mobile Hotspot. Connect Wi-Fi or Ethernet and try again.");
        }

        var attemptErrors = new List<string>();
        var configErrors = new List<string>();
        var trimmedSsid = ssid.Trim();
        var wantsExplicitBand = band != HotspotBand.Auto;
        var targetBand = band switch
        {
            HotspotBand.FiveGhz => TetheringWiFiBand.FiveGigahertz,
            HotspotBand.TwoPointFourGhz => TetheringWiFiBand.TwoPointFourGigahertz,
            _ => TetheringWiFiBand.Auto
        };

        // Primary Windows Internet profile is already prioritized inside GetCandidateConnectionProfilesForHotspot()
        // (only when it maps to a real physical Wi-Fi/Ethernet adapter, never NetBridge-TUN or VPN profiles).

        for (int attempt = 0; attempt < 2; attempt++)
        {
            if (attempt == 1)
            {
                RestartWindowsService("icssvc");
                EnsureWindowsServiceRunning("SharedAccess");
                await Task.Delay(1200, ct);
            }

            foreach (var profile in candidates)
            {
                var pName = string.IsNullOrWhiteSpace(profile.ProfileName) ? "(unnamed)" : profile.ProfileName;

                try
                {
                    _tetheringManager = NetworkOperatorTetheringManager.CreateFromConnectionProfile(profile);
                }
                catch (Exception ex)
                {
                    attemptErrors.Add($"Create({pName}): {FormatComError(ex)}");
                    continue;
                }

                await WaitWhileInTransitionAsync(_tetheringManager, TimeSpan.FromSeconds(8), ct);

                // Read existing AP config and keep a reference so we mutate it in place (preserves internal Win10 Band/Auth fields)
                NetworkOperatorTetheringAccessPointConfiguration? currentCfg = null;
                bool needsChange = true;
                bool bandApplied = false;
                try
                {
                    currentCfg = _tetheringManager.GetCurrentAccessPointConfiguration();
                    bool needsBand = false;
                    if (wantsExplicitBand)
                    {
                        try
                        {
                            needsBand = currentCfg.IsBandSupported(targetBand) && currentCfg.Band != targetBand;
                        }
                        catch
                        {
                            needsBand = false;
                        }
                    }

                    needsChange = !string.Equals(currentCfg.Ssid, trimmedSsid, StringComparison.Ordinal)
                        || !string.Equals(currentCfg.Passphrase, password, StringComparison.Ordinal)
                        || needsBand;
                }
                catch (Exception ex)
                {
                    configErrors.Add($"ReadCfg({pName}): {FormatComError(ex)}");
                }

                // If Hotspot is already running with the exact desired SSID/password/band, reuse it immediately
                if (_tetheringManager.TetheringOperationalState == TetheringOperationalState.On && !needsChange)
                {
                    var (s, p) = ReadActualHotspotCredentials(_tetheringManager);
                    return (s, p, null);
                }

                // Windows 10/11 requires stopping Mobile Hotspot before changing SSID/password
                if (_tetheringManager.TetheringOperationalState == TetheringOperationalState.On && needsChange)
                {
                    try
                    {
                        await _tetheringManager.StopTetheringAsync().AsTask();
                        await WaitWhileInTransitionAsync(_tetheringManager, TimeSpan.FromSeconds(8), ct);
                        await Task.Delay(500, ct);
                    }
                    catch
                    {
                        // Continue — try configuring anyway
                    }
                }

                // Apply desired SSID & password (mutating existing config first, never forcing Band when Auto)
                if (needsChange)
                {
                    bool configured = false;
                    try
                    {
                        var configToApply = currentCfg ?? new NetworkOperatorTetheringAccessPointConfiguration();
                        configToApply.Ssid = trimmedSsid;
                        configToApply.Passphrase = password;

                        if (wantsExplicitBand)
                        {
                            try
                            {
                                if (configToApply.IsBandSupported(targetBand))
                                {
                                    configToApply.Band = targetBand;
                                    bandApplied = true;
                                }
                            }
                            catch
                            {
                                bandApplied = false;
                            }
                        }

                        await _tetheringManager.ConfigureAccessPointAsync(configToApply).AsTask();
                        configured = true;
                        await Task.Delay(400, ct);
                    }
                    catch (Exception ex)
                    {
                        configErrors.Add($"Config1({pName}): {FormatComError(ex)}");
                    }

                    // Fallback: fresh minimal object with ONLY Ssid + Passphrase (never touching Band at all!)
                    if (!configured)
                    {
                        try
                        {
                            var minimalConfig = new NetworkOperatorTetheringAccessPointConfiguration
                            {
                                Ssid = trimmedSsid,
                                Passphrase = password
                            };
                            bandApplied = false;
                            await _tetheringManager.ConfigureAccessPointAsync(minimalConfig).AsTask();
                            configured = true;
                            await Task.Delay(400, ct);
                        }
                        catch (Exception ex)
                        {
                            configErrors.Add($"Config2({pName}): {FormatComError(ex)}");
                        }
                    }

                    if (!configured)
                    {
                        // Keep note so the user explicitly knows why Windows kept its old SSID/password
                        attemptErrors.Add($"Config({pName}) failed");
                    }
                }

                await WaitWhileInTransitionAsync(_tetheringManager, TimeSpan.FromSeconds(8), ct);

                try
                {
                    if (_tetheringManager.TetheringOperationalState == TetheringOperationalState.On)
                    {
                        var (s, p) = ReadActualHotspotCredentials(_tetheringManager);
                        var note = BuildConfigMismatchNote(trimmedSsid, password, s, p, configErrors);
                        return (s, p, note);
                    }

                    var result = await _tetheringManager.StartTetheringAsync().AsTask();

                    if (result.Status != TetheringOperationStatus.Success && bandApplied)
                    {
                        try
                        {
                            var fallbackConfig = new NetworkOperatorTetheringAccessPointConfiguration
                            {
                                Ssid = trimmedSsid,
                                Passphrase = password
                            };
                            await _tetheringManager.ConfigureAccessPointAsync(fallbackConfig).AsTask();
                            await Task.Delay(400, ct);
                        }
                        catch
                        {
                            // Retry start anyway
                        }
                        await WaitWhileInTransitionAsync(_tetheringManager, TimeSpan.FromSeconds(8), ct);
                        result = await _tetheringManager.StartTetheringAsync().AsTask();
                    }

                    if (result.Status == TetheringOperationStatus.Unknown
                        || _tetheringManager.TetheringOperationalState == TetheringOperationalState.InTransition)
                    {
                        await WaitWhileInTransitionAsync(_tetheringManager, TimeSpan.FromSeconds(10), ct);
                        if (_tetheringManager.TetheringOperationalState != TetheringOperationalState.On)
                        {
                            result = await _tetheringManager.StartTetheringAsync().AsTask();
                        }
                    }

                    if (_tetheringManager.TetheringOperationalState == TetheringOperationalState.On
                        || result.Status == TetheringOperationStatus.Success)
                    {
                        await Task.Delay(350, ct);
                        var (s, p) = ReadActualHotspotCredentials(_tetheringManager);
                        var note = BuildConfigMismatchNote(trimmedSsid, password, s, p, configErrors);
                        return (s, p, note);
                    }

                    var detail = string.IsNullOrWhiteSpace(result.AdditionalErrorMessage)
                        ? ""
                        : $" ({result.AdditionalErrorMessage})";
                    attemptErrors.Add($"Start({pName}): Status={result.Status}{detail}");
                }
                catch (Exception ex)
                {
                    attemptErrors.Add($"Start({pName}): {FormatComError(ex)}");
                }
            }
        }

        var summary = attemptErrors.Count > 0
            ? string.Join(" | ", attemptErrors.Distinct(StringComparer.Ordinal).Take(4))
            : "No compatible adapter accepted Mobile Hotspot.";

        throw new InvalidOperationException(
            $"[Hotspot] Could not start Windows Mobile Hotspot. Make sure Wi-Fi is turned ON in Windows Settings. Details: {summary}");
    }

    private static string? BuildConfigMismatchNote(
        string requestedSsid,
        string requestedPass,
        string? actualSsid,
        string? actualPass,
        List<string> configErrors)
    {
        bool mismatch = (!string.IsNullOrWhiteSpace(actualSsid) && !string.Equals(actualSsid, requestedSsid, StringComparison.Ordinal))
            || (!string.IsNullOrWhiteSpace(actualPass) && !string.Equals(actualPass, requestedPass, StringComparison.Ordinal));
        if (!mismatch)
        {
            return null;
        }

        var reason = configErrors.Count > 0 ? $" · {configErrors.Last()}" : "";
        return $"Windows kept '{actualSsid}'{reason}";
    }

    private static (string? ActualSsid, string? ActualPassword) ReadActualHotspotCredentials(NetworkOperatorTetheringManager manager)
    {
        try
        {
            var actual = manager.GetCurrentAccessPointConfiguration();
            return (actual.Ssid, actual.Passphrase);
        }
        catch
        {
            return (null, null);
        }
    }

    private static string FormatComError(Exception ex)
    {
        var hex = $"0x{ex.HResult:X8}";
        var msg = ex.Message.Trim();
        return msg.Contains(hex, StringComparison.OrdinalIgnoreCase)
            ? msg
            : $"{msg} ({hex})";
    }

    private static List<ConnectionProfile> GetCandidateConnectionProfilesForHotspot()
    {
        var allProfiles = NetworkInformation.GetConnectionProfiles().ToList();
        var nicByGuid = new Dictionary<string, NetworkInterface>(StringComparer.OrdinalIgnoreCase);
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            var key = nic.Id.Trim('{', '}');
            if (!string.IsNullOrWhiteSpace(key))
            {
                nicByGuid[key] = nic;
            }
        }

        string[] virtualKeywords =
        [
            "wintun", "wireguard", "amnezia", "tap-windows", "tap-proton", "tap-nord",
            "openvpn", "openconnect", "cisco", "anyconnect", "proton", "windscribe",
            "nordlynx", "nordvpn", "mullvad", "expressvpn", "surfshark", "cyberghost",
            "softether", "tailscale", "zerotier", "cloudflare", "warp", "outline",
            "sing-tun", "sing-box", "nekobox", "clash", "mihomo", "hiddify", "vpn",
            "hyper-v", "vethernet", "vmware", "virtualbox", "vbox", "loopback",
            "teredo", "isatap", "6to4", "bluetooth", "wi-fi direct", "hosted network",
            "local area connection*", "netbridge-tun", "kernel debug", "wan miniport",
            "pptp", "l2tp", "sstp", "ikev2", "tun", "tap"
        ];

        NetworkInterface? GetMatchingNic(ConnectionProfile p)
        {
            try
            {
                var id = p.NetworkAdapter?.NetworkAdapterId.ToString("D");
                if (!string.IsNullOrWhiteSpace(id) && nicByGuid.TryGetValue(id, out var nic))
                {
                    return nic;
                }
            }
            catch
            {
                // Ignore adapter lookup errors
            }
            return null;
        }

        bool IsVirtualOrVpn(ConnectionProfile p)
        {
            var nic = GetMatchingNic(p);
            var combined = $"{p.ProfileName} {nic?.Name} {nic?.Description}";
            if (virtualKeywords.Any(kw => combined.Contains(kw, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            if (nic is not null && nic.NetworkInterfaceType is NetworkInterfaceType.Ppp
                or NetworkInterfaceType.Tunnel
                or NetworkInterfaceType.Loopback
                or NetworkInterfaceType.Unknown)
            {
                return true;
            }

            // OpenConnect-GUI & TAP/TUN adapters often have names like host_hexid while having IanaInterfaceType 53/131
            var iana = p.NetworkAdapter?.IanaInterfaceType ?? 0;
            if (iana is 23 or 53 or 131)
            {
                return true;
            }

            return false;
        }

        bool IsPhysicalUp(ConnectionProfile p)
        {
            if (IsVirtualOrVpn(p)) return false;
            var nic = GetMatchingNic(p);
            if (nic is not null && nic.OperationalStatus != OperationalStatus.Up)
            {
                return false;
            }

            if (p.IsWlanConnectionProfile) return true;
            if (nic is not null && nic.NetworkInterfaceType is NetworkInterfaceType.Wireless80211
                or NetworkInterfaceType.Ethernet
                or NetworkInterfaceType.GigabitEthernet
                or NetworkInterfaceType.FastEthernetT
                or NetworkInterfaceType.FastEthernetFx)
            {
                return true;
            }

            return p.NetworkAdapter?.IanaInterfaceType is 6 or 71;
        }

        bool IsTetheringEnabled(ConnectionProfile p)
        {
            try
            {
                return NetworkOperatorTetheringManager.GetTetheringCapabilityFromConnectionProfile(p)
                    == TetheringCapability.Enabled;
            }
            catch
            {
                return false;
            }
        }

        bool HasConnectivity(ConnectionProfile p)
        {
            try
            {
                return p.GetNetworkConnectivityLevel() != NetworkConnectivityLevel.None;
            }
            catch
            {
                return false;
            }
        }

        var ordered = new List<ConnectionProfile>();
        void AddUnique(IEnumerable<ConnectionProfile> items)
        {
            foreach (var item in items)
            {
                if (!ordered.Contains(item))
                {
                    ordered.Add(item);
                }
            }
        }

        ConnectionProfile? internet = null;
        try
        {
            internet = NetworkInformation.GetInternetConnectionProfile();
        }
        catch
        {
            // Ignore lookup errors
        }

        bool IsPrimaryInternet(ConnectionProfile p)
        {
            if (internet is null) return false;
            try
            {
                var pId = p.NetworkAdapter?.NetworkAdapterId;
                var iId = internet.NetworkAdapter?.NetworkAdapterId;
                if (pId.HasValue && iId.HasValue && pId.Value == iId.Value)
                {
                    return true;
                }
            }
            catch
            {
                // Fallback to name match
            }
            return string.Equals(p.ProfileName, internet.ProfileName, StringComparison.OrdinalIgnoreCase);
        }

        // Priority 0: Windows' primary Internet profile if it is a real physical Wi-Fi/Ethernet adapter (matches Win10 Settings UI)
        AddUnique(allProfiles.Where(p => IsPrimaryInternet(p) && IsPhysicalUp(p) && IsTetheringEnabled(p)));
        AddUnique(allProfiles.Where(p => IsPrimaryInternet(p) && IsPhysicalUp(p)));
        // Priority 1: Real physical Wi-Fi/Ethernet adapter that is UP, has connectivity, and supports tethering
        AddUnique(allProfiles.Where(p => IsPhysicalUp(p) && HasConnectivity(p) && IsTetheringEnabled(p)));
        // Priority 2: Real physical Wi-Fi/Ethernet adapter that is UP and supports tethering (even if VPN masks connectivity)
        AddUnique(allProfiles.Where(p => IsPhysicalUp(p) && IsTetheringEnabled(p)));
        // Priority 3: Real physical Wi-Fi/Ethernet adapter that is UP (try even if capability query threw)
        AddUnique(allProfiles.Where(p => IsPhysicalUp(p)));
        // Priority 4: Any other non-virtual adapter with connectivity
        AddUnique(allProfiles.Where(p => !IsVirtualOrVpn(p) && HasConnectivity(p)));

        // Priority 5 (last resort only): Non-NetBridge-TUN internet/VPN profiles
        if (internet is not null
            && !(internet.ProfileName?.Contains(TunBridgeService.TunAdapterName, StringComparison.OrdinalIgnoreCase) ?? false))
        {
            AddUnique([internet]);
        }

        AddUnique(allProfiles.Where(p =>
            HasConnectivity(p)
            && !(p.ProfileName?.Contains(TunBridgeService.TunAdapterName, StringComparison.OrdinalIgnoreCase) ?? false)));

        return ordered;
    }

    private static void RestartWindowsService(string serviceName)
    {
        try
        {
            using var sc = new System.ServiceProcess.ServiceController(serviceName);
            if (sc.Status == System.ServiceProcess.ServiceControllerStatus.Running)
            {
                sc.Stop();
                sc.WaitForStatus(System.ServiceProcess.ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(5));
            }
            sc.Start();
            sc.WaitForStatus(System.ServiceProcess.ServiceControllerStatus.Running, TimeSpan.FromSeconds(6));
        }
        catch
        {
            // Non-fatal
        }
    }

    private static async Task WaitWhileInTransitionAsync(
        NetworkOperatorTetheringManager manager,
        TimeSpan timeout,
        CancellationToken ct)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (manager.TetheringOperationalState == TetheringOperationalState.InTransition && DateTime.UtcNow < deadline)
        {
            await Task.Delay(250, ct);
        }
    }

    private static async Task EnableIpv6LeakGuardAsync(string privateAdapterName, CancellationToken ct)
    {
        await RunCommandAsync("netsh.exe", $"advfirewall firewall delete rule name=\"{LegacyIpv6GuardFirewallRuleName}\"", ct);
        await RunCommandAsync("netsh.exe", $"interface ipv6 set interface \"{privateAdapterName}\" routerdiscovery=disabled advertise=disabled", ct);
    }

    private static void DisableIpv6LeakGuardSync(string? privateAdapterName)
    {
        RunCommandSync("netsh.exe", $"advfirewall firewall delete rule name=\"{LegacyIpv6GuardFirewallRuleName}\"");
        if (!string.IsNullOrWhiteSpace(privateAdapterName))
        {
            RunCommandSync("netsh.exe", $"interface ipv6 set interface \"{privateAdapterName}\" routerdiscovery=enabled advertise=default");
        }
    }

    private static async Task<(string AdapterName, string AdapterId)> WaitForHotspotVirtualAdapterAsync(CancellationToken ct)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            var all = NetworkInterface.GetAllNetworkInterfaces();

            // 1. Most reliable & locale-independent: whichever Wi-Fi Direct / virtual adapter holds 192.168.137.1
            var byIp = all.FirstOrDefault(n =>
                n.GetIPProperties().UnicastAddresses.Any(u => u.Address.ToString() == "192.168.137.1"));
            if (byIp is not null)
            {
                return (byIp.Name, byIp.Id);
            }

            // 2. Fallback: Up Wi-Fi Direct / Hosted Network virtual adapter
            var byDesc = all.FirstOrDefault(n =>
                n.OperationalStatus == OperationalStatus.Up
                && (n.Description.Contains("Wi-Fi Direct Virtual Adapter", StringComparison.OrdinalIgnoreCase)
                    || n.Description.Contains("Hosted Network Virtual Adapter", StringComparison.OrdinalIgnoreCase)));
            if (byDesc is not null)
            {
                return (byDesc.Name, byDesc.Id);
            }

            // 3. Fallback: English Local Area Connection* pattern
            var byName = all.FirstOrDefault(n =>
                n.OperationalStatus == OperationalStatus.Up
                && n.Name.Contains("Local Area Connection*", StringComparison.OrdinalIgnoreCase));
            if (byName is not null)
            {
                return (byName.Name, byName.Id);
            }

            await Task.Delay(350, ct);
        }

        throw new System.TimeoutException("[Hotspot] Timed out waiting for Microsoft Wi-Fi Direct Virtual Adapter (192.168.137.1) to come online.");
    }

    private static async Task<(string PrivateAdapterName, string? FallbackNote)> EnableIcsSharingWithRetryAsync(
        string publicAdapterName,
        string? publicAdapterId,
        string privateAdapterName,
        string? privateAdapterId,
        ShareMode mode,
        Func<Task<(string Name, string Id)>>? restartHotspotAsync,
        CancellationToken ct)
    {
        var attemptErrors = new List<string>();
        var currentPrivateName = privateAdapterName;
        var currentPrivateId = privateAdapterId;
        string? repairNote = null;

        for (int attempt = 1; attempt <= 5; attempt++)
        {
            try
            {
                EnsureAllIcsDependenciesRunning(mode);

                // Attempt 2: Repair COM+ / hnetcfg.dll registration, stop conflicting RRAS, clear stale WMI flags (keeps Hotspot alive)
                if (attempt == 2)
                {
                    repairNote = TryRepairIcsSubsystem();
                    ResetStaleHomeNetIcsFlags();
                    await Task.Delay(600, ct);
                }

                // Attempt 3: Full clean reset — clear WMI, restart SharedAccess, then recreate Hotspot adapter
                if (attempt == 3)
                {
                    ResetStaleHomeNetIcsFlags();
                    RestartWindowsService("SharedAccess");
                    await Task.Delay(900, ct);
                    if (mode == ShareMode.Hotspot && restartHotspotAsync is not null)
                    {
                        var restarted = await restartHotspotAsync();
                        currentPrivateName = restarted.Name;
                        currentPrivateId = restarted.Id;
                    }
                }

                // Attempts 1-3: In-process STA COM call
                if (attempt <= 3)
                {
                    bool reverseOrder = attempt == 2;
                    bool skipGlobalDisable = attempt == 1;

                    await RunOnStaThreadAsync(() =>
                    {
                        EnableIcsSharingCore(
                            publicAdapterName,
                            publicAdapterId,
                            currentPrivateName,
                            currentPrivateId,
                            skipGlobalDisable,
                            reverseOrder);
                    });
                    return (currentPrivateName, null);
                }

                // Attempt 4: Fresh native 64-bit Windows PowerShell STA process (bypasses single-file .NET 10 COM quirks)
                // Attempt 5: Fresh native 32-bit (SysWOW64) Windows PowerShell STA process (bypasses x64 COM event subscriber mismatch)
                bool use32Bit = attempt == 5;
                var psExe = GetWindowsPowerShellPath(use32Bit);
                if (psExe is null)
                {
                    continue;
                }

                await EnableIcsViaPowerShellAsync(
                    psExe,
                    publicAdapterName,
                    publicAdapterId,
                    currentPrivateName,
                    currentPrivateId,
                    ct);
                return (currentPrivateName, use32Bit ? "ICS via x86 host" : "ICS via PowerShell host");
            }
            catch (Exception ex)
            {
                var realEx = UnwrapException(ex);
                var msg = realEx is InvalidOperationException && realEx.Message.StartsWith('[')
                    ? realEx.Message
                    : FormatComError(realEx);
                attemptErrors.Add($"Try{attempt}: {msg}");
                if (attempt < 5)
                {
                    await Task.Delay(500, ct);
                }
            }
        }

        // Never fake success when ncpa.cpl has nothing actually shared — report exact Windows diagnostics instead.
        var detail = string.Join(" | ", attemptErrors.Distinct(StringComparer.Ordinal));
        var diag = CollectIcsDiagnosticSnapshot(repairNote);
        var hint = detail.Contains("0x80040201", StringComparison.OrdinalIgnoreCase)
            ? " | Fix: Click 'Open ncpa.cpl' -> right-click your VPN/NetBridge-TUN -> Properties -> Sharing -> enable sharing once (this primes Windows ICS)."
            : "";

        throw new InvalidOperationException(
            $"[ICS] Real Windows sharing failed for '{publicAdapterName}' -> '{currentPrivateName}': {detail} | Diag: {diag}{hint}");
    }

    private static void EnsureAllIcsDependenciesRunning(ShareMode mode)
    {
        EnsureWindowsServiceRunning("RpcSs");
        EnsureWindowsServiceRunning("BFE");
        EnsureWindowsServiceRunning("mpssvc");
        EnsureWindowsServiceRunning("EventSystem");
        EnsureWindowsServiceRunning("SENS");
        EnsureWindowsServiceRunning("COMSysApp");
        EnsureWindowsServiceRunning("Winmgmt");
        EnsureWindowsServiceRunning("Dhcp");
        EnsureWindowsServiceRunning("Netman");
        EnsureWindowsServiceRunning("netprofm");
        EnsureWindowsServiceRunning("NlaSvc");
        EnsureWindowsServiceRunning("SharedAccess");
        if (mode == ShareMode.Hotspot)
        {
            EnsureWindowsServiceRunning("icssvc");
        }
    }

    private static string? TryRepairIcsSubsystem()
    {
        var notes = new List<string>();

        // Stop RRAS (RemoteAccess) if running — it hijacks NAT and breaks ICS with 0x80040201
        try
        {
            using var rras = new System.ServiceProcess.ServiceController("RemoteAccess");
            if (rras.Status == System.ServiceProcess.ServiceControllerStatus.Running
                || rras.Status == System.ServiceProcess.ServiceControllerStatus.StartPending)
            {
                rras.Stop();
                rras.WaitForStatus(System.ServiceProcess.ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(5));
                notes.Add("RRAS=Stopped");
            }
        }
        catch (InvalidOperationException)
        {
            // Service not installed — normal on Windows 10/11 client builds
        }
        catch (Exception ex)
        {
            notes.Add($"RRAS={ex.GetType().Name}");
        }

        // Re-register hnetcfg.dll so INetSharingManager / COM+ EventSystem hooks are intact
        try
        {
            var regsvr = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "regsvr32.exe");
            if (File.Exists(regsvr))
            {
                using var proc = Process.Start(new ProcessStartInfo
                {
                    FileName = regsvr,
                    Arguments = "/s hnetcfg.dll",
                    UseShellExecute = false,
                    CreateNoWindow = true
                });
                if (proc is not null && proc.WaitForExit(5000))
                {
                    notes.Add($"regsvr32={proc.ExitCode}");
                }
            }
        }
        catch (Exception ex)
        {
            notes.Add($"regsvr32={ex.GetType().Name}");
        }

        // Ensure EnableRebootPersistConnection is enabled under SharedAccess
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.CreateSubKey(
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\SharedAccess", writable: true);
            key?.SetValue("EnableRebootPersistConnection", 1, Microsoft.Win32.RegistryValueKind.DWord);
        }
        catch
        {
            // Non-fatal
        }

        return notes.Count > 0 ? string.Join(",", notes) : null;
    }

    private static string CollectIcsDiagnosticSnapshot(string? repairNote)
    {
        string[] servicesToCheck =
        [
            "SharedAccess", "mpssvc", "BFE", "EventSystem", "SENS", "COMSysApp",
            "Netman", "netprofm", "Winmgmt", "Dhcp", "icssvc", "RemoteAccess"
        ];

        var issues = new List<string>();
        foreach (var svcName in servicesToCheck)
        {
            try
            {
                using var sc = new System.ServiceProcess.ServiceController(svcName);
                var status = sc.Status;
                if (string.Equals(svcName, "RemoteAccess", StringComparison.OrdinalIgnoreCase))
                {
                    if (status == System.ServiceProcess.ServiceControllerStatus.Running)
                    {
                        issues.Add("RemoteAccess=Running!");
                    }
                }
                else if (status != System.ServiceProcess.ServiceControllerStatus.Running)
                {
                    issues.Add($"{svcName}={status}");
                }
            }
            catch
            {
                if (!string.Equals(svcName, "RemoteAccess", StringComparison.OrdinalIgnoreCase))
                {
                    issues.Add($"{svcName}=Missing");
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(repairNote))
        {
            issues.Add(repairNote);
        }

        return issues.Count > 0 ? string.Join(", ", issues) : "AllServicesRunning";
    }

    private static string? GetWindowsPowerShellPath(bool wow64x86)
    {
        var winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var path = wow64x86
            ? Path.Combine(winDir, "SysWOW64", "WindowsPowerShell", "v1.0", "powershell.exe")
            : Path.Combine(winDir, "System32", "WindowsPowerShell", "v1.0", "powershell.exe");
        return File.Exists(path) ? path : null;
    }

    private static async Task EnableIcsViaPowerShellAsync(
        string powerShellExe,
        string publicAdapterName,
        string? publicAdapterId,
        string privateAdapterName,
        string? privateAdapterId,
        CancellationToken ct)
    {
        const string script = """
            $ErrorActionPreference = 'Stop'
            function Match-Nic($guid, $name, $targetGuid, $targetName) {
                if (-not [string]::IsNullOrWhiteSpace($guid) -and -not [string]::IsNullOrWhiteSpace($targetGuid)) {
                    $a = $guid.Trim().Trim('{','}')
                    $b = $targetGuid.Trim().Trim('{','}')
                    if ($a.Equals($b, [System.StringComparison]::OrdinalIgnoreCase)) { return $true }
                }
                return (-not [string]::IsNullOrWhiteSpace($name) -and $name.Trim().Equals($targetName.Trim(), [System.StringComparison]::OrdinalIgnoreCase))
            }
            try {
                $m = New-Object -ComObject HNetCfg.HNetShare
                $pubCfg = $null
                $privCfg = $null
                foreach ($c in $m.EnumEveryConnection) {
                    $p = $m.NetConnectionProps.Invoke($c)
                    if ($null -eq $pubCfg -and (Match-Nic $p.Guid $p.Name $env:NB_PUB_GUID $env:NB_PUB_NAME)) {
                        $pubCfg = $m.INetSharingConfigurationForINetConnection.Invoke($c)
                    } elseif ($null -eq $privCfg -and (Match-Nic $p.Guid $p.Name $env:NB_PRIV_GUID $env:NB_PRIV_NAME)) {
                        $privCfg = $m.INetSharingConfigurationForINetConnection.Invoke($c)
                    }
                }
                if ($null -eq $pubCfg) { throw "[Lookup] Source adapter not found in ICS." }
                if ($null -eq $privCfg) { throw "[Lookup] Destination adapter not found in ICS." }
                if ($pubCfg.SharingEnabled -and $pubCfg.SharingConnectionType -eq 0 -and $privCfg.SharingEnabled -and $privCfg.SharingConnectionType -eq 1) {
                    exit 0
                }
                if ($pubCfg.SharingEnabled) { try { $pubCfg.DisableSharing() } catch {} }
                if ($privCfg.SharingEnabled) { try { $privCfg.DisableSharing() } catch {} }
                Start-Sleep -Milliseconds 300
                try {
                    $pubCfg.EnableSharing(0)
                } catch {
                    $ex = $_.Exception
                    $hrVal = if ($ex.InnerException -and $ex.InnerException.HResult -ne 0) { $ex.InnerException.HResult } else { $ex.HResult }
                    $hr = '0x{0:X8}' -f $hrVal
                    throw "[PS:EnablePublic] $($ex.Message) ($hr)"
                }
                Start-Sleep -Milliseconds 350
                try {
                    $privCfg.EnableSharing(1)
                } catch {
                    $ex = $_.Exception
                    $hrVal = if ($ex.InnerException -and $ex.InnerException.HResult -ne 0) { $ex.InnerException.HResult } else { $ex.HResult }
                    $hr = '0x{0:X8}' -f $hrVal
                    throw "[PS:EnablePrivate] $($ex.Message) ($hr)"
                }
                Start-Sleep -Milliseconds 250
                if (-not ($pubCfg.SharingEnabled -and $pubCfg.SharingConnectionType -eq 0 -and $privCfg.SharingEnabled -and $privCfg.SharingConnectionType -eq 1)) {
                    throw "[PS:Verify] Windows did not persist ICS Public/Private state."
                }
            } catch {
                $ex = $_.Exception
                $hrVal = if ($ex.InnerException -and $ex.InnerException.HResult -ne 0) { $ex.InnerException.HResult } else { $ex.HResult }
                $hr = '0x{0:X8}' -f $hrVal
                $msg = $ex.Message
                if ($msg -notmatch '0x[0-9A-Fa-f]{8}') { $msg = "$msg ($hr)" }
                [Console]::Error.WriteLine($msg)
                exit 1
            }
            """;

        var encodedCommand = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(script));
        var psi = new ProcessStartInfo
        {
            FileName = powerShellExe,
            Arguments = $"-NoProfile -NonInteractive -STA -ExecutionPolicy Bypass -EncodedCommand {encodedCommand}",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        psi.Environment["NB_PUB_NAME"] = publicAdapterName;
        psi.Environment["NB_PUB_GUID"] = publicAdapterId ?? "";
        psi.Environment["NB_PRIV_NAME"] = privateAdapterName;
        psi.Environment["NB_PRIV_GUID"] = privateAdapterId ?? "";

        using var proc = Process.Start(psi)
            ?? throw new InvalidOperationException("[PS] Failed to launch Windows PowerShell host.");

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(18));

        var stdErrTask = proc.StandardError.ReadToEndAsync(timeoutCts.Token);
        var stdOutTask = proc.StandardOutput.ReadToEndAsync(timeoutCts.Token);

        try
        {
            await proc.WaitForExitAsync(timeoutCts.Token);
        }
        catch (OperationCanceledException)
        {
            try { proc.Kill(entireProcessTree: true); } catch { }
            throw new InvalidOperationException("[PS] Timed out waiting for Windows ICS PowerShell host.");
        }

        var err = (await stdErrTask).Trim();
        var stdout = (await stdOutTask).Trim();

        if (proc.ExitCode != 0)
        {
            var reason = !string.IsNullOrWhiteSpace(err) ? err : (!string.IsNullOrWhiteSpace(stdout) ? stdout : $"ExitCode={proc.ExitCode}");
            reason = reason.Replace("\r", " ").Replace("\n", " ").Trim();
            throw new InvalidOperationException(reason.StartsWith('[') ? reason : $"[PS] {reason}");
        }
    }

    private static void ResetStaleHomeNetIcsFlags()
    {
        try
        {
            var scope = new ManagementScope(@"\\.\ROOT\Microsoft\HomeNet");
            scope.Connect();
            var query = new ObjectQuery("SELECT * FROM HNet_ConnectionProperties");
            using var searcher = new ManagementObjectSearcher(scope, query);
            foreach (ManagementObject entry in searcher.Get())
            {
                using (entry)
                {
                    bool changed = false;
                    if (entry["IsIcsPrivate"] is true)
                    {
                        entry["IsIcsPrivate"] = false;
                        changed = true;
                    }
                    if (entry["IsIcsPublic"] is true)
                    {
                        entry["IsIcsPublic"] = false;
                        changed = true;
                    }
                    if (changed)
                    {
                        entry.Put();
                    }
                }
            }
        }
        catch
        {
            // Non-fatal WMI cleanup fallback
        }
    }

    private static Exception UnwrapException(Exception ex)
    {
        var current = ex;
        while (current is TargetInvocationException tie && tie.InnerException is not null)
        {
            current = tie.InnerException;
        }
        return current;
    }

    private static void EnableIcsSharingCore(
        string publicAdapterName,
        string? publicAdapterId,
        string privateAdapterName,
        string? privateAdapterId,
        bool skipGlobalDisable,
        bool reverseOrder)
    {
        var sharingType = Type.GetTypeFromProgID("HNetCfg.HNetShare")
            ?? throw new PlatformNotSupportedException("Windows ICS (HNetCfg.HNetShare) COM component is unavailable.");

        var manager = Activator.CreateInstance(sharingType)
            ?? throw new InvalidOperationException("Failed to instantiate HNetCfg.HNetShare COM object.");

        object? enumConnections = null;
        object? publicConfig = null;
        object? privateConfig = null;
        try
        {
            if (!skipGlobalDisable)
            {
                DisableAllIcsSharingInternal(manager);
                Thread.Sleep(500);
            }

            enumConnections = GetComProperty(manager, "EnumEveryConnection");
            if (enumConnections is not System.Collections.IEnumerable enumerable)
            {
                throw new InvalidOperationException("[Enum] ICS EnumEveryConnection returned null.");
            }

            foreach (var conn in enumerable)
            {
                if (conn is null) continue;
                object? props = null;
                bool matched = false;
                try
                {
                    props = GetComIndexedProperty(manager, "NetConnectionProps", conn);
                    if (props is null) continue;

                    var connGuid = GetComProperty(props, "Guid")?.ToString();
                    var connName = GetComProperty(props, "Name")?.ToString();

                    bool isPublic = IsAdapterMatch(connGuid, connName, publicAdapterId, publicAdapterName);
                    bool isPrivate = IsAdapterMatch(connGuid, connName, privateAdapterId, privateAdapterName);

                    if (isPublic && publicConfig is null)
                    {
                        publicConfig = GetComIndexedProperty(manager, "INetSharingConfigurationForINetConnection", conn);
                        matched = true;
                    }
                    else if (isPrivate && privateConfig is null)
                    {
                        privateConfig = GetComIndexedProperty(manager, "INetSharingConfigurationForINetConnection", conn);
                        matched = true;
                    }
                }
                finally
                {
                    if (props is not null && Marshal.IsComObject(props))
                    {
                        Marshal.ReleaseComObject(props);
                    }
                    if (!matched && Marshal.IsComObject(conn))
                    {
                        Marshal.ReleaseComObject(conn);
                    }
                }
            }

            if (publicConfig is null)
            {
                throw new InvalidOperationException($"[Lookup] Source adapter '{publicAdapterName}' ({publicAdapterId ?? "no-guid"}) not found in ICS.");
            }
            if (privateConfig is null)
            {
                throw new InvalidOperationException($"[Lookup] Destination adapter '{privateAdapterName}' ({privateAdapterId ?? "no-guid"}) not found in ICS.");
            }

            // If this exact pair is already enabled as Public (0) + Private (1), leave it running cleanly
            if (IsSharingConfiguredAs(publicConfig, expectedType: 0) && IsSharingConfiguredAs(privateConfig, expectedType: 1))
            {
                return;
            }

            // Clear any conflicting sharing state on just the target pair before enabling
            TryDisableSharingOn(publicConfig);
            TryDisableSharingOn(privateConfig);
            Thread.Sleep(300);

            // 0 = ICSSHARINGTYPE_PUBLIC, 1 = ICSSHARINGTYPE_PRIVATE
            if (!reverseOrder)
            {
                InvokeIcsStep(publicConfig, "EnablePublic", "EnableSharing", 0);
                Thread.Sleep(350);
                InvokeIcsStep(privateConfig, "EnablePrivate", "EnableSharing", 1);
            }
            else
            {
                InvokeIcsStep(privateConfig, "EnablePrivate", "EnableSharing", 1);
                Thread.Sleep(350);
                InvokeIcsStep(publicConfig, "EnablePublic", "EnableSharing", 0);
            }

            // Confirm Windows actually persisted Public + Private sharing in ncpa.cpl
            Thread.Sleep(250);
            bool pubActive = IsSharingConfiguredAs(publicConfig, expectedType: 0);
            bool privActive = IsSharingConfiguredAs(privateConfig, expectedType: 1);
            if (!pubActive || !privActive)
            {
                throw new InvalidOperationException(
                    $"[Verify] Windows did not keep ICS active (Public={pubActive}, Private={privActive}).");
            }
        }
        finally
        {
            if (publicConfig is not null && Marshal.IsComObject(publicConfig)) Marshal.ReleaseComObject(publicConfig);
            if (privateConfig is not null && Marshal.IsComObject(privateConfig)) Marshal.ReleaseComObject(privateConfig);
            if (enumConnections is not null && Marshal.IsComObject(enumConnections)) Marshal.ReleaseComObject(enumConnections);
            if (Marshal.IsComObject(manager)) Marshal.ReleaseComObject(manager);
        }
    }

    private static bool IsSharingConfiguredAs(object config, int expectedType)
    {
        try
        {
            var enabled = GetComProperty(config, "SharingEnabled");
            if (enabled is not true) return false;

            var typeObj = GetComProperty(config, "SharingConnectionType");
            if (typeObj is null) return false;
            return Convert.ToInt32(typeObj) == expectedType;
        }
        catch
        {
            return false;
        }
    }

    private static void TryDisableSharingOn(object config)
    {
        try
        {
            if (GetComProperty(config, "SharingEnabled") is true)
            {
                InvokeComMethod(config, "DisableSharing");
            }
        }
        catch
        {
            // Best-effort clear before re-enabling
        }
    }

    private static void InvokeIcsStep(object comObj, string stage, string methodName, params object[] args)
    {
        try
        {
            InvokeComMethod(comObj, methodName, args);
        }
        catch (Exception ex)
        {
            var inner = UnwrapException(ex);
            throw new InvalidOperationException($"[{stage}] {FormatComError(inner)}", inner);
        }
    }

    private static void DisableAllIcsSharingSafe()
    {
        try
        {
            var task = RunOnStaThreadAsync(() =>
            {
                var sharingType = Type.GetTypeFromProgID("HNetCfg.HNetShare");
                if (sharingType is null) return;

                var manager = Activator.CreateInstance(sharingType);
                if (manager is null) return;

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
            });
            task.Wait(TimeSpan.FromSeconds(4));
        }
        catch
        {
            // Best effort cleanup
        }
    }

    private static void DisableAllIcsSharingInternal(object manager)
    {
        object? enumConnections = null;
        try
        {
            enumConnections = GetComProperty(manager, "EnumEveryConnection");
            if (enumConnections is not System.Collections.IEnumerable enumerable)
            {
                return;
            }

            foreach (var conn in enumerable)
            {
                if (conn is null) continue;
                try
                {
                    var cfg = GetComIndexedProperty(manager, "INetSharingConfigurationForINetConnection", conn);
                    if (cfg is null) continue;
                    try
                    {
                        if (GetComProperty(cfg, "SharingEnabled") is true)
                        {
                            InvokeComMethod(cfg, "DisableSharing");
                        }
                    }
                    finally
                    {
                        if (Marshal.IsComObject(cfg))
                        {
                            Marshal.ReleaseComObject(cfg);
                        }
                    }
                }
                catch
                {
                    // Continue disabling remaining interfaces
                }
                finally
                {
                    if (Marshal.IsComObject(conn))
                    {
                        Marshal.ReleaseComObject(conn);
                    }
                }
            }
        }
        finally
        {
            if (enumConnections is not null && Marshal.IsComObject(enumConnections))
            {
                Marshal.ReleaseComObject(enumConnections);
            }
        }
    }

    private static bool IsAdapterMatch(string? connGuid, string? connName, string? targetGuid, string targetName)
    {
        if (!string.IsNullOrWhiteSpace(connGuid) && !string.IsNullOrWhiteSpace(targetGuid))
        {
            var normA = connGuid.Trim().Trim('{', '}');
            var normB = targetGuid.Trim().Trim('{', '}');
            if (string.Equals(normA, normB, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return !string.IsNullOrWhiteSpace(connName)
            && string.Equals(connName.Trim(), targetName.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    // Pure IDispatch COM helpers — eliminates C# dynamic RuntimeBinderException on .NET 10 __ComObject
    private static object? GetComProperty(object comObj, string propertyName)
        => comObj.GetType().InvokeMember(propertyName, BindingFlags.GetProperty, null, comObj, null);

    private static object? GetComIndexedProperty(object comObj, string propertyName, params object[] args)
    {
        try
        {
            return comObj.GetType().InvokeMember(propertyName, BindingFlags.GetProperty, null, comObj, args);
        }
        catch (MissingMethodException)
        {
            return comObj.GetType().InvokeMember(propertyName, BindingFlags.InvokeMethod, null, comObj, args);
        }
    }

    private static void InvokeComMethod(object comObj, string methodName, params object[] args)
        => comObj.GetType().InvokeMember(methodName, BindingFlags.InvokeMethod, null, comObj, args);

    private static Task RunOnStaThreadAsync(Action action)
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                action();
                tcs.SetResult();
            }
            catch (Exception ex)
            {
                tcs.SetException(ex);
            }
        })
        {
            IsBackground = true
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return tcs.Task;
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
                sc.WaitForStatus(System.ServiceProcess.ServiceControllerStatus.Running, TimeSpan.FromSeconds(5));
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

        if (!string.IsNullOrWhiteSpace(state.PrivateAdapterName) && state.OriginalPrivateMtu is int origMtu)
        {
            await RunCommandAsync("netsh.exe", $"interface ipv4 set subinterface \"{state.PrivateAdapterName}\" mtu={origMtu} store=active");
        }

        if (!string.IsNullOrWhiteSpace(state.PublicAdapterName))
        {
            if (!state.TunBridgeWasCreated)
            {
                if (state.PublicDnsWasDhcp)
                {
                    await RunCommandAsync("netsh.exe", $"interface ipv4 set dnsservers name=\"{state.PublicAdapterName}\" source=dhcp");
                }
                else if (!string.IsNullOrWhiteSpace(state.OriginalPublicDnsPrimary))
                {
                    await ApplyDnsAsync(state.PublicAdapterName, state.OriginalPublicDnsPrimary, state.OriginalPublicDnsSecondary ?? "", CancellationToken.None);
                }
            }

            if (state.OriginalPublicMtu is int origPubMtu)
            {
                await RunCommandAsync("netsh.exe", $"interface ipv4 set subinterface \"{state.PublicAdapterName}\" mtu={origPubMtu} store=active");
            }
        }
    }

    private static string? FindAdapterIdByName(string adapterName)
    {
        return NetworkInterface.GetAllNetworkInterfaces()
            .FirstOrDefault(n => string.Equals(n.Name, adapterName, StringComparison.OrdinalIgnoreCase))
            ?.Id;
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
