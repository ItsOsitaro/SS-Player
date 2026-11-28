namespace SSPlayer.Models;

/// <summary>
/// Model representing a configurable keyboard action with its default and user-assigned shortcuts.
/// </summary>
public sealed class KeybindingAction
{
    public string ActionId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Category { get; set; } = "General";
    public string DefaultGesture { get; set; } = string.Empty;
    public string? CustomGesture { get; set; }

    public string CurrentGesture =>
        !string.IsNullOrWhiteSpace(CustomGesture) ? CustomGesture : DefaultGesture;

    public bool IsCustomized =>
        !string.IsNullOrWhiteSpace(CustomGesture) && CustomGesture != DefaultGesture;
}
