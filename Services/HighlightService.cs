using System.IO;
using System.Text;
using System.Text.Json;

namespace SSPlayer.Services;

/// <summary>
/// Saved highlight clip segment referencing a media file or URL and time range.
/// </summary>
public sealed class HighlightReelItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = string.Empty;
    public string FilePathOrUrl { get; set; } = string.Empty;
    public double StartSeconds { get; set; }
    public double EndSeconds { get; set; }
}

/// <summary>
/// Thread-safe persistence and sequential navigation for highlight reel clips.
/// </summary>
public sealed class HighlightService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public string FolderPath { get; }
    public string FilePath { get; }

    private readonly object _lock = new();

    public HighlightService(string? customFolder = null)
    {
        FolderPath = customFolder ?? AppPaths.DataDirectory;
        FilePath = Path.Combine(FolderPath, "highlights.json");
        EnsureDirectory();
    }

    private void EnsureDirectory()
    {
        try
        {
            AppPaths.EnsureDirectory(FolderPath);
        }
        catch
        {
            // Ignore directory creation errors
        }
    }

    public HighlightReelItem? AddClip(string title, string path, double startSec, double endSec)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;

        double safeStart = Math.Max(0.0, startSec);
        double safeEnd = Math.Max(safeStart, endSec);
        string resolvedTitle = string.IsNullOrWhiteSpace(title)
            ? (Path.GetFileName(path) is { Length: > 0 } name ? name : path.Trim())
            : title.Trim();

        var item = new HighlightReelItem
        {
            Id = Guid.NewGuid().ToString("N"),
            Title = resolvedTitle,
            FilePathOrUrl = path.Trim(),
            StartSeconds = safeStart,
            EndSeconds = safeEnd
        };

        lock (_lock)
        {
            var items = ReadAllInternal();
            items.Add(item);
            WriteAllInternal(items);
        }

        return item;
    }

    public bool RemoveClip(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return false;

        lock (_lock)
        {
            var items = ReadAllInternal();
            int removed = items.RemoveAll(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));
            if (removed > 0)
            {
                WriteAllInternal(items);
                return true;
            }

            return false;
        }
    }

    public List<HighlightReelItem> LoadAll()
    {
        lock (_lock)
        {
            return ReadAllInternal();
        }
    }

    public HighlightReelItem? FindNextClip(string currentId)
    {
        if (string.IsNullOrWhiteSpace(currentId))
            return null;

        lock (_lock)
        {
            var items = ReadAllInternal();
            int idx = items.FindIndex(c => string.Equals(c.Id, currentId, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0 && idx + 1 < items.Count)
            {
                return items[idx + 1];
            }

            return null;
        }
    }

    private List<HighlightReelItem> ReadAllInternal()
    {
        if (!File.Exists(FilePath))
            return new List<HighlightReelItem>();

        try
        {
            string json = File.ReadAllText(FilePath, Encoding.UTF8);
            if (string.IsNullOrWhiteSpace(json))
                return new List<HighlightReelItem>();

            return JsonSerializer.Deserialize<List<HighlightReelItem>>(json) ?? new List<HighlightReelItem>();
        }
        catch
        {
            return new List<HighlightReelItem>();
        }
    }

    private void WriteAllInternal(List<HighlightReelItem> items)
    {
        string tempPath = FilePath + ".tmp";
        try
        {
            EnsureDirectory();
            string json = JsonSerializer.Serialize(items, JsonOptions);
            File.WriteAllText(tempPath, json, Encoding.UTF8);
            File.Move(tempPath, FilePath, overwrite: true);
        }
        catch
        {
            try
            {
                if (File.Exists(tempPath))
                    File.Delete(tempPath);
            }
            catch
            {
                // Ignore temp cleanup failure
            }
        }
    }
}
