using System;
using Windows.Media;

namespace SSPlayer.Services;

/// <summary>
/// Connects SS Player with Windows 11 SystemMediaTransportControls (SMTC)
/// allowing hardware media keys (Play/Pause/Next/Prev) and Windows 11 Taskbar Quick Settings media controls.
/// </summary>
public sealed class SmtcService : IDisposable
{
    private SystemMediaTransportControls? _smtc;
    private bool _disposed = false;

    public event Action? PlayRequested;
    public event Action? PauseRequested;
    public event Action? NextRequested;
    public event Action? PreviousRequested;
    public event Action? StopRequested;

    public SmtcService(IntPtr windowHandle)
    {
        if (windowHandle == IntPtr.Zero) return;

        try
        {
            _smtc = SystemMediaTransportControlsInterop.GetForWindow(windowHandle);
            if (_smtc != null)
            {
                _smtc.IsPlayEnabled = true;
                _smtc.IsPauseEnabled = true;
                _smtc.IsNextEnabled = true;
                _smtc.IsPreviousEnabled = true;
                _smtc.IsStopEnabled = true;

                _smtc.PlaybackStatus = MediaPlaybackStatus.Closed;
                _smtc.ButtonPressed += Smtc_ButtonPressed;
            }
        }
        catch
        {
            // Graceful degradation if SMTC interop is unavailable
            _smtc = null;
        }
    }

    private void Smtc_ButtonPressed(SystemMediaTransportControls sender, SystemMediaTransportControlsButtonPressedEventArgs args)
    {
        switch (args.Button)
        {
            case SystemMediaTransportControlsButton.Play:
                PlayRequested?.Invoke();
                break;
            case SystemMediaTransportControlsButton.Pause:
                PauseRequested?.Invoke();
                break;
            case SystemMediaTransportControlsButton.Next:
                NextRequested?.Invoke();
                break;
            case SystemMediaTransportControlsButton.Previous:
                PreviousRequested?.Invoke();
                break;
            case SystemMediaTransportControlsButton.Stop:
                StopRequested?.Invoke();
                break;
        }
    }

    public void UpdatePlaybackStatus(bool isPlaying)
    {
        if (_smtc == null) return;
        try
        {
            _smtc.PlaybackStatus = isPlaying
                ? MediaPlaybackStatus.Playing
                : MediaPlaybackStatus.Paused;
        }
        catch
        {
        }
    }

    public void UpdateMetadata(string title, string artist = "SS Player")
    {
        if (_smtc == null) return;
        try
        {
            var updater = _smtc.DisplayUpdater;
            updater.Type = MediaPlaybackType.Video;
            updater.VideoProperties.Title = title ?? string.Empty;
            updater.VideoProperties.Subtitle = artist;
            updater.Update();
        }
        catch
        {
        }
    }

    public void ClearMetadata()
    {
        if (_smtc == null) return;
        try
        {
            _smtc.PlaybackStatus = MediaPlaybackStatus.Closed;
            _smtc.DisplayUpdater.ClearAll();
            _smtc.DisplayUpdater.Update();
        }
        catch
        {
        }
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            if (_smtc != null)
            {
                try
                {
                    _smtc.ButtonPressed -= Smtc_ButtonPressed;
                    _smtc.PlaybackStatus = MediaPlaybackStatus.Closed;
                    _smtc.DisplayUpdater.ClearAll();
                    _smtc.DisplayUpdater.Update();
                }
                catch
                {
                }
                _smtc = null;
            }
        }
    }
}
