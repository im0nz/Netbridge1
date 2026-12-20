using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using NetBridge.Models;

namespace NetBridge.Services;

public sealed class TunBridgeService : IAsyncDisposable
{
    public const string TunAdapterName = "NetBridge-TUN";
    private const string TunIpAddress = "10.255.0.1";
    private const string TunSubnetMask = "255.255.255.0";
    private const string TunGatewayAddress = "10.255.0.2";

    private static readonly string WorkDir = Path.Combine(Path.GetTempPath(), "NetBridge_imonz");
    private Process? _tunProcess;

    public bool IsRunning => _tunProcess is { HasExited: false };

    public async Task<(string AdapterName, string AdapterId)> StartBridgeAsync(DetectedSource proxySource, CancellationToken ct = default)
    {
        if (proxySource.Kind != SourceKind.LocalProxy || proxySource.ProxyPort is not int port)
        {
            throw new InvalidOperationException("[Wintun] TunBridgeService requires an adapter-less LocalProxy source.");
        }

        await StopBridgeAsync();
        KillOrphanTun2SocksProcesses();
        await Task.Delay(200, ct);
        await ExtractNativeAssetsAsync(ct);

        var tun2SocksPath = Path.Combine(WorkDir, "tun2socks.exe");
        var physicalOutboundNic = FindPrimaryPhysicalOutboundAdapterName();

        var scheme = proxySource.ProxyProtocol == ProxyProtocol.Http ? "http" : "socks5";
        var psi = new ProcessStartInfo
        {
            FileName = tun2SocksPath,
            WorkingDirectory = WorkDir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        // Use double-dash flags required by xjasonlyu/tun2socks v2.x (pflag) and ArgumentList for safe adapter names
        psi.ArgumentList.Add("--device");
        psi.ArgumentList.Add($"tun://{TunAdapterName}");
        psi.ArgumentList.Add("--proxy");
        psi.ArgumentList.Add($"{scheme}://127.0.0.1:{port}");
        if (!string.IsNullOrWhiteSpace(physicalOutboundNic))
        {
            psi.ArgumentList.Add("--interface");
            psi.ArgumentList.Add(physicalOutboundNic);
        }
        psi.ArgumentList.Add("--loglevel");
        psi.ArgumentList.Add("warn");

        _tunProcess = Process.Start(psi)
            ?? throw new InvalidOperationException("[Wintun] Failed to start tun2socks.exe process.");

        var stderrBuffer = new List<string>();
        _tunProcess.ErrorDataReceived += (_, e) =>
        {
            if (!string.IsNullOrWhiteSpace(e.Data))
            {
                lock (stderrBuffer)
                {
                    if (stderrBuffer.Count < 20) stderrBuffer.Add(e.Data);
                }
            }
        };
        _tunProcess.BeginOutputReadLine();
        _tunProcess.BeginErrorReadLine();

        // Wait up to 10 seconds for Wintun adapter "NetBridge-TUN" to appear
        var deadline = DateTime.UtcNow.AddSeconds(10);
        NetworkInterface? tunNic = null;
        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            if (_tunProcess.HasExited)
            {
                string err;
                lock (stderrBuffer) err = string.Join(" | ", stderrBuffer);
                throw new InvalidOperationException($"[Wintun] tun2socks exited ({_tunProcess.ExitCode}): {err}");
            }

            tunNic = NetworkInterface.GetAllNetworkInterfaces()
                .FirstOrDefault(n => string.Equals(n.Name, TunAdapterName, StringComparison.OrdinalIgnoreCase));

            if (tunNic is not null)
            {
                break;
            }

            await Task.Delay(250, ct);
        }

        if (tunNic is null)
        {
            await StopBridgeAsync();
            throw new System.TimeoutException($"[Wintun] Timed out waiting for virtual adapter '{TunAdapterName}' to initialize.");
        }

        // Assign static IPv4 + peer gateway with high metric so host traffic isn't hijacked,
        // while Windows ICS recognizes NetBridge-TUN as a valid routable Public NAT interface.
        await RunNetshAsync($"interface ipv4 set address name=\"{TunAdapterName}\" static {TunIpAddress} {TunSubnetMask} {TunGatewayAddress} 900", ct);
        await RunNetshAsync($"interface ipv4 set interface \"{TunAdapterName}\" metric=900", ct);
        await RunNetshAsync($"interface ipv4 set dnsservers name=\"{TunAdapterName}\" static 1.1.1.1 primary validate=no", ct);

        return (tunNic.Name, tunNic.Id);
    }

    public async Task StopBridgeAsync()
    {
        if (_tunProcess is not null)
        {
            try
            {
                if (!_tunProcess.HasExited)
                {
                    _tunProcess.Kill(entireProcessTree: true);
                    await _tunProcess.WaitForExitAsync();
                }
            }
            catch
            {
                // Best effort process termination
            }
            finally
            {
                _tunProcess.Dispose();
                _tunProcess = null;
            }
        }

        KillOrphanTun2SocksProcesses();
    }

    public static void KillOrphanTun2SocksProcesses()
    {
        foreach (var proc in Process.GetProcessesByName("tun2socks"))
        {
            try
            {
                var path = proc.MainModule?.FileName;
                if (path is null || path.StartsWith(WorkDir, StringComparison.OrdinalIgnoreCase))
                {
                    proc.Kill(entireProcessTree: true);
                    proc.WaitForExit(1500);
                }
            }
            catch
            {
                // Ignore protected processes
            }
            finally
            {
                proc.Dispose();
            }
        }
    }

    private static async Task ExtractNativeAssetsAsync(CancellationToken ct)
    {
        Directory.CreateDirectory(WorkDir);

        await ExtractSingleAssetAsync("NetBridge.Native.wintun.dll", "wintun.dll", ct);
        await ExtractSingleAssetAsync("NetBridge.Native.tun2socks.exe", "tun2socks.exe", ct);
    }

    private static async Task ExtractSingleAssetAsync(string resourceName, string fileName, CancellationToken ct)
    {
        var destPath = Path.Combine(WorkDir, fileName);
        var assembly = Assembly.GetExecutingAssembly();

        await using var resourceStream = assembly.GetManifestResourceStream(resourceName);
        if (resourceStream is not null)
        {
            if (File.Exists(destPath) && new FileInfo(destPath).Length == resourceStream.Length)
            {
                return;
            }

            // Retry briefly in case a previous tun2socks instance was still releasing file locks
            for (int attempt = 1; attempt <= 3; attempt++)
            {
                try
                {
                    resourceStream.Position = 0;
                    await using var fs = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.Read);
                    await resourceStream.CopyToAsync(fs, ct);
                    return;
                }
                catch (IOException) when (attempt < 3)
                {
                    await Task.Delay(300, ct);
                }
            }
        }

        var adjacentCandidate = Path.Combine(AppContext.BaseDirectory, "Assets", "Native", fileName);
        if (File.Exists(adjacentCandidate))
        {
            File.Copy(adjacentCandidate, destPath, overwrite: true);
            return;
        }

        if (!File.Exists(destPath))
        {
            throw new FileNotFoundException(
                $"[Wintun] Required native binary '{fileName}' was not found embedded in NetBridge or in '{adjacentCandidate}'.",
                destPath);
        }
    }

    private static string? FindPrimaryPhysicalOutboundAdapterName()
    {
        var candidates = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up
                     && (n.NetworkInterfaceType == NetworkInterfaceType.Ethernet
                         || n.NetworkInterfaceType == NetworkInterfaceType.GigabitEthernet
                         || n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211)
                     && !n.Description.Contains("Virtual", StringComparison.OrdinalIgnoreCase)
                     && !n.Description.Contains("Wintun", StringComparison.OrdinalIgnoreCase)
                     && !n.Description.Contains("TAP-Windows", StringComparison.OrdinalIgnoreCase)
                     && !n.Description.Contains("Wi-Fi Direct", StringComparison.OrdinalIgnoreCase)
                     && !string.Equals(n.Name, TunAdapterName, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(n => n.GetIPProperties().GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork))
            .ToList();

        return candidates.FirstOrDefault()?.Name;
    }

    private static async Task RunNetshAsync(string arguments, CancellationToken ct)
    {
        using var proc = Process.Start(new ProcessStartInfo
        {
            FileName = "netsh.exe",
            Arguments = arguments,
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

    public async ValueTask DisposeAsync()
    {
        await StopBridgeAsync();
    }
}
