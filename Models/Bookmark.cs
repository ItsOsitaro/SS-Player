namespace SSPlayer.Models;

public sealed class Bookmark
{
    public string FilePathOrUrl { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public double PositionSeconds { get; set; }
    public double DurationSeconds { get; set; }
    public DateTime LastWatched { get; set; } = DateTime.Now;
    public string? ThumbnailPath { get; set; }

    public double ProgressPercent => (DurationSeconds > 0)
        ? Math.Clamp((PositionSeconds / DurationSeconds) * 100.0, 0.0, 100.0)
        : 0.0;

    public string ResumeFormatted
    {
        get
        {
            var pos = TimeSpan.FromSeconds(PositionSeconds);
            string posStr = pos.Hours > 0 ? pos.ToString(@"h\:mm\:ss") : pos.ToString(@"m\:ss");
            return $"Resume at {posStr}";
        }
    }
}
