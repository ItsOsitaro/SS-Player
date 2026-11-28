using System.Globalization;
using System.IO;
using System.Text.Json;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SSPlayer.Helpers;
using SSPlayer.Models;
using SSPlayer.Mpv;
using SSPlayer.Services;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Pickers;
using WinRT.Interop;
using Win32 = SSPlayer.Helpers.Win32Interop;

namespace SSPlayer;

public sealed partial class MainWindow : Window
{
    private void WireExtendedEvents()
    {
        // Hold Left-Button >420ms -> temporary 2x playback speed
        _holdSpeedTimer.Tick += (s, e) =>
        {
            _holdSpeedTimer.Stop();
            if (!_isHolding2xSpeed && !_isKidLocked && _mpv.IsReady && HomeDashboardGrid.Visibility != Visibility.Visible)
            {
                _savedSpeedBeforeHold = _currentSpeed;
                _isHolding2xSpeed = true;
                SetPlaybackSpeed(2.0, notify: false);
                _mpv.ShowOsd("2.0× (Hold Speed)");
            }
        };

        // Dock extras & dynamic Chapters submenu inside More (...) flyout
        ElapsedTimeText.PointerPressed += (s, e) => ToggleSmpteTimecode();
        MoreToolsFlyout.Opening += (s, e) => PopulateChaptersMenu();

        // Playlist groups, shares & virtual highlights
        PlaylistGroupComboBox.SelectionChanged += (s, e) =>
        {
            if (PlaylistGroupComboBox.SelectedItem is ComboBoxItem cbi && cbi.Tag is string grp)
            {
                _playlistGroupFilter = grp;
                FilterPlaylist(PlaylistSearchBox.Text ?? string.Empty);
            }
        };
        PlaylistSharesButton.Click += (s, e) => ShowNetworkSharesDialog();
        AddAbHighlightButton.Click += (s, e) => AddCurrentAbToHighlights();
        PlayHighlightsButton.Click += (s, e) => StartHighlightReelPlayback();
        HighlightsListView.ItemClick += (s, e) =>
        {
            if (e.ClickedItem is HighlightReelItem clip)
            {
                PlayHighlightClip(clip);
            }
        };

        // Subtitle advanced controls
        AssOverrideComboBox.SelectionChanged += (s, e) =>
        {
            if (_isApplyingConfig || _isUpdatingSubUi) return;
            if (AssOverrideComboBox.SelectedItem is ComboBoxItem cbi && cbi.Tag is string mode)
            {
                _subtitleService.SetAssOverrideMode(mode);
                _configService.Config.AssOverrideMode = mode;
                _configService.SaveDebounced();
                ShowToast($"ASS Override: {mode}");
            }
        };

        SecondarySubSizeSlider.ValueChanged += (s, e) =>
        {
            if (_isApplyingConfig || _isUpdatingSubUi) return;
            SecondarySubScaleLabel.Text = $"{e.NewValue:0.00}×";
            _configService.Config.SecondarySubtitleSize = e.NewValue;
            _configService.SaveDebounced();
            _subtitleService.SetSecondaryStyle(e.NewValue, _configService.Config.SecondarySubtitleColor);
        };

        SecondarySubColorComboBox.SelectionChanged += (s, e) =>
        {
            if (_isApplyingConfig || _isUpdatingSubUi) return;
            if (SecondarySubColorComboBox.SelectedItem is ComboBoxItem cbi && cbi.Tag is string colorHex)
            {
                _configService.Config.SecondarySubtitleColor = colorHex;
                _configService.SaveDebounced();
                _subtitleService.SetSecondaryStyle(_configService.Config.SecondarySubtitleSize, colorHex);
                ShowToast($"Secondary Sub Color updated");
            }
        };

        Convert25To23976Button.Click += (s, e) => ResyncActiveSubtitle(23.976 / 25.0, "25 → 23.976 fps");
        Convert23976To25Button.Click += (s, e) => ResyncActiveSubtitle(25.0 / 23.976, "23.976 → 25 fps");
        TranslateSrtButton.Click += (s, e) => TranslateActiveSubtitleAsync();
        GenerateWhisperSubButton.Click += (s, e) => GenerateWhisperSubtitleAsync();

        // Audio extras
        CrossfeedToggle.Toggled += (s, e) =>
        {
            if (_isApplyingConfig || _isUpdatingAudioUi) return;
            _audioService.SetCrossfeed(CrossfeedToggle.IsOn);
            _configService.Config.CrossfeedEnabled = CrossfeedToggle.IsOn;
            _configService.SaveDebounced();
            ShowToast($"Headphone Crossfeed: {(CrossfeedToggle.IsOn ? "Enabled (bs2b)" : "Off")}");
        };

        GaplessAudioToggle.Toggled += (s, e) =>
        {
            if (_isApplyingConfig || _isUpdatingAudioUi) return;
            _audioService.SetGaplessAudio(GaplessAudioToggle.IsOn);
            _configService.Config.GaplessAudio = GaplessAudioToggle.IsOn;
            _configService.SaveDebounced();
            ShowToast($"Gapless Audio: {(GaplessAudioToggle.IsOn ? "On" : "Off")}");
        };

        SilenceSkipToggle.Toggled += (s, e) =>
        {
            if (_isApplyingConfig || _isUpdatingAudioUi) return;
            _audioService.SetSilenceDetect(SilenceSkipToggle.IsOn);
            _configService.Config.SilenceSkipEnabled = SilenceSkipToggle.IsOn;
            _configService.SaveDebounced();
            if (!SilenceSkipToggle.IsOn && _isSilenceAccelerated)
            {
                _isSilenceAccelerated = false;
                SetPlaybackSpeed(_configService.Config.Speed, notify: false);
            }
            ShowToast($"Smart Silence Skip: {(SilenceSkipToggle.IsOn ? "Active (2.5× on silence)" : "Off")}");
        };

        // Video extras
        SplitCompareToggle.Toggled += (s, e) =>
        {
            _shaderService.SetSplitCompare(SplitCompareToggle.IsOn);
            ShowToast($"Shader Split Compare: {(SplitCompareToggle.IsOn ? "Left Raw | Right Enhanced" : "Off")}");
        };

        BlackBarCropComboBox.SelectionChanged += (s, e) =>
        {
            if (_isApplyingConfig || _isUpdatingVideoUi) return;
            if (BlackBarCropComboBox.SelectedItem is ComboBoxItem cbi && cbi.Tag is string preset)
            {
                _videoFxService.SetBlackBarCrop(preset);
                _configService.Config.BlackBarCropPreset = _videoFxService.BlackBarCropPreset;
                _configService.SaveDebounced();
                ShowToast($"Crop Preset: {_videoFxService.BlackBarCropPreset}");
            }
        };

        Mode3DComboBox.SelectionChanged += (s, e) =>
        {
            if (_isApplyingConfig || _isUpdatingVideoUi) return;
            if (Mode3DComboBox.SelectedItem is ComboBoxItem cbi && cbi.Tag is string mode)
            {
                _videoFxService.Set3DMode(mode);
                _configService.Config.Stereoscopic3DMode = _videoFxService.Stereoscopic3DMode;
                _configService.SaveDebounced();
                ShowToast($"3D Mode: {_videoFxService.Stereoscopic3DMode}");
            }
        };

        WarmthSlider.ValueChanged += (s, e) =>
        {
            if (_isApplyingConfig || _isUpdatingVideoUi) return;
            int val = (int)e.NewValue;
            _videoFxService.SetWarmth(val);
            WarmthLabelText.Text = $"{val}%";
            _configService.Config.Warmth = val;
            _configService.SaveDebounced();
        };

        SaveFolderProfileButton.Click += (s, e) => SaveCurrentFolderProfile();
        LosslessCutButton.Click += (s, e) => ExportClipLossless();

        // Bookmarks notes export
        ExportNotesMdButton.Click += (s, e) => ExportStudyNotesAsync(isHtml: false);
        ExportNotesHtmlButton.Click += (s, e) => ExportStudyNotesAsync(isHtml: true);

        // Stats tools
        RepairContainerButton.Click += (s, e) => RepairActiveContainerAsync();

        // History scope
        HistoryScopeComboBox.SelectionChanged += (s, e) =>
        {
            if (HistoryScopeComboBox.SelectedItem is ComboBoxItem cbi && cbi.Tag is string scope)
            {
                _historyTimeScope = scope;
                RefreshHistoryUI();
            }
        };

        // Settings backup/clear & About diagnostics
        SettingsExportBackupButton.Click += (s, e) => SaveBackupZipAsync();
        SettingsImportBackupButton.Click += (s, e) => RestoreBackupZipAsync();
        SettingsClearCacheButton.Click += (s, e) =>
        {
            _thumbnailService.ClearCacheAndLogs();
            try
            {
                if (Directory.Exists(AppPaths.AudioCoversDirectory))
                {
                    foreach (string f in Directory.EnumerateFiles(AppPaths.AudioCoversDirectory))
                    {
                        try { File.Delete(f); } catch { }
                    }
                }
            }
            catch { }
            SettingsClearCacheButton.Content = "Clear Cache (0.0 MB)";
            ShowToast("Cleared thumbnail preview, cover & log cache");
        };
        AboutExportDiagnosticsButton.Click += (s, e) => ExportDiagnosticsZipAsync();

        // Watch Together wiring
        WtStartHostButton.Click += (s, e) =>
        {
            int port = (int)Math.Clamp(double.IsNaN(WtHostPortBox.Value) ? 9765 : WtHostPortBox.Value, 1024, 65535);
            try
            {
                _watchTogetherService.StartHost(port);
                WatchTogetherStatusText.Text = _watchTogetherService.CurrentStatus;
            }
            catch (Exception ex)
            {
                WatchTogetherStatusText.Text = $"Host failed: {ex.Message}";
            }
        };

        WtJoinButton.Click += async (s, e) =>
        {
            string host = WtJoinIpBox.Text?.Trim() ?? string.Empty;
            int port = (int)Math.Clamp(double.IsNaN(WtHostPortBox.Value) ? 9765 : WtHostPortBox.Value, 1024, 65535);
            if (string.IsNullOrWhiteSpace(host)) return;
            await _watchTogetherService.ConnectAsync(host, port);
            WatchTogetherStatusText.Text = _watchTogetherService.CurrentStatus;
        };

        WtDisconnectButton.Click += (s, e) =>
        {
            _watchTogetherService.Stop();
            WatchTogetherStatusText.Text = "Status: Disconnected";
        };

        _watchTogetherService.StatusChanged += msg =>
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                if (WatchTogetherStatusText != null) WatchTogetherStatusText.Text = msg;
                ShowToast(msg);
            });
        };

        _watchTogetherService.RemoteEventReceived += msg =>
        {
            DispatcherQueue.TryEnqueue(() => HandleRemoteWatchTogether(msg));
        };

        // Gamepad & Audio Endpoint Monitor
        _gamepadHelper.ButtonPressed += action =>
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                if (!_isKidLocked) ExecuteAction(action);
            });
        };

        _audioEndpointMonitor.ShouldPausePlayback += reason =>
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                if (_configService.Config.AutoPauseOnAudioDisconnect && _mpv.IsReady && !_currentPaused &&
                    HomeDashboardGrid.Visibility != Visibility.Visible)
                {
                    _mpv.Pause();
                    ShowToast($"Auto-Paused: {reason}", InfoBarSeverity.Warning);
                }
            });
        };

        // Media Wall & Shares
        MediaWallAddFolderButton.Click += async (s, e) => await AddMediaWallFolderAsync();
        MediaWallListView.ItemClick += (s, e) =>
        {
            if (e.ClickedItem is MediaWallEntry entry)
            {
                MediaWallDialog.Hide();
                OpenFile(entry.FilePath, autoLoadFolder: true);
            }
        };

        AddNetworkShareButton.Click += (s, e) =>
        {
            string path = NetworkSharePathBox.Text?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(path)) return;
            _networkShareService.AddShare(Path.GetFileName(path.TrimEnd('\\', '/')), path);
            NetworkSharePathBox.Text = string.Empty;
            RefreshNetworkSharesUI();
        };

        NetworkSharesListView.ItemClick += (s, e) =>
        {
            if (e.ClickedItem is NetworkShareBookmark share)
            {
                if (share.PathOrUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                {
                    NetworkSharesDialog.Hide();
                    OpenFile(share.PathOrUrl);
                }
                else
                {
                    var files = _networkShareService.ListMediaInShare(share.PathOrUrl);
                    NetworkShareFilesListView.ItemsSource = files;
                }
            }
        };

        NetworkShareFilesListView.ItemClick += (s, e) =>
        {
            if (e.ClickedItem is string path)
            {
                NetworkSharesDialog.Hide();
                OpenFile(path, autoLoadFolder: File.Exists(path));
            }
        };

        // Command Palette search & click
        CommandPaletteSearchBox.TextChanged += (s, e) => RefreshCommandPaletteItems();
        CommandPaletteListView.ItemClick += (s, e) =>
        {
            if (e.ClickedItem is KeybindingAction kb)
            {
                CommandPaletteDialog.Hide();
                ExecuteAction(kb.ActionId);
            }
        };
    }

    private void ApplyLocalization(string? lang)
    {
        string code = string.IsNullOrWhiteSpace(lang) ? "en" : lang;
        bool isRtl = LocalizationService.IsRtl(code);
        RootGrid.FlowDirection = isRtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
    }

    private void ApplyAccentColor(string? hex)
    {
        try
        {
            bool win11 = AnitaleThemeHelper.IsWindows11Style(_configService?.Config.UiStyle);
            string defaultHex = win11
                ? (RootGrid.ActualTheme == ElementTheme.Light ? "#FFE05324" : "#FFF2673A")
                : (RootGrid.ActualTheme == ElementTheme.Light ? "#FFD1375C" : "#FFFE7791");
            string raw = string.IsNullOrWhiteSpace(hex)
                || string.Equals(hex, "Anitale", StringComparison.OrdinalIgnoreCase)
                || string.Equals(hex, "Win11", StringComparison.OrdinalIgnoreCase)
                ? defaultHex
                : hex;

            string cleaned = raw.Trim().TrimStart('#');
            if (cleaned.Length == 6) cleaned = "FF" + cleaned;
            if (cleaned.Length != 8) return;
            byte a = Convert.ToByte(cleaned[..2], 16);
            byte r = Convert.ToByte(cleaned[2..4], 16);
            byte g = Convert.ToByte(cleaned[4..6], 16);
            byte b = Convert.ToByte(cleaned[6..8], 16);
            var targetColor = Windows.UI.Color.FromArgb(a, r, g, b);

            string themeKey = RootGrid.ActualTheme == ElementTheme.Light ? "Light" : "Dark";
            foreach (var merged in Application.Current.Resources.MergedDictionaries)
            {
                if (merged.ThemeDictionaries.TryGetValue(themeKey, out object? dictObj)
                    && dictObj is ResourceDictionary rd
                    && rd.ContainsKey("AnitalePrimaryColor"))
                {
                    foreach (string brushKey in new[]
                    {
                        "AnitalePrimaryBrush",
                        "AccentFillColorDefaultBrush",
                        "AccentButtonBackground",
                        "SliderTrackValueFill",
                        "SliderThumbBackground",
                        "ProgressBarForeground"
                    })
                    {
                        if (rd.ContainsKey(brushKey))
                            AnitaleThemeHelper.SetBrushSafe(rd, brushKey, targetColor);
                    }
                }
            }
            if (PlayPauseRingBorder != null)
            {
                PlayPauseRingBorder.BorderBrush = AnitaleThemeHelper.GetPlayRingGradient(_configService?.Config.UiStyle);
            }
            ApplyAmbilightVisual(_configService?.Config.AmbilightEnabled == true);
        }
        catch
        {
            // Keep default skin accent on malformed hex
        }
    }

    private void ApplyAmbilightVisual(bool enabled)
    {
        if (enabled && GetThemeBrush("AnitalePrimaryBrush") is SolidColorBrush accent)
        {
            var c = accent.Color;
            ControlDockBorder.BorderBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(145, c.R, c.G, c.B));
            ControlDockBorder.BorderThickness = new Thickness(1.5);
        }
        else
        {
            ControlDockBorder.BorderBrush = GetThemeBrush("AnitaleBorderBrush");
            ControlDockBorder.BorderThickness = new Thickness(1);
        }
    }

    private void OnMpvLogSilenceHandler(string prefix, string level, string text)
    {
        if (!_configService.Config.SilenceSkipEnabled || string.IsNullOrEmpty(text)) return;

        if (text.Contains("silence_start:", StringComparison.OrdinalIgnoreCase))
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                if (_configService.Config.SilenceSkipEnabled && !_isSilenceAccelerated && !_isHolding2xSpeed)
                {
                    _isSilenceAccelerated = true;
                    SetPlaybackSpeed(2.5, notify: false);
                }
            });
        }
        else if (text.Contains("silence_end:", StringComparison.OrdinalIgnoreCase))
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                if (_isSilenceAccelerated)
                {
                    _isSilenceAccelerated = false;
                    SetPlaybackSpeed(_configService.Config.Speed, notify: false);
                }
            });
        }
    }

    private void ToggleSmpteTimecode()
    {
        _showSmpteTimecode = !_showSmpteTimecode;
        UpdateElapsedTimeText(_currentPos);
    }

    private void UpdateElapsedTimeText(double pos)
    {
        if (_showSmpteTimecode)
        {
            var ts = TimeSpan.FromSeconds(Math.Max(0, pos));
            double fps = _mpv.GetEstimatedFps();
            long frame = (long)Math.Max(0, Math.Floor(pos * fps));
            ElapsedTimeText.Text = $"{ts:hh\\:mm\\:ss\\.fff} (F#{frame})";
        }
        else
        {
            ElapsedTimeText.Text = FormatTime(pos);
        }
    }

    private void ToggleIncognitoMode()
    {
        _isIncognito = !_isIncognito;
        UpdateIncognitoVisual();
        if (_isIncognito)
        {
            _discordRpcService.ClearPresence();
        }
        ShowToast(_isIncognito ? "Incognito Mode: ON (History, Bookmarks & Discord paused)" : "Incognito Mode: OFF");
    }

    private void UpdateIncognitoVisual()
    {
        if (MoreIncognitoItem != null)
            MoreIncognitoItem.IsChecked = _isIncognito;
    }

    private void ToggleKidLock()
    {
        _isKidLocked = !_isKidLocked;
        UpdateKidLockVisual();
        ShowToast(_isKidLocked ? "Controls Locked (Press Ctrl+Shift+L to unlock)" : "Controls Unlocked");
    }

    private void UpdateKidLockVisual()
    {
        if (MoreKidLockItem != null)
            MoreKidLockItem.IsChecked = _isKidLocked;
    }

    private void ToggleStreamRecord()
    {
        if (!_mpv.IsReady || string.IsNullOrEmpty(_currentLoadedPath))
        {
            ShowToast("Open a stream or video before recording", InfoBarSeverity.Warning);
            return;
        }

        if (_isRecordingStream)
        {
            _mpv.SetStreamRecord(null);
            _isRecordingStream = false;
            UpdateRecordStreamVisual();
            ShowToast("Live stream recording saved & stopped");
        }
        else
        {
            string recDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "SS Player Recordings");
            Directory.CreateDirectory(recDir);
            string dest = Path.Combine(recDir, $"record_{DateTime.Now:yyyyMMdd_HHmmss}.mkv");
            _mpv.SetStreamRecord(dest);
            _isRecordingStream = true;
            UpdateRecordStreamVisual();
            ShowToast($"Recording live stream → {Path.GetFileName(dest)}");
        }
    }

    private void UpdateRecordStreamVisual()
    {
        if (MoreRecordStreamItem != null)
        {
            MoreRecordStreamItem.Text = _isRecordingStream
                ? "Stop Recording Live Stream (DVR)"
                : "Record Live Stream (DVR)";
        }
    }

    private void PopulateChaptersMenu()
    {
        ChaptersMenuSubItem.Items.Clear();
        var chapters = _mpv.GetChapters();
        if (chapters.Count == 0)
        {
            ChaptersMenuSubItem.Items.Add(new MenuFlyoutItem { Text = "No chapters in this media", IsEnabled = false });
            return;
        }

        foreach (var ch in chapters)
        {
            var item = new MenuFlyoutItem { Text = $"[{FormatTime(ch.TimeSeconds)}]  {ch.Title}" };
            double target = ch.TimeSeconds;
            item.Click += (s, e) => _mpv.Seek(target);
            ChaptersMenuSubItem.Items.Add(item);
        }
    }

    private void UpdateAudioModePanel(string path)
    {
        string ext = Path.GetExtension(path);
        bool isAudioExt = ext.Equals(".mp3", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".flac", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".wav", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".aac", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".m4a", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".ogg", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".opus", StringComparison.OrdinalIgnoreCase);

        string? vid = _mpv.GetProperty("vid");
        _isAudioOnlyMedia = isAudioExt || string.Equals(vid, "no", StringComparison.OrdinalIgnoreCase);

        var audioMeta = isAudioExt || string.Equals(vid, "no", StringComparison.OrdinalIgnoreCase)
            ? _lyricsService.ReadAudioMetadata(path)
            : new AudioTrackMetadata(null, null, null, null);
        string? cover = audioMeta.CoverPath;
        if (!string.IsNullOrEmpty(cover))
        {
            try
            {
                var bmp = new BitmapImage(new Uri(cover));
                BottomCoverImage.Source = bmp;
                BottomCoverImage.Visibility = Visibility.Visible;
                BottomCoverFallbackIcon.Visibility = Visibility.Collapsed;
            }
            catch
            {
                // Ignore invalid sidecar/extracted image
            }
        }

        if (_isAudioOnlyMedia && HomeDashboardGrid.Visibility != Visibility.Visible)
        {
            Win32.ShowChildWindow(_videoHwnd, false);
            AudioModePanel.Visibility = Visibility.Visible;
            AudioModeTitleText.Text = !string.IsNullOrWhiteSpace(audioMeta.Title)
                ? audioMeta.Title
                : (_configService.Config.CleanMediaTitles ? _mediaWallService.CleanTitle(path) : Path.GetFileNameWithoutExtension(path));
            AudioModeMetaText.Text = !string.IsNullOrWhiteSpace(audioMeta.Artist)
                ? (!string.IsNullOrWhiteSpace(audioMeta.Album) ? $"{audioMeta.Artist} • {audioMeta.Album}" : audioMeta.Artist)
                : Path.GetExtension(path).TrimStart('.').ToUpperInvariant() + " Audio";

            if (!string.IsNullOrEmpty(cover))
            {
                AudioCoverImage.Source = new BitmapImage(new Uri(cover));
                AudioCoverImage.Visibility = Visibility.Visible;
                AudioCoverFallbackIcon.Visibility = Visibility.Collapsed;
            }
            else
            {
                AudioCoverImage.Visibility = Visibility.Collapsed;
                AudioCoverFallbackIcon.Visibility = Visibility.Visible;
            }

            string? lrc = _lyricsService.FindSidecarLrcFile(path);
            _activeLyrics = !string.IsNullOrEmpty(lrc) && File.Exists(lrc)
                ? _lyricsService.ParseLrc(File.ReadAllText(lrc))
                : new List<LyricLine>();
            UpdateLyricsForPosition(_currentPos);
        }
        else
        {
            AudioModePanel.Visibility = Visibility.Collapsed;
            _activeLyrics.Clear();
            if (HomeDashboardGrid.Visibility != Visibility.Visible && !_isAudioOnlyMedia)
            {
                PositionVideoWindow();
            }
        }
    }

    private void UpdateLyricsForPosition(double pos)
    {
        if (!_isAudioOnlyMedia || AudioModePanel.Visibility != Visibility.Visible) return;
        if (_activeLyrics.Count == 0)
        {
            AudioLyricPrevText.Text = string.Empty;
            AudioLyricActiveText.Text = "Drop a matching .lrc file next to this song for live lyrics";
            AudioLyricNextText.Text = string.Empty;
            return;
        }

        var active = _lyricsService.GetActiveLine(_activeLyrics, pos);
        int idx = active != null ? _activeLyrics.IndexOf(active) : -1;
        AudioLyricPrevText.Text = idx > 0 ? _activeLyrics[idx - 1].Text : string.Empty;
        AudioLyricActiveText.Text = idx >= 0 ? _activeLyrics[idx].Text : _activeLyrics[0].Text;
        AudioLyricNextText.Text = idx >= 0 && idx + 1 < _activeLyrics.Count ? _activeLyrics[idx + 1].Text : string.Empty;
    }

    private NextEpisodeOverlayWindow EnsureNextEpisodeWindow()
    {
        if (_nextEpisodeWindow != null) return _nextEpisodeWindow;
        _nextEpisodeWindow = new NextEpisodeOverlayWindow(_mainHwnd);
        _nextEpisodeWindow.ApplyTheme(RootGrid.ActualTheme);
        _nextEpisodeWindow.PlayNowClicked += () => DispatcherQueue.TryEnqueue(() =>
        {
            _nextEpisodeWindow?.HideCard();
            PlayNext();
        });
        _nextEpisodeWindow.CancelClicked += () =>
        {
            _nextEpisodeDismissedPath = _currentLoadedPath;
        };
        return _nextEpisodeWindow;
    }

    private void UpdateUpNextOverlay(double pos, double dur)
    {
        if (dur <= 30 || _playlistService.Items.Count < 2 ||
            _playlistService.CurrentIndex < 0 ||
            _playlistService.CurrentIndex + 1 >= _playlistService.Items.Count ||
            _nextEpisodeDismissedPath == _currentLoadedPath)
        {
            _nextEpisodeWindow?.HideCard();
            return;
        }

        double remaining = dur - pos;
        if (remaining is > 0 and <= 10.5)
        {
            var next = _playlistService.Items[_playlistService.CurrentIndex + 1];
            Win32.GetWindowRect(_mainHwnd, out Win32.RECT rect);
            double scale = DpiHelper.GetDpiScaleForHwnd(_mainHwnd);
            EnsureNextEpisodeWindow().ShowCountdown(next.Title, (int)Math.Ceiling(remaining), rect.Right, rect.Bottom, scale);
        }
        else
        {
            _nextEpisodeWindow?.HideCard();
        }
    }

    private void UpdateBitrateSparkline()
    {
        double vKbps = _mpv.GetVideoBitrateKbps();
        double aKbps = _mpv.GetAudioBitrateKbps();
        StatsLiveBitrateText.Text = $"{vKbps:F0}k V / {aKbps:F0}k A";

        _bitrateSamples.Enqueue(vKbps);
        while (_bitrateSamples.Count > 24) _bitrateSamples.Dequeue();

        StatsBitrateCanvas.Children.Clear();
        double w = StatsBitrateCanvas.ActualWidth;
        double h = StatsBitrateCanvas.ActualHeight;
        if (w <= 10 || h <= 4 || _bitrateSamples.Count == 0) return;

        double max = Math.Max(100, _bitrateSamples.Max());
        double barW = Math.Max(2, (w - 4) / 24.0 - 2);
        int i = 0;
        foreach (double sample in _bitrateSamples)
        {
            double barH = Math.Max(2, (sample / max) * (h - 4));
            var bar = new Microsoft.UI.Xaml.Shapes.Rectangle
            {
                Width = barW,
                Height = barH,
                Fill = GetThemeBrush("AnitalePrimaryBrush"),
                RadiusX = 1,
                RadiusY = 1
            };
            Canvas.SetLeft(bar, 2 + i * (barW + 2));
            Canvas.SetTop(bar, h - barH - 2);
            StatsBitrateCanvas.Children.Add(bar);
            i++;
        }
    }

    private void RefreshHighlightsUI()
    {
        HighlightsListView.ItemsSource = _highlightService.LoadAll();
    }

    private void AddCurrentAbToHighlights()
    {
        if (string.IsNullOrWhiteSpace(_currentLoadedPath) || _abLoopPosB <= _abLoopPosA)
        {
            ShowToast("Set A-B loop points (L) before adding to Highlight Reel", InfoBarSeverity.Warning);
            return;
        }

        string title = $"{Path.GetFileNameWithoutExtension(_currentLoadedPath)} [{FormatTime(_abLoopPosA)}-{FormatTime(_abLoopPosB)}]";
        _highlightService.AddClip(title, _currentLoadedPath, _abLoopPosA, _abLoopPosB);
        RefreshHighlightsUI();
        ShowToast($"Added highlight: {title}");
    }

    private void StartHighlightReelPlayback()
    {
        var all = _highlightService.LoadAll();
        if (all.Count == 0)
        {
            ShowToast("Highlight Reel is empty — set A-B Loop and click + A-B", InfoBarSeverity.Warning);
            return;
        }
        PlayHighlightClip(all[0]);
    }

    private void PlayHighlightClip(HighlightReelItem clip)
    {
        _isPlayingHighlightReel = true;
        _activeHighlightId = clip.Id;
        OpenFile(clip.FilePathOrUrl, seekTo: clip.StartSeconds);
        ShowToast($"Playing Highlight: {clip.Title}");
    }

    private void ResyncActiveSubtitle(double scaleFactor, string label)
    {
        string? subPath = _subtitleService.GetActiveExternalSubtitlePath();
        if (string.IsNullOrEmpty(subPath))
        {
            ShowToast("Load an external .srt subtitle first to resync FPS", InfoBarSeverity.Warning);
            return;
        }
        string? synced = SubtitleService.ResyncAndSaveSrtFile(subPath, scaleFactor, 0);
        if (!string.IsNullOrEmpty(synced))
        {
            _subtitleService.AddExternalSubtitle(synced);
            RefreshSubtitleDrawerUI();
            ShowToast($"Resynced subtitle ({label}) → {Path.GetFileName(synced)}");
        }
    }

    private async void TranslateActiveSubtitleAsync()
    {
        string? subPath = _subtitleService.GetActiveExternalSubtitlePath();
        if (string.IsNullOrEmpty(subPath))
        {
            ShowToast("Load an external .srt subtitle first", InfoBarSeverity.Warning);
            return;
        }

        ShowToast("Translating subtitle lines to Persian...");
        string raw = File.ReadAllText(subPath);
        string translated = await _translationService.TranslateSrtContentAsync(raw, "fa", _configService.Config.TranslationEndpoint);
        string dest = Path.Combine(Path.GetDirectoryName(subPath) ?? "", Path.GetFileNameWithoutExtension(subPath) + ".fa.srt");
        await File.WriteAllTextAsync(dest, translated, new System.Text.UTF8Encoding(true));
        _subtitleService.AddExternalSubtitle(dest);
        RefreshSubtitleDrawerUI();
        ShowToast($"Translated subtitle loaded: {Path.GetFileName(dest)}");
    }

    private async void GenerateWhisperSubtitleAsync()
    {
        if (string.IsNullOrWhiteSpace(_currentLoadedPath) || !File.Exists(_currentLoadedPath))
        {
            ShowToast("Open a local video or audio file first", InfoBarSeverity.Warning);
            return;
        }

        ShowToast("Running offline Whisper AI subtitle generation...");
        string? ffmpeg = _thumbnailService.HasFfmpeg ? Path.Combine(AppContext.BaseDirectory, "ffmpeg.exe") : null;
        if (ffmpeg != null && !File.Exists(ffmpeg)) ffmpeg = "ffmpeg";
        var (srtPath, err) = await _whisperService.GenerateSubtitlesAsync(_currentLoadedPath, ffmpeg);
        if (!string.IsNullOrEmpty(srtPath) && File.Exists(srtPath))
        {
            _subtitleService.AddExternalSubtitle(srtPath);
            RefreshSubtitleDrawerUI();
            ShowToast($"Whisper generated subtitle: {Path.GetFileName(srtPath)}");
        }
        else
        {
            ShowToast(err ?? "Whisper unavailable (place whisper-cli.exe + ggml-base.bin next to exe)", InfoBarSeverity.Warning);
        }
    }

    private void SaveCurrentFolderProfile()
    {
        if (string.IsNullOrWhiteSpace(_currentLoadedPath) || !File.Exists(_currentLoadedPath))
        {
            ShowToast("Open a local file to save its folder profile", InfoBarSeverity.Warning);
            return;
        }

        string? dir = Path.GetDirectoryName(_currentLoadedPath);
        if (string.IsNullOrEmpty(dir)) return;

        _profileService.SaveProfile(new FolderProfile
        {
            FolderPath = dir,
            SubtitleFont = _configService.Config.SubtitleFont,
            SubtitleSize = _configService.Config.SubtitleSize,
            SubtitleDelay = _subtitleService.DelaySeconds,
            AudioDelay = _audioService.DelaySeconds,
            ShaderPreset = _shaderService.ActivePreset,
            NightMode = _audioService.IsNightModeEnabled,
            DialogueNormalization = _audioService.IsLoudnormEnabled,
            SmoothMotion = _videoFxService.IsSmoothMotionEnabled,
            Brightness = _videoFxService.Brightness,
            Contrast = _videoFxService.Contrast
        });
        ShowToast($"Saved profile for folder: {Path.GetFileName(dir)}");
    }

    private void ApplyFolderProfileAndAutoRules(string path)
    {
        var profile = _profileService.FindMatchingProfile(path);
        if (profile != null)
        {
            _subtitleService.SetFont(profile.SubtitleFont);
            _subtitleService.SetScale(profile.SubtitleSize);
            _shaderService.ApplyPreset(profile.ShaderPreset);
            _audioService.SetNightMode(profile.NightMode);
            _audioService.SetLoudnorm(profile.DialogueNormalization);
            _videoFxService.SetSmoothMotion(profile.SmoothMotion);
            _videoFxService.SetBrightness(profile.Brightness);
            _videoFxService.SetContrast(profile.Contrast);
        }

        foreach (var rule in _autoRulesService.EvaluateMatchingRules(path, DateTime.Now.TimeOfDay))
        {
            switch (rule.ActionType)
            {
                case "Shader":
                    _shaderService.ApplyPreset(rule.ActionValue);
                    break;
                case "NightMode":
                    _audioService.SetNightMode(string.Equals(rule.ActionValue, "true", StringComparison.OrdinalIgnoreCase));
                    break;
                case "Loudnorm":
                    _audioService.SetLoudnorm(string.Equals(rule.ActionValue, "true", StringComparison.OrdinalIgnoreCase));
                    break;
                case "Speed":
                    if (double.TryParse(rule.ActionValue, NumberStyles.Float, CultureInfo.InvariantCulture, out double spd))
                        SetPlaybackSpeed(spd, notify: false);
                    break;
            }
        }
    }

    private async void ExportClipLossless()
    {
        if (string.IsNullOrEmpty(_currentLoadedPath) || _abLoopPosB <= _abLoopPosA)
        {
            ShowToast("Set A-B loop points (L) first!", InfoBarSeverity.Warning);
            return;
        }
        ShowToast("Performing lossless fast cut (-c copy)...");
        string? outFile = await _thumbnailService.ExportClipAsync(_currentLoadedPath, _abLoopPosA, _abLoopPosB, isGif: false, losslessCopy: true);
        ShowToast(!string.IsNullOrEmpty(outFile) ? $"Lossless cut saved: {Path.GetFileName(outFile)}" : "Lossless cut failed (ffmpeg required)",
            !string.IsNullOrEmpty(outFile) ? InfoBarSeverity.Success : InfoBarSeverity.Error);
    }

    private async void ExportStudyNotesAsync(bool isHtml)
    {
        if (string.IsNullOrWhiteSpace(_currentLoadedPath))
        {
            ShowToast("Open a video with bookmarks first", InfoBarSeverity.Warning);
            return;
        }
        var picker = new FileSavePicker();
        InitializeWithWindow.Initialize(picker, _mainHwnd);
        picker.SuggestedFileName = Path.GetFileNameWithoutExtension(_currentLoadedPath) + "_notes";
        picker.FileTypeChoices.Add(isHtml ? "HTML Study Notes" : "Markdown Notes", new List<string> { isHtml ? ".html" : ".md" });
        var file = await picker.PickSaveFileAsync();
        if (file != null)
        {
            string body = isHtml
                ? _bookmarkService.ExportStudyNotesHtml(_currentLoadedPath)
                : _bookmarkService.ExportStudyNotesMarkdown(_currentLoadedPath);
            await File.WriteAllTextAsync(file.Path, body, new System.Text.UTF8Encoding(true));
            ShowToast($"Exported study notes: {file.Name}");
        }
    }

    private async void RepairActiveContainerAsync()
    {
        if (string.IsNullOrWhiteSpace(_currentLoadedPath) || !File.Exists(_currentLoadedPath))
        {
            ShowToast("Open a local video file to repair", InfoBarSeverity.Warning);
            return;
        }
        ShowToast("Remuxing container & rebuilding seek index...");
        string? repaired = await _thumbnailService.RepairMediaContainerAsync(_currentLoadedPath);
        if (!string.IsNullOrEmpty(repaired))
        {
            ShowToast($"Repaired file saved: {Path.GetFileName(repaired)}", InfoBarSeverity.Success);
        }
        else
        {
            ShowToast("Container repair failed (ffmpeg required)", InfoBarSeverity.Error);
        }
    }

    private async void SaveBackupZipAsync()
    {
        var picker = new FileSavePicker();
        InitializeWithWindow.Initialize(picker, _mainHwnd);
        picker.SuggestedFileName = $"SSPlayer_Backup_{DateTime.Now:yyyyMMdd}";
        picker.FileTypeChoices.Add("ZIP Archive", new List<string> { ".zip" });
        var file = await picker.PickSaveFileAsync();
        if (file != null)
        {
            _configService.SaveImmediate();
            int count = _backupService.ExportBackup(file.Path);
            ShowToast($"Exported {count} configuration files to {file.Name}");
        }
    }

    private async void RestoreBackupZipAsync()
    {
        var picker = new FileOpenPicker();
        InitializeWithWindow.Initialize(picker, _mainHwnd);
        picker.FileTypeFilter.Add(".zip");
        var file = await picker.PickSingleFileAsync();
        if (file != null)
        {
            int count = _backupService.ImportBackup(file.Path);
            ShowToast($"Restored {count} files from backup (restart recommended)");
        }
    }

    private async void ExportDiagnosticsZipAsync()
    {
        var picker = new FileSavePicker();
        InitializeWithWindow.Initialize(picker, _mainHwnd);
        picker.SuggestedFileName = $"SSPlayer_Diagnostics_{DateTime.Now:yyyyMMdd_HHmm}";
        picker.FileTypeChoices.Add("ZIP Archive", new List<string> { ".zip" });
        var file = await picker.PickSaveFileAsync();
        if (file != null)
        {
            var sanitized = JsonSerializer.Serialize(new
            {
                _configService.Config.Language,
                _configService.Config.VideoRenderer,
                _configService.Config.HardwareDecoding,
                _configService.Config.ToneMapping,
                _configService.Config.Theme,
                PortableMode = AppPaths.IsPortableMode,
                WebRemotePin = string.IsNullOrEmpty(_configService.Config.WebRemotePin) ? "" : "***",
                SubdlApiKey = string.IsNullOrEmpty(_configService.Config.SubdlApiKey) ? "" : "***"
            }, new JsonSerializerOptions { WriteIndented = true });

            bool ok = UpdateService.ExportDiagnosticBundle(file.Path, sanitized, AboutDiagnosticsText.Text);
            ShowToast(ok ? $"Diagnostics exported: {file.Name}" : "Failed to export diagnostics",
                ok ? InfoBarSeverity.Success : InfoBarSeverity.Error);
        }
    }

    private void ToggleCompareVideoFile()
    {
        if (string.IsNullOrEmpty(_comparePathB) || !File.Exists(_comparePathB))
        {
            _comparePathA = _currentLoadedPath;
            PickCompareFileBAsync();
            return;
        }

        double pos = _currentPos;
        string nextTarget = string.Equals(_currentLoadedPath, _comparePathA, StringComparison.OrdinalIgnoreCase)
            ? _comparePathB
            : _comparePathA;
        if (!string.IsNullOrEmpty(nextTarget))
        {
            OpenFile(nextTarget, seekTo: pos);
            ShowToast($"A/B Compare → {Path.GetFileName(nextTarget)} at {FormatTime(pos)}");
        }
    }

    private async void PickCompareFileBAsync()
    {
        var picker = new FileOpenPicker();
        InitializeWithWindow.Initialize(picker, _mainHwnd);
        picker.FileTypeFilter.Add(".mp4");
        picker.FileTypeFilter.Add(".mkv");
        picker.FileTypeFilter.Add(".avi");
        picker.FileTypeFilter.Add(".webm");
        var file = await picker.PickSingleFileAsync();
        if (file != null)
        {
            _comparePathB = file.Path;
            OpenFile(_comparePathB, seekTo: _currentPos);
            ShowToast($"Compare File B loaded (press Ctrl+Shift+C to flip A↔B)");
        }
    }

    private async void PasteAndPlayClipboard()
    {
        try
        {
            var view = Clipboard.GetContent();
            if (view.Contains(StandardDataFormats.Text))
            {
                string raw = (await view.GetTextAsync())?.Trim().Trim('"') ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(raw) &&
                    (File.Exists(raw) || raw.StartsWith("http", StringComparison.OrdinalIgnoreCase) || raw.StartsWith("rtsp", StringComparison.OrdinalIgnoreCase)))
                {
                    var item = _playlistService.AddFile(raw);
                    _playlistService.CurrentIndex = _playlistService.Items.IndexOf(item);
                    UpdatePlaylistView();
                    OpenFile(raw, autoLoadFolder: File.Exists(raw));
                    return;
                }
            }
            ShowToast("Clipboard does not contain a valid media path or URL", InfoBarSeverity.Warning);
        }
        catch
        {
            ShowToast("Unable to read clipboard", InfoBarSeverity.Warning);
        }
    }

    private void HandleRemoteWatchTogether(WatchTogetherMessage msg)
    {
        switch (msg.Action)
        {
            case "PLAY":
                if (Math.Abs(_currentPos - msg.Position) > 1.5) _mpv.Seek(msg.Position);
                _mpv.Play();
                break;
            case "PAUSE":
                _mpv.Seek(msg.Position);
                _mpv.Pause();
                break;
            case "SEEK":
                _mpv.Seek(msg.Position);
                break;
        }
    }

    private async void ShowCommandPaletteDialog()
    {
        CommandPaletteDialog.XamlRoot = Content.XamlRoot;
        CommandPaletteSearchBox.Text = string.Empty;
        RefreshCommandPaletteItems();
        await ShowContentDialogSafeAsync(CommandPaletteDialog);
    }

    private void RefreshCommandPaletteItems()
    {
        string q = CommandPaletteSearchBox.Text?.Trim() ?? string.Empty;
        var all = _keybindingService.GetAllActions();
        CommandPaletteListView.ItemsSource = string.IsNullOrEmpty(q)
            ? all
            : all.Where(a => a.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || a.Category.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    private async void ShowWatchTogetherDialog()
    {
        WatchTogetherDialog.XamlRoot = Content.XamlRoot;
        WatchTogetherStatusText.Text = _watchTogetherService.CurrentStatus;
        await ShowContentDialogSafeAsync(WatchTogetherDialog);
    }

    private async void ShowMediaWallDialog()
    {
        MediaWallDialog.XamlRoot = Content.XamlRoot;
        var entries = _mediaWallService.ScanFolders(_configService.Config.MediaLibraryFolders);
        MediaWallListView.ItemsSource = entries;
        MediaWallStatusText.Text = $"{entries.Count} movies & episodes across {_configService.Config.MediaLibraryFolders.Count} folder(s)";
        await ShowContentDialogSafeAsync(MediaWallDialog);
    }

    private async Task AddMediaWallFolderAsync()
    {
        var picker = new FolderPicker();
        InitializeWithWindow.Initialize(picker, _mainHwnd);
        picker.FileTypeFilter.Add("*");
        var folder = await picker.PickSingleFolderAsync();
        if (folder != null)
        {
            if (!_configService.Config.MediaLibraryFolders.Contains(folder.Path, StringComparer.OrdinalIgnoreCase))
            {
                _configService.Config.MediaLibraryFolders.Add(folder.Path);
                _configService.SaveDebounced();
            }
            var entries = _mediaWallService.ScanFolders(_configService.Config.MediaLibraryFolders);
            MediaWallListView.ItemsSource = entries;
            MediaWallStatusText.Text = $"Scanned {entries.Count} items";
        }
    }

    private async void ShowNetworkSharesDialog()
    {
        NetworkSharesDialog.XamlRoot = Content.XamlRoot;
        RefreshNetworkSharesUI();
        await ShowContentDialogSafeAsync(NetworkSharesDialog);
    }

    private void RefreshNetworkSharesUI()
    {
        NetworkSharesListView.ItemsSource = _networkShareService.GetShares();
    }
}
