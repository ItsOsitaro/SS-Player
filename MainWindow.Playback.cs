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
    private void WireTransportControlEvents()
    {
        // Transport controls (Prev / PlayPause / Next)
        PrevButton.Click += (s, e) => PlayPrevious();
        PlayPauseButton.Click += (s, e) => _mpv.CyclePause();
        NextButton.Click += (s, e) => PlayNext();

        // Seek Slider & Total Time Click (handledEventsToo=true so thumb drag never fights mpv updates)
        SeekSlider.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((s, e) => _isSeeking = true), true);
        SeekSlider.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((s, e) =>
        {
            if (_isSeeking)
            {
                _mpv.Seek(SeekSlider.Value);
                _isSeeking = false;
            }
        }), true);
        SeekSlider.PointerCaptureLost += (s, e) =>
        {
            if (_isSeeking)
            {
                _mpv.Seek(SeekSlider.Value);
                _isSeeking = false;
            }
        };

        // Mouse Wheel Seek on Seekbar
        SeekSlider.PointerWheelChanged += (s, e) =>
        {
            var props = e.GetCurrentPoint(SeekSlider).Properties;
            int delta = props.MouseWheelDelta;
            if (delta > 0)
            {
                _mpv.SeekRelative(5);
                _mpv.ShowOsd("+5s");
            }
            else if (delta < 0)
            {
                _mpv.SeekRelative(-5);
                _mpv.ShowOsd("-5s");
            }
            e.Handled = true;
        };

        // Hover Preview on Seekbar
        SeekSlider.PointerMoved += (s, e) =>
        {
            if (_currentDur <= 0 || string.IsNullOrEmpty(_currentLoadedPath)) return;
            var pt = e.GetCurrentPoint(SeekSlider);
            double w = SeekSlider.ActualWidth;
            if (w <= 0) return;

            double ratio = Math.Clamp(pt.Position.X / w, 0.0, 1.0);
            double hoverSec = ratio * _currentDur;

            var transform = SeekSlider.TransformToVisual(null);
            var winPt = transform.TransformPoint(pt.Position);
            double scale = DpiHelper.GetDpiScaleForHwnd(_mainHwnd);
            if (scale <= 0) scale = 1.0;

            Win32.POINT clientPt = new Win32.POINT
            {
                X = (int)Math.Round(winPt.X * scale),
                Y = (int)Math.Round(winPt.Y * scale)
            };
            Win32.ClientToScreen(_mainHwnd, ref clientPt);

            HandleSeekbarHover(hoverSec, clientPt.X, clientPt.Y);
        };
        SeekSlider.PointerExited += (s, e) => HandleSeekbarHoverEnd();

        TotalTimeText.PointerPressed += (s, e) => ToggleRemainingTime();

        // Mute & Volume Flyout
        VolumeFlyoutMuteButton.Click += (s, e) =>
        {
            _mpv.CycleMute();
            UpdateMuteGlyphs();
        };
        MuteButton.RightTapped += (s, e) =>
        {
            _mpv.CycleMute();
            UpdateMuteGlyphs();
            e.Handled = true;
        };

        VolumeSlider.ValueChanged += (s, e) =>
        {
            int vol = (int)e.NewValue;
            _mpv.SetProperty("volume", vol.ToString());
            VolumeLabelText.Text = $"{vol}%";
            _hudWindow?.UpdateVolume(vol);

            if (!_isApplyingConfig)
            {
                _configService.Config.Volume = vol;
                _configService.SaveDebounced();
            }

            UpdateVolumeBadgeColors(vol);
            UpdateMuteGlyphs();
        };

        // Fullscreen & Mini-Player bottom buttons
        FullscreenButton.Click += (s, e) => ToggleFullscreen();

        // Playback Speed & Sleep Timer SubMenus inside MoreToolsFlyout (...)
        foreach (var item in SpeedMenuSubItem.Items.OfType<MenuFlyoutItem>())
        {
            item.Click += (s, e) =>
            {
                if (item.Tag is string spd && double.TryParse(spd, NumberStyles.Number, CultureInfo.InvariantCulture, out double val))
                {
                    SetPlaybackSpeed(val);
                }
            };
        }

        foreach (var item in SleepTimerSubItem.Items.OfType<MenuFlyoutItem>())
        {
            item.Click += (s, e) =>
            {
                if (item.Tag is string mode)
                {
                    SetSleepTimer(mode);
                }
            };
        }

        SleepActionCloseAppToggle.Click += (s, e) =>
        {
            SleepActionCloseAppToggle.IsChecked = true;
            SleepActionSleepPcToggle.IsChecked = false;
            _sleepActionIsSuspend = false;
            ShowToast("Sleep Action: Close SS Player");
        };

        SleepActionSleepPcToggle.Click += (s, e) =>
        {
            SleepActionSleepPcToggle.IsChecked = true;
            SleepActionCloseAppToggle.IsChecked = false;
            _sleepActionIsSuspend = true;
            ShowToast("Sleep Action: Sleep PC (Suspend)");
        };

        // More (...) Flyout Menu Actions
        MoreOpenFileItem.Click += (s, e) => PickAndOpenMultipleFiles();
        MoreOpenUrlItem.Click += (s, e) => ShowStreamUrlDialog();
        MoreStopItem.Click += (s, e) => StopPlayback();

        MoreSubtitlesItem.Click += (s, e) => ToggleDrawerTab(1);
        MoreAudioItem.Click += (s, e) => ToggleDrawerTab(2);
        MoreVideoFxItem.Click += (s, e) => ToggleDrawerTab(3);
        MorePlaylistDrawerItem.Click += (s, e) => ToggleDrawerTab(0);
        MoreBookmarksDrawerItem.Click += (s, e) => ToggleDrawerTab(4);
        MoreStatsItem.Click += (s, e) => ToggleDrawerTab(5);
        MoreHistoryItem.Click += (s, e) => ToggleDrawerTab(6);

        MoreSkipIntroItem.Click += (s, e) => SkipIntro();
        MoreFramePrevItem.Click += (s, e) => FrameBackStep();
        MoreFrameNextItem.Click += (s, e) => FrameForwardStep();
        MoreAbLoopItem.Click += (s, e) => ToggleAbLoop();
        MoreBookmarkItem.Click += (s, e) => AddCurrentTimeBookmark();
        MoreScreenshotItem.Click += (s, e) => TakeScreenshot();
        MoreThumbSheetItem.Click += (s, e) => SaveThumbnailSheet();
        MoreAutoFitItem.Click += (s, e) => AutoFitWindow();
        MoreRecordStreamItem.Click += (s, e) => ToggleStreamRecord();

        MoreCommandPaletteItem.Click += (s, e) => ShowCommandPaletteDialog();
        MoreWatchTogetherItem.Click += (s, e) => ShowWatchTogetherDialog();
        MoreCompareItem.Click += (s, e) => ToggleCompareVideoFile();
        MoreKeybindingsItem.Click += (s, e) => ShowKeybindingsDialog();
        MorePinTopItem.Click += (s, e) => ToggleAlwaysOnTop();
        MoreIncognitoItem.Click += (s, e) => ToggleIncognitoMode();
        MoreKidLockItem.Click += (s, e) => ToggleKidLock();
        MoreSettingsItem.Click += (s, e) => NavigateToShellPage("Settings");
    }

    private void UpdateMuteGlyphs()
    {
        bool muted = string.Equals(_mpv.GetProperty("mute"), "yes", StringComparison.OrdinalIgnoreCase);
        int vol = (int)VolumeSlider.Value;
        string glyph = (muted || vol <= 0) ? "\uE74F"
            : vol < 35 ? "\uE993"
            : vol < 70 ? "\uE994"
            : "\uE767";
        MuteIcon.Glyph = glyph;
        VolumeFlyoutMuteIcon.Glyph = glyph;
    }

    private void SetPlaybackSpeed(double speed, bool notify = true)
    {
        _currentSpeed = Math.Clamp(speed, 0.25, 4.0);
        string spdStr = _currentSpeed.ToString("F2", CultureInfo.InvariantCulture);
        _mpv.SetProperty("speed", spdStr);
        _hudWindow?.UpdateSpeed($"{_currentSpeed:0.##}");
        if (!_isApplyingConfig)
        {
            _configService.Config.Speed = _currentSpeed;
            _configService.SaveDebounced();
        }
        if (notify)
        {
            ShowToast($"Speed: {_currentSpeed:0.##}×");
        }
    }

    private void AdjustPlaybackSpeed(double delta)
    {
        SetPlaybackSpeed(Math.Round(_currentSpeed + delta, 2));
    }

    private void ToggleAbLoop()
    {
        if (!_mpv.IsReady) return;

        string? timeProp = _mpv.GetProperty("time-pos");
        double.TryParse(timeProp, NumberStyles.Number, CultureInfo.InvariantCulture, out double pos);

        if (_abLoopState == 0)
        {
            // Set Loop A
            _abLoopPosA = pos;
            _mpv.SetProperty("ab-loop-a", pos.ToString("F3", CultureInfo.InvariantCulture));
            _abLoopState = 1;
            AbLoopStatusText.Text = $"Point A: {FormatTime(pos)} (Press 'L' again for Point B)";
            ShowToast($"A-B Loop: Point A set ({FormatTime(pos)})");
        }
        else if (_abLoopState == 1)
        {
            // Set Loop B
            _abLoopPosB = pos;
            _mpv.SetProperty("ab-loop-b", pos.ToString("F3", CultureInfo.InvariantCulture));
            _abLoopState = 2;
            AbLoopStatusText.Text = $"Active Loop: {FormatTime(_abLoopPosA)} - {FormatTime(_abLoopPosB)}";
            ShowToast($"A-B Loop active: {FormatTime(_abLoopPosA)} → {FormatTime(pos)}");
        }
        else
        {
            // Clear Loop
            _mpv.SetProperty("ab-loop-a", "no");
            _mpv.SetProperty("ab-loop-b", "no");
            _abLoopState = 0;
            _abLoopPosB = 0.0;
            AbLoopStatusText.Text = "A-B Loop: Press 'L' to set points A and B";
            ShowToast("A-B Loop cleared");
        }
    }

    private void UpdateVolumeBadgeColors(int vol)
    {
        if (vol > 100)
        {
            VolumeBadgeBorder.Background = GetThemeBrush("AnitaleWarningSoftBrush");
            VolumeLabelText.Foreground = GetThemeBrush("AnitaleWarningBrush");
        }
        else
        {
            VolumeBadgeBorder.Background = new SolidColorBrush(Colors.Transparent);
            VolumeLabelText.Foreground = GetThemeBrush("AnitaleTextPrimaryBrush");
        }
    }

    private void RefreshAbLoopVisual()
    {
        // Loop indicator lives in drawer AbLoopStatusText and MoreAbLoopItem
    }

    private void TakeScreenshot()
    {
        if (!_mpv.IsReady || string.IsNullOrWhiteSpace(_currentLoadedPath))
        {
            ShowToast("No media active for screenshot", InfoBarSeverity.Warning);
            return;
        }

        try
        {
            string picsDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "SS Player");
            if (!Directory.Exists(picsDir))
            {
                Directory.CreateDirectory(picsDir);
            }

            string timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff");
            string fileName = $"SSPlayer_{timestamp}.png";
            string fullPath = Path.Combine(picsDir, fileName);

            string flag = _configService.Config.CleanScreenshot ? "video" : "subtitles";
            int rc = _mpv.TakeScreenshot(fullPath, flag);
            if (rc >= 0)
            {
                ShowToast($"Screenshot saved: {fileName}");
            }
            else
            {
                ShowToast("Failed to take screenshot", InfoBarSeverity.Error);
            }
        }
        catch (Exception ex)
        {
            ShowToast($"Screenshot error: {ex.Message}", InfoBarSeverity.Error);
        }
    }

    private void FrameForwardStep()
    {
        if (!_mpv.IsReady) return;
        _mpv.FrameStep();
        ShowToast("Frame Step (+1)");
    }

    private void FrameBackStep()
    {
        if (!_mpv.IsReady) return;
        _mpv.FrameBackStep();
        ShowToast("Frame Step (-1)");
    }

    // ──────────────────────────────────────────────────────────────────
    // Event-Driven libmpv Handlers & Bookmark Autosave
    // ──────────────────────────────────────────────────────────────────

    private void OnMpvPositionChanged(double pos)
    {
        if (_isClosing) return;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_isClosing || !RootGrid.IsLoaded || !double.IsFinite(pos)) return;
            _currentPos = pos;
            if (string.IsNullOrEmpty(_currentLoadedPath)) return;

            UpdateElapsedTimeText(pos);
            if (!_isSeeking)
            {
                _isSeeking = true;
                SeekSlider.Value = Math.Clamp(pos, 0, Math.Max(SeekSlider.Maximum, pos));
                _isSeeking = false;
            }

            UpdateDurationDisplay();
            UpdateBufferProgress();
            UpdateLyricsForPosition(pos);
            if (HomeDashboardGrid.Visibility != Visibility.Visible)
            {
                UpdateUpNextOverlay(pos, _currentDur);
            }

            if (_isPlayingHighlightReel && !string.IsNullOrEmpty(_activeHighlightId))
            {
                var currentClip = _highlightService.LoadAll().FirstOrDefault(h => h.Id == _activeHighlightId);
                if (currentClip != null && pos >= currentClip.EndSeconds)
                {
                    var nextClip = _highlightService.FindNextClip(_activeHighlightId);
                    if (nextClip != null)
                        PlayHighlightClip(nextClip);
                    else
                        _isPlayingHighlightReel = false;
                }
            }

            _taskbarProgress?.UpdateProgress(pos, _currentDur, _currentPaused);
            _vm.SyncPlaybackState(pos, _currentDur, VolumeSlider.Value, !_currentPaused, _currentLoadedPath, _currentSpeed);

            if (_layoutController.IsFullscreen && _hudWindow != null)
            {
                _hudWindow.UpdatePlayback(_currentPaused, pos, _currentDur);
            }
        });
    }

    private void OnMpvDurationChanged(double dur)
    {
        if (_isClosing) return;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_isClosing || !RootGrid.IsLoaded || !double.IsFinite(dur) || dur < 0) return;
            _currentDur = dur;
            if (string.IsNullOrEmpty(_currentLoadedPath)) return;

            SeekSlider.Maximum = dur;
            BufferProgressBar.Maximum = Math.Max(1.0, dur);
            UpdateDurationDisplay();
            if (HomeDashboardGrid.Visibility != Visibility.Visible)
            {
                RenderChapterMarks();
            }
            UpdateBufferProgress();
            _taskbarProgress?.UpdateProgress(_currentPos, dur, _currentPaused);
            _vm.SyncPlaybackState(_currentPos, dur, VolumeSlider.Value, !_currentPaused, _currentLoadedPath, _currentSpeed);

            if (_layoutController.IsFullscreen && _hudWindow != null)
            {
                _hudWindow.UpdatePlayback(_currentPaused, _currentPos, dur);
            }
        });
    }

    private void OnMpvPauseChanged(bool isPaused)
    {
        if (_isClosing) return;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_isClosing || !RootGrid.IsLoaded) return;
            _currentPaused = isPaused;
            PlayPauseIcon.Glyph = isPaused ? "\uE768" : "\uE769";
            _smtcService?.UpdatePlaybackStatus(!isPaused);
            _miniPlayerOverlayWindow?.UpdatePlayback(isPaused);
            _taskbarProgress?.UpdateProgress(_currentPos, _currentDur, isPaused);
            if (!_isIncognito)
            {
                _discordRpcService.UpdatePresence(Path.GetFileName(_currentLoadedPath), _currentPos, _currentDur, isPaused);
            }
            _ = _webhookService.SendEventAsync(isPaused ? "pause" : "play", Path.GetFileName(_currentLoadedPath), _layoutController.IsFullscreen, isPaused);
            _ = _watchTogetherService.BroadcastAsync(isPaused ? "PAUSE" : "PLAY", _currentPos, Path.GetFileName(_currentLoadedPath));
            _vm.SyncPlaybackState(_currentPos, _currentDur, VolumeSlider.Value, !isPaused, _currentLoadedPath, _currentSpeed);

            if (_layoutController.IsFullscreen && _hudWindow != null)
            {
                _hudWindow.UpdatePlayback(isPaused, _currentPos, _currentDur);
            }
        });
    }

    private void OnCacheDurationChanged(double cacheDur)
    {
        if (_isClosing) return;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_isClosing || !RootGrid.IsLoaded || !double.IsFinite(cacheDur)) return;
            _lastCacheDuration = cacheDur;
            UpdateBufferProgress();
        });
    }

    private void UpdateBufferProgress()
    {
        if (_isClosing || !RootGrid.IsLoaded) return;

        if (_currentDur > 0 && double.IsFinite(_currentDur) && double.IsFinite(_currentPos) && double.IsFinite(_lastCacheDuration))
        {
            double bufferedEnd = Math.Clamp(_currentPos + Math.Max(0, _lastCacheDuration), 0, _currentDur);
            BufferProgressBar.Maximum = _currentDur;
            BufferProgressBar.Value = bufferedEnd;
            _hudWindow?.UpdateBuffer(_currentPos, _lastCacheDuration, _currentDur);
        }

        bool isStream = !string.IsNullOrEmpty(_currentLoadedPath) &&
            (_currentLoadedPath.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
             _currentLoadedPath.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
             _currentLoadedPath.StartsWith("rtmp://", StringComparison.OrdinalIgnoreCase) ||
             _currentLoadedPath.StartsWith("rtsp://", StringComparison.OrdinalIgnoreCase) ||
             _currentLoadedPath.StartsWith("udp://", StringComparison.OrdinalIgnoreCase) ||
             _currentLoadedPath.StartsWith("mms://", StringComparison.OrdinalIgnoreCase) ||
             _currentLoadedPath.StartsWith("mmsh://", StringComparison.OrdinalIgnoreCase) ||
             _currentLoadedPath.StartsWith("ytdl://", StringComparison.OrdinalIgnoreCase));

        if (isStream && _lastCacheDuration > 0)
        {
            StreamBufferBadge.Visibility = Visibility.Visible;
            double rawRate = _mpv.GetCacheSpeed();
            string speedText = ThumbnailService.FormatNetworkSpeed(rawRate);
            StreamBufferText.Text = $"{ThumbnailService.FormatBufferDuration(_lastCacheDuration)} • {speedText}";
        }
        else
        {
            StreamBufferBadge.Visibility = Visibility.Collapsed;
        }
    }

    private void OnMpvEofReached()
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_sleepAtEof)
            {
                _sleepAtEof = false;
                ExecuteSleepAction();
                return;
            }

            PlayNext();
        });
    }

    private void OnMpvFileLoaded()
    {
        if (_isClosing) return;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_isClosing || !RootGrid.IsLoaded) return;
            UpdateAudioModePanel(_currentLoadedPath);
            UpdateBottomNowPlayingBar(_currentLoadedPath);
            if (HomeDashboardGrid.Visibility != Visibility.Visible)
            {
                if (!_isAudioOnlyMedia && _videoHwnd != IntPtr.Zero)
                {
                    ShowVideoHost();
                    Win32.AttachVideoMouseHook(_videoHwnd, OnVideoMouseMessage, OnVideoFilesDropped);
                }
                RenderChapterMarks();
                ApplyFolderProfileAndAutoRules(_currentLoadedPath);
            }
        });
    }

    private void OnMpvVideoReconfig()
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_videoHwnd != IntPtr.Zero && HomeDashboardGrid.Visibility != Visibility.Visible)
            {
                Win32.AttachVideoMouseHook(_videoHwnd, OnVideoMouseMessage, OnVideoFilesDropped);
            }
        });
    }

    private void OnMpvTrackListChanged()
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (PlaylistColumn.Width.Value > 0)
            {
                if (_activeDrawerTab == 1) RefreshSubtitleDrawerUI();
                else if (_activeDrawerTab == 2) RefreshAudioDrawerUI();
                else if (_activeDrawerTab == 5) RefreshTechnicalStats();
            }
        });
    }

    private void OnMpvChapterListChanged()
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            RenderChapterMarks();
            if (PlaylistColumn.Width.Value > 0 && _activeDrawerTab == 5)
            {
                RefreshTechnicalStats();
            }
        });
    }

    public void OnTotalTimePointerPressed(object sender, PointerRoutedEventArgs e)
    {
        ToggleRemainingTime();
    }

    private void ToggleRemainingTime()
    {
        _showRemainingTime = !_showRemainingTime;
        UpdateDurationDisplay();
        _hudWindow?.SetShowRemainingTime(_showRemainingTime);
    }

    private void UpdateDurationDisplay()
    {
        if (_showRemainingTime && _currentDur > 0)
        {
            double rem = Math.Max(0, _currentDur - _currentPos);
            TotalTimeText.Text = "-" + FormatTime(rem);
            ToolTipService.SetToolTip(TotalTimeText, "Remaining time (Click to show total duration)");
        }
        else
        {
            TotalTimeText.Text = FormatTime(_currentDur);
            ToolTipService.SetToolTip(TotalTimeText, "Total duration (Click to show remaining time)");
        }
    }

    private void RenderChapterMarks()
    {
        if (ChapterMarksCanvas == null || _currentDur <= 0)
        {
            ChapterMarksCanvas?.Children.Clear();
            return;
        }

        ChapterMarksCanvas.Children.Clear();
        double width = ChapterMarksCanvas.ActualWidth;
        if (width <= 0) return;

        // 1. A-B Loop Range Highlight
        if (_abLoopState == 2 && _abLoopPosB > _abLoopPosA)
        {
            double xA = Math.Clamp(_abLoopPosA / _currentDur, 0, 1) * width;
            double xB = Math.Clamp(_abLoopPosB / _currentDur, 0, 1) * width;
            var abBand = new Microsoft.UI.Xaml.Shapes.Rectangle
            {
                Width = Math.Max(3, xB - xA),
                Height = 6,
                Fill = GetThemeBrush("AnitaleAccentTintBrush"),
                RadiusX = 2,
                RadiusY = 2
            };
            Canvas.SetLeft(abBand, xA);
            Canvas.SetTop(abBand, 3);
            ToolTipService.SetToolTip(abBand, $"A-B Loop: {FormatTime(_abLoopPosA)} → {FormatTime(_abLoopPosB)}");
            ChapterMarksCanvas.Children.Add(abBand);
        }

        // 2. SponsorBlock Segments (Amber overlay)
        foreach (var seg in _sponsorSegments)
        {
            double xS = Math.Clamp(seg.StartTime / _currentDur, 0, 1) * width;
            double xE = Math.Clamp(seg.EndTime / _currentDur, 0, 1) * width;
            var sbBand = new Microsoft.UI.Xaml.Shapes.Rectangle
            {
                Width = Math.Max(3, xE - xS),
                Height = 5,
                Fill = new SolidColorBrush(Windows.UI.Color.FromArgb(190, 245, 158, 11)),
                RadiusX = 2,
                RadiusY = 2
            };
            Canvas.SetLeft(sbBand, xS);
            Canvas.SetTop(sbBand, 4);
            ToolTipService.SetToolTip(sbBand, $"SponsorBlock ({seg.Category}): {FormatTime(seg.StartTime)} → {FormatTime(seg.EndTime)}");
            ChapterMarksCanvas.Children.Add(sbBand);
        }

        // 3. Custom Bookmarks (Gold markers)
        foreach (var bm in _bookmarkService.LoadCustomBookmarks(_currentLoadedPath))
        {
            if (bm.PositionSeconds <= 0 || bm.PositionSeconds >= _currentDur) continue;
            double bx = (bm.PositionSeconds / _currentDur) * width;
            var mark = new Microsoft.UI.Xaml.Shapes.Ellipse
            {
                Width = 6,
                Height = 6,
                Fill = new SolidColorBrush(Windows.UI.Color.FromArgb(240, 255, 215, 0))
            };
            Canvas.SetLeft(mark, Math.Max(0, bx - 3));
            Canvas.SetTop(mark, 3);
            ToolTipService.SetToolTip(mark, $"{bm.Note} ({bm.FormattedPosition})");
            ChapterMarksCanvas.Children.Add(mark);
        }

        // 4. Chapters (Crisp white ticks)
        var chapters = _mpv.GetChapters();
        foreach (var ch in chapters)
        {
            if (ch.TimeSeconds <= 0 || ch.TimeSeconds >= _currentDur) continue;
            double x = (ch.TimeSeconds / _currentDur) * width;

            var tick = new Microsoft.UI.Xaml.Shapes.Rectangle
            {
                Width = 2,
                Height = 8,
                Fill = GetThemeBrush("AnitaleTextSecondaryBrush"),
                RadiusX = 1,
                RadiusY = 1,
                VerticalAlignment = VerticalAlignment.Center
            };
            Canvas.SetLeft(tick, Math.Max(0, x - 1));
            Canvas.SetTop(tick, 2);
            ToolTipService.SetToolTip(tick, $"{ch.Title} ({FormatTime(ch.TimeSeconds)})");

            ChapterMarksCanvas.Children.Add(tick);
        }

        _hudWindow?.UpdateChapters(chapters, _currentDur);
    }

    private void PlaybackTimer_Tick(object? sender, object e)
    {
        if (!_mpv.IsReady || HomeDashboardGrid.Visibility == Visibility.Visible) return;

        _bookmarkTickCounter++;
        bool captureThumb = (_bookmarkTickCounter % 6 == 0); // Screenshot every 30s, not every 5s

        if (!_isIncognito)
        {
            // Periodic Bookmark Save (every 5s, thumbnail every 30s)
            SaveCurrentBookmark(captureThumb);

            // Update watch history progress without inflating PlaybackCount or rewriting JSON every 5s
            if (!string.IsNullOrEmpty(_currentLoadedPath) && _currentDur > 0)
            {
                _historyService.UpdateProgress(_currentLoadedPath, _currentPos, _currentDur, persistNow: captureThumb);
            }
        }

        // Update bitrate sparkline & stats if stats drawer is visible
        if (PlaylistColumn.Width.Value > 0 && _activeDrawerTab == 5)
        {
            RefreshTechnicalStats();
            UpdateBitrateSparkline();
        }
    }

    private void UpdateShuffleUi()
    {
        Brush brush = _playlistService.IsShuffle
            ? GetThemeBrush("AnitalePrimaryBrush")
            : GetThemeBrush("AnitaleTextPrimaryBrush");
        ShuffleIcon.Foreground = brush;
        DockShuffleIcon.Foreground = brush;
        string tip = $"Shuffle: {(_playlistService.IsShuffle ? "On" : "Off")}";
        ToolTipService.SetToolTip(PlaylistShuffleButton, tip);
        ToolTipService.SetToolTip(DockShuffleButton, tip);
    }

    private void UpdateRepeatUi()
    {
        string label = _playlistService.RepeatMode switch
        {
            PlaylistRepeatMode.All => "All",
            PlaylistRepeatMode.One => "One",
            _ => "Off"
        };
        Brush brush = _playlistService.RepeatMode != PlaylistRepeatMode.Off
            ? GetThemeBrush("AnitalePrimaryBrush")
            : GetThemeBrush("AnitaleTextPrimaryBrush");
        string glyph = _playlistService.RepeatMode == PlaylistRepeatMode.One ? "\uE8ED" : "\uE8EE";

        RepeatIcon.Foreground = brush;
        RepeatIcon.Glyph = glyph;
        DockRepeatIcon.Foreground = brush;
        DockRepeatIcon.Glyph = glyph;

        ToolTipService.SetToolTip(PlaylistRepeatButton, $"Repeat: {label}");
        ToolTipService.SetToolTip(DockRepeatButton, $"Repeat: {label}");
    }

    private void SaveCurrentBookmark(bool captureThumbnail = false)
    {
        if (_isIncognito || string.IsNullOrWhiteSpace(_currentLoadedPath)) return;

        string? timeProp = _mpv.GetProperty("time-pos");
        string? durProp = _mpv.GetProperty("duration");

        if (double.TryParse(timeProp, NumberStyles.Number, CultureInfo.InvariantCulture, out double pos) &&
            double.TryParse(durProp, NumberStyles.Number, CultureInfo.InvariantCulture, out double dur))
        {
            string title = TitleBarMediaTitle.Text;
            if (string.IsNullOrEmpty(title))
                title = Path.GetFileName(_currentLoadedPath);

            string currentPath = _currentLoadedPath;
            _bookmarkService.SaveBookmark(currentPath, title, pos, dur);

            if (captureThumbnail)
            {
                // Asynchronously capture/extract real scene thumbnail for Continue Watching
                Task.Run(async () =>
                {
                    string? thumb = await _thumbnailService.SaveContinueWatchingThumbnailAsync(
                        currentPath,
                        pos,
                        path => _mpv.TakeScreenshot(path, "video") == 0);

                    if (!string.IsNullOrEmpty(thumb))
                    {
                        _bookmarkService.UpdateThumbnailPath(currentPath, thumb);
                    }
                });
            }
        }
    }

    // ──────────────────────────────────────────────────────────────────
    // Home Dashboard: Continue Watching Strip
    // ──────────────────────────────────────────────────────────────────

    public void OpenFile(string path, double seekTo = 0, bool autoLoadFolder = false)
    {
        _currentLoadedPath = path;
        _bookmarkTickCounter = 0;
        _lastCacheDuration = 0;
        BufferProgressBar.Value = 0;
        StreamBufferBadge.Visibility = Visibility.Collapsed;

        bool isAudio = IsAudioExtension(path);
        _isAudioOnlyMedia = isAudio;

        // Video/stream hides Shell and shows Win32 video viewport; music keeps user in Win11 Library/Home with bottom bar playing
        if (!isAudio)
        {
            EnterMediaViewSurface(isAudio: false);
        }
        else
        {
            UpdateAudioModePanel(path);
            UpdateShellChromeForMode();
        }

        // Update TitleBar & Win11 Bottom Now-Playing Card
        string title = Path.GetFileName(path);
        if (string.IsNullOrWhiteSpace(title)) title = path;
        TitleBarMediaTitle.Text = title;
        Title = $"{title} — SS Player";
        UpdateBottomNowPlayingBar(path);

        // Auto-scan and queue sibling video files only when opening a single file directly
        if (autoLoadFolder && File.Exists(path))
        {
            _playlistService.AutoLoadFolderSiblings(path);
            UpdatePlaylistView();
        }

        // Detect anime episode filler classification (Canon / Filler / Mixed / Recap) via Anitale API
        _ = UpdateAnimeFillerStatusAsync(path);

        // Update SMTC metadata & playback status
        _smtcService?.UpdateMetadata(title);
        _smtcService?.UpdatePlaybackStatus(true);

        // Load media in libmpv
        if (seekTo <= 0)
        {
            var saved = _bookmarkService.LoadBookmarks()
                .FirstOrDefault(b => string.Equals(b.FilePathOrUrl, path, StringComparison.OrdinalIgnoreCase));
            if (saved != null && saved.PositionSeconds > 10 &&
                (saved.DurationSeconds <= 0 || saved.PositionSeconds < saved.DurationSeconds - 10))
            {
                if (string.Equals(_configService.Config.ResumeBehavior, "AutoResume", StringComparison.OrdinalIgnoreCase))
                {
                    seekTo = saved.PositionSeconds;
                }
                else if (string.Equals(_configService.Config.ResumeBehavior, "Ask", StringComparison.OrdinalIgnoreCase))
                {
                    ShowToast($"Saved bookmark at {saved.ResumeFormatted} (Open Home/Bookmarks to resume)");
                }
            }
        }

        _mpv.LoadFile(path);
        if (seekTo > 0)
        {
            _mpv.Seek(seekTo);
        }

        if (!isAudio)
        {
            // Immediately re-sync video host positioning & Z-order
            ShowVideoHost();

            // Immediate follow-up guard: re-position after layout pass settles
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal, () =>
            {
                if (HomeDashboardGrid.Visibility != Visibility.Visible)
                {
                    ShowVideoHost();
                }
            });

            // 50ms next-frame follow-up guard: ensures DesktopWindowXamlSource never steals Z-order back
            var postLoadTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
            postLoadTimer.Tick += (s, e) =>
            {
                postLoadTimer.Stop();
                if (HomeDashboardGrid.Visibility != Visibility.Visible && !_isAudioOnlyMedia)
                {
                    ShowVideoHost();
                    Win32.AttachVideoMouseHook(_videoHwnd, OnVideoMouseMessage, OnVideoFilesDropped);
                }
            };
            postLoadTimer.Start();
        }

        // Reset A-B Loop
        _abLoopState = 0;
        _abLoopPosB = 0.0;
        AbLoopStatusText.Text = "A-B Loop: Press 'L' to set points A and B";

        // Auto-discover and load matching subtitle files (same dir or Subs/ / Subtitles/)
        if (File.Exists(path))
        {
            _subtitleService.AutoLoadDiscoveredSubtitles(path);
        }

        // Apply GPU shader preset
        _shaderService.ApplyPreset(_configService.Config.ActiveShaderPreset);

        // Fetch YouTube SponsorBlock segments in the background if applicable
        _sponsorBlockCts?.Cancel();
        _sponsorSegments = Array.Empty<SponsorSegment>();
        string? ytId = SkipIntroService.TryExtractYouTubeVideoId(path);
        if (!string.IsNullOrEmpty(ytId))
        {
            _sponsorBlockCts = new CancellationTokenSource();
            var sbCt = _sponsorBlockCts.Token;
            Task.Run(async () =>
            {
                var segments = await _skipIntroService.FetchSponsorBlockSegmentsAsync(ytId, sbCt);
                if (!sbCt.IsCancellationRequested && segments.Count > 0)
                {
                    DispatcherQueue.TryEnqueue(() => _sponsorSegments = segments);
                }
            }, sbCt);
        }

        // Record in watch history & Discord RPC (skip in Incognito Mode)
        if (!_isIncognito)
        {
            _historyService.AddOrUpdate(path, seekTo, _currentDur, title);
            _discordRpcService.UpdatePresence(title, seekTo, _currentDur, false);
        }
        _ = _webhookService.SendEventAsync("play", title, _layoutController.IsFullscreen, false);
        _nextEpisodeWindow?.HideCard();

        // Refresh tracks and dynamic UI panels
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal, () =>
        {
            OnlineSubSearchBox.Text = OnlineSubtitleService.ParseSearchQuery(path).Title;
            OnlineSubResultsListView.ItemsSource = null;
            SubLineSearchBox.Text = string.Empty;
            SubLineResultsListView.ItemsSource = null;
            RefreshSubtitleDrawerUI();
            RefreshAudioDrawerUI();
            RefreshVideoFxUI();
            RefreshCustomBookmarksUI();
            RefreshTechnicalStats();
            RefreshHistoryUI();
        });

        ShowToast($"Playing: {title}");
    }

    private void PlayNext()
    {
        var next = _playlistService.GetNext();
        if (next != null)
        {
            OpenFile(next.FilePathOrUrl);
            UpdatePlaylistSelection();
        }
        else
        {
            StopPlayback();
        }
    }

    private void PlayPrevious()
    {
        var prev = _playlistService.GetPrevious();
        if (prev != null)
        {
            OpenFile(prev.FilePathOrUrl);
            UpdatePlaylistSelection();
        }
    }

    private void StopPlayback()
    {
        SaveCurrentBookmark(captureThumbnail: true);
        _historyService.Flush();
        if (_isRecordingStream)
        {
            _mpv.SetStreamRecord(null);
            _isRecordingStream = false;
            UpdateRecordStreamVisual();
        }
        _mpv.Stop();
        _sponsorBlockCts?.Cancel();
        _fillerLookupCts?.Cancel();
        UpdateAnimeFillerBadgeUi(null);
        _sponsorSegments = Array.Empty<SponsorSegment>();
        _nextEpisodeWindow?.HideCard();
        AudioModePanel.Visibility = Visibility.Collapsed;
        _isAudioOnlyMedia = false;
        _isPlayingHighlightReel = false;
        _taskbarProgress?.ClearProgress();
        _discordRpcService.ClearPresence();
        _ = _webhookService.SendEventAsync("stop", TitleBarMediaTitle.Text, false, true);
        _currentLoadedPath = string.Empty;
        _lastCacheDuration = 0;
        BufferProgressBar.Value = 0;
        StreamBufferBadge.Visibility = Visibility.Collapsed;
        _hudWindow?.UpdateBuffer(0, 0, 0);
        TitleBarMediaTitle.Text = string.Empty;
        Title = "SS Player";

        _smtcService?.ClearMetadata();

        if (_layoutController.IsFullscreen)
        {
            ToggleFullscreen();
        }

        Win32.ShowChildWindow(_videoHwnd, false);
        UpdateBottomNowPlayingBar(string.Empty);
        ShowShellContainer();
        RefreshHomeDashboard();
        RefreshActiveShellPage();
    }

    private async Task UpdateAnimeFillerStatusAsync(string mediaPath)
    {
        try
        {
            _fillerLookupCts?.Cancel();
            _fillerLookupCts?.Dispose();
        }
        catch
        {
            // Ignore disposal race during rapid track switching
        }

        var cts = new CancellationTokenSource();
        _fillerLookupCts = cts;
        CancellationToken ct = cts.Token;

        // Clear stale badge or show immediate cached hit before awaiting network
        var cached = _anitaleFillerService.TryGetCachedEpisodeFiller(mediaPath);
        UpdateAnimeFillerBadgeUi(cached);

        if (string.IsNullOrWhiteSpace(mediaPath) ||
            mediaPath.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            mediaPath.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        try
        {
            var resolved = await _anitaleFillerService.GetEpisodeFillerAsync(mediaPath, ct).ConfigureAwait(true);
            if (ct.IsCancellationRequested || !string.Equals(_currentLoadedPath, mediaPath, StringComparison.OrdinalIgnoreCase))
                return;

            UpdateAnimeFillerBadgeUi(resolved);
            UpdatePlaylistFillerBadgesFromCache();
        }
        catch (OperationCanceledException)
        {
            // Expected when user switches episodes quickly or stops playback
        }
        catch
        {
            // Offline/API failure must remain completely silent and non-disruptive
        }
    }

    private void UpdateAnimeFillerBadgeUi(AnimeEpisodeFillerInfo? info)
    {
        _currentEpisodeFiller = info != null && info.IsKnown ? info : null;

        if (_currentEpisodeFiller == null)
        {
            AnimeFillerBadge.Visibility = Visibility.Collapsed;
            AnimeFillerBadgeText.Text = string.Empty;
            ToolTipService.SetToolTip(AnimeFillerBadge, null);

            BottomAnimeFillerBadge.Visibility = Visibility.Collapsed;
            BottomAnimeFillerBadgeText.Text = string.Empty;
            ToolTipService.SetToolTip(BottomAnimeFillerBadge, null);
            return;
        }

        (string fgKey, string bgKey) = _currentEpisodeFiller.Kind switch
        {
            AnimeFillerKind.Canon => ("AnitaleCanonBrush", "AnitaleCanonSoftBrush"),
            AnimeFillerKind.Filler => ("AnitaleFillerBrush", "AnitaleFillerSoftBrush"),
            AnimeFillerKind.Mixed => ("AnitaleMixedBrush", "AnitaleMixedSoftBrush"),
            AnimeFillerKind.Recap => ("AnitaleRecapBrush", "AnitaleRecapSoftBrush"),
            _ => ("AnitaleTextSecondaryBrush", "AnitaleMutedSurfaceBrush")
        };

        Brush fgBrush = GetThemeBrush(fgKey);
        Brush bgBrush = GetThemeBrush(bgKey);
        Brush borderBrush = fgBrush is SolidColorBrush solidFg
            ? new SolidColorBrush(Windows.UI.Color.FromArgb(92, solidFg.Color.R, solidFg.Color.G, solidFg.Color.B))
            : GetThemeBrush("AnitaleBorderBrush");

        AnimeFillerBadge.Background = bgBrush;
        AnimeFillerBadge.BorderBrush = borderBrush;
        AnimeFillerBadgeDot.Fill = fgBrush;
        AnimeFillerBadgeText.Foreground = fgBrush;
        AnimeFillerBadgeText.Text = _currentEpisodeFiller.BadgeLabel;
        ToolTipService.SetToolTip(AnimeFillerBadge, _currentEpisodeFiller.TooltipText);
        AnimeFillerBadge.Visibility = Visibility.Visible;

        BottomAnimeFillerBadge.Background = bgBrush;
        BottomAnimeFillerBadge.BorderBrush = borderBrush;
        BottomAnimeFillerBadgeDot.Fill = fgBrush;
        BottomAnimeFillerBadgeText.Foreground = fgBrush;
        BottomAnimeFillerBadgeText.Text = _currentEpisodeFiller.BadgeLabel;
        ToolTipService.SetToolTip(BottomAnimeFillerBadge, _currentEpisodeFiller.TooltipText);
        BottomAnimeFillerBadge.Visibility = Visibility.Visible;
    }

    // ──────────────────────────────────────────────────────────────────
    // Playlist View Operations
    // ──────────────────────────────────────────────────────────────────

    private async void PickAndOpenFile()
    {
        var picker = new FileOpenPicker();
        InitializeWithWindow.Initialize(picker, _mainHwnd);
        picker.SuggestedStartLocation = PickerLocationId.VideosLibrary;
        picker.FileTypeFilter.Add(".mp4");
        picker.FileTypeFilter.Add(".mkv");
        picker.FileTypeFilter.Add(".avi");
        picker.FileTypeFilter.Add(".mov");
        picker.FileTypeFilter.Add(".wmv");
        picker.FileTypeFilter.Add(".flv");
        picker.FileTypeFilter.Add(".webm");
        picker.FileTypeFilter.Add(".ts");
        picker.FileTypeFilter.Add(".m2ts");
        picker.FileTypeFilter.Add(".mpg");
        picker.FileTypeFilter.Add(".mpeg");
        picker.FileTypeFilter.Add(".mp3");
        picker.FileTypeFilter.Add(".flac");
        picker.FileTypeFilter.Add(".opus");
        picker.FileTypeFilter.Add(".iso");
        picker.FileTypeFilter.Add(".ifo");
        picker.FileTypeFilter.Add(".mpls");
        picker.FileTypeFilter.Add("*");

        var file = await picker.PickSingleFileAsync();
        if (file != null)
        {
            var item = _playlistService.AddFile(file.Path);
            _playlistService.CurrentIndex = _playlistService.Items.IndexOf(item);
            UpdatePlaylistView();
            OpenFile(file.Path, autoLoadFolder: true);
        }
    }

    private async void PickAndOpenIptv()
    {
        var picker = new FileOpenPicker();
        InitializeWithWindow.Initialize(picker, _mainHwnd);
        picker.SuggestedStartLocation = PickerLocationId.VideosLibrary;
        picker.FileTypeFilter.Add(".m3u");
        picker.FileTypeFilter.Add(".m3u8");

        var file = await picker.PickSingleFileAsync();
        if (file != null)
        {
            int added = _playlistService.LoadM3u(file.Path);
            UpdatePlaylistView();
            ShowToast($"Loaded {added} IPTV channels");

            // Open playlist drawer so user can pick channel
            OpenDrawerTab(0);
        }
    }

    private async void ShowStreamUrlDialog()
    {
        UrlStreamDialog.XamlRoot = Content.XamlRoot;
        UrlStreamTextBox.Text = string.Empty;

        UpdateYtDlpButton.Click -= OnUpdateYtDlpClick;
        UpdateYtDlpButton.Click += OnUpdateYtDlpClick;

        var result = await ShowContentDialogSafeAsync(UrlStreamDialog);
        if (result == ContentDialogResult.Primary)
        {
            string url = UrlStreamTextBox.Text?.Trim() ?? string.Empty;
            if (!string.IsNullOrEmpty(url))
            {
                // Apply selected stream quality
                string quality = "bestvideo+bestaudio/best";
                if (StreamQualityComboBox.SelectedItem is ComboBoxItem cbi && cbi.Tag is string qTag)
                {
                    quality = qTag;
                }
                _mpv.SetProperty("ytdl-format", quality);
                _configService.Config.YtdlQuality = quality;
                _configService.SaveDebounced();

                if (PlaylistService.IsYtdlpPlaylistOrSearchUrl(url))
                {
                    string? ytdlp = ResolveYtDlpPath();
                    if (!string.IsNullOrEmpty(ytdlp))
                    {
                        ShowToast("Extracting YouTube playlist / search results...");
                        var entries = await _playlistService.FetchAndLoadYtdlpPlaylistAsync(url, ytdlp);
                        if (entries.Count > 0)
                        {
                            UpdatePlaylistView();
                            OpenDrawerTab(0);
                            OpenFile(entries[0].FilePathOrUrl);
                            ShowToast($"Loaded {entries.Count} items into playlist");
                            return;
                        }
                    }
                }

                var item = _playlistService.AddFile(url);
                _playlistService.CurrentIndex = _playlistService.Items.IndexOf(item);
                UpdatePlaylistView();
                OpenFile(url);
            }
        }
    }

    private void OnUpdateYtDlpClick(object sender, RoutedEventArgs e)
    {
        UpdateYtDlpAsync();
    }

    // ──────────────────────────────────────────────────────────────────
    // Always-On-Top, Mini-Player & Fullscreen Modes
    // ──────────────────────────────────────────────────────────────────

    private void SkipIntro()
    {
        if (!_mpv.IsReady) return;

        // 1. SponsorBlock match (YouTube)
        var sponsorSeg = SkipIntroService.FindSponsorBlockSkipTarget(_currentPos, _sponsorSegments);
        if (sponsorSeg != null)
        {
            _mpv.Seek(sponsorSeg.EndTime);
            _mpv.ShowOsd($"Skipped {sponsorSeg.Category} (SponsorBlock)");
            ShowToast($"Skipped {sponsorSeg.Category} → {FormatTime(sponsorSeg.EndTime)}");
            return;
        }

        // 2. Smart Chapter match (Intro / Opening / OP)
        double? chapterTarget = SkipIntroService.FindChapterSkipTarget(_currentPos, _mpv.GetChapters());
        if (chapterTarget.HasValue)
        {
            _mpv.Seek(chapterTarget.Value);
            _mpv.ShowOsd($"Skipped Intro Chapter → {FormatTime(chapterTarget.Value)}");
            ShowToast($"Skipped Intro Chapter → {FormatTime(chapterTarget.Value)}");
            return;
        }

        // 3. Fallback fixed jump (+85s configurable)
        int seconds = _configService.Config.SkipIntroSeconds;
        if (seconds <= 0) seconds = 85;
        _mpv.SeekRelative(seconds);
        _mpv.ShowOsd($"Skip Intro: +{seconds}s");
        ShowToast($"Skipped Intro (+{seconds}s)");
    }

    private async void UpdateYtDlpAsync()
    {
        ShowToast("Checking for yt-dlp update...", InfoBarSeverity.Informational);

        string? ytDlpPath = ResolveYtDlpPath();
        if (string.IsNullOrEmpty(ytDlpPath))
        {
            ShowToast("yt-dlp.exe not found in app directory or PATH", InfoBarSeverity.Warning);
            return;
        }

        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = ytDlpPath,
                Arguments = "-U",
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using var proc = System.Diagnostics.Process.Start(psi);
            if (proc != null)
            {
                string output = await proc.StandardOutput.ReadToEndAsync();
                string error = await proc.StandardError.ReadToEndAsync();
                await proc.WaitForExitAsync();

                string msg = !string.IsNullOrWhiteSpace(output) ? output.Trim() : error.Trim();
                if (msg.Length > 100) msg = msg.Substring(0, 100) + "...";
                ShowToast(string.IsNullOrEmpty(msg) ? "yt-dlp updated successfully" : msg);
            }
        }
        catch (Exception ex)
        {
            ShowToast($"Failed to update yt-dlp: {ex.Message}", InfoBarSeverity.Error);
        }
    }

    private static string? ResolveYtDlpPath()
    {
        string local = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "yt-dlp.exe");
        if (File.Exists(local)) return local;

        string? pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrEmpty(pathEnv))
        {
            foreach (var dir in pathEnv.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                try
                {
                    string candidate = Path.Combine(dir.Trim('"', ' '), "yt-dlp.exe");
                    if (File.Exists(candidate)) return candidate;
                }
                catch { }
            }
        }
        return null;
    }
}
