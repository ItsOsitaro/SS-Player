using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using SSPlayer.Models;

namespace SSPlayer.Services;

public sealed record SponsorSegment(double StartTime, double EndTime, string Category);

/// <summary>
/// Smart intro & sponsor skipping:
/// 1. Matches SponsorBlock segments for YouTube URLs.
/// 2. Matches chapter metadata (Intro / Opening / OP / etc.).
/// 3. Falls back to fixed SkipIntroSeconds.
/// </summary>
public sealed partial class SkipIntroService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(5) };

    [GeneratedRegex(@"(?:youtube\.com/(?:watch\?.*?v=|shorts/|live/|embed/)|youtu\.be/)([A-Za-z0-9_-]{11})", RegexOptions.IgnoreCase)]
    private static partial Regex YouTubeIdRegex();

    [GeneratedRegex(@"\b(op\d*|opening|intro|recap|تیزر|تیتراژ)\b", RegexOptions.IgnoreCase)]
    private static partial Regex IntroChapterRegex();

    public static string? TryExtractYouTubeVideoId(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var m = YouTubeIdRegex().Match(url);
        return m.Success ? m.Groups[1].Value : null;
    }

    public static double? FindChapterSkipTarget(double currentPos, IReadOnlyList<MpvChapter>? chapters)
    {
        if (chapters == null || chapters.Count < 2) return null;

        for (int i = 0; i < chapters.Count - 1; i++)
        {
            var ch = chapters[i];
            var next = chapters[i + 1];
            double segLen = next.TimeSeconds - ch.TimeSeconds;
            if (segLen <= 3.0 || segLen > 240.0) continue; // Ignore bogus/tiny or full-movie chapters

            if (!IntroChapterRegex().IsMatch(ch.Title ?? string.Empty)) continue;

            // Active inside intro chapter, or within 3s right before it begins
            if (currentPos >= Math.Max(0, ch.TimeSeconds - 3.0) && currentPos < next.TimeSeconds - 1.0)
            {
                return next.TimeSeconds;
            }
        }

        return null;
    }

    public static SponsorSegment? FindSponsorBlockSkipTarget(double currentPos, IReadOnlyList<SponsorSegment>? segments)
    {
        if (segments == null || segments.Count == 0) return null;

        foreach (var seg in segments)
        {
            if (seg.EndTime > seg.StartTime + 1.0 &&
                currentPos >= Math.Max(0, seg.StartTime - 2.0) &&
                currentPos < seg.EndTime - 1.0)
            {
                return seg;
            }
        }

        return null;
    }

    public static IReadOnlyList<SponsorSegment> ParseSponsorBlockJson(string json)
    {
        var result = new List<SponsorSegment>();
        if (string.IsNullOrWhiteSpace(json)) return result;

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return result;

            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (!item.TryGetProperty("segment", out var segArr) || segArr.ValueKind != JsonValueKind.Array || segArr.GetArrayLength() < 2)
                    continue;

                double start = segArr[0].GetDouble();
                double end = segArr[1].GetDouble();
                string category = item.TryGetProperty("category", out var catProp)
                    ? (catProp.GetString() ?? "sponsor")
                    : "sponsor";

                if (end > start)
                {
                    result.Add(new SponsorSegment(start, end, category));
                }
            }
        }
        catch
        {
            // Ignore malformed SponsorBlock response
        }

        return result;
    }

    public async Task<IReadOnlyList<SponsorSegment>> FetchSponsorBlockSegmentsAsync(string videoId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(videoId)) return Array.Empty<SponsorSegment>();

        try
        {
            string url = $"https://sponsor.ajay.app/api/skipSegments?videoID={Uri.EscapeDataString(videoId)}&categories=[\"sponsor\",\"intro\",\"outro\",\"selfpromo\"]";
            using var resp = await Http.GetAsync(url, ct);
            if (!resp.IsSuccessStatusCode) return Array.Empty<SponsorSegment>();

            string body = await resp.Content.ReadAsStringAsync(ct);
            return ParseSponsorBlockJson(body);
        }
        catch
        {
            return Array.Empty<SponsorSegment>();
        }
    }
}
