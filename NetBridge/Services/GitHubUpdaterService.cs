using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using NetBridge.Models;

namespace NetBridge.Services;

public sealed class GitHubUpdaterService
{
    private const string LatestReleaseApiUrl = "https://api.github.com/repos/imonz/NetBridge/releases/latest";

    public static Version CurrentVersion
    {
        get
        {
            var raw = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0);
            return new Version(raw.Major, raw.Minor, Math.Max(0, raw.Build));
        }
    }

    public async Task<GitHubReleaseInfo?> CheckForUpdateAsync(CancellationToken ct = default)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("NetBridge-imonz-Updater/1.0");
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");

        using var response = await http.GetAsync(LatestReleaseApiUrl, ct);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        var root = doc.RootElement;

        var tagName = root.GetProperty("tag_name").GetString() ?? "v1.0.0";
        var normalized = tagName.TrimStart('v', 'V').Split('-')[0];
        if (!Version.TryParse(normalized, out var parsedRemote))
        {
            return null;
        }

        var remoteVersion = new Version(parsedRemote.Major, parsedRemote.Minor, Math.Max(0, parsedRemote.Build));
        if (remoteVersion <= CurrentVersion)
        {
            return null;
        }

        string? exeUrl = null;
        if (root.TryGetProperty("assets", out var assets))
        {
            foreach (var asset in assets.EnumerateArray())
            {
                var name = asset.GetProperty("name").GetString() ?? "";
                if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    exeUrl = asset.GetProperty("browser_download_url").GetString();
                    break;
                }
            }
        }

        if (string.IsNullOrWhiteSpace(exeUrl))
        {
            return null;
        }

        return new GitHubReleaseInfo
        {
            TagName = tagName,
            ParsedVersion = remoteVersion,
            ReleaseNotes = root.TryGetProperty("body", out var body) ? (body.GetString() ?? "") : "",
            DownloadUrl = exeUrl,
            HtmlUrl = root.TryGetProperty("html_url", out var html) ? (html.GetString() ?? "https://github.com/imonz/NetBridge/releases") : "https://github.com/imonz/NetBridge/releases"
        };
    }

    public async Task DownloadAndApplyUpdateAsync(
        GitHubReleaseInfo release,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        var currentExePath = Environment.ProcessPath
            ?? throw new InvalidOperationException("Cannot determine running executable path.");

        var workDir = Path.Combine(Path.GetTempPath(), "NetBridge_imonz");
        Directory.CreateDirectory(workDir);

        var downloadedExePath = Path.Combine(workDir, "NetBridge_update.exe");
        var updaterScriptPath = Path.Combine(workDir, "apply_update.cmd");

        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("NetBridge-imonz-Updater/1.0");

        using var response = await http.GetAsync(release.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();

        var totalBytes = response.Content.Headers.ContentLength ?? -1L;
        await using var sourceStream = await response.Content.ReadAsStreamAsync(ct);
        await using (var destStream = new FileStream(downloadedExePath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            var buffer = new byte[81920];
            long totalRead = 0;
            int bytesRead;
            while ((bytesRead = await sourceStream.ReadAsync(buffer, ct)) > 0)
            {
                await destStream.WriteAsync(buffer.AsMemory(0, bytesRead), ct);
                totalRead += bytesRead;
                if (totalBytes > 0)
                {
                    progress?.Report((double)totalRead / totalBytes * 100.0);
                }
            }
        }

        var currentPid = Environment.ProcessId;
        var scriptContent = $"""
@echo off
setlocal
:waitloop
tasklist /FI "PID eq {currentPid}" 2>NUL | find /I "{currentPid}" >NUL
if "%ERRORLEVEL%"=="0" (
    timeout /t 1 /nobreak >NUL
    goto waitloop
)
move /Y "{downloadedExePath}" "{currentExePath}" >NUL
start "" "{currentExePath}"
del "%~f0"
""";

        await File.WriteAllTextAsync(updaterScriptPath, scriptContent, ct);

        Process.Start(new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = $"/c \"{updaterScriptPath}\"",
            CreateNoWindow = true,
            UseShellExecute = false
        });
    }
}
