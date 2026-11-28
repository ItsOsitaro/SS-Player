using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using SSPlayer.Models;

namespace SSPlayer.Services;

/// <summary>
/// Thread-safe service for managing playback watch history and user favorites.
/// Automatically persists entries to %AppData%\SS Player\history.json with atomic writes.
/// </summary>
public sealed class HistoryService
{
    public string FolderPath { get; }
    public string FilePath { get; }

    private readonly object _lock = new();
    private List<HistoryItem> _items = new();

    public event Action? HistoryChanged;

    public HistoryService(string? customFolder = null)
    {
        FolderPath = customFolder ?? AppPaths.DataDirectory;
        FilePath = Path.Combine(FolderPath, "history.json");

        try
        {
            if (!Directory.Exists(FolderPath))
            {
                Directory.CreateDirectory(FolderPath);
            }
        }
        catch
        {
            // Ignore directory creation errors
        }

        Load();
    }

    private void Load()
    {
        lock (_lock)
        {
            if (!File.Exists(FilePath))
            {
                _items = new List<HistoryItem>();
                return;
            }

            try
            {
                string json = File.ReadAllText(FilePath);
                if (!string.IsNullOrWhiteSpace(json))
                {
                    var list = JsonSerializer.Deserialize<List<HistoryItem>>(json);
                    _items = list ?? new List<HistoryItem>();
                }
            }
            catch
            {
                _items = new List<HistoryItem>();
            }
        }
    }

    private void SaveInternal()
    {
        try
        {
            string json = JsonSerializer.Serialize(_items, new JsonSerializerOptions { WriteIndented = true });
            string tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch
        {
            // Ignore background save errors
        }
    }

    public void AddOrUpdate(string filePathOrUrl, double position, double duration, string? customTitle = null)
    {
        if (string.IsNullOrWhiteSpace(filePathOrUrl)) return;

        lock (_lock)
        {
            string cleanPath = filePathOrUrl.Trim();
            var existing = _items.FirstOrDefault(x => string.Equals(x.FilePathOrUrl, cleanPath, StringComparison.OrdinalIgnoreCase));

            string title = customTitle ?? Path.GetFileName(cleanPath);
            if (string.IsNullOrWhiteSpace(title)) title = cleanPath;

            if (existing != null)
            {
                existing.LastPlayed = DateTime.Now;
                existing.PositionSeconds = Math.Max(0, position);
                if (duration > 0) existing.DurationSeconds = duration;
                if (!string.IsNullOrEmpty(customTitle)) existing.Title = customTitle;
                existing.PlaybackCount++;

                // Move to front of recent history
                _items.Remove(existing);
                _items.Insert(0, existing);
            }
            else
            {
                var newItem = new HistoryItem
                {
                    FilePathOrUrl = cleanPath,
                    Title = title,
                    LastPlayed = DateTime.Now,
                    PositionSeconds = Math.Max(0, position),
                    DurationSeconds = Math.Max(0, duration),
                    PlaybackCount = 1,
                    IsFavorite = false
                };
                _items.Insert(0, newItem);
            }

            // Keep max 200 non-favorite items to avoid unbounded file growth
            var favorites = _items.Where(x => x.IsFavorite).ToList();
            var nonFavorites = _items.Where(x => !x.IsFavorite).Take(200).ToList();
            _items = favorites.Concat(nonFavorites).OrderByDescending(x => x.LastPlayed).ToList();

            SaveInternal();
        }

        HistoryChanged?.Invoke();
    }

    /// <summary>
    /// Updates playback position in memory without incrementing PlaybackCount.
    /// Call Flush() on stop/exit to persist updated timestamps cleanly.
    /// </summary>
    public void UpdateProgress(string filePathOrUrl, double position, double duration, bool persistNow = false)
    {
        if (string.IsNullOrWhiteSpace(filePathOrUrl)) return;

        lock (_lock)
        {
            string cleanPath = filePathOrUrl.Trim();
            var existing = _items.FirstOrDefault(x => string.Equals(x.FilePathOrUrl, cleanPath, StringComparison.OrdinalIgnoreCase));
            if (existing != null)
            {
                existing.PositionSeconds = Math.Max(0, position);
                if (duration > 0) existing.DurationSeconds = duration;
                if (persistNow)
                {
                    SaveInternal();
                }
            }
        }
    }

    public void Flush()
    {
        lock (_lock)
        {
            SaveInternal();
        }
    }

    public bool ToggleFavorite(string filePathOrUrl)
    {
        if (string.IsNullOrWhiteSpace(filePathOrUrl)) return false;

        bool newState = false;
        lock (_lock)
        {
            string cleanPath = filePathOrUrl.Trim();
            var item = _items.FirstOrDefault(x => string.Equals(x.FilePathOrUrl, cleanPath, StringComparison.OrdinalIgnoreCase));
            if (item != null)
            {
                item.IsFavorite = !item.IsFavorite;
                newState = item.IsFavorite;
            }
            else
            {
                string title = Path.GetFileName(cleanPath);
                if (string.IsNullOrWhiteSpace(title)) title = cleanPath;

                item = new HistoryItem
                {
                    FilePathOrUrl = cleanPath,
                    Title = title,
                    LastPlayed = DateTime.Now,
                    IsFavorite = true
                };
                _items.Insert(0, item);
                newState = true;
            }

            SaveInternal();
        }

        HistoryChanged?.Invoke();
        return newState;
    }

    public bool Remove(string filePathOrUrl)
    {
        if (string.IsNullOrWhiteSpace(filePathOrUrl)) return false;

        bool removed = false;
        lock (_lock)
        {
            string cleanPath = filePathOrUrl.Trim();
            int countBefore = _items.Count;
            _items.RemoveAll(x => string.Equals(x.FilePathOrUrl, cleanPath, StringComparison.OrdinalIgnoreCase));
            removed = _items.Count < countBefore;
            if (removed)
            {
                SaveInternal();
            }
        }

        if (removed) HistoryChanged?.Invoke();
        return removed;
    }

    public void Clear(bool keepFavorites = true)
    {
        lock (_lock)
        {
            if (keepFavorites)
            {
                _items = _items.Where(x => x.IsFavorite).ToList();
            }
            else
            {
                _items.Clear();
            }
            SaveInternal();
        }

        HistoryChanged?.Invoke();
    }

    public List<HistoryItem> GetHistory(string? filter = null, bool favoritesOnly = false, string timeScope = "all")
    {
        lock (_lock)
        {
            IEnumerable<HistoryItem> query = _items;

            if (favoritesOnly)
            {
                query = query.Where(x => x.IsFavorite);
            }

            query = FilterByScope(query, timeScope, DateTime.Now);

            if (!string.IsNullOrWhiteSpace(filter))
            {
                string f = filter.Trim();
                query = query.Where(x =>
                    x.Title.Contains(f, StringComparison.OrdinalIgnoreCase) ||
                    x.FilePathOrUrl.Contains(f, StringComparison.OrdinalIgnoreCase));
            }

            return query.OrderByDescending(x => x.LastPlayed).ToList();
        }
    }

    public static IEnumerable<HistoryItem> FilterByScope(IEnumerable<HistoryItem> source, string? timeScope, DateTime now)
    {
        return (timeScope ?? "all").ToLowerInvariant() switch
        {
            "today" => source.Where(x => x.LastPlayed.Date == now.Date),
            "week" => source.Where(x => (now - x.LastPlayed).TotalDays <= 7.0),
            "local" => source.Where(x => !x.IsStreamOrUrl),
            "streams" => source.Where(x => x.IsStreamOrUrl),
            _ => source
        };
    }

    public double GetTotalWatchedSeconds()
    {
        lock (_lock)
        {
            return _items.Sum(x => Math.Max(0, x.PositionSeconds));
        }
    }

    public int Count
    {
        get { lock (_lock) { return _items.Count; } }
    }

    public int FavoriteCount
    {
        get { lock (_lock) { return _items.Count(x => x.IsFavorite); } }
    }
}
