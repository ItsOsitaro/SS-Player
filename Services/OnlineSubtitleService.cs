using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace SSPlayer.Services;

public sealed record SubtitleSearchQuery(string Title, int? Season, int? Episode, int? Year);

public sealed class OnlineSubtitleResult
{
    public string Title { get; set; } = string.Empty;
    public string Language { get; set; } = string.Empty;
    public string Provider { get; set; } = string.Empty;
    public string DownloadUrl { get; set; } = string.Empty;
    public bool IsArchive { get; set; } = true;
}

/// <summary>
/// Online subtitle search & download helper supporting Podnapisi XML (zero-key) and SubDL API (optional free key).
/// Downloaded archives are unpacked to the video directory and Persian subtitles can be auto-repaired.
/// </summary>
public sealed partial class OnlineSubtitleService
{
    private static readonly HttpClient Http = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("SSPlayer/1.0");
        return client;
    }

    [GeneratedRegex(@"\bS(?<s>\d{1,2})E(?<e>\d{1,3})\b|\b(?<s>\d{1,2})x(?<e>\d{1,3})\b", RegexOptions.IgnoreCase)]
    private static partial Regex EpisodePatternRegex();

    [GeneratedRegex(@"\b(?<y>19\d{2}|20\d{2})\b")]
    private static partial Regex YearPatternRegex();

    [GeneratedRegex(@"\[[^\]]*\]|\([^\)]*\)", RegexOptions.Compiled)]
    private static partial Regex BracketNoiseRegex();

    [GeneratedRegex(@"\b(2160p|1080p|720p|480p|4k|8k|hdr|bluray|bdrip|brrip|webrip|web-dl|webdl|web|hdtv|dvdrip|x264|x265|hevc|h\.?264|h\.?265|10bit|aac|ac3|dts|ddp?\d\.?\d?|proper|repack|extended|remux|yify|rarbg|psa|pahe)\b", RegexOptions.IgnoreCase)]
    private static partial Regex ReleaseNoiseRegex();

    public static SubtitleSearchQuery ParseSearchQuery(string? filePathOrName)
    {
        if (string.IsNullOrWhiteSpace(filePathOrName))
            return new SubtitleSearchQuery(string.Empty, null, null, null);

        string name = filePathOrName.Contains("://", StringComparison.Ordinal)
            ? filePathOrName
            : Path.GetFileNameWithoutExtension(filePathOrName);

        name = name.Replace('.', ' ').Replace('_', ' ');
        name = BracketNoiseRegex().Replace(name, " ");

        int? season = null;
        int? episode = null;
        var epMatch = EpisodePatternRegex().Match(name);
        if (epMatch.Success)
        {
            if (int.TryParse(epMatch.Groups["s"].Value, out int s)) season = s;
            if (int.TryParse(epMatch.Groups["e"].Value, out int e)) episode = e;
            name = name[..epMatch.Index];
        }

        int? year = null;
        var yearMatch = YearPatternRegex().Match(name);
        if (yearMatch.Success)
        {
            if (int.TryParse(yearMatch.Groups["y"].Value, out int y)) year = y;
            name = name[..yearMatch.Index];
        }

        name = ReleaseNoiseRegex().Replace(name, " ");
        string cleaned = Regex.Replace(name, @"\s+", " ").Trim(' ', '-', '_');

        return new SubtitleSearchQuery(cleaned, season, episode, year);
    }

    public static IReadOnlyList<OnlineSubtitleResult> ParsePodnapisiXml(string xml)
    {
        var list = new List<OnlineSubtitleResult>();
        if (string.IsNullOrWhiteSpace(xml)) return list;

        try
        {
            var doc = XDocument.Parse(xml);
            foreach (var node in doc.Descendants("subtitle"))
            {
                string release = node.Element("release")?.Value?.Trim()
                    ?? node.Element("title")?.Value?.Trim()
                    ?? "Subtitle";
                string lang = node.Element("languageName")?.Value?.Trim()
                    ?? node.Element("language")?.Value?.Trim()
                    ?? string.Empty;
                string pid = node.Element("pid")?.Value?.Trim() ?? string.Empty;
                string url = node.Element("url")?.Value?.Trim() ?? string.Empty;

                string downloadUrl = !string.IsNullOrEmpty(pid)
                    ? $"https://www.podnapisi.net/subtitles/{pid}/download"
                    : (!string.IsNullOrEmpty(url) ? (url.TrimEnd('/') + "/download") : string.Empty);

                if (!string.IsNullOrEmpty(downloadUrl))
                {
                    list.Add(new OnlineSubtitleResult
                    {
                        Title = release,
                        Language = lang,
                        Provider = "Podnapisi",
                        DownloadUrl = downloadUrl,
                        IsArchive = true
                    });
                }
            }
        }
        catch
        {
            // Ignore malformed XML
        }

        return list;
    }

    public static IReadOnlyList<OnlineSubtitleResult> ParseSubdlJson(string json)
    {
        var list = new List<OnlineSubtitleResult>();
        if (string.IsNullOrWhiteSpace(json)) return list;

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("subtitles", out var subs) || subs.ValueKind != JsonValueKind.Array)
                return list;

            foreach (var item in subs.EnumerateArray())
            {
                string release = item.TryGetProperty("release_name", out var rProp) ? (rProp.GetString() ?? string.Empty) : string.Empty;
                if (string.IsNullOrWhiteSpace(release) && item.TryGetProperty("name", out var nProp))
                    release = nProp.GetString() ?? "Subtitle";
                string lang = item.TryGetProperty("language", out var lProp) ? (lProp.GetString() ?? string.Empty) : string.Empty;
                string path = item.TryGetProperty("url", out var uProp) ? (uProp.GetString() ?? string.Empty) : string.Empty;

                if (!string.IsNullOrWhiteSpace(path))
                {
                    string dl = path.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                        ? path
                        : $"https://dl.subdl.com{path}";
                    list.Add(new OnlineSubtitleResult
                    {
                        Title = release,
                        Language = lang,
                        Provider = "SubDL",
                        DownloadUrl = dl,
                        IsArchive = !dl.EndsWith(".srt", StringComparison.OrdinalIgnoreCase)
                    });
                }
            }
        }
        catch
        {
            // Ignore malformed JSON
        }

        return list;
    }

    public async Task<IReadOnlyList<OnlineSubtitleResult>> SearchAsync(
        string query,
        string languageCode,
        string? subdlApiKey = null,
        int? season = null,
        int? episode = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(query))
            return Array.Empty<OnlineSubtitleResult>();

        var combined = new List<OnlineSubtitleResult>();

        // 1. SubDL API if user configured an API key
        if (!string.IsNullOrWhiteSpace(subdlApiKey))
        {
            try
            {
                string langParam = languageCode switch
                {
                    "fa" => "&languages=FA",
                    "en" => "&languages=EN",
                    _ => "&languages=FA,EN"
                };
                string epParam = season.HasValue ? $"&season_number={season.Value}" : string.Empty;
                epParam += episode.HasValue ? $"&episode_number={episode.Value}" : string.Empty;

                string url = $"https://api.subdl.com/api/v1/subtitles?api_key={Uri.EscapeDataString(subdlApiKey.Trim())}&film_name={Uri.EscapeDataString(query.Trim())}{langParam}{epParam}&subs_per_page=15";
                using var resp = await Http.GetAsync(url, ct);
                if (resp.IsSuccessStatusCode)
                {
                    string json = await resp.Content.ReadAsStringAsync(ct);
                    combined.AddRange(ParseSubdlJson(json));
                }
            }
            catch
            {
                // Continue to public provider fallback
            }
        }

        // 2. Public Podnapisi XML search (zero API key required)
        try
        {
            string sJ = languageCode switch
            {
                "fa" => "&sJ=37",
                "en" => "&sJ=2",
                _ => string.Empty
            };
            string epParams = season.HasValue ? $"&sTS={season.Value}" : string.Empty;
            epParams += episode.HasValue ? $"&sTE={episode.Value}" : string.Empty;

            string xmlUrl = $"https://www.podnapisi.net/subtitles/search/old?sXML=1&sK={Uri.EscapeDataString(query.Trim())}{sJ}{epParams}";
            using var resp = await Http.GetAsync(xmlUrl, ct);
            if (resp.IsSuccessStatusCode)
            {
                string xml = await resp.Content.ReadAsStringAsync(ct);
                combined.AddRange(ParsePodnapisiXml(xml));
            }
        }
        catch
        {
            // Ignore network errors cleanly
        }

        return combined;
    }

    public async Task<string?> DownloadAndExtractAsync(
        OnlineSubtitleResult item,
        string targetDirectory,
        string videoBaseName,
        CancellationToken ct = default)
    {
        if (item == null || string.IsNullOrWhiteSpace(item.DownloadUrl)) return null;

        try
        {
            if (!Directory.Exists(targetDirectory))
                Directory.CreateDirectory(targetDirectory);

            using var resp = await Http.GetAsync(item.DownloadUrl, ct);
            if (!resp.IsSuccessStatusCode) return null;

            byte[] bytes = await resp.Content.ReadAsByteArrayAsync(ct);
            if (bytes.Length == 0) return null;

            string safeLang = string.IsNullOrWhiteSpace(item.Language) ? "sub" : item.Language.ToLowerInvariant().Replace(' ', '_');
            bool looksLikeZip = bytes.Length >= 4 && bytes[0] == 0x50 && bytes[1] == 0x4B;

            if (looksLikeZip || item.IsArchive)
            {
                using var ms = new MemoryStream(bytes);
                using var archive = new ZipArchive(ms, ZipArchiveMode.Read);
                var subEntry = archive.Entries
                    .FirstOrDefault(e => e.Name.EndsWith(".srt", StringComparison.OrdinalIgnoreCase)
                                      || e.Name.EndsWith(".ass", StringComparison.OrdinalIgnoreCase)
                                      || e.Name.EndsWith(".vtt", StringComparison.OrdinalIgnoreCase));

                if (subEntry == null) return null;

                string ext = Path.GetExtension(subEntry.Name);
                string destPath = Path.Combine(targetDirectory, $"{videoBaseName}.{safeLang}{ext}");
                using var entryStream = subEntry.Open();
                using var outStream = File.Create(destPath);
                await entryStream.CopyToAsync(outStream, ct);
                return destPath;
            }
            else
            {
                string destPath = Path.Combine(targetDirectory, $"{videoBaseName}.{safeLang}.srt");
                await File.WriteAllBytesAsync(destPath, bytes, ct);
                return destPath;
            }
        }
        catch
        {
            return null;
        }
    }
}
