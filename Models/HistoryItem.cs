using System;
using System.IO;

namespace SSPlayer.Models;

/// <summary>
/// Model representing a watched media history entry or favorited item.
/// </summary>
public sealed class HistoryItem
{
    public string FilePathOrUrl { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public DateTime LastPlayed { get; set; } = DateTime.Now;
    public double PositionSeconds { get; set; } = 0.0;
    public double DurationSeconds { get; set; } = 0.0;
    public bool IsFavorite { get; set; } = false;
    public int PlaybackCount { get; set; } = 1;

    public string FormattedPosition => FormatTime(PositionSeconds);
    public string FormattedDuration => FormatTime(DurationSeconds);

    public double ProgressPercentage =>
        DurationSeconds > 0 ? Math.Clamp((PositionSeconds / DurationSeconds) * 100.0, 0.0, 100.0) : 0.0;

    public bool IsStreamOrUrl =>
        FilePathOrUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
        FilePathOrUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
        FilePathOrUrl.StartsWith("rtsp://", StringComparison.OrdinalIgnoreCase);

    public string FavoriteGlyph => IsFavorite ? "\uE735" : "\uE734"; // Filled Star vs Outline Star

    public string FormattedLastPlayed
    {
        get
        {
            var diff = DateTime.Now - LastPlayed;
            if (diff.TotalMinutes < 1) return "Just now";
            if (diff.TotalMinutes < 60) return $"{(int)diff.TotalMinutes}m ago";
            if (diff.TotalHours < 24) return $"{(int)diff.TotalHours}h ago";
            if (diff.TotalDays < 7) return $"{(int)diff.TotalDays}d ago";
            return LastPlayed.ToString("yyyy-MM-dd");
        }
    }

    private static string FormatTime(double seconds)
    {
        if (seconds < 0) seconds = 0;
        var ts = TimeSpan.FromSeconds(seconds);
        return ts.Hours > 0
            ? ts.ToString(@"h\:mm\:ss")
            : ts.ToString(@"m\:ss");
    }
}
