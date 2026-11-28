namespace SSPlayer.Models;

/// <summary>
/// Represents a user-created bookmark at an exact timestamp in a video.
/// </summary>
public sealed class CustomBookmark
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string FilePathOrUrl { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Note { get; set; } = string.Empty;
    public string Label { get => Note; set => Note = value; }
    public string ThumbnailPath { get; set; } = string.Empty;
    public double PositionSeconds { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;

    public string FormattedPosition
    {
        get
        {
            var ts = TimeSpan.FromSeconds(Math.Max(0, PositionSeconds));
            return ts.Hours > 0 ? ts.ToString(@"h\:mm\:ss") : ts.ToString(@"m\:ss");
        }
    }
}
