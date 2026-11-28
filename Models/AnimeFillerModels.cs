using System;

namespace SSPlayer.Models;

/// <summary>
/// Canonical Anitale episode classification kinds.
/// </summary>
public enum AnimeFillerKind
{
    Unknown = 0,
    Canon = 1,
    Filler = 2,
    Mixed = 3,
    Recap = 4
}

/// <summary>
/// Result of parsing an anime media file path into a clean series title, optional season, and episode number.
/// </summary>
public sealed class AnimeParseResult
{
    public string RawInput { get; init; } = string.Empty;
    public string AnimeTitle { get; init; } = string.Empty;
    public string? AlternateSeasonTitle { get; init; }
    public int? SeasonNumber { get; init; }
    public int EpisodeNumber { get; init; }
    public bool IsValid => !string.IsNullOrWhiteSpace(AnimeTitle) && EpisodeNumber > 0;
}

/// <summary>
/// Resolved filler classification details for a specific episode returned by the Anitale API.
/// </summary>
public sealed class AnimeEpisodeFillerInfo
{
    public string AnimeTitle { get; init; } = string.Empty;
    public string AnimeTitleFa { get; init; } = string.Empty;
    public string Slug { get; init; } = string.Empty;
    public int MalId { get; init; }
    public int EpisodeNumber { get; init; }
    public AnimeFillerKind Kind { get; init; } = AnimeFillerKind.Unknown;
    public string EpisodeTitle { get; init; } = string.Empty;
    public string EpisodeTitleFa { get; init; } = string.Empty;
    public int FillerPercent { get; init; }

    public bool IsKnown => Kind != AnimeFillerKind.Unknown;
    public string BadgeLabel => GetPersianBadgeLabel(Kind);
    public string TooltipText => BuildTooltipText();

    public static AnimeFillerKind ParseKind(string? rawKind)
    {
        if (string.IsNullOrWhiteSpace(rawKind))
            return AnimeFillerKind.Unknown;

        return rawKind.Trim().ToLowerInvariant() switch
        {
            "canon" or "manga canon" or "manga_canon" or "anime canon" or "anime_canon" => AnimeFillerKind.Canon,
            "filler" => AnimeFillerKind.Filler,
            "mixed" or "mixed canon/filler" or "mixed_canon_filler" => AnimeFillerKind.Mixed,
            "recap" => AnimeFillerKind.Recap,
            _ => AnimeFillerKind.Unknown
        };
    }

    public static string GetPersianBadgeLabel(AnimeFillerKind kind) => kind switch
    {
        AnimeFillerKind.Canon => "کانن",
        AnimeFillerKind.Filler => "فیلر",
        AnimeFillerKind.Mixed => "ترکیبی",
        AnimeFillerKind.Recap => "خلاصه",
        _ => string.Empty
    };

    public string BuildTooltipText()
    {
        string kindText = Kind switch
        {
            AnimeFillerKind.Canon => "کانن — داستان اصلی",
            AnimeFillerKind.Filler => "فیلر — قابل رد کردن",
            AnimeFillerKind.Mixed => "ترکیبی — بخش اصلی + فیلر",
            AnimeFillerKind.Recap => "خلاصه — مرور قسمت‌های قبل",
            _ => string.Empty
        };

        if (string.IsNullOrEmpty(kindText))
            return string.Empty;

        string showName = !string.IsNullOrWhiteSpace(AnimeTitleFa) ? AnimeTitleFa : AnimeTitle;
        string epDesc = !string.IsNullOrWhiteSpace(EpisodeTitleFa)
            ? EpisodeTitleFa
            : EpisodeTitle;

        string details = !string.IsNullOrWhiteSpace(showName)
            ? $"\n{showName} • قسمت {EpisodeNumber}"
            : $"\nقسمت {EpisodeNumber}";

        if (!string.IsNullOrWhiteSpace(epDesc))
            details += $"\n«{epDesc}»";

        if (FillerPercent > 0)
            details += $"\nدرصد فیلر کل سری: {FillerPercent}%";

        return kindText + details;
    }
}
