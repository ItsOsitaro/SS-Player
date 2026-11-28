using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;
using SSPlayer.Services;

namespace SSPlayer.Models;

/// <summary>
/// View item bound to the virtualized UniformGridLayout media cards on Home,
/// Music library, Video library, and Global Search results.
/// </summary>
public sealed class ShellMediaCardItem
{
    public string Title { get; set; } = string.Empty;
    public string Subtitle { get; set; } = string.Empty;
    public string FilePath { get; set; } = string.Empty;
    public string? ImagePath { get; set; }
    public string FallbackGlyph { get; set; } = "\uE714";
    public double ResumePositionSeconds { get; set; }
    public bool IsAudio { get; set; }

    public AnimeFillerKind FillerKind { get; set; } = AnimeFillerKind.Unknown;
    public string FillerBadgeText { get; set; } = string.Empty;
    public string FillerTooltip { get; set; } = string.Empty;

    private BitmapImage? _thumbnailBitmap;
    private bool _bitmapAttempted;

    public BitmapImage? ThumbnailBitmap
    {
        get
        {
            if (!_bitmapAttempted)
            {
                _bitmapAttempted = true;
                if (!string.IsNullOrWhiteSpace(ImagePath) && System.IO.File.Exists(ImagePath))
                {
                    try
                    {
                        _thumbnailBitmap = new BitmapImage(new Uri(ImagePath))
                        {
                            DecodePixelWidth = 344
                        };
                    }
                    catch
                    {
                        _thumbnailBitmap = null;
                    }
                }
            }
            return _thumbnailBitmap;
        }
    }

    public bool HasImage => ThumbnailBitmap != null;
    public Visibility ImageVisibility => HasImage ? Visibility.Visible : Visibility.Collapsed;
    public Visibility FallbackVisibility => HasImage ? Visibility.Collapsed : Visibility.Visible;
    public Visibility SubtitleVisibility => string.IsNullOrWhiteSpace(Subtitle) ? Visibility.Collapsed : Visibility.Visible;
    public bool HasFillerBadge => FillerKind != AnimeFillerKind.Unknown && !string.IsNullOrWhiteSpace(FillerBadgeText);
}

public sealed class ShellLibraryFolderItem
{
    public string Path { get; set; } = string.Empty;
    public string CategoryKey { get; set; } = "Other";
    public bool IsSystem { get; set; }
    public string BadgeText => IsSystem ? "System" : "Custom";
    public Visibility RemoveVisibility => IsSystem ? Visibility.Collapsed : Visibility.Visible;
}
