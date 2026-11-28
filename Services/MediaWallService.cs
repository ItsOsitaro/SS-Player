using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace SSPlayer.Services;

public sealed class MediaWallEntry
{
    public string Title { get; set; } = string.Empty;
    public string FilePath { get; set; } = string.Empty;
    public string SubtitleBadge { get; set; } = string.Empty;
    public string? PosterPath { get; set; }
    public string Overview { get; set; } = string.Empty;
    public double Rating { get; set; }
    public int? Year { get; set; }
    public bool IsSeries { get; set; }
}

/// <summary>
/// Scans local/network folders for video files, cleans release-style filenames,
/// and optionally enriches entries with TMDb metadata and cached w342 poster art.
/// </summary>
public sealed class MediaWallService
{
    private static readonly HttpClient SharedHttpClient = new()
    {
        Timeout = TimeSpan.FromSeconds(20)
    };

    private static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".mkv", ".avi", ".mov", ".webm", ".m4v", ".ts", ".wmv", ".flv"
    };

    private static readonly Regex EpisodeRegex = new(
        @"(?:^|[.\s_\-\[])S(\d{1,2})E(\d{1,2})(?=$|[.\s_\-\]])",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex YearRegex = new(
        @"(?:^|[.\s_\-\(\[])((?:19|20)\d{2})(?=$|[.\s_\-\)\]])",
        RegexOptions.Compiled);

    private static readonly Regex ResolutionRegex = new(
        @"(?:^|[.\s_\-\[])(2160p|4K|1080p|720p|480p)(?=$|[.\s_\-\]])",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex BracketedTagRegex = new(
        @"\[[^\]]*\]|\([^)]*\)",
        RegexOptions.Compiled);

    private static readonly Regex ReleaseNoiseRegex = new(
        @"\b(?:2160p|1080p|720p|480p|4K|UHD|HDR|HDR10|DV|BluRay|BDRip|BRRip|WEBRip|WEB-DL|WEB|HDRip|DVDRip|HDTV|CAM|TS|x264|x265|H\.?264|H\.?265|HEVC|AVC|XviD|AAC|AC3|DTS|DDP5\.1|5\.1|10bit|REMUX|PROPER|REPACK|EXTENDED|UNRATED|YIFY|YTS|RARBG|PSA)\b.*$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex MultiSpaceRegex = new(@"\s+", RegexOptions.Compiled);

    public List<MediaWallEntry> ScanFolders(IEnumerable<string> folderPaths, int maxItems = 250)
    {
        var entries = new List<MediaWallEntry>();
        if (folderPaths is null || maxItems <= 0)
            return entries;

        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var options = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            RecurseSubdirectories = true
        };

        foreach (string folder in folderPaths)
        {
            if (entries.Count >= maxItems)
                break;

            if (string.IsNullOrWhiteSpace(folder))
                continue;

            try
            {
                if (!Directory.Exists(folder))
                    continue;

                foreach (string filePath in Directory.EnumerateFiles(folder, "*", options))
                {
                    if (entries.Count >= maxItems)
                        break;

                    string ext = Path.GetExtension(filePath);
                    if (!VideoExtensions.Contains(ext))
                        continue;

                    if (!seenPaths.Add(filePath))
                        continue;

                    entries.Add(BuildEntryFromFile(filePath));
                }
            }
            catch
            {
                // Ignore inaccessible or disconnected directories
            }
        }

        entries.Sort((a, b) => string.Compare(a.Title, b.Title, StringComparison.OrdinalIgnoreCase));
        return entries;
    }

    public string CleanTitle(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return string.Empty;

        ParsedFileInfo parsed = ParseFileName(filePath);

        if (parsed.IsSeries && !string.IsNullOrEmpty(parsed.EpisodeBadge))
            return $"{parsed.Title} · {parsed.EpisodeBadge}";

        if (parsed.Year.HasValue)
            return $"{parsed.Title} ({parsed.Year.Value})";

        return parsed.Title;
    }

    public async Task<bool> EnrichFromTmdbAsync(
        MediaWallEntry entry,
        string tmdbApiKey,
        string thumbsDir,
        CancellationToken ct = default)
    {
        if (entry is null ||
            string.IsNullOrWhiteSpace(tmdbApiKey) ||
            string.IsNullOrWhiteSpace(entry.Title))
        {
            return false;
        }

        string url =
            $"https://api.themoviedb.org/3/search/multi?api_key={Uri.EscapeDataString(tmdbApiKey.Trim())}&query={Uri.EscapeDataString(entry.Title)}";

        using HttpResponseMessage response = await SharedHttpClient
            .GetAsync(url, ct)
            .ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
            return false;

        string json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        using JsonDocument doc = JsonDocument.Parse(json);

        if (!doc.RootElement.TryGetProperty("results", out JsonElement results) ||
            results.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        JsonElement? bestMatch = SelectBestTmdbResult(results, entry);
        if (bestMatch is null)
            return false;

        JsonElement match = bestMatch.Value;

        if (match.TryGetProperty("overview", out JsonElement overviewEl) &&
            overviewEl.ValueKind == JsonValueKind.String)
        {
            entry.Overview = overviewEl.GetString() ?? string.Empty;
        }

        if (match.TryGetProperty("vote_average", out JsonElement ratingEl) &&
            ratingEl.ValueKind == JsonValueKind.Number &&
            ratingEl.TryGetDouble(out double rating))
        {
            entry.Rating = Math.Round(rating, 1);
        }

        if (entry.Year is null)
        {
            string? dateText = null;
            if (match.TryGetProperty("release_date", out JsonElement relEl) && relEl.ValueKind == JsonValueKind.String)
                dateText = relEl.GetString();
            else if (match.TryGetProperty("first_air_date", out JsonElement airEl) && airEl.ValueKind == JsonValueKind.String)
                dateText = airEl.GetString();

            if (!string.IsNullOrWhiteSpace(dateText) &&
                dateText.Length >= 4 &&
                int.TryParse(dateText.AsSpan(0, 4), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedYear))
            {
                entry.Year = parsedYear;
            }
        }

        if (match.TryGetProperty("poster_path", out JsonElement posterEl) &&
            posterEl.ValueKind == JsonValueKind.String)
        {
            string? posterPath = posterEl.GetString();
            if (!string.IsNullOrWhiteSpace(posterPath) && !string.IsNullOrWhiteSpace(thumbsDir))
            {
                string? localPoster = await DownloadPosterAsync(posterPath, thumbsDir, ct).ConfigureAwait(false);
                if (!string.IsNullOrEmpty(localPoster))
                {
                    entry.PosterPath = localPoster;
                }
            }
        }

        return true;
    }

    private static MediaWallEntry BuildEntryFromFile(string filePath)
    {
        ParsedFileInfo parsed = ParseFileName(filePath);
        string badge = parsed.IsSeries
            ? parsed.EpisodeBadge
            : (!string.IsNullOrEmpty(parsed.Resolution)
                ? parsed.Resolution
                : (parsed.Year?.ToString(CultureInfo.InvariantCulture) ?? string.Empty));

        return new MediaWallEntry
        {
            Title = parsed.Title,
            FilePath = filePath,
            SubtitleBadge = badge,
            PosterPath = FindLocalPoster(filePath),
            Year = parsed.Year,
            IsSeries = parsed.IsSeries
        };
    }

    private static ParsedFileInfo ParseFileName(string filePath)
    {
        string rawName = Path.GetFileNameWithoutExtension(filePath);
        if (string.IsNullOrWhiteSpace(rawName))
            return new ParsedFileInfo(filePath, null, false, string.Empty, string.Empty);

        string working = rawName;
        bool isSeries = false;
        string episodeBadge = string.Empty;
        int? year = null;
        string resolution = string.Empty;

        Match resMatch = ResolutionRegex.Match(working);
        if (resMatch.Success)
        {
            resolution = resMatch.Groups[1].Value.ToUpperInvariant();
            if (resolution != "4K")
                resolution = resMatch.Groups[1].Value.ToLowerInvariant();
        }

        Match epMatch = EpisodeRegex.Match(working);
        if (epMatch.Success &&
            int.TryParse(epMatch.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int season) &&
            int.TryParse(epMatch.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int episode))
        {
            isSeries = true;
            episodeBadge = $"S{season:D2}E{episode:D2}";
            working = working[..epMatch.Index];
        }

        MatchCollection yearMatches = YearRegex.Matches(working);
        if (yearMatches.Count > 0)
        {
            for (int i = yearMatches.Count - 1; i >= 0; i--)
            {
                Match ym = yearMatches[i];
                if (ym.Groups[1].Index == 0 && yearMatches.Count == 1)
                    continue;

                if (int.TryParse(ym.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedYear))
                {
                    year = parsedYear;
                    working = working[..ym.Index];
                    break;
                }
            }
        }

        working = ReleaseNoiseRegex.Replace(working, string.Empty);
        working = BracketedTagRegex.Replace(working, " ");
        working = working.Replace('.', ' ').Replace('_', ' ');
        working = MultiSpaceRegex.Replace(working, " ").Trim(' ', '-', '.');

        if (string.IsNullOrWhiteSpace(working))
            working = rawName.Replace('.', ' ').Replace('_', ' ').Trim();

        return new ParsedFileInfo(working, year, isSeries, episodeBadge, resolution);
    }

    private static string? FindLocalPoster(string videoFilePath)
    {
        try
        {
            string? dir = Path.GetDirectoryName(videoFilePath);
            string stem = Path.GetFileNameWithoutExtension(videoFilePath);
            if (string.IsNullOrWhiteSpace(dir))
                return null;

            string[] candidates =
            {
                Path.Combine(dir, stem + ".jpg"),
                Path.Combine(dir, stem + ".png"),
                Path.Combine(dir, stem + "-poster.jpg"),
                Path.Combine(dir, stem + "-poster.png"),
                Path.Combine(dir, "poster.jpg"),
                Path.Combine(dir, "poster.png")
            };

            foreach (string candidate in candidates)
            {
                if (File.Exists(candidate))
                    return candidate;
            }
        }
        catch
        {
            // Ignore filesystem errors
        }

        return null;
    }

    private static JsonElement? SelectBestTmdbResult(JsonElement results, MediaWallEntry entry)
    {
        string preferredMediaType = entry.IsSeries ? "tv" : "movie";
        JsonElement? fallback = null;

        foreach (JsonElement item in results.EnumerateArray())
        {
            string? mediaType = item.TryGetProperty("media_type", out JsonElement mt) && mt.ValueKind == JsonValueKind.String
                ? mt.GetString()
                : null;

            if (mediaType is not ("movie" or "tv"))
                continue;

            fallback ??= item;

            if (!string.Equals(mediaType, preferredMediaType, StringComparison.OrdinalIgnoreCase))
                continue;

            if (entry.Year is int targetYear)
            {
                string? dateProp = mediaType == "tv" ? "first_air_date" : "release_date";
                if (item.TryGetProperty(dateProp, out JsonElement d) &&
                    d.ValueKind == JsonValueKind.String &&
                    d.GetString() is string ds &&
                    ds.Length >= 4 &&
                    int.TryParse(ds.AsSpan(0, 4), NumberStyles.Integer, CultureInfo.InvariantCulture, out int itemYear) &&
                    itemYear == targetYear)
                {
                    return item;
                }
            }
            else
            {
                return item;
            }
        }

        return fallback;
    }

    private static async Task<string?> DownloadPosterAsync(string posterPath, string thumbsDir, CancellationToken ct)
    {
        string fileName = Path.GetFileName(posterPath.TrimStart('/'));
        if (string.IsNullOrWhiteSpace(fileName))
            return null;

        AppPaths.EnsureDirectory(thumbsDir);
        string localPath = Path.Combine(thumbsDir, "tmdb_" + fileName);
        if (File.Exists(localPath))
            return localPath;

        string normalizedPosterPath = posterPath.StartsWith('/') ? posterPath : "/" + posterPath;
        string imageUrl = "https://image.tmdb.org/t/p/w342" + normalizedPosterPath;

        using HttpResponseMessage imgResp = await SharedHttpClient.GetAsync(imageUrl, ct).ConfigureAwait(false);
        if (!imgResp.IsSuccessStatusCode)
            return null;

        byte[] bytes = await imgResp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        if (bytes.Length == 0)
            return null;

        string tempPath = localPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllBytesAsync(tempPath, bytes, ct).ConfigureAwait(false);
            File.Move(tempPath, localPath, overwrite: true);
            return localPath;
        }
        finally
        {
            try
            {
                if (File.Exists(tempPath))
                    File.Delete(tempPath);
            }
            catch
            {
                // Ignore cleanup error
            }
        }
    }

    private sealed record ParsedFileInfo(
        string Title,
        int? Year,
        bool IsSeries,
        string EpisodeBadge,
        string Resolution);
}
