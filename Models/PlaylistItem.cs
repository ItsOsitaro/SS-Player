using System.ComponentModel;

namespace SSPlayer.Models;

public sealed class PlaylistItem : INotifyPropertyChanged
{
    private AnimeFillerKind _fillerKind = AnimeFillerKind.Unknown;
    private string _fillerBadgeText = string.Empty;
    private string? _fillerTooltip;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Title { get; set; } = string.Empty;
    public string FilePathOrUrl { get; set; } = string.Empty;
    public double DurationSeconds { get; set; } = 0.0;
    public bool IsStream { get; set; } = false;
    public string GroupTitle { get; set; } = string.Empty;
    public string TvgLogo { get; set; } = string.Empty;
    public string TvgId { get; set; } = string.Empty;

    public AnimeFillerKind FillerKind
    {
        get => _fillerKind;
        private set
        {
            if (_fillerKind != value)
            {
                _fillerKind = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FillerKind)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasFillerBadge)));
            }
        }
    }

    public string FillerBadgeText
    {
        get => _fillerBadgeText;
        private set
        {
            if (!string.Equals(_fillerBadgeText, value, StringComparison.Ordinal))
            {
                _fillerBadgeText = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FillerBadgeText)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasFillerBadge)));
            }
        }
    }

    public string? FillerTooltip
    {
        get => _fillerTooltip;
        private set
        {
            if (!string.Equals(_fillerTooltip, value, StringComparison.Ordinal))
            {
                _fillerTooltip = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FillerTooltip)));
            }
        }
    }

    public bool HasFillerBadge =>
        FillerKind != AnimeFillerKind.Unknown && !string.IsNullOrEmpty(FillerBadgeText);

    public string FormattedDuration => DurationSeconds > 0
        ? (DurationSeconds >= 3600
            ? TimeSpan.FromSeconds(DurationSeconds).ToString(@"h\:mm\:ss")
            : TimeSpan.FromSeconds(DurationSeconds).ToString(@"m\:ss"))
        : (IsStream ? "Live / Stream" : "--:--");

    public void SetFillerInfo(AnimeEpisodeFillerInfo? info)
    {
        if (info == null || !info.IsKnown)
        {
            FillerKind = AnimeFillerKind.Unknown;
            FillerBadgeText = string.Empty;
            FillerTooltip = null;
            return;
        }

        FillerBadgeText = info.BadgeLabel;
        FillerTooltip = info.TooltipText;
        FillerKind = info.Kind;
    }

    public void NotifyFillerThemeChanged()
    {
        if (HasFillerBadge)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FillerKind)));
        }
    }

    public override string ToString() => Title;
}
