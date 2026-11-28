using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using SSPlayer.Models;

namespace SSPlayer.Services;

public enum PlaylistRepeatMode
{
    Off,
    All,
    One
}

public sealed class NaturalStringComparer : IComparer<string>
{
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int StrCmpLogicalW(string psz1, string psz2);

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y)) return 0;
        if (x == null) return -1;
        if (y == null) return 1;

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            try
            {
                return StrCmpLogicalW(x, y);
            }
            catch
            {
                // Fallback to chunk comparison if P/Invoke fails
            }
        }

        return FallbackNaturalCompare(x, y);
    }

    private static int FallbackNaturalCompare(string x, string y)
    {
        var regex = new Regex(@"(\d+|\D+)");
        var xParts = regex.Matches(x);
        var yParts = regex.Matches(y);

        int count = Math.Min(xParts.Count, yParts.Count);
        for (int i = 0; i < count; i++)
        {
            string px = xParts[i].Value;
            string py = yParts[i].Value;

            if (char.IsDigit(px[0]) && char.IsDigit(py[0]))
            {
                if (long.TryParse(px, out long nx) && long.TryParse(py, out long ny))
                {
                    int numComp = nx.CompareTo(ny);
                    if (numComp != 0) return numComp;
                }
            }

            int strComp = string.Compare(px, py, StringComparison.OrdinalIgnoreCase);
            if (strComp != 0) return strComp;
        }

        return xParts.Count.CompareTo(yParts.Count);
    }
}

public sealed class PlaylistService
{
    private static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".mkv", ".avi", ".mov", ".wmv", ".flv", ".webm",
        ".ts", ".m2ts", ".mpg", ".mpeg", ".m4v", ".3gp",
        ".mp3", ".flac", ".aac", ".wav", ".m4a", ".ogg", ".opus",
        ".iso", ".ifo", ".mpls"
    };

    public ObservableCollection<PlaylistItem> Items { get; } = new();

    public int CurrentIndex { get; set; } = -1;

    public PlaylistItem? CurrentItem => (CurrentIndex >= 0 && CurrentIndex < Items.Count)
        ? Items[CurrentIndex]
        : null;

    public PlaylistRepeatMode RepeatMode { get; set; } = PlaylistRepeatMode.Off;

    public bool IsShuffle { get; set; } = false;

    private readonly Random _random = new();

    public PlaylistItem AddFile(string path)
    {
        bool isStream = IsNetworkStream(path);
        string title = isStream ? path : Path.GetFileNameWithoutExtension(path);

        var item = new PlaylistItem
        {
            Title = title,
            FilePathOrUrl = path,
            IsStream = isStream
        };

        Items.Add(item);
        if (CurrentIndex == -1)
        {
            CurrentIndex = 0;
        }

        return item;
    }

    public void AddFiles(IEnumerable<string> paths)
    {
        foreach (var p in paths)
        {
            if (File.Exists(p) || IsNetworkStream(p))
            {
                AddFile(p);
            }
        }
    }

    public void AddFolder(string folderPath)
    {
        if (!Directory.Exists(folderPath)) return;

        try
        {
            var files = Directory.EnumerateFiles(folderPath, "*.*", SearchOption.AllDirectories)
                .Where(f => SupportedExtensions.Contains(Path.GetExtension(f)))
                .ToList();

            files.Sort(new NaturalStringComparer());

            foreach (var file in files)
            {
                AddFile(file);
            }
        }
        catch
        {
            // Ignore folder enumeration errors
        }
    }

    /// <summary>
    /// Scans sibling media files in the same folder as the target file, sorts them naturally (e.g. Ep 1..12),
    /// replaces the playlist with the sibling files, and sets CurrentIndex to the target file.
    /// </summary>
    public int AutoLoadFolderSiblings(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return 0;

        string? dir = Path.GetDirectoryName(filePath);
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
            return 0;

        try
        {
            var siblings = Directory.EnumerateFiles(dir, "*.*", SearchOption.TopDirectoryOnly)
                .Where(f => SupportedExtensions.Contains(Path.GetExtension(f)))
                .ToList();

            if (siblings.Count == 0) return 0;

            siblings.Sort(new NaturalStringComparer());

            Items.Clear();
            int targetIndex = 0;
            for (int i = 0; i < siblings.Count; i++)
            {
                string s = siblings[i];
                var item = new PlaylistItem
                {
                    Title = Path.GetFileNameWithoutExtension(s),
                    FilePathOrUrl = s,
                    IsStream = false
                };
                Items.Add(item);

                if (string.Equals(s, filePath, StringComparison.OrdinalIgnoreCase))
                {
                    targetIndex = i;
                }
            }

            CurrentIndex = targetIndex;
            return Items.Count;
        }
        catch
        {
            return 0;
        }
    }

    public int LoadM3u(string filePath)
    {
        if (!File.Exists(filePath)) return 0;

        string directory = Path.GetDirectoryName(filePath) ?? string.Empty;
        string content;

        try
        {
            // Detect encoding (UTF-8 BOM, UTF-8, or system default)
            using var reader = new StreamReader(filePath, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            content = reader.ReadToEnd();
        }
        catch
        {
            return 0;
        }

        var lines = content.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);
        int addedCount = 0;
        string pendingTitle = string.Empty;
        string pendingGroup = string.Empty;
        string pendingLogo = string.Empty;
        string pendingTvgId = string.Empty;

        foreach (var rawLine in lines)
        {
            string line = rawLine.Trim();
            if (string.IsNullOrEmpty(line)) continue;

            if (line.StartsWith("#EXTINF:", StringComparison.OrdinalIgnoreCase))
            {
                var grpMatch = Regex.Match(line, "group-title=\"([^\"]+)\"", RegexOptions.IgnoreCase);
                pendingGroup = grpMatch.Success ? grpMatch.Groups[1].Value.Trim() : string.Empty;

                var logoMatch = Regex.Match(line, "tvg-logo=\"([^\"]+)\"", RegexOptions.IgnoreCase);
                pendingLogo = logoMatch.Success ? logoMatch.Groups[1].Value.Trim() : string.Empty;

                var idMatch = Regex.Match(line, "tvg-id=\"([^\"]+)\"", RegexOptions.IgnoreCase);
                pendingTvgId = idMatch.Success ? idMatch.Groups[1].Value.Trim() : string.Empty;

                // Format: #EXTINF:-1 tvg-name="Channel" ... ,Channel Display Name
                int commaIndex = line.LastIndexOf(',');
                if (commaIndex >= 0 && commaIndex < line.Length - 1)
                {
                    pendingTitle = line[(commaIndex + 1)..].Trim();
                }
                else
                {
                    var match = Regex.Match(line, "tvg-name=\"([^\"]+)\"");
                    if (match.Success)
                        pendingTitle = match.Groups[1].Value.Trim();
                }
            }
            else if (!line.StartsWith("#"))
            {
                // Line is a media URL or file path
                string mediaPath = line;
                bool isStream = IsNetworkStream(mediaPath);

                if (!isStream && !Path.IsPathRooted(mediaPath))
                {
                    mediaPath = Path.Combine(directory, mediaPath);
                }

                string title = !string.IsNullOrEmpty(pendingTitle)
                    ? pendingTitle
                    : (isStream ? mediaPath : Path.GetFileNameWithoutExtension(mediaPath));

                Items.Add(new PlaylistItem
                {
                    Title = title,
                    FilePathOrUrl = mediaPath,
                    IsStream = isStream,
                    GroupTitle = pendingGroup,
                    TvgLogo = pendingLogo,
                    TvgId = pendingTvgId
                });

                addedCount++;
                pendingTitle = string.Empty;
                pendingGroup = string.Empty;
                pendingLogo = string.Empty;
                pendingTvgId = string.Empty;
            }
        }

        if (CurrentIndex == -1 && Items.Count > 0)
        {
            CurrentIndex = 0;
        }

        return addedCount;
    }

    public PlaylistItem? GetNext()
    {
        if (Items.Count == 0) return null;

        if (RepeatMode == PlaylistRepeatMode.One && CurrentItem != null)
        {
            return CurrentItem;
        }

        if (IsShuffle)
        {
            if (Items.Count == 1) return Items[0];
            int nextIdx;
            do
            {
                nextIdx = _random.Next(Items.Count);
            } while (nextIdx == CurrentIndex && Items.Count > 1);

            CurrentIndex = nextIdx;
            return Items[CurrentIndex];
        }

        if (CurrentIndex + 1 < Items.Count)
        {
            CurrentIndex++;
            return Items[CurrentIndex];
        }

        if (RepeatMode == PlaylistRepeatMode.All)
        {
            CurrentIndex = 0;
            return Items[0];
        }

        return null;
    }

    public PlaylistItem? GetPrevious()
    {
        if (Items.Count == 0) return null;

        if (RepeatMode == PlaylistRepeatMode.One && CurrentItem != null)
        {
            return CurrentItem;
        }

        if (CurrentIndex > 0)
        {
            CurrentIndex--;
            return Items[CurrentIndex];
        }

        if (RepeatMode == PlaylistRepeatMode.All)
        {
            CurrentIndex = Items.Count - 1;
            return Items[CurrentIndex];
        }

        return null;
    }

    public void Remove(PlaylistItem item)
    {
        int idx = Items.IndexOf(item);
        if (idx >= 0)
        {
            Items.RemoveAt(idx);
            if (idx == CurrentIndex)
            {
                if (CurrentIndex >= Items.Count)
                    CurrentIndex = Items.Count - 1;
            }
            else if (idx < CurrentIndex)
            {
                CurrentIndex--;
            }
        }
    }

    public void Clear()
    {
        Items.Clear();
        CurrentIndex = -1;
    }

    private static bool IsNetworkStream(string path)
    {
        return path.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
               path.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
               path.StartsWith("rtsp://", StringComparison.OrdinalIgnoreCase) ||
               path.StartsWith("rtmp://", StringComparison.OrdinalIgnoreCase) ||
               path.StartsWith("mms://", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsYtdlpPlaylistOrSearchUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        return url.StartsWith("ytsearch", StringComparison.OrdinalIgnoreCase)
            || url.Contains("playlist?list=", StringComparison.OrdinalIgnoreCase)
            || (url.Contains("youtube.com/", StringComparison.OrdinalIgnoreCase) && url.Contains("list=", StringComparison.OrdinalIgnoreCase));
    }

    public static IReadOnlyList<PlaylistItem> ParseYtdlpPlaylistJson(string? json)
    {
        var list = new List<PlaylistItem>();
        if (string.IsNullOrWhiteSpace(json)) return list;

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("entries", out var entries) || entries.ValueKind != JsonValueKind.Array)
                return list;

            foreach (var entry in entries.EnumerateArray())
            {
                string title = entry.TryGetProperty("title", out var tProp) ? (tProp.GetString() ?? "Stream") : "Stream";
                string? url = entry.TryGetProperty("webpage_url", out var wProp) ? wProp.GetString() : null;
                if (string.IsNullOrWhiteSpace(url) && entry.TryGetProperty("url", out var uProp))
                    url = uProp.GetString();
                if (string.IsNullOrWhiteSpace(url) && entry.TryGetProperty("id", out var idProp))
                {
                    string? id = idProp.GetString();
                    if (!string.IsNullOrWhiteSpace(id))
                        url = $"https://www.youtube.com/watch?v={id}";
                }

                if (!string.IsNullOrWhiteSpace(url))
                {
                    double dur = 0;
                    if (entry.TryGetProperty("duration", out var dProp) && dProp.ValueKind == JsonValueKind.Number)
                        dur = dProp.GetDouble();

                    list.Add(new PlaylistItem
                    {
                        Title = title,
                        FilePathOrUrl = url,
                        IsStream = true,
                        DurationSeconds = dur
                    });
                }
            }
        }
        catch
        {
            // Ignore malformed yt-dlp JSON
        }

        return list;
    }

    public async Task<IReadOnlyList<PlaylistItem>> FetchAndLoadYtdlpPlaylistAsync(
        string url,
        string ytdlpPath,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(ytdlpPath) || !File.Exists(ytdlpPath))
            return Array.Empty<PlaylistItem>();

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = ytdlpPath,
                Arguments = $"--flat-playlist -J --no-warnings \"{url}\"",
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8
            };

            using var proc = Process.Start(psi);
            if (proc == null) return Array.Empty<PlaylistItem>();

            string json = await proc.StandardOutput.ReadToEndAsync(ct);
            await proc.WaitForExitAsync(ct);
            var parsed = ParseYtdlpPlaylistJson(json);
            if (parsed.Count > 0)
            {
                foreach (var item in parsed)
                    Items.Add(item);
                if (CurrentIndex < 0) CurrentIndex = 0;
            }
            return parsed;
        }
        catch
        {
            return Array.Empty<PlaylistItem>();
        }
    }

    // ──────────────────────────────────────────────────────────────────
    // Saved User Playlists (.m3u8 files under AppPaths.PlaylistsDirectory)
    // ──────────────────────────────────────────────────────────────────

    public sealed class SavedPlaylistSummary
    {
        public string Name { get; set; } = string.Empty;
        public string FilePath { get; set; } = string.Empty;
        public int TrackCount { get; set; }
        public DateTime LastModified { get; set; }
        public string DisplaySubtitle => $"{TrackCount} item(s) • {LastModified:MMM d, yyyy}";
    }

    public static string SanitizePlaylistFileName(string name)
    {
        string cleaned = string.IsNullOrWhiteSpace(name) ? "New Playlist" : name.Trim();
        foreach (char c in Path.GetInvalidFileNameChars())
            cleaned = cleaned.Replace(c, '_');
        cleaned = cleaned.Trim('.', ' ');
        return string.IsNullOrWhiteSpace(cleaned) ? "New Playlist" : cleaned;
    }

    public List<SavedPlaylistSummary> ListSavedPlaylists(string? playlistsDir = null)
    {
        string dir = string.IsNullOrWhiteSpace(playlistsDir) ? AppPaths.PlaylistsDirectory : playlistsDir;
        AppPaths.EnsureDirectory(dir);

        var result = new List<SavedPlaylistSummary>();
        try
        {
            var files = Directory.EnumerateFiles(dir, "*.m3u8")
                .Concat(Directory.EnumerateFiles(dir, "*.m3u"))
                .Distinct(StringComparer.OrdinalIgnoreCase);

            foreach (string file in files)
            {
                try
                {
                    int count = File.ReadLines(file, Encoding.UTF8)
                        .Count(l => !string.IsNullOrWhiteSpace(l) && !l.TrimStart().StartsWith('#'));
                    result.Add(new SavedPlaylistSummary
                    {
                        Name = Path.GetFileNameWithoutExtension(file),
                        FilePath = file,
                        TrackCount = count,
                        LastModified = File.GetLastWriteTime(file)
                    });
                }
                catch
                {
                    // Skip unreadable playlist files
                }
            }
        }
        catch
        {
            // Ignore directory enumeration failure
        }

        return result.OrderByDescending(p => p.LastModified).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public SavedPlaylistSummary CreateOrSavePlaylist(string name, IEnumerable<string> mediaPathsOrUrls, string? playlistsDir = null)
    {
        string dir = string.IsNullOrWhiteSpace(playlistsDir) ? AppPaths.PlaylistsDirectory : playlistsDir;
        AppPaths.EnsureDirectory(dir);

        string safeName = SanitizePlaylistFileName(name);
        string dest = Path.Combine(dir, safeName + ".m3u8");

        var entries = mediaPathsOrUrls
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var sb = new StringBuilder();
        sb.AppendLine("#EXTM3U");
        foreach (string path in entries)
        {
            string title = IsNetworkStream(path) ? path : Path.GetFileNameWithoutExtension(path);
            sb.AppendLine($"#EXTINF:-1,{title}");
            sb.AppendLine(path);
        }

        File.WriteAllText(dest, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return new SavedPlaylistSummary
        {
            Name = safeName,
            FilePath = dest,
            TrackCount = entries.Count,
            LastModified = File.GetLastWriteTime(dest)
        };
    }

    public bool AddFileToSavedPlaylist(string playlistPath, string mediaPathOrUrl)
    {
        if (string.IsNullOrWhiteSpace(playlistPath) || !File.Exists(playlistPath) || string.IsNullOrWhiteSpace(mediaPathOrUrl))
            return false;

        try
        {
            var lines = File.ReadAllLines(playlistPath, Encoding.UTF8).ToList();
            if (lines.Any(l => string.Equals(l.Trim(), mediaPathOrUrl.Trim(), StringComparison.OrdinalIgnoreCase)))
                return true;

            if (lines.Count == 0 || !lines[0].StartsWith("#EXTM3U", StringComparison.OrdinalIgnoreCase))
                lines.Insert(0, "#EXTM3U");

            string title = IsNetworkStream(mediaPathOrUrl) ? mediaPathOrUrl : Path.GetFileNameWithoutExtension(mediaPathOrUrl);
            lines.Add($"#EXTINF:-1,{title}");
            lines.Add(mediaPathOrUrl);
            File.WriteAllLines(playlistPath, lines, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            return true;
        }
        catch
        {
            return false;
        }
    }

    public bool DeleteSavedPlaylist(string playlistPath)
    {
        if (string.IsNullOrWhiteSpace(playlistPath) || !File.Exists(playlistPath))
            return false;

        try
        {
            File.Delete(playlistPath);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
