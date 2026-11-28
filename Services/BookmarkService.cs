using System.IO;
using System.Text.Json;
using SSPlayer.Models;

namespace SSPlayer.Services;

/// <summary>
/// Combined persistence for "Continue Watching" playback positions and user Custom Bookmarks.
/// </summary>
public sealed class BookmarkStore
{
    public List<Bookmark> Recent { get; set; } = new();
    public List<CustomBookmark> Custom { get; set; } = new();
}

public sealed class BookmarkService
{
    public string FolderPath { get; }
    public string FilePath { get; }

    private readonly object _lock = new();

    public BookmarkService(string? customFolder = null)
    {
        FolderPath = customFolder ?? AppPaths.DataDirectory;
        FilePath = Path.Combine(FolderPath, "bookmarks.json");

        try
        {
            if (!Directory.Exists(FolderPath))
            {
                Directory.CreateDirectory(FolderPath);
            }
        }
        catch
        {
            // Ignore directory creation issues
        }
    }

    private BookmarkStore ReadStore()
    {
        if (!File.Exists(FilePath))
            return new BookmarkStore();

        try
        {
            string json = File.ReadAllText(FilePath);
            if (string.IsNullOrWhiteSpace(json))
                return new BookmarkStore();

            // Try reading as BookmarkStore
            try
            {
                var store = JsonSerializer.Deserialize<BookmarkStore>(json);
                if (store != null && (store.Recent.Count > 0 || store.Custom.Count > 0))
                    return store;
            }
            catch
            {
                // Fall back to reading legacy list
            }

            // Fallback: legacy List<Bookmark>
            var legacyList = JsonSerializer.Deserialize<List<Bookmark>>(json);
            if (legacyList != null)
            {
                return new BookmarkStore { Recent = legacyList };
            }
        }
        catch
        {
            // Ignore deserialize error
        }

        return new BookmarkStore();
    }

    private void WriteStore(BookmarkStore store)
    {
        string tempPath = FilePath + ".tmp";
        try
        {
            if (!Directory.Exists(FolderPath))
            {
                Directory.CreateDirectory(FolderPath);
            }

            string json = JsonSerializer.Serialize(store, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(tempPath, json, System.Text.Encoding.UTF8);
            File.Move(tempPath, FilePath, overwrite: true);
        }
        catch
        {
            try
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
            catch
            {
                // Ignore cleanup error
            }
        }
    }

    // ── Continue Watching (Recent Bookmarks) ───────────────────────────

    public List<Bookmark> LoadBookmarks()
    {
        lock (_lock)
        {
            var store = ReadStore();
            return store.Recent
                .OrderByDescending(b => b.LastWatched)
                .Take(8)
                .ToList();
        }
    }

    public void SaveBookmark(string pathOrUrl, string title, double position, double duration, string? thumbnailPath = null)
    {
        if (string.IsNullOrWhiteSpace(pathOrUrl)) return;

        // Skip bookmarks for tiny progress (< 5s) or almost finished (> 95%)
        if (duration > 0 && (position / duration > 0.95 || position < 5))
        {
            RemoveBookmark(pathOrUrl);
            return;
        }

        if (position < 5) return;

        lock (_lock)
        {
            var store = ReadStore();
            var existing = store.Recent.FirstOrDefault(b => string.Equals(b.FilePathOrUrl, pathOrUrl, StringComparison.OrdinalIgnoreCase));
            string? effectiveThumb = thumbnailPath ?? existing?.ThumbnailPath;

            store.Recent.RemoveAll(b => string.Equals(b.FilePathOrUrl, pathOrUrl, StringComparison.OrdinalIgnoreCase));

            store.Recent.Insert(0, new Bookmark
            {
                FilePathOrUrl = pathOrUrl,
                Title = string.IsNullOrWhiteSpace(title) ? Path.GetFileName(pathOrUrl) : title,
                PositionSeconds = position,
                DurationSeconds = duration,
                LastWatched = DateTime.Now,
                ThumbnailPath = effectiveThumb
            });

            if (store.Recent.Count > 10)
                store.Recent = store.Recent.Take(10).ToList();

            WriteStore(store);
        }
    }

    public void UpdateThumbnailPath(string pathOrUrl, string thumbnailPath)
    {
        if (string.IsNullOrWhiteSpace(pathOrUrl) || string.IsNullOrWhiteSpace(thumbnailPath)) return;

        lock (_lock)
        {
            var store = ReadStore();
            var bm = store.Recent.FirstOrDefault(b => string.Equals(b.FilePathOrUrl, pathOrUrl, StringComparison.OrdinalIgnoreCase));
            if (bm != null)
            {
                bm.ThumbnailPath = thumbnailPath;
                WriteStore(store);
            }
        }
    }

    public void RemoveBookmark(string pathOrUrl)
    {
        if (string.IsNullOrWhiteSpace(pathOrUrl)) return;

        lock (_lock)
        {
            var store = ReadStore();
            int removed = store.Recent.RemoveAll(b => string.Equals(b.FilePathOrUrl, pathOrUrl, StringComparison.OrdinalIgnoreCase));
            if (removed > 0)
            {
                WriteStore(store);
            }
        }
    }

    // ── User Custom Bookmarks (Specific timestamps) ────────────────────

    public List<CustomBookmark> LoadCustomBookmarks(string? filePathOrUrl = null)
    {
        lock (_lock)
        {
            var store = ReadStore();
            if (string.IsNullOrWhiteSpace(filePathOrUrl))
            {
                return store.Custom
                    .OrderByDescending(c => c.CreatedAt)
                    .ToList();
            }

            return store.Custom
                .Where(c => string.Equals(c.FilePathOrUrl, filePathOrUrl, StringComparison.OrdinalIgnoreCase))
                .OrderBy(c => c.PositionSeconds)
                .ToList();
        }
    }

    public CustomBookmark AddCustomBookmark(string filePathOrUrl, double position, string? note = null, string? title = null)
    {
        var cb = new CustomBookmark
        {
            FilePathOrUrl = filePathOrUrl ?? string.Empty,
            PositionSeconds = position,
            Note = note ?? string.Empty,
            Title = string.IsNullOrWhiteSpace(title) ? Path.GetFileName(filePathOrUrl ?? string.Empty) : title,
            CreatedAt = DateTime.Now
        };
        AddCustomBookmark(cb);
        return cb;
    }

    public void AddCustomBookmark(CustomBookmark bookmark)
    {
        if (bookmark == null) return;

        lock (_lock)
        {
            var store = ReadStore();
            store.Custom.Insert(0, bookmark);

            // Limit total custom bookmarks to 100
            if (store.Custom.Count > 100)
                store.Custom = store.Custom.Take(100).ToList();

            WriteStore(store);
        }
    }

    public void RemoveCustomBookmark(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return;

        lock (_lock)
        {
            var store = ReadStore();
            int removed = store.Custom.RemoveAll(c => c.Id == id);
            if (removed > 0)
            {
                WriteStore(store);
            }
        }
    }

    public string ExportStudyNotesMarkdown(string filePathOrUrl)
    {
        var items = LoadCustomBookmarks(filePathOrUrl);
        string title = items.FirstOrDefault()?.Title ?? Path.GetFileName(filePathOrUrl);
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"# Study Notes — {title}");
        sb.AppendLine($"Source: `{filePathOrUrl}`");
        sb.AppendLine();

        foreach (var bm in items)
        {
            string note = string.IsNullOrWhiteSpace(bm.Note) ? "(Bookmark)" : bm.Note.Trim();
            sb.AppendLine($"- **[{bm.FormattedPosition}]** {note}");
            if (!string.IsNullOrWhiteSpace(bm.ThumbnailPath) && File.Exists(bm.ThumbnailPath))
            {
                sb.AppendLine($"  - Snapshot: `{bm.ThumbnailPath}`");
            }
        }
        return sb.ToString();
    }

    public string ExportStudyNotesHtml(string filePathOrUrl)
    {
        var items = LoadCustomBookmarks(filePathOrUrl);
        string title = System.Net.WebUtility.HtmlEncode(items.FirstOrDefault()?.Title ?? Path.GetFileName(filePathOrUrl));
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("<!DOCTYPE html><html><head><meta charset=\"utf-8\">");
        sb.AppendLine($"<title>Study Notes - {title}</title>");
        sb.AppendLine("<style>body{font-family:Segoe UI,sans-serif;background:#11131a;color:#eee;padding:24px;max-width:860px;margin:auto}li{margin:10px 0;padding:10px;background:#1b1f2a;border-radius:8px}.ts{color:#00d2ff;font-family:Consolas,monospace;font-weight:bold}img{max-width:240px;border-radius:6px;display:block;margin-top:8px}</style>");
        sb.AppendLine($"</head><body><h1>Study Notes: {title}</h1><ul>");
        foreach (var bm in items)
        {
            string note = System.Net.WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(bm.Note) ? "Bookmark" : bm.Note);
            sb.Append($"<li><span class=\"ts\">[{bm.FormattedPosition}]</span> {note}");
            if (!string.IsNullOrWhiteSpace(bm.ThumbnailPath) && File.Exists(bm.ThumbnailPath))
            {
                string src = System.Net.WebUtility.HtmlEncode(new Uri(bm.ThumbnailPath).AbsoluteUri);
                sb.Append($"<img src=\"{src}\" alt=\"frame\"/>");
            }
            sb.AppendLine("</li>");
        }
        sb.AppendLine("</ul></body></html>");
        return sb.ToString();
    }
}
