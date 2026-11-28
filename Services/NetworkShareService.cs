using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;

namespace SSPlayer.Services;

public sealed class NetworkShareBookmark
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public string PathOrUrl { get; set; } = string.Empty;
    public string Username { get; set; } = string.Empty;
}

/// <summary>
/// Thread-safe persistence and safe enumeration for SMB/UNC/local network media share bookmarks.
/// </summary>
public sealed class NetworkShareService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private static readonly HashSet<string> MediaExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".mkv", ".avi", ".mov", ".webm", ".m4v", ".ts", ".wmv", ".flv",
        ".mp3", ".flac", ".wav", ".aac", ".ogg", ".opus", ".m4a", ".wma",
        ".m3u", ".m3u8"
    };

    public string FolderPath { get; }
    public string FilePath { get; }

    private readonly object _lock = new();
    private List<NetworkShareBookmark> _shares;

    public NetworkShareService(string? customFolder = null)
    {
        FolderPath = string.IsNullOrWhiteSpace(customFolder)
            ? AppPaths.DataDirectory
            : customFolder;
        FilePath = Path.Combine(FolderPath, "network_shares.json");

        try
        {
            AppPaths.EnsureDirectory(FolderPath);
        }
        catch
        {
            // Ignore directory creation errors
        }

        _shares = LoadShares();
    }

    public IReadOnlyList<NetworkShareBookmark> GetShares()
    {
        lock (_lock)
        {
            return _shares
                .ConvertAll(s => new NetworkShareBookmark
                {
                    Id = s.Id,
                    Name = s.Name,
                    PathOrUrl = s.PathOrUrl,
                    Username = s.Username
                });
        }
    }

    public NetworkShareBookmark AddShare(string name, string pathOrUrl, string? username = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pathOrUrl);

        string trimmedPath = pathOrUrl.Trim();
        string resolvedName = string.IsNullOrWhiteSpace(name) ? trimmedPath : name.Trim();
        string resolvedUser = username?.Trim() ?? string.Empty;

        lock (_lock)
        {
            NetworkShareBookmark? existing = _shares.Find(
                s => string.Equals(s.PathOrUrl, trimmedPath, StringComparison.OrdinalIgnoreCase));

            if (existing is not null)
            {
                existing.Name = resolvedName;
                existing.Username = resolvedUser;
                SaveShares(_shares);
                return existing;
            }

            var bookmark = new NetworkShareBookmark
            {
                Id = Guid.NewGuid().ToString("N"),
                Name = resolvedName,
                PathOrUrl = trimmedPath,
                Username = resolvedUser
            };

            _shares.Add(bookmark);
            SaveShares(_shares);
            return bookmark;
        }
    }

    public bool RemoveShare(string idOrPath)
    {
        if (string.IsNullOrWhiteSpace(idOrPath))
            return false;

        string target = idOrPath.Trim();

        lock (_lock)
        {
            int removed = _shares.RemoveAll(s =>
                string.Equals(s.Id, target, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(s.PathOrUrl, target, StringComparison.OrdinalIgnoreCase));

            if (removed > 0)
            {
                SaveShares(_shares);
                return true;
            }

            return false;
        }
    }

    public List<string> ListMediaInShare(string pathOrUrl, int maxFiles = 150)
    {
        var results = new List<string>();
        if (string.IsNullOrWhiteSpace(pathOrUrl) || maxFiles <= 0)
            return results;

        try
        {
            if (!Directory.Exists(pathOrUrl))
                return results;

            var options = new EnumerationOptions
            {
                IgnoreInaccessible = true,
                RecurseSubdirectories = true
            };

            foreach (string filePath in Directory.EnumerateFiles(pathOrUrl, "*", options))
            {
                if (results.Count >= maxFiles)
                    break;

                if (MediaExtensions.Contains(Path.GetExtension(filePath)))
                {
                    results.Add(filePath);
                }
            }

            results.Sort(StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            // Never throw on offline or unreachable network shares
        }

        return results;
    }

    private List<NetworkShareBookmark> LoadShares()
    {
        if (!File.Exists(FilePath))
            return new List<NetworkShareBookmark>();

        try
        {
            string json = File.ReadAllText(FilePath, Encoding.UTF8);
            if (string.IsNullOrWhiteSpace(json))
                return new List<NetworkShareBookmark>();

            return JsonSerializer.Deserialize<List<NetworkShareBookmark>>(json) ?? new List<NetworkShareBookmark>();
        }
        catch
        {
            return new List<NetworkShareBookmark>();
        }
    }

    private void SaveShares(List<NetworkShareBookmark> shares)
    {
        string tempPath = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            AppPaths.EnsureDirectory(FolderPath);
            string json = JsonSerializer.Serialize(shares, JsonOptions);
            File.WriteAllText(tempPath, json, Encoding.UTF8);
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
                // Ignore cleanup failure
            }
        }
    }
}
