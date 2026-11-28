using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace SSPlayer.ViewModels;

/// <summary>
/// Main MVVM ViewModel for SS Player.
/// Uses CommunityToolkit.Mvvm source generators for boilerplate-free
/// ObservableProperty and RelayCommand.
/// </summary>
public sealed partial class MainViewModel : ObservableObject
{
    // ── Events ─────────────────────────────────────────────────────────

    public event EventHandler<string>?  PlayRequested;
    public event EventHandler?          PauseRequested;
    public event EventHandler?          StopRequested;
    public event EventHandler<double>?  SeekRequested;
    public event EventHandler<double>?  VolumeChanged;
    public event EventHandler<double>?  SpeedChanged;

    // ── Observable Properties ──────────────────────────────────────────

    [ObservableProperty]
    private bool _isPlaying = false;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ElapsedFormatted))]
    private double _position = 0.0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DurationFormatted))]
    private double _duration = 0.0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VolumeLabel))]
    private double _volume = 100.0;

    [ObservableProperty]
    private string _selectedSpeed = "1×";

    [ObservableProperty]
    private string? _currentFilePath;

    // ── Computed Properties ────────────────────────────────────────────

    public string ElapsedFormatted => FormatTime(Position);
    public string DurationFormatted => FormatTime(Duration);
    public string VolumeLabel       => $"{(int)Volume}%";

    // Available playback speed options
    public List<string> SpeedOptions { get; } = new()
    {
        "0.25×", "0.5×", "0.75×", "1×", "1.25×", "1.5×", "1.75×", "2×", "3×", "4×"
    };

    // ── Commands ───────────────────────────────────────────────────────

    [RelayCommand]
    private void Play(string? path)
    {
        if (!string.IsNullOrWhiteSpace(path))
        {
            CurrentFilePath = path;
            PlayRequested?.Invoke(this, path);
        }
    }

    [RelayCommand]
    private void PlayPause()
    {
        if (IsPlaying)
            PauseRequested?.Invoke(this, EventArgs.Empty);
        else
            PauseRequested?.Invoke(this, EventArgs.Empty); // cycle pause works for both
    }

    [RelayCommand]
    private void Stop()
    {
        StopRequested?.Invoke(this, EventArgs.Empty);
        Position = 0;
        IsPlaying = false;
    }

    // ── Property change side-effects ───────────────────────────────────

    private bool _isSyncing;

    partial void OnPositionChanged(double value)
    {
        if (!_isSyncing) SeekRequested?.Invoke(this, value);
    }

    partial void OnVolumeChanged(double value)
    {
        if (!_isSyncing) VolumeChanged?.Invoke(this, value);
    }

    partial void OnSelectedSpeedChanged(string value)
    {
        if (_isSyncing) return;
        double speed = ParseSpeedLabel(value);
        SpeedChanged?.Invoke(this, speed);
    }

    // ── Helpers ────────────────────────────────────────────────────────

    /// <summary>
    /// Updates observable state from mpv engine telemetry without re-firing UI command events.
    /// </summary>
    public void SyncPlaybackState(double position, double duration, double volume, bool isPlaying, string? currentFilePath, double speed)
    {
        try
        {
            _isSyncing = true;
            Position = position;
            Duration = duration;
            Volume = volume;
            IsPlaying = isPlaying;
            CurrentFilePath = currentFilePath;
            SelectedSpeed = $"{speed:0.##}×";
        }
        finally
        {
            _isSyncing = false;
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

    private static double ParseSpeedLabel(string label)
    {
        // e.g. "1.25×" → 1.25
        string raw = label.TrimEnd('×').Trim();
        return double.TryParse(raw, System.Globalization.NumberStyles.Number,
                               System.Globalization.CultureInfo.InvariantCulture,
                               out double val) ? val : 1.0;
    }
}
