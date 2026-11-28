using System;
using System.Collections.Generic;
using System.Globalization;
using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace SSPlayer.Services;

public sealed record LyricLine(double TimeSeconds, string Text);

public sealed record AudioTrackMetadata(string? Title, string? Artist, string? Album, string? CoverPath);

/// <summary>
/// Parses synchronized .lrc lyric files, locates active lyric lines by playback timestamp,
/// and discovers sidecar .lrc and album cover artwork files next to audio media.
/// </summary>
public sealed class LyricsService
{
    private static readonly Regex TimestampRegex = new(
        @"\[(\d{1,3}):(\d{1,2})(?:[.:](\d{1,3}))?\]",
        RegexOptions.Compiled);

    private static readonly string[] SidecarCoverNames =
    {
        "cover.jpg",
        "cover.png",
        "folder.jpg",
        "folder.png",
        "front.jpg",
        "front.png",
        "album.jpg",
        "album.png"
    };

    public List<LyricLine> ParseLrc(string? content)
    {
        var result = new List<LyricLine>();
        if (string.IsNullOrWhiteSpace(content))
            return result;

        using var reader = new StringReader(content);
        string? rawLine;
        while ((rawLine = reader.ReadLine()) is not null)
        {
            if (string.IsNullOrWhiteSpace(rawLine))
                continue;

            MatchCollection matches = TimestampRegex.Matches(rawLine);
            if (matches.Count == 0)
                continue;

            string text = TimestampRegex.Replace(rawLine, string.Empty).Trim();

            foreach (Match match in matches)
            {
                if (!int.TryParse(match.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int minutes) ||
                    !int.TryParse(match.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int seconds))
                {
                    continue;
                }

                if (seconds >= 60)
                    continue;

                double fractionalSeconds = 0.0;
                if (match.Groups[3].Success)
                {
                    string fracText = match.Groups[3].Value;
                    if (int.TryParse(fracText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int fracValue))
                    {
                        double divisor = fracText.Length switch
                        {
                            1 => 10.0,
                            2 => 100.0,
                            _ => 1000.0
                        };
                        fractionalSeconds = fracValue / divisor;
                    }
                }

                double totalSeconds = (minutes * 60.0) + seconds + fractionalSeconds;
                result.Add(new LyricLine(totalSeconds, text));
            }
        }

        result.Sort((a, b) => a.TimeSeconds.CompareTo(b.TimeSeconds));
        return result;
    }

    public LyricLine? GetActiveLine(IReadOnlyList<LyricLine>? lines, double posSeconds)
    {
        if (lines is null || lines.Count == 0 || double.IsNaN(posSeconds))
            return null;

        if (posSeconds < lines[0].TimeSeconds)
            return null;

        int lo = 0;
        int hi = lines.Count - 1;
        int bestIndex = -1;

        while (lo <= hi)
        {
            int mid = lo + ((hi - lo) / 2);
            if (lines[mid].TimeSeconds <= posSeconds)
            {
                bestIndex = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }

        return bestIndex >= 0 ? lines[bestIndex] : null;
    }

    public string? FindSidecarLrcFile(string? audioFilePath)
    {
        if (string.IsNullOrWhiteSpace(audioFilePath))
            return null;

        try
        {
            string? directory = Path.GetDirectoryName(audioFilePath);
            string stem = Path.GetFileNameWithoutExtension(audioFilePath);
            if (string.IsNullOrWhiteSpace(directory) || string.IsNullOrWhiteSpace(stem))
                return null;

            string candidate = Path.Combine(directory, stem + ".lrc");
            return File.Exists(candidate) ? candidate : null;
        }
        catch
        {
            return null;
        }
    }

    public string? FindSidecarCoverImage(string? audioFilePath)
    {
        if (string.IsNullOrWhiteSpace(audioFilePath))
            return null;

        try
        {
            string? directory = Path.GetDirectoryName(audioFilePath);
            if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
                return null;

            string stem = Path.GetFileNameWithoutExtension(audioFilePath);
            if (!string.IsNullOrWhiteSpace(stem))
            {
                string jpgSidecar = Path.Combine(directory, stem + ".jpg");
                if (File.Exists(jpgSidecar))
                    return jpgSidecar;

                string pngSidecar = Path.Combine(directory, stem + ".png");
                if (File.Exists(pngSidecar))
                    return pngSidecar;
            }

            foreach (string coverName in SidecarCoverNames)
            {
                string candidate = Path.Combine(directory, coverName);
                if (File.Exists(candidate))
                    return candidate;
            }

            return null;
        }
        catch
        {
            return null;
        }
    }

    private readonly ConcurrentDictionary<string, AudioTrackMetadata> _metadataCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Reads embedded audio tags (Title, Artist, Album) and extracts embedded album art
    /// via TagLibSharp, caching extracted cover images on disk for instant subsequent scans.
    /// </summary>
    public AudioTrackMetadata ReadAudioMetadata(string? audioFilePath, string? coverCacheDir = null)
    {
        if (string.IsNullOrWhiteSpace(audioFilePath) || !File.Exists(audioFilePath))
            return new AudioTrackMetadata(null, null, null, null);

        if (_metadataCache.TryGetValue(audioFilePath, out var cached) &&
            (cached.CoverPath == null || File.Exists(cached.CoverPath)))
        {
            return cached;
        }

        string? sidecarCover = FindSidecarCoverImage(audioFilePath);
        string? title = null;
        string? artist = null;
        string? album = null;
        string? coverPath = sidecarCover;

        try
        {
            using var tagFile = TagLib.File.Create(audioFilePath);
            title = string.IsNullOrWhiteSpace(tagFile.Tag.Title) ? null : tagFile.Tag.Title.Trim();
            artist = tagFile.Tag.Performers?.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p))?.Trim()
                ?? tagFile.Tag.AlbumArtists?.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p))?.Trim();
            album = string.IsNullOrWhiteSpace(tagFile.Tag.Album) ? null : tagFile.Tag.Album.Trim();

            if (string.IsNullOrEmpty(coverPath) && tagFile.Tag.Pictures is { Length: > 0 } pics)
            {
                var pic = pics.FirstOrDefault(p => p.Data != null && p.Data.Count > 0);
                if (pic != null)
                {
                    string targetDir = string.IsNullOrWhiteSpace(coverCacheDir)
                        ? AppPaths.AudioCoversDirectory
                        : coverCacheDir;
                    AppPaths.EnsureDirectory(targetDir);

                    string ext = pic.MimeType?.Contains("png", StringComparison.OrdinalIgnoreCase) == true ? ".png"
                        : pic.MimeType?.Contains("webp", StringComparison.OrdinalIgnoreCase) == true ? ".webp"
                        : ".jpg";

                    byte[] hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(audioFilePath).ToLowerInvariant()));
                    string hash = Convert.ToHexString(hashBytes)[..24];
                    string cachedFile = Path.Combine(targetDir, $"{hash}{ext}");

                    if (!File.Exists(cachedFile))
                    {
                        File.WriteAllBytes(cachedFile, pic.Data.Data);
                    }
                    coverPath = cachedFile;
                }
            }
        }
        catch
        {
            // Ignore malformed tags or unsupported containers gracefully
        }

        var result = new AudioTrackMetadata(title, artist, album, coverPath);
        _metadataCache[audioFilePath] = result;
        return result;
    }

    public string? FindOrExtractCoverImage(string? audioFilePath, string? coverCacheDir = null)
        => ReadAudioMetadata(audioFilePath, coverCacheDir).CoverPath;
}
