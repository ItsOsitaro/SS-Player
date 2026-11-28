using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using SSPlayer.Models;

namespace SSPlayer.Services;

/// <summary>
/// Extracts normalized anime title, optional season number, and episode number
/// from release-style anime video filenames and optional parent directory names.
/// </summary>
public static class AnimeTitleParser
{
    private static readonly Regex SquareOrJpBracketRegex = new(
        @"\[[^\]]*\]|【[^】]*】|（[^）]*）",
        RegexOptions.Compiled);

    private static readonly Regex ParenthesesNoiseRegex = new(
        @"\((?:[^)]*(?:1080p|720p|480p|2160p|4K|HD|FHD|UHD|WEB|BluRay|BD|BDRip|DVDRip|x264|x265|H\.?264|H\.?265|HEVC|AVC|10bit|8bit|AAC|AC3|DTS|FLAC|Opus|Dual|Multi|Sub|Dub|CR|NF|AMZN|Bilibili|Hi10|Vorbis|\d{3,4}x\d{3,4})[^)]*|\d{4})\)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex SeasonEpisodeRegex = new(
        @"(?:^|[\s._\-\[])(?:S(?:eason)?\s*(\d{1,2})\s*[\s._\-]*E(?:p(?:isode)?)?|(\d{1,2})x)(\d{1,4})(?:v\d+)?(?=$|[\s._\-\]\),])",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex ExplicitEpisodeRegex = new(
        @"(?:^|[\s._\-\[])(?:Episode|Ep\.?|E)\s*(\d{1,4})(?:v\d+)?(?=$|[\s._\-\]\),])",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex DashEpisodeRegex = new(
        @"(?:^|\s)[-–—]\s*(\d{1,4})(?:v\d+)?(?=\s*(?:$|[-–—(\[]|\b(?:1080p|720p|480p|2160p|4K|WEB|HDTV|BluRay|BDRip|x264|x265|HEVC|10bit|AAC|FLAC|END|FIN)\b))",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex LeadingNumberRegex = new(
        @"^\s*(\d{1,4})(?:v\d+)?(?=$|\s|[-–—])",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex TrailingNumberRegex = new(
        @"\s+(\d{1,4})(?:v\d+)?\s*$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex TrailingReleaseNoiseRegex = new(
        @"(?:^|\s)(?:2160p|1080p|720p|480p|4K|UHD|FHD|HDR|HDR10|DV|BluRay|BDRip|BRRip|WEBRip|WEB-DL|WEB|HDTV|DVDRip|x264|x265|H\.?264|H\.?265|HEVC|AVC|10bit|8bit|Hi10P|AAC|AC3|DTS|FLAC|Opus|Dual[\s._\-]*Audio|Multi[\s._\-]*Sub|UNCENSORED|REPACK|PROPER)\b.*$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex FolderSeasonRegex = new(
        @"^(?:S(?:eason)?[\s._\-]*(\d{1,2}))$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex TrailingTitleSeasonRegex = new(
        @"(?:^|\s)(?:Season\s*(\d{1,2})|S(\d{1,2}))\s*$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly HashSet<string> IgnoredDirectoryNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "anime", "animes", "series", "tv", "tv shows", "shows", "movies", "videos",
        "video", "downloads", "download", "desktop", "documents", "media", "temp",
        "episodes", "subs", "subtitles", "completed", "new folder", "dual audio",
        "bd", "bluray", "ova", "specials"
    };

    /// <summary>
    /// Parses a file path, URL, or filename into anime title, optional season, and episode number.
    /// </summary>
    public static AnimeParseResult Parse(string? filePathOrTitle)
    {
        if (string.IsNullOrWhiteSpace(filePathOrTitle))
            return new AnimeParseResult { RawInput = string.Empty };

        string trimmed = filePathOrTitle.Trim();
        string rawName;
        string? directoryPath = null;

        if (trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
                return new AnimeParseResult { RawInput = trimmed };

            string lastSeg = Path.GetFileName(Uri.UnescapeDataString(uri.AbsolutePath));
            if (string.IsNullOrWhiteSpace(lastSeg) || !lastSeg.Contains('.'))
                return new AnimeParseResult { RawInput = trimmed };

            rawName = Path.GetFileNameWithoutExtension(lastSeg);
        }
        else
        {
            directoryPath = SafeGetDirectoryName(trimmed);
            string fileName = Path.GetFileName(trimmed);
            rawName = string.IsNullOrWhiteSpace(fileName) ? trimmed : Path.GetFileNameWithoutExtension(fileName);
        }

        string normalized = NormalizeFilenameStem(rawName);
        int? season = null;
        int episode = 0;
        string rawTitle = string.Empty;

        // 1. S03E04 / Season 3 Ep 4 / 3x04
        var mSe = SeasonEpisodeRegex.Match(normalized);
        if (mSe.Success)
        {
            string sStr = !string.IsNullOrEmpty(mSe.Groups[1].Value) ? mSe.Groups[1].Value : mSe.Groups[2].Value;
            if (int.TryParse(sStr, out int parsedSeason) && parsedSeason > 0)
                season = parsedSeason;
            int.TryParse(mSe.Groups[3].Value, out episode);
            rawTitle = normalized[..mSe.Index];
        }
        else
        {
            // 2. Episode 12 / Ep 12 / EP12 / E1015
            var mEp = ExplicitEpisodeRegex.Match(normalized);
            if (mEp.Success)
            {
                int.TryParse(mEp.Groups[1].Value, out episode);
                rawTitle = normalized[..mEp.Index];
            }
            else
            {
                // 3. "- 026" / "- 1015" (take last valid episode dash group to preserve titles like "Mob Psycho 100 - 05")
                var dashMatches = DashEpisodeRegex.Matches(normalized);
                if (dashMatches.Count > 0)
                {
                    var lastDash = dashMatches[^1];
                    int.TryParse(lastDash.Groups[1].Value, out episode);
                    rawTitle = normalized[..lastDash.Index];
                }
                else
                {
                    // 4. Leading episode number (e.g., "026.mkv" or "026 - Forest of Death") -> title from parent folder
                    var mLead = LeadingNumberRegex.Match(normalized);
                    if (mLead.Success && int.TryParse(mLead.Groups[1].Value, out int leadEp) && leadEp > 0)
                    {
                        episode = leadEp;
                        rawTitle = string.Empty;
                    }
                    else
                    {
                        // 5. Trailing standalone number (e.g., "One Piece 1015.mkv")
                        var mTrail = TrailingNumberRegex.Match(normalized);
                        if (mTrail.Success &&
                            int.TryParse(mTrail.Groups[1].Value, out int trailEp) &&
                            trailEp > 0 &&
                            !(trailEp >= 1950 && trailEp <= 2035))
                        {
                            episode = trailEp;
                            rawTitle = normalized[..mTrail.Index];
                        }
                    }
                }
            }
        }

        string cleanTitle = CleanExtractedTitle(rawTitle);

        // Fallback to parent/grandparent folder if filename didn't contain the anime name (e.g., "026.mkv" or "Episode 04.mkv")
        if (string.IsNullOrWhiteSpace(cleanTitle) && episode > 0 && !string.IsNullOrEmpty(directoryPath))
        {
            (cleanTitle, int? folderSeason) = ExtractTitleFromDirectories(directoryPath);
            if (!season.HasValue && folderSeason.HasValue)
                season = folderSeason;
        }

        if (string.IsNullOrWhiteSpace(cleanTitle) || episode <= 0)
        {
            return new AnimeParseResult
            {
                RawInput = trimmed,
                AnimeTitle = cleanTitle,
                SeasonNumber = season,
                EpisodeNumber = episode
            };
        }

        // Check if season was embedded at end of extracted title (e.g. "Overlord Season 2")
        if (!season.HasValue)
        {
            var mTitleSeason = TrailingTitleSeasonRegex.Match(cleanTitle);
            if (mTitleSeason.Success)
            {
                string sVal = !string.IsNullOrEmpty(mTitleSeason.Groups[1].Value)
                    ? mTitleSeason.Groups[1].Value
                    : mTitleSeason.Groups[2].Value;
                if (int.TryParse(sVal, out int ts) && ts > 0)
                    season = ts;
            }
        }

        string? altSeasonTitle = null;
        if (season is > 1 &&
            !TrailingTitleSeasonRegex.IsMatch(cleanTitle))
        {
            altSeasonTitle = $"{cleanTitle} Season {season.Value}";
        }

        return new AnimeParseResult
        {
            RawInput = trimmed,
            AnimeTitle = cleanTitle,
            AlternateSeasonTitle = altSeasonTitle,
            SeasonNumber = season,
            EpisodeNumber = episode
        };
    }

    private static string NormalizeFilenameStem(string stem)
    {
        string s = SquareOrJpBracketRegex.Replace(stem, " ");
        s = ParenthesesNoiseRegex.Replace(s, " ");

        // Remove standalone release tags early before matching episode separators
        s = TrailingReleaseNoiseRegex.Replace(s, " ");

        // Replace underscores and scene dots with spaces while keeping whitespace normalized
        s = s.Replace('_', ' ').Replace('.', ' ');
        s = Regex.Replace(s, @"\s+", " ").Trim();
        return s;
    }

    private static string CleanExtractedTitle(string title)
    {
        if (string.IsNullOrWhiteSpace(title))
            return string.Empty;

        string s = TrailingReleaseNoiseRegex.Replace(title, " ");
        s = Regex.Replace(s, @"^[\s\-–—._:]+|[\s\-–—._:]+$", string.Empty);
        s = Regex.Replace(s, @"\s+", " ").Trim();
        return s;
    }

    private static (string title, int? season) ExtractTitleFromDirectories(string directoryPath)
    {
        int? folderSeason = null;
        string? cur = directoryPath;

        for (int depth = 0; depth < 3 && !string.IsNullOrEmpty(cur); depth++)
        {
            string folderName = Path.GetFileName(cur.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (string.IsNullOrWhiteSpace(folderName))
                break;

            var mFolderSeason = FolderSeasonRegex.Match(folderName.Trim());
            if (mFolderSeason.Success && int.TryParse(mFolderSeason.Groups[1].Value, out int fs))
            {
                folderSeason ??= fs;
                cur = SafeGetDirectoryName(cur);
                continue;
            }

            string cleanedFolder = CleanExtractedTitle(NormalizeFilenameStem(folderName));
            if (!string.IsNullOrWhiteSpace(cleanedFolder) && !IgnoredDirectoryNames.Contains(cleanedFolder))
                return (cleanedFolder, folderSeason);

            cur = SafeGetDirectoryName(cur);
        }

        return (string.Empty, folderSeason);
    }

    private static string? SafeGetDirectoryName(string path)
    {
        try
        {
            return Path.GetDirectoryName(path);
        }
        catch
        {
            return null;
        }
    }
}
