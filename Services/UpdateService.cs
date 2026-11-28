using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json;

namespace SSPlayer.Services;

public sealed record AppReleaseInfo(string TagName, string HtmlUrl, bool IsNewer, string Message);

/// <summary>
/// Runtime diagnostics and optional GitHub release update checking for SS Player.
/// </summary>
public sealed class UpdateService
{
    private static readonly HttpClient Http = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("SSPlayer/1.0");
        return client;
    }

    public static string GetAppVersion()
    {
        var ver = Assembly.GetEntryAssembly()?.GetName().Version;
        return ver != null ? $"{ver.Major}.{ver.Minor}.{Math.Max(0, ver.Build)}" : "1.0.0";
    }

    public static Version ParseNormalizedVersion(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return new Version(1, 0, 0);
        string cleaned = raw.Trim().TrimStart('v', 'V');
        int dash = cleaned.IndexOf('-');
        if (dash >= 0) cleaned = cleaned[..dash];
        return Version.TryParse(cleaned, out var v) ? v : new Version(1, 0, 0);
    }

    public static bool IsNewerVersion(string? latestTag, string? currentVersion)
    {
        var latest = ParseNormalizedVersion(latestTag);
        var current = ParseNormalizedVersion(currentVersion);
        return latest > current;
    }

    public static AppReleaseInfo? ParseGitHubReleaseJson(string json, string currentVersion)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            string tag = root.TryGetProperty("tag_name", out var tProp) ? (tProp.GetString() ?? string.Empty) : string.Empty;
            string url = root.TryGetProperty("html_url", out var uProp) ? (uProp.GetString() ?? string.Empty) : string.Empty;
            if (string.IsNullOrWhiteSpace(tag)) return null;

            bool newer = IsNewerVersion(tag, currentVersion);
            string msg = newer
                ? $"Update available: {tag} (current: v{currentVersion})"
                : $"You are on the latest version (v{currentVersion}).";

            return new AppReleaseInfo(tag, url, newer, msg);
        }
        catch
        {
            return null;
        }
    }

    public async Task<AppReleaseInfo> CheckForUpdatesAsync(
        string? repoSlug = null,
        CancellationToken ct = default)
    {
        string current = GetAppVersion();
        string slug = string.IsNullOrWhiteSpace(repoSlug) ? "island-dev/ss-player" : repoSlug.Trim();
        string apiUrl = $"https://api.github.com/repos/{slug}/releases/latest";

        try
        {
            using var resp = await Http.GetAsync(apiUrl, ct);
            if (!resp.IsSuccessStatusCode)
            {
                return new AppReleaseInfo($"v{current}", string.Empty, false,
                    $"Current version: v{current} (No remote release feed configured or reachable: {(int)resp.StatusCode}).");
            }

            string json = await resp.Content.ReadAsStringAsync(ct);
            return ParseGitHubReleaseJson(json, current)
                ?? new AppReleaseInfo($"v{current}", string.Empty, false, $"Current version: v{current}.");
        }
        catch
        {
            return new AppReleaseInfo($"v{current}", string.Empty, false,
                $"Current version: v{current} (Offline or update endpoint unavailable).");
        }
    }

    public static string BuildDiagnosticsReport(
        bool mpvReady,
        string? libmpvPath,
        string? ytdlpPath,
        bool hasFfmpeg,
        string shadersDir)
    {
        string mpvStatus = mpvReady
            ? $"Ready ({Path.GetFileName(libmpvPath ?? "libmpv-2.dll")})"
            : "Missing / Failed to initialize";
        string ytdlpStatus = !string.IsNullOrEmpty(ytdlpPath)
            ? $"Found ({Path.GetFileName(ytdlpPath)})"
            : "Not found (stream extraction unavailable)";
        string thumbStatus = hasFfmpeg
            ? "ffmpeg.exe detected (Fast Extract + Contact Sheet + Clip/GIF)"
            : "Built-in libmpv fallback (Hover frames active; ffmpeg needed for GIF/Sheet)";

        return
            $"libmpv Engine:   {mpvStatus}\n" +
            $"yt-dlp Binary:   {ytdlpStatus}\n" +
            $"Thumbnails/FX:   {thumbStatus}\n" +
            $"Shaders Folder:  {shadersDir}";
    }

    public static bool ExportDiagnosticBundle(
        string destZipPath,
        string sanitizedConfigJson,
        string diagnosticsReport,
        string? logsDir = null)
    {
        if (string.IsNullOrWhiteSpace(destZipPath)) return false;

        string tmpZip = destZipPath + ".tmp";
        try
        {
            string? parent = Path.GetDirectoryName(destZipPath);
            if (!string.IsNullOrEmpty(parent) && !Directory.Exists(parent))
                Directory.CreateDirectory(parent);
            if (File.Exists(tmpZip)) File.Delete(tmpZip);

            using (var archive = ZipFile.Open(tmpZip, ZipArchiveMode.Create))
            {
                WriteTextEntry(archive, "diagnostics.txt", diagnosticsReport);
                WriteTextEntry(archive, "config_sanitized.json", sanitizedConfigJson);

                string targetLogs = logsDir ?? AppPaths.LogsDirectory;
                if (Directory.Exists(targetLogs))
                {
                    foreach (var log in Directory.EnumerateFiles(targetLogs, "*.log").Take(10))
                    {
                        archive.CreateEntryFromFile(log, Path.Combine("logs", Path.GetFileName(log)));
                    }
                }

                string startupErr = Path.Combine(AppPaths.BaseDirectory, "startup_error.log");
                if (File.Exists(startupErr))
                {
                    archive.CreateEntryFromFile(startupErr, "startup_error.log");
                }
            }

            File.Move(tmpZip, destZipPath, overwrite: true);
            return true;
        }
        catch
        {
            try { if (File.Exists(tmpZip)) File.Delete(tmpZip); } catch { }
            return false;
        }
    }

    private static void WriteTextEntry(ZipArchive archive, string entryName, string content)
    {
        var entry = archive.CreateEntry(entryName);
        using var writer = new StreamWriter(entry.Open(), Encoding.UTF8);
        writer.Write(content ?? string.Empty);
    }
}
