namespace SSPlayer.Models;

/// <summary>
/// Represents an audio or subtitle track discovered in the active media.
/// </summary>
public sealed class MediaTrack
{
    public int Id { get; set; }
    public string Type { get; set; } = string.Empty; // "audio", "sub", "video"
    public string Title { get; set; } = string.Empty;
    public string Lang { get; set; } = string.Empty;
    public string Codec { get; set; } = string.Empty;
    public bool IsSelected { get; set; }
    public bool IsExternal { get; set; }

    public string DisplayName
    {
        get
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(Title))
                parts.Add(Title);
            if (!string.IsNullOrWhiteSpace(Lang))
                parts.Add(Lang.ToUpperInvariant());
            if (!string.IsNullOrWhiteSpace(Codec))
                parts.Add(Codec);

            string desc = parts.Count > 0 ? string.Join(" - ", parts) : $"Track {Id}";
            if (IsExternal)
                desc += " [Ext]";
            return $"#{Id}: {desc}";
        }
    }
}
