using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using NetBridge.Models;

namespace NetBridge.Services;

public sealed record UpdateCheckResult(
    GitHubReleaseInfo? Release,
    string? ErrorMessage,
    string CheckedRepo,
    string? LatestFoundTag);

public sealed class GitHubUpdaterService
{
    private const string DefaultRepository = "imonz/NetBridge";

    private static readonly string ConfigPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NetBridge_imonz",
        "updater.json");

    private static readonly Regex SemVerRegex = new(
        @"(\d+)\.(\d+)(?:\.(\d+))?",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static Version CurrentVersion
    {
        get
        {
            var infoAttr = Assembly.GetExecutingAssembly()
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (!string.IsNullOrWhiteSpace(infoAttr) && TryParseReleaseVersion(infoAttr.Split('+')[0], out var infoVer))
            {
                return infoVer;
            }

            var raw = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0);
            return new Version(raw.Major, raw.Minor, Math.Max(0, raw.Build));
        }
    }

    public static string ResolveRepository()
    {
        try
        {
            var meta = Assembly.GetExecutingAssembly()
                .GetCustomAttributes<AssemblyMetadataAttribute>()
                .FirstOrDefault(a => string.Equals(a.Key, "GitHubRepository", StringComparison.OrdinalIgnoreCase))
                ?.Value?.Trim();

            if (!string.IsNullOrWhiteSpace(meta) && meta.Contains('/'))
            {
                return meta;
            }
        }
        catch
        {
            // Fall through to local config or default repo
        }

        try
        {
            if (File.Exists(ConfigPath))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(ConfigPath));
                if (doc.RootElement.TryGetProperty("repository", out var prop))
                {
                    var configured = prop.GetString()?.Trim();
                    if (!string.IsNullOrWhiteSpace(configured) && configured.Contains('/'))
                    {
                        return configured;
                    }
                }
            }
        }
        catch
        {
            // Fall through to default repo
        }

        return DefaultRepository;
    }

    public async Task<UpdateCheckResult> CheckForUpdateDetailedAsync(CancellationToken ct = default)
    {
        var repo = ResolveRepository();
        var cacheBust = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var latestUrl = $"https://api.github.com/repos/{repo}/releases/latest?t={cacheBust}";
        var listUrl = $"https://api.github.com/repos/{repo}/releases?per_page=10&t={cacheBust}";

        try
        {
            using var http = CreateGitHubClient();

            string? latestTagSeen = null;
            GitHubReleaseInfo? bestRelease = null;

            using var latestResp = await http.GetAsync(latestUrl, ct);
            if (latestResp.IsSuccessStatusCode)
            {
                await using var stream = await latestResp.Content.ReadAsStreamAsync(ct);
                using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
                var parsed = ParseReleaseElement(doc.RootElement, repo);
                if (parsed.Tag is not null)
                {
                    latestTagSeen = parsed.Tag;
                }
                if (parsed.Release is not null && parsed.Release.ParsedVersion > CurrentVersion)
                {
                    bestRelease = parsed.Release;
                }
            }
            else if (latestResp.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
            {
                return new UpdateCheckResult(null, $"GitHub API rate limit (HTTP {(int)latestResp.StatusCode}) on {repo}.", repo, null);
            }
            else if (latestResp.StatusCode != HttpStatusCode.NotFound)
            {
                return new UpdateCheckResult(null, $"GitHub API returned HTTP {(int)latestResp.StatusCode} for {repo}.", repo, null);
            }

            // Fallback to listing recent releases if /latest was 404, missing an .exe asset, or not newer
            if (bestRelease is null)
            {
                using var listResp = await http.GetAsync(listUrl, ct);
                if (!listResp.IsSuccessStatusCode)
                {
                    if (latestResp.StatusCode == HttpStatusCode.NotFound)
                    {
                        return new UpdateCheckResult(
                            null,
                            $"No releases found for '{repo}' (HTTP {(int)listResp.StatusCode}).",
                            repo,
                            latestTagSeen);
                    }

                    return new UpdateCheckResult(
                        null,
                        $"GitHub API returned HTTP {(int)listResp.StatusCode} for {repo}.",
                        repo,
                        latestTagSeen);
                }

                await using var listStream = await listResp.Content.ReadAsStreamAsync(ct);
                using var listDoc = await JsonDocument.ParseAsync(listStream, cancellationToken: ct);
                if (listDoc.RootElement.ValueKind == JsonValueKind.Array)
                {
                    Version? highestTagVersion = null;
                    foreach (var elem in listDoc.RootElement.EnumerateArray())
                    {
                        if (elem.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True)
                        {
                            continue;
                        }

                        var parsed = ParseReleaseElement(elem, repo);
                        if (parsed.Tag is not null && TryParseReleaseVersion(parsed.Tag, out var tv))
                        {
                            if (highestTagVersion is null || tv > highestTagVersion)
                            {
                                highestTagVersion = tv;
                                latestTagSeen = parsed.Tag;
                            }
                        }

                        if (parsed.Release is not null && parsed.Release.ParsedVersion > CurrentVersion)
                        {
                            if (bestRelease is null || parsed.Release.ParsedVersion > bestRelease.ParsedVersion)
                            {
                                bestRelease = parsed.Release;
                            }
                        }
                    }
                }
            }

            if (bestRelease is not null)
            {
                return new UpdateCheckResult(bestRelease, null, repo, bestRelease.TagName);
            }

            return new UpdateCheckResult(null, null, repo, latestTagSeen);
        }
        catch (OperationCanceledException)
        {
            return new UpdateCheckResult(null, $"Update check timed out while contacting {repo}.", repo, null);
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(null, $"Could not reach GitHub ({repo}): {ex.Message}", repo, null);
        }
    }

    public async Task<GitHubReleaseInfo?> CheckForUpdateAsync(CancellationToken ct = default)
    {
        var result = await CheckForUpdateDetailedAsync(ct);
        return result.Release;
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
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"NetBridge-imonz-Updater/{CurrentVersion.ToString(3)}");
        http.DefaultRequestHeaders.CacheControl = new CacheControlHeaderValue { NoCache = true, NoStore = true };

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
set tries=0
:waitloop
tasklist /FI "PID eq {currentPid}" 2>NUL | find /I "{currentPid}" >NUL
if "%ERRORLEVEL%"=="0" (
    timeout /t 1 /nobreak >NUL
    goto waitloop
)
:moveloop
move /Y "{downloadedExePath}" "{currentExePath}" >NUL 2>&1
if "%ERRORLEVEL%" NEQ "0" (
    set /a tries+=1
    if %tries% GEQ 10 goto launch
    timeout /t 1 /nobreak >NUL
    goto moveloop
)
:launch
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

    private static HttpClient CreateGitHubClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"NetBridge-imonz-Updater/{CurrentVersion.ToString(3)}");
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        http.DefaultRequestHeaders.CacheControl = new CacheControlHeaderValue { NoCache = true, NoStore = true };
        http.DefaultRequestHeaders.Pragma.ParseAdd("no-cache");
        return http;
    }

    private static (string? Tag, GitHubReleaseInfo? Release) ParseReleaseElement(JsonElement root, string repo)
    {
        if (!root.TryGetProperty("tag_name", out var tagProp))
        {
            return (null, null);
        }

        var tagName = tagProp.GetString()?.Trim();
        if (string.IsNullOrWhiteSpace(tagName) || !TryParseReleaseVersion(tagName, out var remoteVersion))
        {
            return (tagName, null);
        }

        string? exeUrl = null;
        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assets.EnumerateArray())
            {
                var name = asset.TryGetProperty("name", out var n) ? (n.GetString() ?? "") : "";
                if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                    && asset.TryGetProperty("browser_download_url", out var urlProp))
                {
                    exeUrl = urlProp.GetString();
                    break;
                }
            }
        }

        if (string.IsNullOrWhiteSpace(exeUrl))
        {
            return (tagName, null);
        }

        var release = new GitHubReleaseInfo
        {
            TagName = tagName,
            ParsedVersion = remoteVersion,
            ReleaseNotes = root.TryGetProperty("body", out var body) ? (body.GetString() ?? "") : "",
            DownloadUrl = exeUrl,
            HtmlUrl = root.TryGetProperty("html_url", out var html)
                ? (html.GetString() ?? $"https://github.com/{repo}/releases")
                : $"https://github.com/{repo}/releases"
        };

        return (tagName, release);
    }

    private static bool TryParseReleaseVersion(string tag, out Version version)
    {
        version = new Version(0, 0, 0);
        var match = SemVerRegex.Match(tag);
        if (!match.Success)
        {
            return false;
        }

        int major = int.Parse(match.Groups[1].Value);
        int minor = int.Parse(match.Groups[2].Value);
        int patch = match.Groups[3].Success ? int.Parse(match.Groups[3].Value) : 0;
        version = new Version(major, minor, patch);
        return true;
    }
}
