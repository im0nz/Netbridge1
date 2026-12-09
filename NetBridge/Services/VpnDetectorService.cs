using System.Diagnostics;
using System.Drawing;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NetBridge.Models;

namespace NetBridge.Services;

public sealed class VpnDetectorService
{
    private sealed record KnownClientSignature(
        string ProcessKey,
        string FriendlyName,
        bool IsLocalProxy,
        int[] DefaultPorts,
        ProxyProtocol DefaultProtocol);

    private static readonly KnownClientSignature[] KnownClients =
    [
        // Local Proxy Cores & GUI Clients
        new("v2rayn", "v2rayN", true, [10808, 10809, 1080], ProxyProtocol.Socks5),
        new("v2ray", "V2Ray Core", true, [10808, 10809, 1080], ProxyProtocol.Socks5),
        new("xray", "Xray Core", true, [10808, 10809, 1080], ProxyProtocol.Socks5),
        new("sing-box", "sing-box", true, [2080, 10808, 7890], ProxyProtocol.Socks5),
        new("nekoray", "Nekoray", true, [2080, 2081, 10808], ProxyProtocol.Socks5),
        new("nekobox", "NekoBox", true, [2080, 2081, 10808], ProxyProtocol.Socks5),
        new("clash-verge", "Clash Verge", true, [7897, 7890, 7891], ProxyProtocol.Http),
        new("clash", "Clash", true, [7890, 7891, 7897], ProxyProtocol.Http),
        new("mihomo", "Mihomo Party", true, [7890, 7897, 10808], ProxyProtocol.Socks5),
        new("hiddify", "Hiddify", true, [12334, 10808, 2334], ProxyProtocol.Socks5),
        new("hiddifynext", "Hiddify", true, [12334, 10808, 2334], ProxyProtocol.Socks5),
        new("matsuri", "Matsuri", true, [10808, 2080], ProxyProtocol.Socks5),
        new("winxray", "WinXray", true, [10808, 10809], ProxyProtocol.Socks5),
        new("v2raya", "v2rayA", true, [20170, 20171, 20172], ProxyProtocol.Socks5),
        new("shadowsocks", "Shadowsocks", true, [1080, 1081], ProxyProtocol.Socks5),
        new("ss-local", "Shadowsocks", true, [1080, 1081], ProxyProtocol.Socks5),
        new("oblivion", "Oblivion Desktop", true, [8086, 1080, 10808], ProxyProtocol.Socks5),
        new("psiphon", "Psiphon", true, [1080, 8080, 1081], ProxyProtocol.Socks5),
        new("lantern", "Lantern", true, [8787, 1080], ProxyProtocol.Http),
        new("tor", "Tor Proxy", true, [9050, 9150], ProxyProtocol.Socks5),
        new("hysteria", "Hysteria", true, [1080, 10808], ProxyProtocol.Socks5),
        new("tuic", "TUIC", true, [1080, 10808], ProxyProtocol.Socks5),
        new("trojan", "Trojan", true, [1080, 1081], ProxyProtocol.Socks5),
        new("brook", "Brook", true, [1080, 2080], ProxyProtocol.Socks5),
        new("gost", "GOST Proxy", true, [1080, 8080], ProxyProtocol.Socks5),
        new("naive", "NaiveProxy", true, [1080, 10808], ProxyProtocol.Socks5),
        new("privoxy", "Privoxy", true, [8118], ProxyProtocol.Http),

        // Adapter-Based VPN Clients
        new("wireguard", "WireGuard", false, [], ProxyProtocol.None),
        new("amnezia", "AmneziaVPN", false, [], ProxyProtocol.None),
        new("openvpn", "OpenVPN", false, [], ProxyProtocol.None),
        new("openvpn-gui", "OpenVPN GUI", false, [], ProxyProtocol.None),
        new("vpnui", "Cisco AnyConnect", false, [], ProxyProtocol.None),
        new("vpnagent", "Cisco AnyConnect", false, [], ProxyProtocol.None),
        new("protonvpn", "Proton VPN", false, [], ProxyProtocol.None),
        new("windscribe", "Windscribe", false, [], ProxyProtocol.None),
        new("nordvpn", "NordVPN", false, [], ProxyProtocol.None),
        new("mullvad", "Mullvad VPN", false, [], ProxyProtocol.None),
        new("expressvpn", "ExpressVPN", false, [], ProxyProtocol.None),
        new("surfshark", "Surfshark", false, [], ProxyProtocol.None),
        new("cyberghost", "CyberGhost VPN", false, [], ProxyProtocol.None),
        new("pia-client", "Private Internet Access", false, [], ProxyProtocol.None),
        new("adguardvpn", "AdGuard VPN", false, [], ProxyProtocol.None),
        new("forticlient", "FortiClient VPN", false, [], ProxyProtocol.None),
        new("pangpa", "GlobalProtect", false, [], ProxyProtocol.None),
        new("softether", "SoftEther VPN", false, [], ProxyProtocol.None),
        new("tailscale", "Tailscale", false, [], ProxyProtocol.None),
        new("cloudflare warp", "Cloudflare WARP", false, [], ProxyProtocol.None),
        new("warp-svc", "Cloudflare WARP", false, [], ProxyProtocol.None),
        new("outline", "Outline VPN", false, [], ProxyProtocol.None)
    ];

    private static readonly string[] VpnAdapterKeywords =
    [
        "wintun", "wireguard", "amnezia", "tap-windows", "openvpn", "cisco", "anyconnect",
        "proton", "windscribe", "nordlynx", "mullvad", "expressvpn", "surfshark", "cyberghost",
        "private internet", "adguard", "softether", "tailscale", "cloudflare", "warp", "outline",
        "sing-tun", "sing-box", "nekobox", "clash", "v2ray", "hiddify", "fortinet", "pulse",
        "globalprotect", "pptp", "l2tp", "sstp", "ikev2", "tun", "vpn"
    ];

    private static readonly string[] ExcludedVirtualAdapters =
    [
        "hyper-v", "vethernet", "vmware", "virtualbox", "vbox", "loopback",
        "teredo", "isatap", "6to4", "ip-https", "bluetooth", "wi-fi direct",
        "microsoft kernel debug", "wan miniport (network monitor)"
    ];

    private static readonly HashSet<int> GenericProxyProbePorts =
    [
        1080, 1081, 1082, 1088, 1089, 2080, 2081, 2334, 7890, 7891, 7897,
        8080, 8086, 8118, 8787, 9050, 9150, 10808, 10809, 10810, 12334,
        20170, 20171, 20172
    ];

    private static readonly HashSet<string> ExcludedNonProxyProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "system", "idle", "svchost", "services", "lsass", "csrss", "wininit",
        "chrome", "msedge", "firefox", "brave", "opera", "code", "devenv",
        "node", "dotnet", "docker", "wsl", "sqlservr", "mysqld", "postgres"
    };

    public async Task<IReadOnlyList<DetectedSource>> DetectSourcesAsync(CancellationToken ct = default)
    {
        var results = new List<DetectedSource>();
        var processes = Process.GetProcesses();
        var pidPortMap = GetListeningTcpPortsByPid();
        var activeAdapters = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up
                     && n.NetworkInterfaceType != NetworkInterfaceType.Loopback
                     && !string.Equals(n.Name, TunBridgeService.TunAdapterName, StringComparison.OrdinalIgnoreCase))
            .ToList();

        // 1. Universal VPN Adapter Scan (Known + Generic Virtual/Tunnel/PPP Adapters)
        foreach (var nic in activeAdapters)
        {
            if (!IsVpnOrTunnelAdapter(nic))
            {
                continue;
            }

            var ipv4 = GetAdapterIPv4(nic);
            if (ipv4 is null)
            {
                continue;
            }

            var matchedProc = FindMatchingProcessForAdapter(nic, processes);
            var friendlyName = ResolveFriendlyAdapterName(nic, matchedProc);
            var icon = matchedProc.ExePath is not null ? ExtractIconImageSource(matchedProc.ExePath) : null;

            results.Add(new DetectedSource
            {
                Id = $"nic:{nic.Id}",
                FriendlyName = friendlyName,
                Subtitle = $"VPN Tunnel · {nic.Name} ({ipv4})",
                Kind = SourceKind.VpnAdapter,
                AdapterId = nic.Id,
                AdapterName = nic.Name,
                AdapterIpAddress = ipv4.ToString(),
                ProcessId = matchedProc.Pid,
                ProcessName = matchedProc.ProcName,
                ExecutablePath = matchedProc.ExePath,
                AppIcon = icon
            });
        }

        // 2. Universal Local Proxy Scan (Known Clients + Generic Proxy Port Listeners)
        var seenProxyKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var proc in processes)
        {
            ct.ThrowIfCancellationRequested();
            string procName;
            try
            {
                procName = proc.ProcessName;
            }
            catch
            {
                continue;
            }

            if (ExcludedNonProxyProcesses.Contains(procName))
            {
                continue;
            }

            var sig = KnownClients.FirstOrDefault(k =>
                k.IsLocalProxy && procName.Contains(k.ProcessKey, StringComparison.OrdinalIgnoreCase));

            var openPorts = pidPortMap.TryGetValue(proc.Id, out var ports) ? ports : [];
            int listeningPort = 0;

            if (sig is not null)
            {
                listeningPort = openPorts
                    .Where(p => p is > 1024 and < 65535)
                    .OrderByDescending(p => sig.DefaultPorts.Contains(p))
                    .FirstOrDefault();

                if (listeningPort == 0)
                {
                    listeningPort = await FindOpenLocalPortAsync(sig.DefaultPorts, ct);
                }
            }
            else
            {
                // Generic proxy discovery: check if ANY unknown app is listening on common proxy ports
                listeningPort = openPorts.FirstOrDefault(p => GenericProxyProbePorts.Contains(p));
            }

            if (listeningPort == 0)
            {
                continue;
            }

            var detectedProtocol = await ProbeProxyProtocolAsync(
                listeningPort,
                sig?.DefaultProtocol ?? ProxyProtocol.None,
                ct);

            // For unknown processes, require confirmed SOCKS5 or HTTP proxy handshake
            if (sig is null && detectedProtocol == ProxyProtocol.None)
            {
                continue;
            }

            var exePath = TryGetMainModulePath(proc);
            var friendly = ResolveFriendlyProcessName(procName, exePath, sig?.FriendlyName ?? procName);
            var dedupKey = $"{friendly}:{listeningPort}";
            if (!seenProxyKeys.Add(dedupKey))
            {
                continue;
            }

            var finalProtocol = detectedProtocol == ProxyProtocol.None ? ProxyProtocol.Socks5 : detectedProtocol;
            results.Add(new DetectedSource
            {
                Id = $"proxy:{proc.Id}:{listeningPort}",
                FriendlyName = friendly,
                Subtitle = $"Local {finalProtocol.ToString().ToUpperInvariant()} Proxy · 127.0.0.1:{listeningPort}",
                Kind = SourceKind.LocalProxy,
                ProxyProtocol = finalProtocol,
                ProcessId = proc.Id,
                ProcessName = procName,
                ExecutablePath = exePath,
                ProxyPort = listeningPort,
                AppIcon = exePath is not null ? ExtractIconImageSource(exePath) : null
            });
        }

        // 3. Run real TCP/HTTP + UDP/NAT probes in parallel
        await Task.WhenAll(results.Select(source => VerifySourceConnectivityAsync(source, ct)));

        return results
            .OrderByDescending(s => s.IsVerified)
            .ThenByDescending(s => s.IsUdpSupported)
            .ThenBy(s => s.Kind)
            .ThenBy(s => s.FriendlyName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task<bool> VerifySourceConnectivityAsync(DetectedSource source, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            if (source.Kind == SourceKind.VpnAdapter && IPAddress.TryParse(source.AdapterIpAddress, out var localIp))
            {
                using var handler = new SocketsHttpHandler
                {
                    ConnectTimeout = TimeSpan.FromSeconds(4),
                    ConnectCallback = async (context, token) =>
                    {
                        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                        socket.Bind(new IPEndPoint(localIp, 0));
                        await socket.ConnectAsync(context.DnsEndPoint, token);
                        return new NetworkStream(socket, ownsSocket: true);
                    }
                };
                using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(5) };
                using var resp = await client.GetAsync("http://cp.cloudflare.com/generate_204", ct);
                sw.Stop();
                source.IsVerified = resp.IsSuccessStatusCode || resp.StatusCode == HttpStatusCode.NoContent;
                source.LatencyMs = (int)sw.ElapsedMilliseconds;

                if (source.IsVerified)
                {
                    source.IsUdpSupported = await ProbeUdpAdapterAsync(localIp, ct);
                    source.UdpStatusLabel = source.IsUdpSupported ? "UDP OK" : "TCP Only";
                    source.VerificationDetail = $"Verified · {source.LatencyMs} ms · {source.UdpStatusLabel}";
                }
                else
                {
                    source.VerificationDetail = $"Probe failed ({(int)resp.StatusCode})";
                }
                return source.IsVerified;
            }

            if (source.Kind == SourceKind.LocalProxy && source.ProxyPort is int port)
            {
                var scheme = source.ProxyProtocol == ProxyProtocol.Http ? "http" : "socks5";
                using var handler = new SocketsHttpHandler
                {
                    Proxy = new WebProxy($"{scheme}://127.0.0.1:{port}"),
                    UseProxy = true,
                    ConnectTimeout = TimeSpan.FromSeconds(4)
                };
                using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(5) };
                using var resp = await client.GetAsync("http://cp.cloudflare.com/generate_204", ct);
                sw.Stop();
                source.IsVerified = resp.IsSuccessStatusCode || resp.StatusCode == HttpStatusCode.NoContent;
                source.LatencyMs = (int)sw.ElapsedMilliseconds;

                if (source.IsVerified)
                {
                    source.IsUdpSupported = source.ProxyProtocol == ProxyProtocol.Socks5
                        && await ProbeSocks5UdpAssociateAsync(port, ct);
                    source.UdpStatusLabel = source.IsUdpSupported ? "UDP OK" : "TCP Only";
                    source.VerificationDetail = $"Verified · {source.LatencyMs} ms · {source.UdpStatusLabel}";
                }
                else
                {
                    source.VerificationDetail = $"Proxy probe failed ({(int)resp.StatusCode})";
                }
                return source.IsVerified;
            }
        }
        catch (Exception ex)
        {
            source.IsVerified = false;
            source.IsUdpSupported = false;
            source.LatencyMs = null;
            source.VerificationDetail = $"No internet ({ex.GetType().Name})";
            return false;
        }

        source.IsVerified = false;
        source.VerificationDetail = "Unreachable";
        return false;
    }

    public static bool IsSourceAlive(DetectedSource source)
    {
        if (source.Kind == SourceKind.VpnAdapter && !string.IsNullOrWhiteSpace(source.AdapterId))
        {
            var nic = NetworkInterface.GetAllNetworkInterfaces()
                .FirstOrDefault(n => string.Equals(n.Id, source.AdapterId, StringComparison.OrdinalIgnoreCase));
            return nic is not null && nic.OperationalStatus == OperationalStatus.Up;
        }

        if (source.Kind == SourceKind.LocalProxy && source.ProxyPort is int port)
        {
            try
            {
                if (source.ProcessId is int pid)
                {
                    using var p = Process.GetProcessById(pid);
                    if (p.HasExited)
                    {
                        return false;
                    }
                }

                using var tcp = new TcpClient();
                var ar = tcp.BeginConnect(IPAddress.Loopback, port, null, null);
                var ok = ar.AsyncWaitHandle.WaitOne(TimeSpan.FromMilliseconds(450));
                if (ok)
                {
                    tcp.EndConnect(ar);
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }

        return false;
    }

    public static IReadOnlyList<EthernetAdapterOption> GetPhysicalEthernetAdapters()
    {
        return NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.NetworkInterfaceType is NetworkInterfaceType.Ethernet
                     or NetworkInterfaceType.GigabitEthernet
                     or NetworkInterfaceType.FastEthernetT
                     or NetworkInterfaceType.FastEthernetFx)
            .Where(n => !IsVpnOrTunnelAdapter(n)
                     && !ExcludedVirtualAdapters.Any(ex => n.Description.Contains(ex, StringComparison.OrdinalIgnoreCase))
                     && !string.Equals(n.Name, TunBridgeService.TunAdapterName, StringComparison.OrdinalIgnoreCase))
            .Select(n => new EthernetAdapterOption
            {
                Id = n.Id,
                Name = n.Name,
                Description = n.Description,
                IsConnected = n.OperationalStatus == OperationalStatus.Up,
                OperationalStatusText = n.OperationalStatus == OperationalStatus.Up ? "Cable Connected" : "Unplugged"
            })
            .OrderByDescending(a => a.IsConnected)
            .ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static bool IsVpnOrTunnelAdapter(NetworkInterface nic)
    {
        var combined = $"{nic.Name} {nic.Description}";
        if (ExcludedVirtualAdapters.Any(ex => combined.Contains(ex, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        if (nic.NetworkInterfaceType is NetworkInterfaceType.Ppp or NetworkInterfaceType.Tunnel)
        {
            return true;
        }

        // Generic virtual adapter type (IfType 53 / Unknown) that isn't physical Wi-Fi or Ethernet
        if (nic.NetworkInterfaceType is NetworkInterfaceType.Unknown or (NetworkInterfaceType)53)
        {
            return true;
        }

        return VpnAdapterKeywords.Any(kw => combined.Contains(kw, StringComparison.OrdinalIgnoreCase));
    }

    private static async Task<bool> ProbeUdpAdapterAsync(IPAddress localIp, CancellationToken ct)
    {
        try
        {
            using var udp = new UdpClient(new IPEndPoint(localIp, 0));
            udp.Client.ReceiveTimeout = 1500;
            var addresses = await Dns.GetHostAddressesAsync("stun.cloudflare.com", ct);
            var stunIp = addresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
            if (stunIp is null) return false;

            var stunReq = BuildStunBindingRequest();
            await udp.SendAsync(stunReq, stunReq.Length, new IPEndPoint(stunIp, 3478));
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(1500);
            var res = await udp.ReceiveAsync(timeoutCts.Token);
            return res.Buffer.Length >= 20 && res.Buffer[0] == 0x01 && res.Buffer[1] == 0x01;
        }
        catch
        {
            return false;
        }
    }

    private static async Task<bool> ProbeSocks5UdpAssociateAsync(int port, CancellationToken ct)
    {
        try
        {
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(IPAddress.Loopback, port, ct);
            var stream = tcp.GetStream();
            stream.ReadTimeout = 1200;
            stream.WriteTimeout = 1200;

            await stream.WriteAsync(new byte[] { 0x05, 0x01, 0x00 }, ct);
            var authResp = new byte[2];
            if (await stream.ReadAsync(authResp, ct) < 2 || authResp[0] != 0x05 || authResp[1] != 0x00)
            {
                return false;
            }

            // SOCKS5 UDP ASSOCIATE request: VER=5, CMD=3 (UDP ASSOCIATE), RSV=0, ATYP=1, 0.0.0.0:0
            byte[] udpAssocReq = [0x05, 0x03, 0x00, 0x01, 0, 0, 0, 0, 0, 0];
            await stream.WriteAsync(udpAssocReq, ct);
            var reply = new byte[10];
            int read = await stream.ReadAsync(reply, ct);
            return read >= 4 && reply[0] == 0x05 && reply[1] == 0x00;
        }
        catch
        {
            return false;
        }
    }

    private static byte[] BuildStunBindingRequest()
    {
        // RFC 5389 STUN Binding Request (20 bytes)
        byte[] packet = new byte[20];
        packet[0] = 0x00;
        packet[1] = 0x01; // Binding Request
        packet[2] = 0x00;
        packet[3] = 0x00; // Length = 0
        packet[4] = 0x21;
        packet[5] = 0x12;
        packet[6] = 0xA4;
        packet[7] = 0x42; // Magic Cookie
        Random.Shared.NextBytes(packet.AsSpan(8, 12));
        return packet;
    }

    private static IPAddress? GetAdapterIPv4(NetworkInterface nic)
    {
        return nic.GetIPProperties().UnicastAddresses
            .Select(u => u.Address)
            .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a));
    }

    private static (int? Pid, string? ProcName, string? ExePath) FindMatchingProcessForAdapter(
        NetworkInterface nic,
        Process[] processes)
    {
        var combined = $"{nic.Name} {nic.Description}";
        foreach (var sig in KnownClients)
        {
            if (!combined.Contains(sig.ProcessKey, StringComparison.OrdinalIgnoreCase)
                && !combined.Contains(sig.FriendlyName.Replace(" ", ""), StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (var proc in processes)
            {
                try
                {
                    if (proc.ProcessName.Contains(sig.ProcessKey, StringComparison.OrdinalIgnoreCase))
                    {
                        return (proc.Id, proc.ProcessName, TryGetMainModulePath(proc));
                    }
                }
                catch
                {
                    // Ignore protected system processes
                }
            }
        }

        return (null, null, null);
    }

    private static string ResolveFriendlyAdapterName(
        NetworkInterface nic,
        (int? Pid, string? ProcName, string? ExePath) proc)
    {
        if (proc.ExePath is not null)
        {
            var desc = TryGetFileDescription(proc.ExePath);
            if (!string.IsNullOrWhiteSpace(desc))
            {
                return desc;
            }
        }

        var combined = $"{nic.Name} {nic.Description}";
        foreach (var sig in KnownClients.Where(k => !k.IsLocalProxy))
        {
            if (combined.Contains(sig.ProcessKey, StringComparison.OrdinalIgnoreCase)
                || combined.Contains(sig.FriendlyName.Replace(" ", ""), StringComparison.OrdinalIgnoreCase))
            {
                return sig.FriendlyName;
            }
        }

        if (combined.Contains("tap-windows", StringComparison.OrdinalIgnoreCase)) return "OpenVPN";
        if (combined.Contains("nordlynx", StringComparison.OrdinalIgnoreCase)) return "NordVPN";
        if (combined.Contains("amnezia", StringComparison.OrdinalIgnoreCase)) return "AmneziaVPN";
        if (combined.Contains("nekobox", StringComparison.OrdinalIgnoreCase)) return "NekoBox TUN";
        if (combined.Contains("sing", StringComparison.OrdinalIgnoreCase)) return "sing-box TUN";
        if (combined.Contains("clash", StringComparison.OrdinalIgnoreCase)) return "Clash TUN";
        if (combined.Contains("hiddify", StringComparison.OrdinalIgnoreCase)) return "Hiddify TUN";
        return nic.Name;
    }

    private static string ResolveFriendlyProcessName(string procName, string? exePath, string fallback)
    {
        if (exePath is not null)
        {
            var desc = TryGetFileDescription(exePath);
            if (!string.IsNullOrWhiteSpace(desc) && desc.Length <= 32)
            {
                return desc;
            }
        }

        return string.IsNullOrWhiteSpace(fallback) ? procName : fallback;
    }

    private static string? TryGetMainModulePath(Process proc)
    {
        try
        {
            return proc.MainModule?.FileName;
        }
        catch
        {
            return null;
        }
    }

    private static string? TryGetFileDescription(string exePath)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(exePath);
            return !string.IsNullOrWhiteSpace(info.ProductName)
                ? info.ProductName.Trim()
                : info.FileDescription?.Trim();
        }
        catch
        {
            return null;
        }
    }

    private static ImageSource? ExtractIconImageSource(string exePath)
    {
        try
        {
            using var icon = System.Drawing.Icon.ExtractAssociatedIcon(exePath);
            if (icon is null)
            {
                return null;
            }

            ImageSource? source = null;
            System.Windows.Application.Current?.Dispatcher.Invoke(() =>
            {
                var bmp = Imaging.CreateBitmapSourceFromHIcon(
                    icon.Handle,
                    Int32Rect.Empty,
                    BitmapSizeOptions.FromEmptyOptions());
                bmp.Freeze();
                source = bmp;
            });
            return source;
        }
        catch
        {
            return null;
        }
    }

    private static async Task<int> FindOpenLocalPortAsync(int[] candidatePorts, CancellationToken ct)
    {
        foreach (var port in candidatePorts)
        {
            try
            {
                using var tcp = new TcpClient();
                await tcp.ConnectAsync(IPAddress.Loopback, port, ct);
                return port;
            }
            catch
            {
                // Port not open
            }
        }

        return 0;
    }

    private static async Task<ProxyProtocol> ProbeProxyProtocolAsync(int port, ProxyProtocol preferred, CancellationToken ct)
    {
        try
        {
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(IPAddress.Loopback, port, ct);
            var stream = tcp.GetStream();
            stream.WriteTimeout = 800;
            stream.ReadTimeout = 800;
            await stream.WriteAsync(new byte[] { 0x05, 0x01, 0x00 }, ct);
            var buf = new byte[2];
            var read = await stream.ReadAsync(buf, ct);
            if (read == 2 && buf[0] == 0x05)
            {
                return ProxyProtocol.Socks5;
            }
        }
        catch
        {
            // Fall through to HTTP CONNECT check
        }

        try
        {
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(IPAddress.Loopback, port, ct);
            var stream = tcp.GetStream();
            var req = Encoding.ASCII.GetBytes("CONNECT 1.1.1.1:443 HTTP/1.1\r\nHost: 1.1.1.1:443\r\n\r\n");
            await stream.WriteAsync(req, ct);
            var buf = new byte[16];
            var read = await stream.ReadAsync(buf, ct);
            if (read > 4 && Encoding.ASCII.GetString(buf, 0, read).StartsWith("HTTP/", StringComparison.OrdinalIgnoreCase))
            {
                return ProxyProtocol.Http;
            }
        }
        catch
        {
            // Keep preferred protocol
        }

        return preferred;
    }

    private static Dictionary<int, List<int>> GetListeningTcpPortsByPid()
    {
        var map = new Dictionary<int, List<int>>();
        const int afInet = 2;
        int bufferSize = 0;
        _ = GetExtendedTcpTable(IntPtr.Zero, ref bufferSize, true, afInet, TcpTableClass.TcpTableOwnerPidListener, 0);
        if (bufferSize <= 0)
        {
            return map;
        }

        var buffer = Marshal.AllocHGlobal(bufferSize);
        try
        {
            if (GetExtendedTcpTable(buffer, ref bufferSize, true, afInet, TcpTableClass.TcpTableOwnerPidListener, 0) != 0)
            {
                return map;
            }

            int rowCount = Marshal.ReadInt32(buffer);
            IntPtr rowPtr = IntPtr.Add(buffer, 4);
            int rowSize = Marshal.SizeOf<MibTcpRowOwnerPid>();
            for (int i = 0; i < rowCount; i++)
            {
                var row = Marshal.PtrToStructure<MibTcpRowOwnerPid>(rowPtr);
                int port = ((row.localPort & 0xFF) << 8) | ((row.localPort >> 8) & 0xFF);
                if (!map.TryGetValue(row.owningPid, out var list))
                {
                    list = [];
                    map[row.owningPid] = list;
                }
                list.Add(port);
                rowPtr = IntPtr.Add(rowPtr, rowSize);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }

        return map;
    }

    private enum TcpTableClass
    {
        TcpTableOwnerPidListener = 3
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MibTcpRowOwnerPid
    {
        public uint state;
        public uint localAddr;
        public int localPort;
        public uint remoteAddr;
        public int remotePort;
        public int owningPid;
    }

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern uint GetExtendedTcpTable(
        IntPtr pTcpTable,
        ref int dwOutBufLen,
        bool sort,
        int ipVersion,
        TcpTableClass tblClass,
        uint reserved);
}
