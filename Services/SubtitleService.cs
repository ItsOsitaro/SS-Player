using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using SSPlayer.Models;
using SSPlayer.Mpv;

namespace SSPlayer.Services;

public sealed class SubtitleCue
{
    public double StartSeconds { get; init; }
    public string TimestampLabel { get; init; } = string.Empty;
    public string Text { get; init; } = string.Empty;
}

/// <summary>
/// Manages primary and secondary subtitles, Persian/RTL fonts, delay sync, styling,
/// smart subtitle discovery in Subs/ folders, and Windows-1256 -> UTF-8 Persian repairs.
/// </summary>
public sealed class SubtitleService
{
    private readonly MpvEngine _mpv;

    static SubtitleService()
    {
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        }
        catch
        {
            // Ignore if already registered
        }
    }

    public List<MediaTrack> SubtitleTracks { get; } = new();
    public double DelaySeconds { get; private set; } = 0.0;
    public double FontScale { get; set; } = 1.0;
    public int Position { get; set; } = 100;
    public string FontName { get; set; } = "Tahoma";
    public string SubColor { get; set; } = "#FFFFFFFF";
    public bool IsOpaqueBox { get; set; } = false;

    public SubtitleService(MpvEngine mpv)
    {
        _mpv = mpv;
    }

    /// <summary>
    /// Scans libmpv track-list and populates SubtitleTracks.
    /// </summary>
    public void RefreshTracks()
    {
        SubtitleTracks.Clear();
        if (!_mpv.IsReady) return;

        string? countStr = _mpv.GetProperty("track-list/count");
        if (int.TryParse(countStr, out int count))
        {
            for (int i = 0; i < count; i++)
            {
                string? type = _mpv.GetProperty($"track-list/{i}/type");
                if (type == "sub")
                {
                    string? idStr = _mpv.GetProperty($"track-list/{i}/id");
                    int.TryParse(idStr, out int id);
                    string title = _mpv.GetProperty($"track-list/{i}/title") ?? string.Empty;
                    string lang = _mpv.GetProperty($"track-list/{i}/lang") ?? string.Empty;
                    string codec = _mpv.GetProperty($"track-list/{i}/codec") ?? string.Empty;
                    bool selected = _mpv.GetProperty($"track-list/{i}/selected") == "yes";
                    bool external = _mpv.GetProperty($"track-list/{i}/external") == "yes";

                    SubtitleTracks.Add(new MediaTrack
                    {
                        Id = id,
                        Type = "sub",
                        Title = title,
                        Lang = lang,
                        Codec = codec,
                        IsSelected = selected,
                        IsExternal = external
                    });
                }
            }
        }
    }

    /// <summary>
    /// Sets primary subtitle track (bottom). Pass null or <= 0 to disable ("no").
    /// </summary>
    public void SetPrimarySubtitle(int? trackId)
    {
        if (!_mpv.IsReady) return;
        string val = (trackId.HasValue && trackId.Value > 0) ? trackId.Value.ToString() : "no";
        _mpv.SetProperty("sid", val);
    }

    /// <summary>
    /// Sets secondary subtitle track (top). Pass null or <= 0 to disable ("no").
    /// </summary>
    public void SetSecondarySubtitle(int? trackId)
    {
        if (!_mpv.IsReady) return;
        string val = (trackId.HasValue && trackId.Value > 0) ? trackId.Value.ToString() : "no";
        _mpv.SetProperty("secondary-sid", val);
    }

    /// <summary>
    /// Adds external subtitle file (.srt, .ass, .ssa, .vtt, .sub) and selects it.
    /// </summary>
    public void AddExternalSubtitle(string filePath)
    {
        if (!_mpv.IsReady || string.IsNullOrWhiteSpace(filePath)) return;
        _mpv.Command("sub-add", filePath, "select");
        RefreshTracks();
    }

    /// <summary>
    /// Set subtitle delay in seconds (e.g. +0.200 or -0.500).
    /// </summary>
    public void SetDelay(double delaySeconds)
    {
        DelaySeconds = Math.Round(delaySeconds, 3);
        if (_mpv.IsReady)
        {
            _mpv.SetProperty("sub-delay", DelaySeconds.ToString("F3", CultureInfo.InvariantCulture));
        }
    }

    public void AdjustDelay(double delta)
    {
        SetDelay(DelaySeconds + delta);
    }

    public void ResetDelay()
    {
        SetDelay(0.0);
    }

    /// <summary>
    /// Sets subtitle scaling factor (0.5 to 3.0, default 1.0).
    /// </summary>
    public void SetScale(double scale)
    {
        FontScale = Math.Clamp(scale, 0.5, 3.0);
        if (_mpv.IsReady)
        {
            _mpv.SetProperty("sub-scale", FontScale.ToString("F2", CultureInfo.InvariantCulture));
        }
    }

    /// <summary>
    /// Sets vertical position offset (0 to 150, default 100).
    /// </summary>
    public void SetPosition(int pos)
    {
        Position = Math.Clamp(pos, 0, 150);
        if (_mpv.IsReady)
        {
            _mpv.SetProperty("sub-pos", Position.ToString());
        }
    }

    /// <summary>
    /// Sets subtitle font face (e.g. Tahoma for Persian/RTL).
    /// </summary>
    public void SetFont(string fontName)
    {
        FontName = fontName;
        if (_mpv.IsReady)
        {
            _mpv.SetProperty("sub-font", fontName);
        }
    }

    /// <summary>
    /// Sets subtitle text color in hex (e.g. "#FFFFFFFF", "#FFFFE600").
    /// </summary>
    public void SetColor(string hexColor)
    {
        SubColor = hexColor;
        if (_mpv.IsReady)
        {
            _mpv.SetProperty("sub-color", hexColor);
        }
    }

    /// <summary>
    /// Toggles between opaque box background and standard outline/shadow.
    /// </summary>
    public void SetOpaqueBox(bool enabled)
    {
        IsOpaqueBox = enabled;
        if (_mpv.IsReady)
        {
            _mpv.SetProperty("sub-border-style", enabled ? "opaque-box" : "outline-and-shadow");
        }
    }

    // ──────────────────────────────────────────────────────────────────
    // Smart Subtitle Discovery
    // ──────────────────────────────────────────────────────────────────

    private static readonly HashSet<string> SubExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".srt", ".ass", ".ssa", ".vtt", ".sub"
    };

    /// <summary>
    /// Scans the video directory and Subs/Subtitles subfolders for matching subtitle files.
    /// </summary>
    public static List<string> DiscoverSubtitles(string videoFilePath)
    {
        var results = new List<string>();
        if (string.IsNullOrWhiteSpace(videoFilePath) || !File.Exists(videoFilePath))
            return results;

        try
        {
            string? dir = Path.GetDirectoryName(videoFilePath);
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                return results;

            string videoBaseName = Path.GetFileNameWithoutExtension(videoFilePath);

            // 1. Check video's own folder
            var dirFiles = Directory.GetFiles(dir);
            foreach (var file in dirFiles)
            {
                string ext = Path.GetExtension(file);
                if (SubExtensions.Contains(ext))
                {
                    string subBase = Path.GetFileNameWithoutExtension(file);
                    if (subBase.StartsWith(videoBaseName, StringComparison.OrdinalIgnoreCase) ||
                        videoBaseName.StartsWith(subBase, StringComparison.OrdinalIgnoreCase))
                    {
                        results.Add(file);
                    }
                }
            }

            // 2. Check subfolders (Subs, Subtitles, sub, etc.)
            bool singleVideoInDir = Directory.GetFiles(dir)
                .Count(f => IsVideoExtension(Path.GetExtension(f))) <= 1;

            string[] subfolderNames = { "Subs", "Subtitles", "sub", "subs", "Sub", "Subtitle" };
            foreach (var sf in subfolderNames)
            {
                string sfPath = Path.Combine(dir, sf);
                if (Directory.Exists(sfPath))
                {
                    var sfFiles = Directory.GetFiles(sfPath, "*.*", SearchOption.AllDirectories);
                    foreach (var file in sfFiles)
                    {
                        string ext = Path.GetExtension(file);
                        if (!SubExtensions.Contains(ext)) continue;

                        string subBase = Path.GetFileNameWithoutExtension(file);
                        string relPath = Path.GetRelativePath(sfPath, file);
                        bool matchesName = subBase.StartsWith(videoBaseName, StringComparison.OrdinalIgnoreCase)
                                        || videoBaseName.StartsWith(subBase, StringComparison.OrdinalIgnoreCase)
                                        || relPath.Contains(videoBaseName, StringComparison.OrdinalIgnoreCase);

                        if (matchesName || singleVideoInDir)
                        {
                            results.Add(file);
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[SubtitleService] Error discovering subtitles: {ex.Message}");
        }

        return results.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// Auto-loads all discovered subtitles for a video into libmpv.
    /// Automatically converts non-UTF8 Persian files to clean UTF-8 before loading.
    /// </summary>
    public void AutoLoadDiscoveredSubtitles(string videoFilePath)
    {
        if (!_mpv.IsReady) return;

        var discovered = DiscoverSubtitles(videoFilePath);
        foreach (var subPath in discovered)
        {
            try
            {
                string effectivePath = subPath;

                // Auto-detect non-UTF8 Persian subtitle and fix if needed
                if (Path.GetExtension(subPath).Equals(".srt", StringComparison.OrdinalIgnoreCase))
                {
                    var (fixedPath, wasConverted) = FixPersianFile(subPath);
                    if (wasConverted)
                    {
                        effectivePath = fixedPath;
                    }
                }

                _mpv.Command("sub-add", effectivePath, "auto");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[SubtitleService] Failed to load subtitle {subPath}: {ex.Message}");
            }
        }

        RefreshTracks();
    }

    // ──────────────────────────────────────────────────────────────────
    // Persian CP1256 Auto-Fix & RTL Typography
    // ──────────────────────────────────────────────────────────────────

    private static bool IsVideoExtension(string ext)
    {
        return ext.Equals(".mp4", StringComparison.OrdinalIgnoreCase) ||
               ext.Equals(".mkv", StringComparison.OrdinalIgnoreCase) ||
               ext.Equals(".avi", StringComparison.OrdinalIgnoreCase) ||
               ext.Equals(".mov", StringComparison.OrdinalIgnoreCase) ||
               ext.Equals(".wmv", StringComparison.OrdinalIgnoreCase) ||
               ext.Equals(".flv", StringComparison.OrdinalIgnoreCase) ||
               ext.Equals(".webm", StringComparison.OrdinalIgnoreCase) ||
               ext.Equals(".ts", StringComparison.OrdinalIgnoreCase) ||
               ext.Equals(".m2ts", StringComparison.OrdinalIgnoreCase) ||
               ext.Equals(".mpg", StringComparison.OrdinalIgnoreCase) ||
               ext.Equals(".mpeg", StringComparison.OrdinalIgnoreCase) ||
               ext.Equals(".m4v", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Determines whether the given text contains Persian/Arabic unicode characters.
    /// </summary>
    public static bool ContainsPersianUnicode(string text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        foreach (char c in text)
        {
            if (c >= '\u0600' && c <= '\u06FF')
                return true;
        }
        return false;
    }

    /// <summary>
    /// Fixes Persian typography (Arabic kaf/yeh -> Persian keheh/yeh, question marks, commas)
    /// while preserving ASS/SSA {override} tags and HTML/VTT &lt;tags&gt;.
    /// </summary>
    public static string FixPersianPunctuation(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;

        var lines = text.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            if (string.IsNullOrWhiteSpace(line) || line.Contains("-->", StringComparison.Ordinal))
                continue;

            // Replace Arabic Kaf/Yeh outside tags
            line = ReplacePersianCharsOutsideTags(line);

            if (ContainsPersianUnicode(line))
            {
                line = ReplacePunctuationOutsideTags(line);
            }
            lines[i] = line;
        }

        return string.Join("\r\n", lines);
    }

    private static string ReplacePersianCharsOutsideTags(string line)
    {
        var sb = new StringBuilder(line.Length);
        int braceDepth = 0;
        int angleDepth = 0;

        foreach (char c in line)
        {
            if (c == '{') { braceDepth++; sb.Append(c); continue; }
            if (c == '}' && braceDepth > 0) { braceDepth--; sb.Append(c); continue; }
            if (c == '<') { angleDepth++; sb.Append(c); continue; }
            if (c == '>' && angleDepth > 0) { angleDepth--; sb.Append(c); continue; }

            if (braceDepth == 0 && angleDepth == 0)
            {
                if (c == '\u0643') { sb.Append('\u06A9'); continue; } // Arabic Kaf -> Persian Keheh
                if (c == '\u064A') { sb.Append('\u06CC'); continue; } // Arabic Yeh -> Persian Yeh
            }
            sb.Append(c);
        }
        return sb.ToString();
    }

    private static string ReplacePunctuationOutsideTags(string line)
    {
        var sb = new StringBuilder(line.Length);
        int braceDepth = 0;
        int angleDepth = 0;

        foreach (char c in line)
        {
            if (c == '{') { braceDepth++; sb.Append(c); continue; }
            if (c == '}' && braceDepth > 0) { braceDepth--; sb.Append(c); continue; }
            if (c == '<') { angleDepth++; sb.Append(c); continue; }
            if (c == '>' && angleDepth > 0) { angleDepth--; sb.Append(c); continue; }

            if (braceDepth == 0 && angleDepth == 0)
            {
                if (c == '?') { sb.Append('\u061F'); continue; }
                if (c == ',') { sb.Append('\u060C'); continue; }
            }
            sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary>
    /// Inspects raw subtitle bytes, detects CP1256/Windows-1256 encoding vs UTF-8,
    /// and converts cleanly to Persian UTF-8 text with corrected punctuation.
    /// </summary>
    public static (string convertedText, bool wasConverted) FixPersianBytes(byte[] bytes)
    {
        if (bytes == null || bytes.Length == 0)
            return (string.Empty, false);

        // 1. Check for UTF-8 BOM
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            string utf8WithBom = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
            return (ContainsPersianUnicode(utf8WithBom) ? FixPersianPunctuation(utf8WithBom) : utf8WithBom, false);
        }

        // 2. Strict UTF-8 check: if valid UTF-8, NEVER misinterpret as CP1256
        try
        {
            var strictUtf8 = new UTF8Encoding(false, true);
            string utf8Text = strictUtf8.GetString(bytes);

            return (ContainsPersianUnicode(utf8Text) ? FixPersianPunctuation(utf8Text) : utf8Text, false);
        }
        catch (DecoderFallbackException)
        {
            // Not valid UTF-8! Likely CP1256 / ANSI bytes.
        }

        // 3. Decode as Windows-1256 (Persian/Arabic ANSI)
        try
        {
            var cp1256 = Encoding.GetEncoding(1256);
            string cp1256Text = cp1256.GetString(bytes);

            if (ContainsPersianUnicode(cp1256Text))
            {
                string fixedText = FixPersianPunctuation(cp1256Text);
                return (fixedText, true);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[SubtitleService] CP1256 decode error: {ex.Message}");
        }

        // Fallback: UTF-8 lossy
        string fallback = Encoding.UTF8.GetString(bytes);
        return (fallback, false);
    }

    /// <summary>
    /// Converts a Windows-1256/CP1256 encoded subtitle file to UTF-8 with BOM and fixed Persian typography.
    /// Returns the path to the converted UTF-8 file.
    /// </summary>
    public static (string outputPath, bool wasConverted) FixPersianFile(string inputPath, string? customOutputPath = null)
    {
        if (string.IsNullOrWhiteSpace(inputPath) || !File.Exists(inputPath))
            return (inputPath, false);

        byte[] bytes = File.ReadAllBytes(inputPath);
        var (fixedText, wasConverted) = FixPersianBytes(bytes);

        if (!wasConverted && customOutputPath == null)
        {
            // Already clean UTF-8
            return (inputPath, false);
        }

        string targetPath = customOutputPath ?? Path.Combine(
            Path.GetDirectoryName(inputPath) ?? "",
            Path.GetFileNameWithoutExtension(inputPath) + "_utf8" + Path.GetExtension(inputPath));

        // Write with UTF-8 BOM so all editors and libmpv recognize it immediately
        File.WriteAllText(targetPath, fixedText, new UTF8Encoding(true));
        return (targetPath, true);
    }

    public string? GetActiveExternalSubtitlePath()
    {
        if (!_mpv.IsReady) return null;
        string? path = _mpv.GetProperty("current-tracks/sub/external-filename");
        return (!string.IsNullOrWhiteSpace(path) && File.Exists(path)) ? path : null;
    }

    public IReadOnlyList<SubtitleCue> LoadActiveSubtitleCues()
    {
        string? file = GetActiveExternalSubtitlePath();
        if (string.IsNullOrEmpty(file)) return Array.Empty<SubtitleCue>();

        try
        {
            byte[] raw = File.ReadAllBytes(file);
            var (text, _) = FixPersianBytes(raw);
            return ParseSubtitleCues(text);
        }
        catch
        {
            return Array.Empty<SubtitleCue>();
        }
    }

    public static IReadOnlyList<SubtitleCue> ParseSubtitleCues(string? content)
    {
        var cues = new List<SubtitleCue>();
        if (string.IsNullOrWhiteSpace(content)) return cues;

        string normalized = content.Replace("\r\n", "\n");
        string[] lines = normalized.Split('\n');

        // Support SRT/VTT timestamps and ASS/SSA Dialogue lines
        var srtTimeRegex = new Regex(@"^(?:(\d{1,2}):)?(\d{2}):(\d{2})[,.](\d{1,3})\s*-->", RegexOptions.Compiled);
        var assRegex = new Regex(@"^Dialogue:\s*\d+,(\d+):(\d{2}):(\d{2})\.(\d{1,3}),[^,]*,[^,]*,[^,]*,\d+,\d+,\d+,[^,]*,(.*)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        var tagStripRegex = new Regex(@"\{[^}]*\}|<[^>]*>", RegexOptions.Compiled);

        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i].Trim();
            if (string.IsNullOrEmpty(line)) continue;

            var assMatch = assRegex.Match(line);
            if (assMatch.Success)
            {
                int h = int.Parse(assMatch.Groups[1].Value, CultureInfo.InvariantCulture);
                int m = int.Parse(assMatch.Groups[2].Value, CultureInfo.InvariantCulture);
                int s = int.Parse(assMatch.Groups[3].Value, CultureInfo.InvariantCulture);
                double sec = h * 3600.0 + m * 60.0 + s;
                string clean = tagStripRegex.Replace(assMatch.Groups[5].Value.Replace("\\N", " ").Replace("\\n", " "), string.Empty).Trim();
                if (!string.IsNullOrWhiteSpace(clean))
                {
                    cues.Add(new SubtitleCue { StartSeconds = sec, TimestampLabel = FormatCueTimestamp(sec), Text = clean });
                }
                continue;
            }

            var srtMatch = srtTimeRegex.Match(line);
            if (srtMatch.Success)
            {
                int h = srtMatch.Groups[1].Success ? int.Parse(srtMatch.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
                int m = int.Parse(srtMatch.Groups[2].Value, CultureInfo.InvariantCulture);
                int s = int.Parse(srtMatch.Groups[3].Value, CultureInfo.InvariantCulture);
                double sec = h * 3600.0 + m * 60.0 + s;

                var textBuilder = new StringBuilder();
                int j = i + 1;
                while (j < lines.Length && !string.IsNullOrWhiteSpace(lines[j]))
                {
                    string dialogue = tagStripRegex.Replace(lines[j].Trim(), string.Empty).Trim();
                    if (!string.IsNullOrEmpty(dialogue))
                    {
                        if (textBuilder.Length > 0) textBuilder.Append(' ');
                        textBuilder.Append(dialogue);
                    }
                    j++;
                }
                i = j;

                string text = textBuilder.ToString().Trim();
                if (!string.IsNullOrWhiteSpace(text))
                {
                    cues.Add(new SubtitleCue { StartSeconds = sec, TimestampLabel = FormatCueTimestamp(sec), Text = text });
                }
            }
        }

        return cues;
    }

    public static IReadOnlyList<SubtitleCue> SearchCues(IReadOnlyList<SubtitleCue>? cues, string? query, int maxResults = 40)
    {
        if (cues == null || cues.Count == 0 || string.IsNullOrWhiteSpace(query))
            return Array.Empty<SubtitleCue>();

        string needle = query.Trim();
        return cues
            .Where(c => c.Text.Contains(needle, StringComparison.OrdinalIgnoreCase))
            .Take(maxResults)
            .ToList();
    }

    private static string FormatCueTimestamp(double seconds)
    {
        var ts = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return ts.Hours > 0 ? ts.ToString(@"h\:mm\:ss") : ts.ToString(@"m\:ss");
    }

    public void SetAssOverrideMode(string mode)
    {
        if (!_mpv.IsReady) return;
        string normalized = mode?.Trim().ToLowerInvariant() switch
        {
            "yes" => "yes",
            "force" => "force",
            "strip" => "strip",
            _ => "no"
        };
        _mpv.SetProperty("sub-ass-override", normalized);
    }

    public void SetSecondaryStyle(double scale, string colorHex)
    {
        if (!_mpv.IsReady) return;
        // Apply secondary positioning at top and custom style overrides when supported
        _mpv.SetProperty("secondary-sub-pos", "5");
        if (!string.IsNullOrWhiteSpace(colorHex))
        {
            _mpv.SetProperty("sub-ass-style-overrides", $"SecondaryColour={colorHex}");
        }
        if (scale > 0.1)
        {
            _mpv.SetProperty("sub-scale-by-window", "yes");
        }
    }

    /// <summary>
    /// Converts or re-times an SRT subtitle string using linear scaleFactor (e.g. 25.0/23.976) and constant offsetSeconds.
    /// </summary>
    public static string ResyncSrtTimestamps(string srtContent, double scaleFactor, double offsetSeconds)
    {
        if (string.IsNullOrWhiteSpace(srtContent)) return string.Empty;

        var tsRegex = new Regex(@"(\d{2}):(\d{2}):(\d{2})[,.](\d{3})\s*-->\s*(\d{2}):(\d{2}):(\d{2})[,.](\d{3})", RegexOptions.Compiled);
        return tsRegex.Replace(srtContent, m =>
        {
            double t1 = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * 3600.0
                      + int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) * 60.0
                      + int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture)
                      + int.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture) / 1000.0;

            double t2 = int.Parse(m.Groups[5].Value, CultureInfo.InvariantCulture) * 3600.0
                      + int.Parse(m.Groups[6].Value, CultureInfo.InvariantCulture) * 60.0
                      + int.Parse(m.Groups[7].Value, CultureInfo.InvariantCulture)
                      + int.Parse(m.Groups[8].Value, CultureInfo.InvariantCulture) / 1000.0;

            double n1 = Math.Max(0, t1 * scaleFactor + offsetSeconds);
            double n2 = Math.Max(n1 + 0.1, t2 * scaleFactor + offsetSeconds);
            return $"{FormatSrtTime(n1)} --> {FormatSrtTime(n2)}";
        });
    }

    public static string? ResyncAndSaveSrtFile(string inputPath, double scaleFactor, double offsetSeconds)
    {
        if (string.IsNullOrWhiteSpace(inputPath) || !File.Exists(inputPath)) return null;
        byte[] raw = File.ReadAllBytes(inputPath);
        var (text, _) = FixPersianBytes(raw);
        string resynced = ResyncSrtTimestamps(text, scaleFactor, offsetSeconds);
        string dest = Path.Combine(
            Path.GetDirectoryName(inputPath) ?? "",
            Path.GetFileNameWithoutExtension(inputPath) + "_synced.srt");
        File.WriteAllText(dest, resynced, new UTF8Encoding(true));
        return dest;
    }

    private static string FormatSrtTime(double seconds)
    {
        var ts = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return $"{(int)ts.TotalHours:00}:{ts.Minutes:00}:{ts.Seconds:00},{ts.Milliseconds:000}";
    }
}
