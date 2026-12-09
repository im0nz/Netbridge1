using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Reflection;
using NetBridge.Models;

namespace NetBridge.Services;

public sealed class TunBridgeService : IAsyncDisposable
{
    public const string TunAdapterName = "NetBridge-TUN";
    private const string TunIpAddress = "10.255.0.1";
    private const string TunSubnetMask = "255.255.255.0";

    private static readonly string WorkDir = Path.Combine(Path.GetTempPath(), "NetBridge_imonz");
    private Process? _tunProcess;

    public bool IsRunning => _tunProcess is { HasExited: false };

    public async Task<string> StartBridgeAsync(DetectedSource proxySource, CancellationToken ct = default)
    {
        if (proxySource.Kind != SourceKind.LocalProxy || proxySource.ProxyPort is not int port)
        {
            throw new InvalidOperationException("TunBridgeService requires an adapter-less LocalProxy source.");
        }

        await StopBridgeAsync();
        await ExtractNativeAssetsAsync(ct);

        var tun2SocksPath = Path.Combine(WorkDir, "tun2socks.exe");
        var physicalOutboundNic = FindPrimaryPhysicalOutboundAdapterName();

        var scheme = proxySource.ProxyProtocol == ProxyProtocol.Http ? "http" : "socks5";
        var args = string.IsNullOrWhiteSpace(physicalOutboundNic)
            ? $"-device tun://{TunAdapterName} -proxy {scheme}://127.0.0.1:{port} -loglevel warning"
            : $"-device tun://{TunAdapterName} -proxy {scheme}://127.0.0.1:{port} -interface \"{physicalOutboundNic}\" -loglevel warning";

        var psi = new ProcessStartInfo
        {
            FileName = tun2SocksPath,
            Arguments = args,
            WorkingDirectory = WorkDir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        _tunProcess = Process.Start(psi)
            ?? throw new InvalidOperationException("Failed to start tun2socks.exe process.");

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

        // Wait up to 8 seconds for Wintun adapter "NetBridge-TUN" to appear
        var deadline = DateTime.UtcNow.AddSeconds(8);
        NetworkInterface? tunNic = null;
        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            if (_tunProcess.HasExited)
            {
                string err;
                lock (stderrBuffer) err = string.Join(" | ", stderrBuffer);
                throw new InvalidOperationException($"tun2socks exited unexpectedly ({_tunProcess.ExitCode}): {err}");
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
            throw new TimeoutException($"Timed out waiting for virtual adapter '{TunAdapterName}' to initialize.");
        }

        // Assign static IPv4 to NetBridge-TUN so Windows ICS can bind it as the shared source
        await RunNetshAsync($"interface ip set address name=\"{TunAdapterName}\" static {TunIpAddress} {TunSubnetMask}", ct);
        await RunNetshAsync($"interface ipv4 set interface \"{TunAdapterName}\" metric=900", ct);

        return TunAdapterName;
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

            await using var fs = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.Read);
            await resourceStream.CopyToAsync(fs, ct);
            return;
        }

        // Fallback: check alongside executable (e.g., Assets\Native\ during local debug)
        var adjacentCandidate = Path.Combine(AppContext.BaseDirectory, "Assets", "Native", fileName);
        if (File.Exists(adjacentCandidate))
        {
            File.Copy(adjacentCandidate, destPath, overwrite: true);
            return;
        }

        if (!File.Exists(destPath))
        {
            throw new FileNotFoundException(
                $"Required native binary '{fileName}' was not found embedded in NetBridge or in '{adjacentCandidate}'. " +
                $"Place '{fileName}' in Assets\\Native\\ before publishing.",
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
                     && !string.Equals(n.Name, TunAdapterName, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(n => n.GetIPProperties().GatewayAddresses.Any(g => g.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork))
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
