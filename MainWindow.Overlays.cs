using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SSPlayer.Helpers;
using SSPlayer.Models;
using SSPlayer.Mpv;
using SSPlayer.Services;
using SSPlayer.ViewModels;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.System;
using WinRT.Interop;
using Win32 = SSPlayer.Helpers.Win32Interop;

namespace SSPlayer;

public sealed partial class MainWindow : Window
{
    private ToastOverlayWindow EnsureToastWindow()
    {
        if (_toastWindow == null)
        {
            _toastWindow = new ToastOverlayWindow(_mainHwnd);
            _toastWindow.ApplyTheme(RootGrid.ActualTheme);
        }
        return _toastWindow;
    }

    private HoverPreviewWindow EnsureHoverPreviewWindow()
    {
        if (_hoverPreviewWindow == null)
        {
            _hoverPreviewWindow = new HoverPreviewWindow(_mainHwnd);
            _hoverPreviewWindow.ApplyTheme(RootGrid.ActualTheme);
        }
        return _hoverPreviewWindow;
    }

    private MiniPlayerOverlayWindow EnsureMiniPlayerOverlayWindow()
    {
        if (_miniPlayerOverlayWindow != null) return _miniPlayerOverlayWindow;

        var overlay = new MiniPlayerOverlayWindow(_mainHwnd)
        {
            OnPlayPauseClicked = () => _mpv.CyclePause(),
            OnPrevClicked = () => PlayPrevious(),
            OnNextClicked = () => PlayNext(),
            OnExitPipClicked = () => ToggleMiniPlayer(),
            OnActivity = () => WakeMiniPlayerOverlay()
        };
        overlay.ApplyTheme(RootGrid.ActualTheme);
        _miniPlayerOverlayWindow = overlay;
        return overlay;
    }

    private FullscreenHudWindow EnsureHudWindow()
    {
        if (_hudWindow != null) return _hudWindow;

        var hud = new FullscreenHudWindow(_mainHwnd)
        {
            OnPlayPauseClicked = () => _mpv.CyclePause(),
            OnPrevClicked = () => PlayPrevious(),
            OnNextClicked = () => PlayNext(),
            OnStopClicked = () => StopPlayback(),
            OnSeekRequested = (pos) => _mpv.Seek(pos),
            OnSeekRelativeRequested = (delta) =>
            {
                _mpv.SeekRelative(delta);
                _mpv.ShowOsd(delta > 0 ? $"+{delta}s" : $"{delta}s");
            },
            OnSeekbarHover = (time, sx, sy) => HandleSeekbarHover(time, sx, sy),
            OnSeekbarHoverEnd = () => HandleSeekbarHoverEnd(),
            OnVolumeChanged = (vol) => { VolumeSlider.Value = vol; },
            OnExitFullscreenClicked = () => ToggleFullscreen(),
            OnActivity = () => WakeFullscreenHud(),
            OnToggleRemainingTimeRequested = () => DispatcherQueue.TryEnqueue(ToggleRemainingTime),
            OnSkipIntroClicked = () => SkipIntro(),
            OnHudKeyDown = (keyArgs) => OnRootKeyDown(this, keyArgs)
        };

        hud.UpdateVolume((int)VolumeSlider.Value);
        hud.UpdateSpeed($"{_currentSpeed:0.##}");
        hud.SetShowRemainingTime(_showRemainingTime);
        hud.UpdatePlayback(_currentPaused, _currentPos, _currentDur);
        hud.UpdateBuffer(_currentPos, _lastCacheDuration, _currentDur);
        hud.UpdateChapters(_mpv.GetChapters(), _currentDur);

        hud.ApplyTheme(RootGrid.ActualTheme);
        _hudWindow = hud;
        return hud;
    }

    private void WakeFullscreenHud()
    {
        if (!_layoutController.IsFullscreen) return;
        EnsureCursorVisible();
        EnsureHudWindow().ShowHud();
        _hudAutoHideTimer.Stop();
        _hudAutoHideTimer.Start();
    }

    private void EnsureCursorVisible()
    {
        if (_isCursorHidden)
        {
            Win32.ShowCursor(true);
            _isCursorHidden = false;
        }
    }

    private void EnsureCursorHidden()
    {
        if (!_isCursorHidden && _layoutController.IsFullscreen)
        {
            Win32.ShowCursor(false);
            _isCursorHidden = true;
        }
    }

    private void HandleSeekbarHover(double timestamp, int screenX, int screenY)
    {
        if (_currentDur <= 0 || string.IsNullOrEmpty(_currentLoadedPath)) return;

        double scale = DpiHelper.GetDpiScaleForHwnd(_mainHwnd);
        string? cached = _thumbnailService.FindCachedThumbnail(_currentLoadedPath, timestamp);

        var preview = EnsureHoverPreviewWindow();
        preview.ShowPreview(cached, timestamp, screenX, screenY, scale);

        if (cached == null)
        {
            _hoverPreviewCts?.Cancel();
            _hoverPreviewCts = new CancellationTokenSource();
            var ct = _hoverPreviewCts.Token;

            string path = _currentLoadedPath;
            Task.Run(async () =>
            {
                string? thumb = await _thumbnailService.GetThumbnailAsync(path, timestamp, ct);
                if (!string.IsNullOrEmpty(thumb) && !ct.IsCancellationRequested)
                {
                    DispatcherQueue.TryEnqueue(() =>
                    {
                        _hoverPreviewWindow?.UpdateImage(thumb);
                    });
                }
            }, ct);
        }
    }

    private void HandleSeekbarHoverEnd()
    {
        _hoverPreviewCts?.Cancel();
        _hoverPreviewWindow?.HidePreview();
    }

    private void WakeMiniPlayerOverlay()
    {
        if (!_layoutController.IsMiniPlayer) return;

        Win32.GetWindowRect(_mainHwnd, out Win32.RECT rect);
        double scale = DpiHelper.GetDpiScaleForHwnd(_mainHwnd);
        int pipW = rect.Right - rect.Left;
        int pipH = rect.Bottom - rect.Top;

        var overlay = EnsureMiniPlayerOverlayWindow();
        overlay.UpdatePlayback(_currentPaused);
        overlay.ShowOverlay(rect.Left, rect.Top, pipW, pipH, scale);

        _miniPlayerOverlayTimer?.Stop();
        _miniPlayerOverlayTimer?.Start();
    }

    private void AutoFitWindow()
    {
        string? wStr = _mpv.GetProperty("video-params/w") ?? _mpv.GetProperty("dwidth");
        string? hStr = _mpv.GetProperty("video-params/h") ?? _mpv.GetProperty("dheight");

        if (!int.TryParse(wStr, out int videoW) || !int.TryParse(hStr, out int videoH) || videoW <= 0 || videoH <= 0)
        {
            ShowToast("Cannot auto-fit: No active video loaded");
            return;
        }

        double ar = (double)videoW / videoH;

        // Query current monitor work area
        var mi = new Win32.MONITORINFO { cbSize = Marshal.SizeOf<Win32.MONITORINFO>() };
        IntPtr hMon = Win32.MonitorFromWindow(_mainHwnd, Win32.MONITOR_DEFAULTTONEAREST);
        int workW = 1920;
        int workH = 1080;
        int workLeft = 0;
        int workTop = 0;

        if (Win32.GetMonitorInfo(hMon, ref mi))
        {
            workW = mi.rcWork.Right - mi.rcWork.Left;
            workH = mi.rcWork.Bottom - mi.rcWork.Top;
            workLeft = mi.rcWork.Left;
            workTop = mi.rcWork.Top;
        }

        int chromeHeight = 120;
        double maxTargetW = workW * 0.85;
        double maxTargetH = (workH - chromeHeight) * 0.85;

        double targetW = videoW;
        double targetH = videoH;

        if (targetW > maxTargetW || targetH > maxTargetH)
        {
            double scale = Math.Min(maxTargetW / targetW, maxTargetH / targetH);
            targetW *= scale;
            targetH *= scale;
        }
        else if (targetW < 640)
        {
            double scale = 640.0 / targetW;
            targetW = 640;
            targetH *= scale;
        }

        int finalW = (int)Math.Round(targetW);
        int finalH = (int)Math.Round(targetH + chromeHeight);

        int finalX = workLeft + (workW - finalW) / 2;
        int finalY = workTop + (workH - finalH) / 2;

        _appWindow.Resize(new Windows.Graphics.SizeInt32(finalW, finalH));
        _appWindow.Move(new Windows.Graphics.PointInt32(finalX, finalY));

        _mpv.ShowOsd($"Auto-Fit: {videoW}×{videoH} ({ar:0.##}:1)");
        ShowToast($"Auto-Fit: {videoW}×{videoH} ({ar:0.##}:1)");
    }

    private void ResizeWindowScale(double scaleFactor)
    {
        if (_appWindow == null || _layoutController.IsFullscreen) return;

        string? wStr = _mpv.GetProperty("video-params/w") ?? _mpv.GetProperty("dwidth");
        string? hStr = _mpv.GetProperty("video-params/h") ?? _mpv.GetProperty("dheight");

        if (!int.TryParse(wStr, out int videoW) || !int.TryParse(hStr, out int videoH) || videoW <= 0 || videoH <= 0)
        {
            videoW = 1280;
            videoH = 720;
        }

        var mi = new Win32.MONITORINFO { cbSize = Marshal.SizeOf<Win32.MONITORINFO>() };
        IntPtr hMon = Win32.MonitorFromWindow(_mainHwnd, Win32.MONITOR_DEFAULTTONEAREST);
        int workW = 1920, workH = 1080, workLeft = 0, workTop = 0;

        if (Win32.GetMonitorInfo(hMon, ref mi))
        {
            workW = mi.rcWork.Right - mi.rcWork.Left;
            workH = mi.rcWork.Bottom - mi.rcWork.Top;
            workLeft = mi.rcWork.Left;
            workTop = mi.rcWork.Top;
        }

        int chromeHeight = 120;
        double targetW = Math.Clamp(videoW * scaleFactor, 480, workW * 0.96);
        double targetH = Math.Clamp(videoH * scaleFactor, 270, (workH - chromeHeight) * 0.96);

        int finalW = (int)Math.Round(targetW);
        int finalH = (int)Math.Round(targetH + chromeHeight);
        int finalX = workLeft + Math.Max(0, (workW - finalW) / 2);
        int finalY = workTop + Math.Max(0, (workH - finalH) / 2);

        _appWindow.Resize(new Windows.Graphics.SizeInt32(finalW, finalH));
        _appWindow.Move(new Windows.Graphics.PointInt32(finalX, finalY));
        _mpv.ShowOsd($"Window Size: {(int)Math.Round(scaleFactor * 100)}%");
    }

    private void CreateVideoChildWindow()
    {
        if (_videoHwnd != IntPtr.Zero) return;

        double scale = DpiHelper.GetDpiScale(this);
        int w = DpiHelper.ToPhysical(VideoViewport.ActualWidth, scale);
        int h = DpiHelper.ToPhysical(VideoViewport.ActualHeight, scale);
        if (w <= 0) w = 640;
        if (h <= 0) h = 360;

        _videoHwnd = Win32.CreateChildWindow(_mainHwnd, 0, 0, w, h);
        if (_videoHwnd != IntPtr.Zero)
        {
            _mpv.SetWid(_videoHwnd);
            Win32.AttachVideoMouseHook(_videoHwnd, OnVideoMouseMessage, OnVideoFilesDropped);
            Win32.ShowChildWindow(_videoHwnd, false);
        }
    }

    private void ShowVideoHost()
    {
        if (_videoHwnd == IntPtr.Zero)
        {
            CreateVideoChildWindow();
        }

        HomeDashboardGrid.Visibility = Visibility.Collapsed;
        PositionVideoWindow();
    }

    private void PositionVideoWindow()
    {
        if (_videoHwnd == IntPtr.Zero || _isClosing || !VideoViewport.IsLoaded || VideoViewport.XamlRoot == null)
            return;

        // If Home Dashboard is active, keep video child window hidden
        if (HomeDashboardGrid.Visibility == Visibility.Visible)
        {
            Win32.ShowChildWindow(_videoHwnd, false);
            return;
        }

        try
        {
            double scale = DpiHelper.GetDpiScale(this);
            if (scale <= 0) scale = 1.0;

            double width = VideoViewport.ActualWidth;
            double height = VideoViewport.ActualHeight;

            // If actual size is not measured yet, try container size or window-derived bounds
            if (width <= 0 || height <= 0)
            {
                if (VideoViewport.Parent is FrameworkElement parentFe && parentFe.ActualWidth > 0 && parentFe.ActualHeight > 0)
                {
                    width = parentFe.ActualWidth;
                    height = parentFe.ActualHeight;
                }
            }

            if (width <= 0 || height <= 0)
            {
                if (_appWindow != null && _appWindow.Size.Width > 0 && _appWindow.Size.Height > 0)
                {
                    double winW = _appWindow.Size.Width / scale;
                    double winH = _appWindow.Size.Height / scale;
                    double drawerW = PlaylistColumn.Width.Value > 0 ? 340 : 0;
                    width = Math.Max(320, winW - drawerW);
                    double topH = (_layoutController.IsFullscreen || _layoutController.IsMiniPlayer) ? 0 : (TitleBarRow.ActualHeight > 0 ? TitleBarRow.ActualHeight : 40);
                    double botH = (_layoutController.IsFullscreen || _layoutController.IsMiniPlayer) ? 0 : 80;
                    height = Math.Max(240, winH - topH - botH);
                }
                else
                {
                    width = 800;
                    height = 450;
                }
            }

            double ptX = 0;
            double ptY = 0;

            if (!_layoutController.IsFullscreen && !_layoutController.IsMiniPlayer)
            {
                try
                {
                    var transform = VideoViewport.TransformToVisual(null);
                    var point = transform.TransformPoint(new Windows.Foundation.Point(0, 0));
                    ptX = point.X;
                    ptY = point.Y;
                }
                catch
                {
                    ptX = 0;
                    ptY = TitleBarRow.ActualHeight > 0 ? TitleBarRow.ActualHeight : 40;
                }
            }

            int x = DpiHelper.ToPhysical(ptX, scale);
            int y = DpiHelper.ToPhysical(ptY, scale);
            int w = DpiHelper.ToPhysical(width, scale);
            int h = DpiHelper.ToPhysical(height, scale);

            if (w > 0 && h > 0)
            {
                Win32.SetChildWindowPos(_videoHwnd, x, y, w, h);
                Win32.ShowWindow(_videoHwnd, Win32.SW_SHOW);
                Win32.UpdateWindow(_videoHwnd);
            }
        }
        catch
        {
            // Silently ignore transform exceptions during rapid resizing
        }
    }

    // ──────────────────────────────────────────────────────────────────
    // Media Playback Operations
    // ──────────────────────────────────────────────────────────────────

    private void ToggleAlwaysOnTop()
    {
        if (_appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsAlwaysOnTop = !presenter.IsAlwaysOnTop;
            _layoutController.IsAlwaysOnTop = presenter.IsAlwaysOnTop;
            MorePinTopItem.IsChecked = _layoutController.IsAlwaysOnTop;
            ShowToast($"Always on Top: {(_layoutController.IsAlwaysOnTop ? "Enabled" : "Disabled")}");
        }
    }

    private void ToggleMiniPlayer()
    {
        bool entering = _layoutController.ToggleMiniPlayer(
            PlaylistColumn.Width.Value > 0,
            _appWindow.Size.Width,
            _appWindow.Size.Height,
            out bool shouldRestoreDrawer);

        if (!entering)
        {
            _miniPlayerOverlayWindow?.HideOverlay();
            _miniPlayerOverlayTimer?.Stop();

            _appWindow.SetPresenter(AppWindowPresenterKind.Default);
            _appWindow.Resize(new Windows.Graphics.SizeInt32(_layoutController.RestoreWidth, _layoutController.RestoreHeight));
            TitleBarRow.Height = new GridLength(44);
            ControlBarRow.Height = GridLength.Auto;

            if (shouldRestoreDrawer)
            {
                OpenDrawerTab(_activeDrawerTab);
            }
            ShowToast("Exited Mini-Player");
        }
        else
        {
            _hudAutoHideTimer.Stop();
            _hudWindow?.HideHud();
            CloseDrawer();

            _appWindow.SetPresenter(AppWindowPresenterKind.CompactOverlay);
            _appWindow.Resize(new Windows.Graphics.SizeInt32(480, 270));

            TitleBarRow.Height = new GridLength(0);
            ControlBarRow.Height = new GridLength(0);
            FullscreenIcon.Glyph = "\uE740";
            ShowToast("Mini-Player Mode (CompactOverlay)");

            DispatcherQueue.TryEnqueue(WakeMiniPlayerOverlay);
        }

        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal,
            PositionVideoWindow);
    }

    private void ToggleFullscreen()
    {
        EnsureCursorVisible();
        bool entering = _layoutController.ToggleFullscreen(
            PlaylistColumn.Width.Value > 0,
            _appWindow.Size.Width,
            _appWindow.Size.Height,
            out bool shouldRestoreDrawer);

        if (!entering)
        {
            _hudAutoHideTimer.Stop();
            _hudWindow?.HideHud();

            _appWindow.SetPresenter(AppWindowPresenterKind.Default);
            TitleBarRow.Height = new GridLength(44);
            ControlBarRow.Height = GridLength.Auto;
            FullscreenIcon.Glyph = "\uE740";

            if (shouldRestoreDrawer)
            {
                OpenDrawerTab(_activeDrawerTab);
            }
        }
        else
        {
            _miniPlayerOverlayWindow?.HideOverlay();
            _miniPlayerOverlayTimer?.Stop();
            CloseDrawer();

            _appWindow.SetPresenter(AppWindowPresenterKind.FullScreen);
            TitleBarRow.Height = new GridLength(0);
            ControlBarRow.Height = new GridLength(0);
            FullscreenIcon.Glyph = "\uE73F";

            var mi = new Win32.MONITORINFO { cbSize = Marshal.SizeOf<Win32.MONITORINFO>() };
            IntPtr hMon = Win32.MonitorFromWindow(_mainHwnd, Win32.MONITOR_DEFAULTTONEAREST);
            int monLeft = 0, monTop = 0;
            int monW = _appWindow.Size.Width;
            int monH = _appWindow.Size.Height;
            if (Win32.GetMonitorInfo(hMon, ref mi))
            {
                monLeft = mi.rcMonitor.Left;
                monTop = mi.rcMonitor.Top;
                monW = mi.rcMonitor.Right - mi.rcMonitor.Left;
                monH = mi.rcMonitor.Bottom - mi.rcMonitor.Top;
            }

            EnsureHudWindow().RepositionBottomCenter(monLeft, monTop, monW, monH, DpiHelper.GetDpiScale(this));
            WakeFullscreenHud();
        }

        _ = _webhookService.SendEventAsync(entering ? "fullscreen_enter" : "fullscreen_exit", TitleBarMediaTitle.Text, entering, _currentPaused);

        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal,
            PositionVideoWindow);
    }

    private void SetSleepTimer(string mode)
    {
        if (mode == "off")
        {
            _sleepTimer.Stop();
            _sleepTargetTime = null;
            _sleepAtEof = false;
            ShowToast("Sleep Timer: Off");
            return;
        }

        if (mode == "eof")
        {
            _sleepTimer.Stop();
            _sleepTargetTime = null;
            _sleepAtEof = true;
            ShowToast($"Sleep Timer: When video ends (Action: {(_sleepActionIsSuspend ? "Sleep PC" : "Close SS Player")})");
            return;
        }

        if (int.TryParse(mode, NumberStyles.Integer, CultureInfo.InvariantCulture, out int minutes))
        {
            _sleepAtEof = false;
            _sleepTargetTime = DateTime.Now.AddMinutes(minutes);
            _sleepTimer.Start();
            ShowToast($"Sleep Timer: {minutes} minutes (Action: {(_sleepActionIsSuspend ? "Sleep PC" : "Close SS Player")})");
        }
    }

    private void OnSleepTimerTick(object? sender, object e)
    {
        if (_sleepTargetTime.HasValue)
        {
            var remaining = _sleepTargetTime.Value - DateTime.Now;
            if (remaining <= TimeSpan.Zero)
            {
                _sleepTimer.Stop();
                _sleepTargetTime = null;
                ExecuteSleepAction();
            }
        }
    }

    private void ExecuteSleepAction()
    {
        if (_sleepActionIsSuspend)
        {
            _mpv.Pause();
            Win32.SetSuspendState(false, true, true);
        }
        else
        {
            Application.Current.Exit();
        }
    }

    // ──────────────────────────────────────────────────────────────────
    // LAN Mobile Web Remote & yt-dlp Auto-Updater
    // ──────────────────────────────────────────────────────────────────

    private object BuildWebRemoteStatusSnapshot()
    {
        string loadedPath = _currentLoadedPath;
        bool isLoaded = !string.IsNullOrEmpty(loadedPath);
        string title = "No Media Loaded";
        if (isLoaded)
        {
            string rawName = Path.GetFileName(loadedPath);
            title = string.IsNullOrEmpty(rawName) ? loadedPath : rawName;
            if (_configService.Config.CleanMediaTitles && !loadedPath.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                string cleaned = _mediaWallService.CleanTitle(loadedPath);
                if (!string.IsNullOrWhiteSpace(cleaned))
                    title = cleaned;
            }
        }

        string? aTrack = _mpv.GetProperty("current-tracks/audio/title")
            ?? _mpv.GetProperty("current-tracks/audio/lang")
            ?? _mpv.GetProperty("aid");
        string? sTrack = _mpv.GetProperty("current-tracks/sub/title")
            ?? _mpv.GetProperty("current-tracks/sub/lang")
            ?? _mpv.GetProperty("sid");
        bool muted = string.Equals(_mpv.GetProperty("mute"), "yes", StringComparison.OrdinalIgnoreCase);

        string resolution = string.Empty;
        string? wStr = _mpv.GetProperty("video-params/w");
        string? hStr = _mpv.GetProperty("video-params/h");
        if (int.TryParse(wStr, out int vw) && int.TryParse(hStr, out int vh) && vw > 0 && vh > 0)
            resolution = $"{vw}×{vh}";

        string? vCodec = _mpv.GetProperty("video-codec");
        string? aCodec = _mpv.GetProperty("audio-codec-name");
        var codecParts = new List<string>(2);
        if (!string.IsNullOrWhiteSpace(vCodec)) codecParts.Add(ShortenCodecName(vCodec));
        if (!string.IsNullOrWhiteSpace(aCodec)) codecParts.Add(ShortenCodecName(aCodec));

        string mediaType = !isLoaded ? "idle" : (_isAudioOnlyMedia ? "audio" : "video");
        bool hasCover = isLoaded && !string.IsNullOrEmpty(_lyricsService.FindSidecarCoverImage(loadedPath));

        int plCount = 0;
        int plIdx = -1;
        try
        {
            plCount = _playlistService.Items.Count;
            plIdx = _playlistService.CurrentIndex;
        }
        catch { }

        return new
        {
            title,
            pos = _currentPos,
            dur = _currentDur,
            paused = _currentPaused,
            volume = _configService.Config.Volume,
            muted,
            speed = _currentSpeed,
            fullscreen = _layoutController.IsFullscreen,
            audioTrack = string.IsNullOrEmpty(aTrack) || aTrack == "no" ? "Off" : aTrack,
            subTrack = string.IsNullOrEmpty(sTrack) || sTrack == "no" ? "Off" : sTrack,
            subText = _mpv.GetActiveSubtitleText() ?? string.Empty,
            skipIntroSec = _configService.Config.SkipIntroSeconds > 0 ? _configService.Config.SkipIntroSeconds : 85,
            shuffle = _playlistService.IsShuffle,
            repeat = _playlistService.RepeatMode.ToString(),
            mediaType,
            resolution,
            codec = string.Join(" • ", codecParts),
            abA = _abLoopState >= 1 ? _abLoopPosA : -1,
            abB = _abLoopState == 2 ? _abLoopPosB : -1,
            subDelay = _subtitleService.DelaySeconds,
            audioDelay = _audioService.DelaySeconds,
            playlistIndex = plIdx,
            playlistCount = plCount,
            hasCover,
            accent = string.IsNullOrWhiteSpace(_configService.Config.AccentColorHex) ||
                     string.Equals(_configService.Config.AccentColorHex, "Anitale", StringComparison.OrdinalIgnoreCase)
                ? (_configService.Config.Theme == "Light" ? "#FFD1375C" : "#FFFE7791")
                : _configService.Config.AccentColorHex
        };
    }

    private static string ShortenCodecName(string raw)
    {
        string first = raw.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0].Trim();
        return first.Length > 10 ? first[..10].ToUpperInvariant() : first.ToUpperInvariant();
    }

    private object BuildWebRemoteDetailsSnapshot()
    {
        var audioTracks = new List<object>();
        var subTracks = new List<object>();

        if (_mpv.IsReady && int.TryParse(_mpv.GetProperty("track-list/count"), out int trackCount))
        {
            for (int i = 0; i < trackCount; i++)
            {
                string? type = _mpv.GetProperty($"track-list/{i}/type");
                if (type != "audio" && type != "sub") continue;

                int.TryParse(_mpv.GetProperty($"track-list/{i}/id"), out int id);
                string title = _mpv.GetProperty($"track-list/{i}/title") ?? string.Empty;
                string lang = _mpv.GetProperty($"track-list/{i}/lang") ?? string.Empty;
                string codec = _mpv.GetProperty($"track-list/{i}/codec") ?? string.Empty;
                bool selected = _mpv.GetProperty($"track-list/{i}/selected") == "yes";
                bool external = _mpv.GetProperty($"track-list/{i}/external") == "yes";

                var entry = new { id, title, lang, codec, selected, external };
                if (type == "audio") audioTracks.Add(entry);
                else subTracks.Add(entry);
            }
        }

        var chapters = new List<object>();
        foreach (var ch in _mpv.GetChapters())
        {
            chapters.Add(new { index = ch.Index, title = ch.Title, time = ch.TimeSeconds });
        }

        var playlist = new List<object>();
        try
        {
            var itemsCopy = _playlistService.Items.ToArray();
            int curIdx = _playlistService.CurrentIndex;
            for (int i = 0; i < itemsCopy.Length; i++)
            {
                var item = itemsCopy[i];
                playlist.Add(new
                {
                    index = i,
                    title = string.IsNullOrWhiteSpace(item.Title) ? Path.GetFileName(item.FilePathOrUrl) : item.Title,
                    duration = item.DurationSeconds,
                    isCurrent = i == curIdx
                });
            }
        }
        catch { }

        return new { audioTracks, subTracks, chapters, playlist };
    }

    private byte[]? GetWebRemoteCoverBytes()
    {
        string loadedPath = _currentLoadedPath;
        if (string.IsNullOrWhiteSpace(loadedPath)) return null;

        lock (_webCoverLock)
        {
            if (string.Equals(_webCoverSourcePath, loadedPath, StringComparison.Ordinal))
                return _webCoverBytes;

            _webCoverSourcePath = loadedPath;
            _webCoverBytes = null;

            string? coverPath = _lyricsService.FindSidecarCoverImage(loadedPath);
            if (!string.IsNullOrEmpty(coverPath) && File.Exists(coverPath))
            {
                try
                {
                    var fi = new FileInfo(coverPath);
                    if (fi.Length > 0 && fi.Length <= 5 * 1024 * 1024)
                        _webCoverBytes = File.ReadAllBytes(coverPath);
                }
                catch { }
            }

            return _webCoverBytes;
        }
    }

    private void HandleWebRemoteCommand(string cmd, string? val)
    {
        switch (cmd)
        {
            case "play_pause":
                _mpv.CyclePause();
                break;
            case "play":
                _mpv.Play();
                break;
            case "pause":
                _mpv.Pause();
                break;
            case "stop":
                StopPlayback();
                break;
            case "next":
                PlayNext();
                break;
            case "prev":
                PlayPrevious();
                break;
            case "seek":
                if (double.TryParse(val, NumberStyles.Number, CultureInfo.InvariantCulture, out double sVal))
                    _mpv.Seek(sVal);
                break;
            case "seek_rel":
                if (double.TryParse(val, NumberStyles.Number, CultureInfo.InvariantCulture, out double rVal))
                    _mpv.SeekRelative(rVal);
                break;
            case "skip_intro":
                SkipIntro();
                break;
            case "volume":
                if (int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out int vVal))
                    VolumeSlider.Value = Math.Clamp(vVal, 0, 200);
                break;
            case "mute":
                _mpv.CycleMute();
                break;
            case "speed":
                if (double.TryParse(val, NumberStyles.Number, CultureInfo.InvariantCulture, out double spdVal))
                    SetPlaybackSpeed(spdVal);
                break;
            case "fullscreen":
                ToggleFullscreen();
                break;
            case "pip":
                ToggleMiniPlayer();
                break;
            case "cycle_audio":
                _mpv.CycleAudio();
                RefreshAudioDrawerUI();
                break;
            case "cycle_sub":
                _mpv.CycleSubtitles();
                RefreshSubtitleDrawerUI();
                break;
            case "select_audio":
                if (int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out int audioId))
                {
                    _audioService.SetAudioTrack(audioId);
                    RefreshAudioDrawerUI();
                    ShowToast(audioId > 0 ? $"Audio Track #{audioId}" : "Audio: Muted");
                }
                break;
            case "select_sub":
                if (int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out int subId))
                {
                    _subtitleService.SetPrimarySubtitle(subId);
                    RefreshSubtitleDrawerUI();
                    ShowToast(subId > 0 ? $"Subtitle Track #{subId}" : "Subtitles: Off");
                }
                break;
            case "play_index":
                if (int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out int pIdx)
                    && pIdx >= 0 && pIdx < _playlistService.Items.Count)
                {
                    _playlistService.CurrentIndex = pIdx;
                    OpenFile(_playlistService.Items[pIdx].FilePathOrUrl);
                }
                break;
            case "shuffle":
                _playlistService.IsShuffle = !_playlistService.IsShuffle;
                _configService.Config.Shuffle = _playlistService.IsShuffle;
                _configService.SaveDebounced();
                UpdateShuffleUi();
                ShowToast($"Shuffle: {(_playlistService.IsShuffle ? "On" : "Off")}");
                break;
            case "repeat":
                _playlistService.RepeatMode = _playlistService.RepeatMode switch
                {
                    PlaylistRepeatMode.Off => PlaylistRepeatMode.All,
                    PlaylistRepeatMode.All => PlaylistRepeatMode.One,
                    _ => PlaylistRepeatMode.Off
                };
                _configService.Config.RepeatMode = _playlistService.RepeatMode.ToString();
                _configService.SaveDebounced();
                UpdateRepeatUi();
                ShowToast($"Repeat: {_playlistService.RepeatMode}");
                break;
            case "screenshot":
                TakeScreenshot();
                break;
            case "sub_delay":
                if (string.Equals(val, "0", StringComparison.OrdinalIgnoreCase) || string.Equals(val, "reset", StringComparison.OrdinalIgnoreCase))
                    _subtitleService.ResetDelay();
                else if (double.TryParse(val, NumberStyles.Number, CultureInfo.InvariantCulture, out double subDelta))
                    _subtitleService.AdjustDelay(subDelta);
                UpdateSubDelayLabel();
                ShowToast($"Sub Delay: {_subtitleService.DelaySeconds:+0.00;-0.00;0.00}s");
                break;
            case "audio_delay":
                if (string.Equals(val, "0", StringComparison.OrdinalIgnoreCase) || string.Equals(val, "reset", StringComparison.OrdinalIgnoreCase))
                    _audioService.ResetDelay();
                else if (double.TryParse(val, NumberStyles.Number, CultureInfo.InvariantCulture, out double audioDelta))
                    _audioService.AdjustDelay(audioDelta);
                UpdateAudioDelayLabel();
                ShowToast($"Audio Delay: {_audioService.DelaySeconds * 1000:+0;-0;0} ms");
                break;
            case "frame_step":
                if (string.Equals(val, "-1", StringComparison.OrdinalIgnoreCase) || string.Equals(val, "back", StringComparison.OrdinalIgnoreCase))
                    FrameBackStep();
                else
                    FrameForwardStep();
                break;
            case "ab_loop":
                if (string.Equals(val, "clear", StringComparison.OrdinalIgnoreCase))
                {
                    if (_abLoopState != 0)
                    {
                        _abLoopState = 2; // ToggleAbLoop clears when state == 2
                        ToggleAbLoop();
                    }
                }
                else
                {
                    ToggleAbLoop();
                }
                break;
            case "bookmark":
                AddCurrentTimeBookmark();
                break;
            case "aspect":
                string ratio = _videoFxService.CycleAspectRatio();
                ShowToast($"Aspect Ratio: {ratio}");
                break;
        }
    }

}
