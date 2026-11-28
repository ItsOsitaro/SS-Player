namespace SSPlayer.Models;

/// <summary>
/// Represents a chapter entry within a media file.
/// </summary>
public sealed class MpvChapter
{
    public int Index { get; set; }
    public string Title { get; set; } = string.Empty;
    public double TimeSeconds { get; set; }
}
