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
    private void WireDrawerEvents()
    {
        ClosePlaylistButton.Click += (s, e) => CloseDrawer();

        DrawerResizeHandle.PointerEntered += (s, e) =>
        {
            Win32.SetCursor(Win32.LoadCursor(IntPtr.Zero, Win32.IDC_SIZEWE));
        };
        DrawerResizeHandle.PointerExited += (s, e) =>
        {
            Win32.SetCursor(Win32.LoadCursor(IntPtr.Zero, Win32.IDC_ARROW));
        };
        DrawerResizeHandle.PointerPressed += (s, e) =>
        {
            _isResizingDrawer = true;
            _drawerResizeStartX = e.GetCurrentPoint(RootGrid).Position.X;
            _drawerResizeStartWidth = PlaylistColumn.Width.Value;
            DrawerResizeHandle.CapturePointer(e.Pointer);
        };
        DrawerResizeHandle.PointerMoved += (s, e) =>
        {
            if (_isResizingDrawer)
            {
                double curX = e.GetCurrentPoint(RootGrid).Position.X;
                double delta = _drawerResizeStartX - curX;
                double newWidth = Math.Clamp(_drawerResizeStartWidth + delta, 260, 600);
                PlaylistColumn.Width = new GridLength(newWidth);
            }
        };
        DrawerResizeHandle.PointerReleased += (s, e) =>
        {
            if (_isResizingDrawer)
            {
                _isResizingDrawer = false;
                DrawerResizeHandle.ReleasePointerCapture(e.Pointer);
                PositionVideoWindow();
            }
        };
        DrawerResizeHandle.PointerCaptureLost += (s, e) =>
        {
            _isResizingDrawer = false;
            PositionVideoWindow();
        };

        DrawerTabPlaylistButton.Click += (s, e) => OpenDrawerTab(0);
        DrawerTabSubtitlesButton.Click += (s, e) => OpenDrawerTab(1);
        DrawerTabAudioButton.Click += (s, e) => OpenDrawerTab(2);
        DrawerTabVideoButton.Click += (s, e) => OpenDrawerTab(3);
        DrawerTabBookmarksButton.Click += (s, e) => OpenDrawerTab(4);
        DrawerTabStatsButton.Click += (s, e) => OpenDrawerTab(5);
        DrawerTabHistoryButton.Click += (s, e) => OpenDrawerTab(6);
        WireHistoryDrawerEvents();

        // Playlist Toolbar
        PlaylistAddFileButton.Click += (s, e) => PickAndAddPlaylistFiles();
        PlaylistAddFolderButton.Click += (s, e) => PickAndAddPlaylistFolder();
        PlaylistAddIptvButton.Click += (s, e) => PickAndOpenIptv();
        PlaylistClearButton.Click += (s, e) =>
        {
            _playlistService.Clear();
            UpdatePlaylistView();
            ShowToast("Playlist cleared");
        };

        PlaylistShuffleButton.Click += (s, e) =>
        {
            _playlistService.IsShuffle = !_playlistService.IsShuffle;
            UpdateShuffleUi();
            _configService.Config.Shuffle = _playlistService.IsShuffle;
            _configService.SaveDebounced();
            ShowToast($"Shuffle: {(_playlistService.IsShuffle ? "On" : "Off")}");
        };

        PlaylistRepeatButton.Click += (s, e) =>
        {
            _playlistService.RepeatMode = _playlistService.RepeatMode switch
            {
                PlaylistRepeatMode.Off => PlaylistRepeatMode.All,
                PlaylistRepeatMode.All => PlaylistRepeatMode.One,
                _ => PlaylistRepeatMode.Off
            };
            UpdateRepeatUi();
            _configService.Config.RepeatMode = _playlistService.RepeatMode.ToString();
            _configService.SaveDebounced();

            string label = _playlistService.RepeatMode switch
            {
                PlaylistRepeatMode.All => "All",
                PlaylistRepeatMode.One => "One",
                _ => "Off"
            };
            ShowToast($"Repeat: {label}");
        };

        PlaylistSearchBox.TextChanged += (s, e) => FilterPlaylist(PlaylistSearchBox.Text);

        PlaylistListView.ItemClick += (s, e) =>
        {
            if (e.ClickedItem is PlaylistItem item)
            {
                int idx = _playlistService.Items.IndexOf(item);
                if (idx >= 0)
                {
                    _playlistService.CurrentIndex = idx;
                    OpenFile(item.FilePathOrUrl);
                }
            }
        };
        PlaylistListView.IsItemClickEnabled = true;
    }

    private void WireSubtitleDrawerEvents()
    {
        PrimarySubComboBox.SelectionChanged += (s, e) =>
        {
            if (_isUpdatingSubUi) return;
            if (PrimarySubComboBox.SelectedItem is ComboBoxItem item && item.Tag is int trackId)
            {
                _subtitleService.SetPrimarySubtitle(trackId);
                ShowToast(trackId > 0 ? $"Primary Subtitle: Track {trackId}" : "Primary Subtitle: Disabled");
            }
        };

        SecondarySubComboBox.SelectionChanged += (s, e) =>
        {
            if (_isUpdatingSubUi) return;
            if (SecondarySubComboBox.SelectedItem is ComboBoxItem item && item.Tag is int trackId)
            {
                _subtitleService.SetSecondarySubtitle(trackId);
                ShowToast(trackId > 0 ? $"Secondary Subtitle (Top): Track {trackId}" : "Secondary Subtitle: Disabled");
            }
        };

        LoadExternalSubButton.Click += (s, e) => PickAndAddSubtitleFile();

        // Delay Sync
        SubDelayMinus500Button.Click += (s, e) => { _subtitleService.AdjustDelay(-0.5); UpdateSubDelayLabel(); };
        SubDelayMinus100Button.Click += (s, e) => { _subtitleService.AdjustDelay(-0.1); UpdateSubDelayLabel(); };
        SubDelayResetButton.Click += (s, e) => { _subtitleService.ResetDelay(); UpdateSubDelayLabel(); };
        SubDelayPlus100Button.Click += (s, e) => { _subtitleService.AdjustDelay(+0.1); UpdateSubDelayLabel(); };
        SubDelayPlus500Button.Click += (s, e) => { _subtitleService.AdjustDelay(+0.5); UpdateSubDelayLabel(); };

        // Font Family
        SubFontComboBox.SelectionChanged += (s, e) =>
        {
            if (_isApplyingConfig || _isUpdatingSubUi) return;
            if (SubFontComboBox.SelectedItem is ComboBoxItem item && item.Tag is string fontName)
            {
                _subtitleService.SetFont(fontName);
                _configService.Config.SubtitleFont = fontName;
                _configService.SaveDebounced();
                ShowToast($"Subtitle Font: {fontName}");
            }
        };

        // Scale
        SubScaleSlider.ValueChanged += (s, e) =>
        {
            if (_isApplyingConfig || _isUpdatingSubUi) return;
            _subtitleService.SetScale(e.NewValue);
            SubScaleLabelText.Text = $"{e.NewValue:F2}×";
            _configService.Config.SubtitleSize = e.NewValue;
            _configService.SaveDebounced();
        };

        // Position
        SubPosSlider.ValueChanged += (s, e) =>
        {
            if (_isApplyingConfig || _isUpdatingSubUi) return;
            int pos = (int)e.NewValue;
            _subtitleService.SetPosition(pos);
            SubPosLabelText.Text = pos.ToString();
            _configService.Config.SubtitlePosition = pos;
            _configService.SaveDebounced();
        };

        // Colors
        SubColorWhiteButton.Click += (s, e) => { _subtitleService.SetColor("#FFFFFFFF"); _configService.Config.SubtitleColor = "#FFFFFFFF"; _configService.SaveDebounced(); ShowToast("Sub Color: White"); };
        SubColorYellowButton.Click += (s, e) => { _subtitleService.SetColor("#FFFFE600"); _configService.Config.SubtitleColor = "#FFFFE600"; _configService.SaveDebounced(); ShowToast("Sub Color: Yellow"); };
        SubColorCyanButton.Click += (s, e) => { _subtitleService.SetColor("#FF00FFFF"); _configService.Config.SubtitleColor = "#FF00FFFF"; _configService.SaveDebounced(); ShowToast("Sub Color: Cyan"); };
        SubColorGreenButton.Click += (s, e) => { _subtitleService.SetColor("#FF00FF00"); _configService.Config.SubtitleColor = "#FF00FF00"; _configService.SaveDebounced(); ShowToast("Sub Color: Green"); };

        // Opaque Box
        SubOpaqueBoxToggle.Toggled += (s, e) =>
        {
            if (_isApplyingConfig || _isUpdatingSubUi) return;
            _subtitleService.SetOpaqueBox(SubOpaqueBoxToggle.IsOn);
            _configService.Config.SubtitleBox = SubOpaqueBoxToggle.IsOn;
            _configService.SaveDebounced();
            ShowToast($"Subtitle Box: {(SubOpaqueBoxToggle.IsOn ? "Solid Background" : "Outline & Shadow")}");
        };

        FixPersianSubtitleButton.Click += (s, e) => FixPersianSubtitleAction();

        SubdlApiKeyBox.TextChanged += (s, e) =>
        {
            if (_isApplyingConfig) return;
            _configService.Config.SubdlApiKey = SubdlApiKeyBox.Text?.Trim() ?? string.Empty;
            _configService.SaveDebounced();
        };

        SubLineSearchBox.TextChanged += (s, e) =>
        {
            string query = SubLineSearchBox.Text?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(query))
            {
                SubLineResultsListView.ItemsSource = null;
                return;
            }
            var cues = _subtitleService.LoadActiveSubtitleCues();
            SubLineResultsListView.ItemsSource = SubtitleService.SearchCues(cues, query);
        };

        SubLineResultsListView.ItemClick += (s, e) =>
        {
            if (e.ClickedItem is SubtitleCue cue && _mpv.IsReady)
            {
                _mpv.Seek(cue.StartSeconds);
                ShowToast($"Jumped to dialogue at {cue.TimestampLabel}");
            }
        };

        SearchOnlineSubButton.Click += (s, e) => SearchOnlineSubtitlesAsync();
        OnlineSubSearchBox.KeyDown += (s, e) =>
        {
            if (e.Key == VirtualKey.Enter)
            {
                e.Handled = true;
                SearchOnlineSubtitlesAsync();
            }
        };
        OnlineSubResultsListView.ItemClick += OnOnlineSubtitleResultClicked;
    }

    private void WireAudioDrawerEvents()
    {
        AudioTrackComboBox.SelectionChanged += (s, e) =>
        {
            if (_isUpdatingAudioUi) return;
            if (AudioTrackComboBox.SelectedItem is ComboBoxItem item && item.Tag is int trackId)
            {
                _audioService.SetAudioTrack(trackId);
                ShowToast(trackId > 0 ? $"Audio Track: #{trackId}" : "Audio: Muted");
            }
        };

        LoadExternalAudioButton.Click += (s, e) => PickAndAddAudioFile();

        AudioDeviceComboBox.SelectionChanged += (s, e) =>
        {
            if (_isApplyingConfig || _isUpdatingAudioUi) return;
            if (AudioDeviceComboBox.SelectedItem is ComboBoxItem item && item.Tag is string devName)
            {
                _audioService.SetAudioDevice(devName);
                ShowToast($"Audio Device: {item.Content}");
            }
        };

        AudioChannelsComboBox.SelectionChanged += (s, e) =>
        {
            if (_isApplyingConfig || _isUpdatingAudioUi) return;
            if (AudioChannelsComboBox.SelectedItem is ComboBoxItem item && item.Tag is string ch)
            {
                _audioService.SetAudioChannels(ch);
                _configService.Config.AudioChannels = _audioService.CurrentChannels;
                _configService.SaveDebounced();
                ShowToast($"Audio Channels: {item.Content}");
            }
        };

        // Audio Sync
        AudioDelayMinusButton.Click += (s, e) => { _audioService.AdjustDelay(-0.1); UpdateAudioDelayLabel(); };
        AudioDelayResetButton.Click += (s, e) => { _audioService.ResetDelay(); UpdateAudioDelayLabel(); };
        AudioDelayPlusButton.Click += (s, e) => { _audioService.AdjustDelay(+0.1); UpdateAudioDelayLabel(); };

        // 10-Band EQ Sliders
        for (int i = 0; i < _eqSliders.Length; i++)
        {
            int bandIndex = i;
            _eqSliders[bandIndex].ValueChanged += (s, e) =>
            {
                if (_isApplyingConfig || _isUpdatingEqUi) return;
                _audioService.SetBandGain(bandIndex, e.NewValue);
                _eqLabels[bandIndex].Text = $"{e.NewValue:+0.0;-0.0;0} dB";
                _configService.Config.EqualizerBands[bandIndex] = _audioService.EqualizerBands[bandIndex];
                _configService.SaveDebounced();
            };
        }

        ResetEqButton.Click += (s, e) =>
        {
            _isUpdatingEqUi = true;
            _audioService.ResetEqualizer();
            for (int i = 0; i < _eqSliders.Length; i++)
            {
                _eqSliders[i].Value = 0;
                _eqLabels[i].Text = "0 dB";
                _configService.Config.EqualizerBands[i] = 0;
            }
            EqPresetComboBox.SelectedIndex = 0;
            _isUpdatingEqUi = false;
            _configService.SaveDebounced();
            ShowToast("Equalizer reset to Flat");
        };

        EqPresetComboBox.SelectionChanged += (s, e) =>
        {
            if (_isApplyingConfig || _isUpdatingEqUi) return;
            if (EqPresetComboBox.SelectedItem is ComboBoxItem item && item.Tag is string preset)
            {
                _isUpdatingEqUi = true;
                _audioService.ApplyPreset(preset);
                for (int i = 0; i < _eqSliders.Length; i++)
                {
                    double gain = _audioService.EqualizerBands[i];
                    _eqSliders[i].Value = gain;
                    _eqLabels[i].Text = $"{gain:+0.0;-0.0;0} dB";
                    _configService.Config.EqualizerBands[i] = gain;
                }
                _isUpdatingEqUi = false;
                _configService.SaveDebounced();
                ShowToast($"EQ Preset: {preset}");
            }
        };

        NightModeToggle.Toggled += (s, e) =>
        {
            if (_isApplyingConfig || _isUpdatingAudioUi) return;
            _audioService.SetNightMode(NightModeToggle.IsOn);
            _configService.Config.NightMode = NightModeToggle.IsOn;
            _configService.SaveDebounced();
            ShowToast($"Night Mode: {(NightModeToggle.IsOn ? "Active" : "Off")}");
        };

        LoudnormToggle.Toggled += (s, e) =>
        {
            if (_isApplyingConfig || _isUpdatingAudioUi) return;
            _audioService.SetLoudnorm(LoudnormToggle.IsOn);
            _configService.Config.DialogueNormalization = LoudnormToggle.IsOn;
            _configService.SaveDebounced();
            ShowToast($"Dialogue Normalization: {(LoudnormToggle.IsOn ? "On (EBU R128)" : "Off")}");
        };

        PitchCorrectionToggle.Toggled += (s, e) =>
        {
            if (_isApplyingConfig || _isUpdatingAudioUi) return;
            _audioService.SetPitchCorrection(PitchCorrectionToggle.IsOn);
            _configService.Config.AudioPitchCorrection = PitchCorrectionToggle.IsOn;
            _configService.SaveDebounced();
            ShowToast($"Pitch Correction: {(PitchCorrectionToggle.IsOn ? "Enabled" : "Disabled")}");
        };
    }

    private void WireVideoDrawerEvents()
    {
        BrightnessSlider.ValueChanged += (s, e) =>
        {
            if (_isApplyingConfig || _isUpdatingVideoUi) return;
            int val = (int)e.NewValue;
            _videoFxService.SetBrightness(val);
            BrightnessLabelText.Text = $"{val:+0;-0;0}";
            _configService.Config.Brightness = val;
            _configService.SaveDebounced();
        };

        ContrastSlider.ValueChanged += (s, e) =>
        {
            if (_isApplyingConfig || _isUpdatingVideoUi) return;
            int val = (int)e.NewValue;
            _videoFxService.SetContrast(val);
            ContrastLabelText.Text = $"{val:+0;-0;0}";
            _configService.Config.Contrast = val;
            _configService.SaveDebounced();
        };

        SaturationSlider.ValueChanged += (s, e) =>
        {
            if (_isApplyingConfig || _isUpdatingVideoUi) return;
            int val = (int)e.NewValue;
            _videoFxService.SetSaturation(val);
            SaturationLabelText.Text = $"{val:+0;-0;0}";
            _configService.Config.Saturation = val;
            _configService.SaveDebounced();
        };

        GammaSlider.ValueChanged += (s, e) =>
        {
            if (_isApplyingConfig || _isUpdatingVideoUi) return;
            int val = (int)e.NewValue;
            _videoFxService.SetGamma(val);
            GammaLabelText.Text = $"{val:+0;-0;0}";
            _configService.Config.Gamma = val;
            _configService.SaveDebounced();
        };

        HueSlider.ValueChanged += (s, e) =>
        {
            if (_isApplyingConfig || _isUpdatingVideoUi) return;
            int val = (int)e.NewValue;
            _videoFxService.SetHue(val);
            HueLabelText.Text = $"{val:+0;-0;0}";
            _configService.Config.Hue = val;
            _configService.SaveDebounced();
        };

        ResetColorFxButton.Click += (s, e) =>
        {
            _isUpdatingVideoUi = true;
            _videoFxService.ResetColors();
            BrightnessSlider.Value = 0;
            ContrastSlider.Value = 0;
            SaturationSlider.Value = 0;
            GammaSlider.Value = 0;
            HueSlider.Value = 0;
            BrightnessLabelText.Text = "0";
            ContrastLabelText.Text = "0";
            SaturationLabelText.Text = "0";
            GammaLabelText.Text = "0";
            HueLabelText.Text = "0";
            _isUpdatingVideoUi = false;
            _configService.Config.Brightness = 0;
            _configService.Config.Contrast = 0;
            _configService.Config.Saturation = 0;
            _configService.Config.Gamma = 0;
            _configService.Config.Hue = 0;
            _configService.SaveDebounced();
            ShowToast("Color FX reset to default");
        };

        AspectComboBox.SelectionChanged += (s, e) =>
        {
            if (_isUpdatingVideoUi) return;
            if (AspectComboBox.SelectedItem is ComboBoxItem item && item.Tag is string ratio)
            {
                _videoFxService.SetAspectRatio(ratio);
                ShowToast($"Aspect Ratio: {item.Content}");
            }
        };

        ZoomSlider.ValueChanged += (s, e) =>
        {
            if (_isUpdatingVideoUi) return;
            _videoFxService.SetZoom(e.NewValue);
            ZoomLabelText.Text = $"{e.NewValue:+0.00;-0.00;0.00}×";
        };

        Rotate0Button.Click += (s, e) => { _videoFxService.SetRotation(0); ShowToast("Rotation: 0°"); };
        Rotate90Button.Click += (s, e) => { _videoFxService.SetRotation(90); ShowToast("Rotation: 90°"); };
        Rotate180Button.Click += (s, e) => { _videoFxService.SetRotation(180); ShowToast("Rotation: 180°"); };
        Rotate270Button.Click += (s, e) => { _videoFxService.SetRotation(270); ShowToast("Rotation: 270°"); };

        ShaderPresetComboBox.SelectionChanged += (s, e) =>
        {
            if (_isUpdatingVideoUi) return;
            if (ShaderPresetComboBox.SelectedItem is ComboBoxItem item && item.Tag is string preset)
            {
                _shaderService.ApplyPreset(preset);
                _configService.Config.ActiveShaderPreset = preset;
                _configService.SaveDebounced();
                ShowToast($"GPU Shader: {preset}");
            }
        };

        VideoRendererComboBox.SelectionChanged += (s, e) =>
        {
            if (_isApplyingConfig || _isUpdatingVideoUi) return;
            if (VideoRendererComboBox.SelectedItem is ComboBoxItem item && item.Tag is string vo)
            {
                _videoFxService.SetVideoRenderer(vo);
                _configService.Config.VideoRenderer = _videoFxService.CurrentRenderer;
                _configService.SaveDebounced();
                ShowToast($"Video Renderer: {_videoFxService.CurrentRenderer}");
            }
        };

        ToneMappingComboBox.SelectionChanged += (s, e) =>
        {
            if (_isApplyingConfig || _isUpdatingVideoUi) return;
            if (ToneMappingComboBox.SelectedItem is ComboBoxItem item && item.Tag is string algo)
            {
                _videoFxService.SetToneMapping(algo);
                _configService.Config.ToneMapping = _videoFxService.CurrentToneMapping;
                _configService.SaveDebounced();
                ShowToast($"HDR Tone Mapping: {_videoFxService.CurrentToneMapping}");
            }
        };

        HwdecComboBox.SelectionChanged += (s, e) =>
        {
            if (_isApplyingConfig || _isUpdatingVideoUi) return;
            if (HwdecComboBox.SelectedItem is ComboBoxItem item && item.Tag is string mode)
            {
                _videoFxService.SetHardwareDecoding(mode);
                _configService.Config.HardwareDecoding = _videoFxService.CurrentHwdec;
                _configService.SaveDebounced();
                ShowToast($"Hardware Decoder: {_videoFxService.CurrentHwdec}");
            }
        };

        DeinterlaceToggle.Toggled += (s, e) =>
        {
            if (_isApplyingConfig || _isUpdatingVideoUi) return;
            _videoFxService.SetDeinterlace(DeinterlaceToggle.IsOn);
            _configService.Config.Deinterlace = DeinterlaceToggle.IsOn;
            _configService.SaveDebounced();
            ShowToast($"Deinterlace: {(DeinterlaceToggle.IsOn ? "Active" : "Off")}");
        };

        SmoothMotionToggle.Toggled += (s, e) =>
        {
            if (_isApplyingConfig || _isUpdatingVideoUi) return;
            _videoFxService.SetSmoothMotion(SmoothMotionToggle.IsOn);
            _configService.Config.SmoothMotion = SmoothMotionToggle.IsOn;
            _configService.SaveDebounced();
            ShowToast($"Smooth Motion: {(SmoothMotionToggle.IsOn ? "Enabled (120Hz+)" : "Off")}");
        };

        ResetPanScanButton.Click += (s, e) =>
        {
            _videoFxService.ResetPanAndScan();
            UpdatePanScanUi();
            ShowToast("Pan & Scan reset to 0,0 (1.0x)");
        };

        PanXSlider.ValueChanged += (s, e) =>
        {
            if (_isUpdatingVideoUi) return;
            _videoFxService.SetPan(e.NewValue, _videoFxService.PanY);
            PanXLabelText.Text = $"{e.NewValue:+0.00;-0.00;0.00}";
        };

        PanYSlider.ValueChanged += (s, e) =>
        {
            if (_isUpdatingVideoUi) return;
            _videoFxService.SetPan(_videoFxService.PanX, e.NewValue);
            PanYLabelText.Text = $"{e.NewValue:+0.00;-0.00;0.00}";
        };

        ExportClipButton.Click += (s, e) => ExportClipOrGif(isGif: false);
        ExportGifButton.Click += (s, e) => ExportClipOrGif(isGif: true);
    }

    private void WireBookmarkDrawerEvents()
    {
        DrawerAddBookmarkButton.Click += (s, e) => AddCurrentTimeBookmark();

        CustomBookmarksListView.ItemClick += (s, e) =>
        {
            if (e.ClickedItem is CustomBookmark bookmark)
            {
                _mpv.Seek(bookmark.PositionSeconds);
                ShowToast($"Jumped to bookmark: {bookmark.FormattedPosition}");
            }
        };
        CustomBookmarksListView.IsItemClickEnabled = true;
    }

    private void WireStatsDrawerEvents()
    {
        RefreshStatsButton.Click += (s, e) => RefreshTechnicalStats();
    }

    // ──────────────────────────────────────────────────────────────────
    // Multi-Tab Drawer Architecture (6 Tabs)
    // ──────────────────────────────────────────────────────────────────

    private void OpenDrawerTab(int tabIndex)
    {
        _activeDrawerTab = tabIndex;

        // Ensure drawer column is expanded
        PlaylistColumn.Width = new GridLength(360);
        PlaylistDrawerBorder.Visibility = Visibility.Visible;

        // Switch active tab view panel
        PlaylistViewPanel.Visibility = (tabIndex == 0) ? Visibility.Visible : Visibility.Collapsed;
        SubtitlesViewPanel.Visibility = (tabIndex == 1) ? Visibility.Visible : Visibility.Collapsed;
        AudioEqViewPanel.Visibility = (tabIndex == 2) ? Visibility.Visible : Visibility.Collapsed;
        VideoViewPanel.Visibility = (tabIndex == 3) ? Visibility.Visible : Visibility.Collapsed;
        BookmarksViewPanel.Visibility = (tabIndex == 4) ? Visibility.Visible : Visibility.Collapsed;
        StatsViewPanel.Visibility = (tabIndex == 5) ? Visibility.Visible : Visibility.Collapsed;
        HistoryViewPanel.Visibility = (tabIndex == 6) ? Visibility.Visible : Visibility.Collapsed;

        // Update Tab Button Highlights
        UpdateTabButtonStyles();

        // Refresh dynamic view contents
        if (tabIndex == 0) UpdatePlaylistView();
        else if (tabIndex == 1) RefreshSubtitleDrawerUI();
        else if (tabIndex == 2) RefreshAudioDrawerUI();
        else if (tabIndex == 3) RefreshVideoFxUI();
        else if (tabIndex == 4) RefreshCustomBookmarksUI();
        else if (tabIndex == 5) RefreshTechnicalStats();
        else if (tabIndex == 6) RefreshHistoryUI();

        // Resync Win32 child HWND to new Viewport size (Airspace safety)
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal,
            PositionVideoWindow);
    }

    private void ToggleDrawerTab(int tabIndex)
    {
        bool isOpen = PlaylistColumn.Width.Value > 0;
        if (isOpen && _activeDrawerTab == tabIndex)
        {
            CloseDrawer();
        }
        else
        {
            OpenDrawerTab(tabIndex);
        }
    }

    private void CloseDrawer()
    {
        PlaylistColumn.Width = new GridLength(0);
        PlaylistDrawerBorder.Visibility = Visibility.Collapsed;

        // Resync Win32 child HWND to full width
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal,
            PositionVideoWindow);
    }

    private void UpdateTabButtonStyles()
    {
        var activeBg = GetThemeBrush("AnitaleSecondaryBrush");
        var trans = new SolidColorBrush(Colors.Transparent);
        var activeText = GetThemeBrush("AnitaleSecondaryTextBrush");
        var inactiveText = GetThemeBrush("AnitaleTextSecondaryBrush");

        DrawerTabPlaylistButton.Background = (_activeDrawerTab == 0) ? activeBg : trans;
        DrawerTabPlaylistButton.Foreground = (_activeDrawerTab == 0) ? activeText : inactiveText;

        DrawerTabSubtitlesButton.Background = (_activeDrawerTab == 1) ? activeBg : trans;
        DrawerTabSubtitlesButton.Foreground = (_activeDrawerTab == 1) ? activeText : inactiveText;

        DrawerTabAudioButton.Background = (_activeDrawerTab == 2) ? activeBg : trans;
        DrawerTabAudioButton.Foreground = (_activeDrawerTab == 2) ? activeText : inactiveText;

        DrawerTabVideoButton.Background = (_activeDrawerTab == 3) ? activeBg : trans;
        DrawerTabVideoButton.Foreground = (_activeDrawerTab == 3) ? activeText : inactiveText;

        DrawerTabBookmarksButton.Background = (_activeDrawerTab == 4) ? activeBg : trans;
        DrawerTabBookmarksButton.Foreground = (_activeDrawerTab == 4) ? activeText : inactiveText;

        DrawerTabStatsButton.Background = (_activeDrawerTab == 5) ? activeBg : trans;
        DrawerTabStatsButton.Foreground = (_activeDrawerTab == 5) ? activeText : inactiveText;

        DrawerTabHistoryButton.Background = (_activeDrawerTab == 6) ? activeBg : trans;
        DrawerTabHistoryButton.Foreground = (_activeDrawerTab == 6) ? activeText : inactiveText;
    }

    // ──────────────────────────────────────────────────────────────────
    // Subtitle & RTL UI Refresh
    // ──────────────────────────────────────────────────────────────────

    private void RefreshSubtitleDrawerUI()
    {
        _isUpdatingSubUi = true;
        try
        {
            _subtitleService.RefreshTracks();

            PrimarySubComboBox.Items.Clear();
            SecondarySubComboBox.Items.Clear();

            // None Option
            PrimarySubComboBox.Items.Add(new ComboBoxItem { Content = "None (Disabled)", Tag = 0 });
            SecondarySubComboBox.Items.Add(new ComboBoxItem { Content = "None (Disabled)", Tag = 0 });

            int primaryIdx = 0;
            int secondaryIdx = 0;

            string? activeSid = _mpv.GetProperty("sid");
            string? activeSecondarySid = _mpv.GetProperty("secondary-sid");

            int itemCounter = 1;
            foreach (var track in _subtitleService.SubtitleTracks)
            {
                var cbItem1 = new ComboBoxItem { Content = track.DisplayName, Tag = track.Id };
                var cbItem2 = new ComboBoxItem { Content = track.DisplayName, Tag = track.Id };

                PrimarySubComboBox.Items.Add(cbItem1);
                SecondarySubComboBox.Items.Add(cbItem2);

                if (activeSid == track.Id.ToString() || (activeSid != "no" && track.IsSelected))
                {
                    primaryIdx = itemCounter;
                }
                if (activeSecondarySid == track.Id.ToString())
                {
                    secondaryIdx = itemCounter;
                }

                itemCounter++;
            }

            PrimarySubComboBox.SelectedIndex = primaryIdx;
            SecondarySubComboBox.SelectedIndex = secondaryIdx;

            UpdateSubDelayLabel();

            if (!string.IsNullOrEmpty(_currentLoadedPath) && string.IsNullOrWhiteSpace(OnlineSubSearchBox.Text))
            {
                var parsed = OnlineSubtitleService.ParseSearchQuery(_currentLoadedPath);
                if (!string.IsNullOrWhiteSpace(parsed.Title))
                {
                    OnlineSubSearchBox.Text = parsed.Title;
                }
            }
        }
        finally
        {
            _isUpdatingSubUi = false;
        }
    }

    private async void SearchOnlineSubtitlesAsync()
    {
        string rawQuery = OnlineSubSearchBox.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(rawQuery) && !string.IsNullOrEmpty(_currentLoadedPath))
        {
            rawQuery = OnlineSubtitleService.ParseSearchQuery(_currentLoadedPath).Title;
            OnlineSubSearchBox.Text = rawQuery;
        }

        if (string.IsNullOrWhiteSpace(rawQuery))
        {
            OnlineSubStatusText.Text = "Enter a movie or series title first.";
            return;
        }

        var parsed = OnlineSubtitleService.ParseSearchQuery(!string.IsNullOrEmpty(_currentLoadedPath) ? _currentLoadedPath : rawQuery);
        string lang = (OnlineSubLangComboBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "fa";

        SearchOnlineSubButton.IsEnabled = false;
        OnlineSubStatusText.Text = $"Searching subtitles for \"{rawQuery}\"...";
        OnlineSubResultsListView.ItemsSource = null;

        try
        {
            var results = await _onlineSubtitleService.SearchAsync(
                rawQuery,
                lang,
                _configService.Config.SubdlApiKey,
                parsed.Season,
                parsed.Episode);

            OnlineSubResultsListView.ItemsSource = results;
            OnlineSubStatusText.Text = results.Count > 0
                ? $"Found {results.Count} subtitle(s). Click one to download & load."
                : "No subtitles found. Try simplifying the title or adding a SubDL API key.";
        }
        catch (Exception ex)
        {
            OnlineSubStatusText.Text = $"Search failed: {ex.Message}";
        }
        finally
        {
            SearchOnlineSubButton.IsEnabled = true;
        }
    }

    private async void OnOnlineSubtitleResultClicked(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not OnlineSubtitleResult item) return;

        string targetDir = (!string.IsNullOrEmpty(_currentLoadedPath) && File.Exists(_currentLoadedPath))
            ? (Path.GetDirectoryName(_currentLoadedPath) ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SS Player", "subs"))
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SS Player", "subs");

        string baseName = (!string.IsNullOrEmpty(_currentLoadedPath) && File.Exists(_currentLoadedPath))
            ? Path.GetFileNameWithoutExtension(_currentLoadedPath)
            : "subtitle";

        OnlineSubStatusText.Text = $"Downloading \"{item.Title}\"...";
        string? savedPath = await _onlineSubtitleService.DownloadAndExtractAsync(item, targetDir, baseName);

        if (string.IsNullOrEmpty(savedPath) || !File.Exists(savedPath))
        {
            OnlineSubStatusText.Text = "Download failed or archive had no supported subtitle file.";
            ShowToast("Failed to download online subtitle", InfoBarSeverity.Warning);
            return;
        }

        bool isPersian = item.Language.Contains("Persian", StringComparison.OrdinalIgnoreCase)
            || item.Language.Contains("Farsi", StringComparison.OrdinalIgnoreCase)
            || item.Language.Equals("fa", StringComparison.OrdinalIgnoreCase);

        if (isPersian)
        {
            var (fixedPath, _) = SubtitleService.FixPersianFile(savedPath);
            if (!string.IsNullOrEmpty(fixedPath))
                savedPath = fixedPath;
        }

        _subtitleService.AddExternalSubtitle(savedPath);
        RefreshSubtitleDrawerUI();
        OnlineSubStatusText.Text = $"Loaded: {Path.GetFileName(savedPath)}";
        ShowToast($"Loaded subtitle: {Path.GetFileName(savedPath)}");
    }

    private void UpdateSubDelayLabel()
    {
        SubDelayLabelText.Text = $"{_subtitleService.DelaySeconds:+0.000;-0.000;0.000} s (, / . / /)";
    }

    private async void PickAndAddSubtitleFile()
    {
        var picker = new FileOpenPicker();
        InitializeWithWindow.Initialize(picker, _mainHwnd);
        picker.SuggestedStartLocation = PickerLocationId.VideosLibrary;
        picker.FileTypeFilter.Add(".srt");
        picker.FileTypeFilter.Add(".ass");
        picker.FileTypeFilter.Add(".ssa");
        picker.FileTypeFilter.Add(".vtt");
        picker.FileTypeFilter.Add(".sub");

        var file = await picker.PickSingleFileAsync();
        if (file != null)
        {
            _subtitleService.AddExternalSubtitle(file.Path);
            RefreshSubtitleDrawerUI();
            ShowToast($"Loaded subtitle: {file.Name}");
        }
    }

    // ──────────────────────────────────────────────────────────────────
    // Audio & 10-Band EQ UI Refresh
    // ──────────────────────────────────────────────────────────────────

    private void RefreshAudioDrawerUI()
    {
        _isUpdatingAudioUi = true;
        try
        {
            _audioService.RefreshTracks();

            AudioTrackComboBox.Items.Clear();
            AudioTrackComboBox.Items.Add(new ComboBoxItem { Content = "None (Muted)", Tag = 0 });

            int selectedIdx = 0;
            string? activeAid = _mpv.GetProperty("aid");

            int itemCounter = 1;
            foreach (var track in _audioService.AudioTracks)
            {
                var cbItem = new ComboBoxItem { Content = track.DisplayName, Tag = track.Id };
                AudioTrackComboBox.Items.Add(cbItem);

                if (activeAid == track.Id.ToString() || (activeAid != "no" && track.IsSelected))
                {
                    selectedIdx = itemCounter;
                }
                itemCounter++;
            }

            AudioTrackComboBox.SelectedIndex = selectedIdx;

            // Populate output audio devices
            AudioDeviceComboBox.Items.Clear();
            string activeDev = _mpv.GetProperty("audio-device") ?? _audioService.CurrentAudioDevice;
            var devices = _audioService.GetAudioDevices();
            int devIdx = 0;
            for (int d = 0; d < devices.Count; d++)
            {
                AudioDeviceComboBox.Items.Add(new ComboBoxItem { Content = devices[d].Description, Tag = devices[d].Name });
                if (string.Equals(devices[d].Name, activeDev, StringComparison.OrdinalIgnoreCase))
                {
                    devIdx = d;
                }
            }
            if (AudioDeviceComboBox.Items.Count == 0)
            {
                AudioDeviceComboBox.Items.Add(new ComboBoxItem { Content = "Default Windows Audio Device", Tag = "auto" });
            }
            AudioDeviceComboBox.SelectedIndex = devIdx;

            UpdateAudioDelayLabel();
        }
        finally
        {
            _isUpdatingAudioUi = false;
        }
    }

    private void UpdateAudioDelayLabel()
    {
        AudioDelayLabelText.Text = $"{_audioService.DelaySeconds * 1000:+0;-0;0} ms";
    }

    private async void PickAndAddAudioFile()
    {
        var picker = new FileOpenPicker();
        InitializeWithWindow.Initialize(picker, _mainHwnd);
        picker.SuggestedStartLocation = PickerLocationId.MusicLibrary;
        picker.FileTypeFilter.Add(".mp3");
        picker.FileTypeFilter.Add(".m4a");
        picker.FileTypeFilter.Add(".aac");
        picker.FileTypeFilter.Add(".flac");
        picker.FileTypeFilter.Add(".wav");
        picker.FileTypeFilter.Add(".ogg");

        var file = await picker.PickSingleFileAsync();
        if (file != null)
        {
            _audioService.AddExternalAudio(file.Path);
            RefreshAudioDrawerUI();
            ShowToast($"Loaded audio track: {file.Name}");
        }
    }

    // ──────────────────────────────────────────────────────────────────
    // Video Color FX UI Refresh
    // ──────────────────────────────────────────────────────────────────

    private void RefreshVideoFxUI()
    {
        _isUpdatingVideoUi = true;
        try
        {
            BrightnessSlider.Value = _videoFxService.Brightness;
            ContrastSlider.Value = _videoFxService.Contrast;
            SaturationSlider.Value = _videoFxService.Saturation;
            GammaSlider.Value = _videoFxService.Gamma;
            HueSlider.Value = _videoFxService.Hue;
            ZoomSlider.Value = _videoFxService.Zoom;

            BrightnessLabelText.Text = $"{_videoFxService.Brightness:+0;-0;0}";
            ContrastLabelText.Text = $"{_videoFxService.Contrast:+0;-0;0}";
            SaturationLabelText.Text = $"{_videoFxService.Saturation:+0;-0;0}";
            GammaLabelText.Text = $"{_videoFxService.Gamma:+0;-0;0}";
            HueLabelText.Text = $"{_videoFxService.Hue:+0;-0;0}";
            ZoomLabelText.Text = $"{_videoFxService.Zoom:+0.00;-0.00;0.00}×";
        }
        finally
        {
            _isUpdatingVideoUi = false;
        }
    }

    // ──────────────────────────────────────────────────────────────────
    // Custom Bookmarks UI Refresh
    // ──────────────────────────────────────────────────────────────────

    private void RefreshCustomBookmarksUI()
    {
        var marks = _bookmarkService.LoadCustomBookmarks(_currentLoadedPath);
        CustomBookmarksListView.ItemsSource = null;
        CustomBookmarksListView.ItemsSource = marks;
    }

    private void AddCurrentTimeBookmark()
    {
        if (string.IsNullOrWhiteSpace(_currentLoadedPath))
        {
            ShowToast("No media playing to bookmark", InfoBarSeverity.Warning);
            return;
        }

        string? timeProp = _mpv.GetProperty("time-pos");
        if (double.TryParse(timeProp, NumberStyles.Number, CultureInfo.InvariantCulture, out double pos))
        {
            string title = TitleBarMediaTitle.Text;
            if (string.IsNullOrEmpty(title))
                title = Path.GetFileName(_currentLoadedPath);

            var bookmark = new CustomBookmark
            {
                FilePathOrUrl = _currentLoadedPath,
                Title = title,
                PositionSeconds = pos,
                Note = $"Bookmark at {FormatTime(pos)}"
            };

            _bookmarkService.AddCustomBookmark(bookmark);
            RefreshCustomBookmarksUI();
            ShowToast($"Bookmark added at {FormatTime(pos)}");

            if (PlaylistColumn.Width.Value > 0 && _activeDrawerTab != 4)
            {
                OpenDrawerTab(4);
            }
        }
    }

    // ──────────────────────────────────────────────────────────────────
    // Technical Stats Diagnostics
    // ──────────────────────────────────────────────────────────────────

    private void RefreshTechnicalStats()
    {
        if (!_mpv.IsReady) return;

        // Video
        string? vCodec = _mpv.GetProperty("video-codec") ?? _mpv.GetProperty("video-format");
        string? width = _mpv.GetProperty("width");
        string? height = _mpv.GetProperty("height");
        string? contFps = _mpv.GetProperty("container-fps");
        string? playFps = _mpv.GetProperty("estimated-vf-fps");
        string? vBitrate = _mpv.GetProperty("video-bitrate");
        string? hwdec = _mpv.GetProperty("hwdec-current");

        StatsVideoCodecText.Text = string.IsNullOrEmpty(vCodec) ? "None" : vCodec.ToUpperInvariant();
        StatsResolutionText.Text = (!string.IsNullOrEmpty(width) && !string.IsNullOrEmpty(height))
            ? $"{width} × {height}"
            : "-";
        StatsContainerFpsText.Text = !string.IsNullOrEmpty(contFps) ? $"{contFps} fps" : "-";
        StatsPlaybackFpsText.Text = !string.IsNullOrEmpty(playFps) ? $"{playFps} fps" : "-";

        if (double.TryParse(vBitrate, NumberStyles.Number, CultureInfo.InvariantCulture, out double vBps))
        {
            StatsVideoBitrateText.Text = $"{vBps / 1000.0:F0} kbps";
        }
        else
        {
            StatsVideoBitrateText.Text = "-";
        }

        StatsHwdecText.Text = string.IsNullOrEmpty(hwdec) || hwdec == "no" ? "Software" : hwdec.ToUpperInvariant();

        // Audio
        string? aCodec = _mpv.GetProperty("audio-codec") ?? _mpv.GetProperty("audio-codec-name");
        string? channels = _mpv.GetProperty("audio-params/channels");
        string? samplerate = _mpv.GetProperty("audio-params/samplerate");
        string? aBitrate = _mpv.GetProperty("audio-bitrate");

        StatsAudioCodecText.Text = string.IsNullOrEmpty(aCodec) ? "None" : aCodec.ToUpperInvariant();
        StatsAudioChannelsText.Text = !string.IsNullOrEmpty(channels) ? $"{channels} Channels" : "-";
        StatsAudioSampleRateText.Text = !string.IsNullOrEmpty(samplerate) ? $"{samplerate} Hz" : "-";

        if (double.TryParse(aBitrate, NumberStyles.Number, CultureInfo.InvariantCulture, out double aBps))
        {
            StatsAudioBitrateText.Text = $"{aBps / 1000.0:F0} kbps";
        }
        else
        {
            StatsAudioBitrateText.Text = "-";
        }

        // Output & Dropped frames
        string? format = _mpv.GetProperty("file-format");
        string? dropped = _mpv.GetProperty("vo-drop-frame-count") ?? _mpv.GetProperty("frame-drop-count");

        StatsFormatText.Text = string.IsNullOrEmpty(format) ? "-" : format.ToUpperInvariant();
        StatsDroppedFramesText.Text = string.IsNullOrEmpty(dropped) ? "0" : dropped;
    }

    // ──────────────────────────────────────────────────────────────────
    // Power-User Features: A-B Loop, Screenshot, Frame Step
    // ──────────────────────────────────────────────────────────────────

    private async void SaveThumbnailSheet()
    {
        if (string.IsNullOrEmpty(_currentLoadedPath) || _currentDur <= 0)
        {
            ShowToast("Cannot generate thumbnail sheet: No active video loaded");
            return;
        }

        ShowToast("Generating 4×4 Thumbnail Sheet... please wait");
        string? result = await _thumbnailService.GenerateContactSheetAsync(_currentLoadedPath, _currentDur);
        if (!string.IsNullOrEmpty(result) && File.Exists(result))
        {
            ShowToast($"Thumbnail sheet saved: {Path.GetFileName(result)}");
        }
        else
        {
            ShowToast("Failed to generate thumbnail sheet: ffmpeg unavailable or failed", InfoBarSeverity.Error);
        }
    }

    private void UpdatePlaylistView()
    {
        if (_configService.Config.CleanMediaTitles)
        {
            foreach (var item in _playlistService.Items)
            {
                if (!item.IsStream && string.IsNullOrEmpty(item.GroupTitle) && File.Exists(item.FilePathOrUrl))
                {
                    item.Title = _mediaWallService.CleanTitle(item.FilePathOrUrl);
                }
            }
        }

        // Rebuild dynamic M3U IPTV groups filter cleanly
        string prevGroup = _playlistGroupFilter;
        PlaylistGroupComboBox.Items.Clear();
        PlaylistGroupComboBox.Items.Add(new ComboBoxItem { Content = "All Groups", Tag = "ALL" });
        var groups = _playlistService.Items
            .Select(i => i.GroupTitle)
            .Where(g => !string.IsNullOrWhiteSpace(g))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g)
            .ToList();
        int selIdx = 0;
        for (int g = 0; g < groups.Count; g++)
        {
            PlaylistGroupComboBox.Items.Add(new ComboBoxItem { Content = groups[g], Tag = groups[g] });
            if (string.Equals(groups[g], prevGroup, StringComparison.OrdinalIgnoreCase))
            {
                selIdx = g + 1;
            }
        }
        PlaylistGroupComboBox.SelectedIndex = selIdx;

        UpdatePlaylistFillerBadgesFromCache();
        FilterPlaylist(PlaylistSearchBox?.Text ?? string.Empty);
        DrawerTabPlaylistText.Text = $"List ({_playlistService.Items.Count})";
        UpdatePlaylistSelection();
        if (_currentShellPage == "Queue")
        {
            RefreshQueuePage();
        }
    }

    private void UpdatePlaylistFillerBadgesFromCache()
    {
        foreach (var item in _playlistService.Items)
        {
            if (item.IsStream || string.IsNullOrWhiteSpace(item.FilePathOrUrl))
            {
                if (item.HasFillerBadge)
                    item.SetFillerInfo(null);
                continue;
            }

            var cached = _anitaleFillerService.TryGetCachedEpisodeFiller(item.FilePathOrUrl);
            if (cached != null)
            {
                item.SetFillerInfo(cached);
            }
        }
    }

    private void RefreshPlaylistFillerBadgeThemes()
    {
        foreach (var item in _playlistService.Items)
        {
            item.NotifyFillerThemeChanged();
        }
    }

    private void UpdatePlaylistSelection()
    {
        if (_playlistService.CurrentIndex >= 0 && _playlistService.CurrentIndex < _playlistService.Items.Count)
        {
            PlaylistListView.SelectedIndex = _playlistService.CurrentIndex;
        }
    }

    private void FilterPlaylist(string query)
    {
        IEnumerable<PlaylistItem> filtered = _playlistService.Items;
        if (!string.Equals(_playlistGroupFilter, "ALL", StringComparison.OrdinalIgnoreCase))
        {
            filtered = filtered.Where(item => string.Equals(item.GroupTitle, _playlistGroupFilter, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(query))
        {
            filtered = filtered.Where(item => item.Title.Contains(query, StringComparison.OrdinalIgnoreCase));
        }

        PlaylistListView.ItemsSource = null;
        PlaylistListView.ItemsSource = filtered.ToList();
    }

    // ──────────────────────────────────────────────────────────────────
    // File / Folder / IPTV Pickers & Stream Dialog
    // ──────────────────────────────────────────────────────────────────

    private async void PickAndAddPlaylistFiles()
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
        picker.FileTypeFilter.Add(".mp3");
        picker.FileTypeFilter.Add("*");

        var files = await picker.PickMultipleFilesAsync();
        if (files != null && files.Count > 0)
        {
            _playlistService.AddFiles(files.Select(f => f.Path));
            UpdatePlaylistView();
            ShowToast($"Added {files.Count} files to playlist");
        }
    }

    private async void PickAndAddPlaylistFolder()
    {
        var picker = new FolderPicker();
        InitializeWithWindow.Initialize(picker, _mainHwnd);
        picker.SuggestedStartLocation = PickerLocationId.VideosLibrary;
        picker.FileTypeFilter.Add("*");

        var folder = await picker.PickSingleFolderAsync();
        if (folder != null)
        {
            int oldCount = _playlistService.Items.Count;
            _playlistService.AddFolder(folder.Path);
            int added = _playlistService.Items.Count - oldCount;
            UpdatePlaylistView();
            ShowToast($"Added {added} media files from folder");
        }
    }

    private async void FixPersianSubtitleAction()
    {
        var picker = new FileOpenPicker();
        InitializeWithWindow.Initialize(picker, _mainHwnd);
        picker.ViewMode = PickerViewMode.List;
        picker.SuggestedStartLocation = PickerLocationId.VideosLibrary;
        picker.FileTypeFilter.Add(".srt");
        picker.FileTypeFilter.Add(".ass");
        picker.FileTypeFilter.Add(".ssa");
        picker.FileTypeFilter.Add(".vtt");

        var file = await picker.PickSingleFileAsync();
        if (file != null)
        {
            var (outputPath, wasConverted) = SubtitleService.FixPersianFile(file.Path);
            if (wasConverted)
            {
                ShowToast($"Converted CP1256 to UTF-8: {Path.GetFileName(outputPath)}");
                _subtitleService.AddExternalSubtitle(outputPath);
                RefreshSubtitleDrawerUI();
            }
            else
            {
                ShowToast($"Subtitle is already valid UTF-8: {Path.GetFileName(file.Path)}");
                _subtitleService.AddExternalSubtitle(file.Path);
                RefreshSubtitleDrawerUI();
            }
        }
    }

    private async void ExportClipOrGif(bool isGif)
    {
        if (string.IsNullOrWhiteSpace(_currentLoadedPath) || !File.Exists(_currentLoadedPath))
        {
            ShowToast("No local video loaded to export", InfoBarSeverity.Warning);
            return;
        }

        if (_abLoopState != 2 || _abLoopPosB <= _abLoopPosA)
        {
            ShowToast("Please set an active A-B loop first using 'L' (Point A and Point B)", InfoBarSeverity.Warning);
            return;
        }

        double duration = _abLoopPosB - _abLoopPosA;
        if (duration < 0.5)
        {
            ShowToast("A-B loop slice is too short (min 0.5s)", InfoBarSeverity.Warning);
            return;
        }

        string typeName = isGif ? "GIF" : "MP4 Clip";
        ShowToast($"Exporting {typeName} ({duration:F1}s)... Please wait.", InfoBarSeverity.Informational);

        string? burnSub = (!isGif && BurnSubExportCheckBox.IsChecked == true)
            ? _subtitleService.GetActiveExternalSubtitlePath()
            : null;
        string? outPath = await _thumbnailService.ExportClipAsync(_currentLoadedPath, _abLoopPosA, _abLoopPosB, isGif, burnSubtitlePath: burnSub);
        if (!string.IsNullOrEmpty(outPath) && File.Exists(outPath))
        {
            ShowToast($"Exported: {Path.GetFileName(outPath)}");
        }
        else
        {
            ShowToast($"Failed to export {typeName}: ffmpeg unavailable or export failed", InfoBarSeverity.Error);
        }
    }

    private void UpdatePanScanUi()
    {
        _isUpdatingVideoUi = true;
        PanXSlider.Value = _videoFxService.PanX;
        PanYSlider.Value = _videoFxService.PanY;
        ZoomSlider.Value = _videoFxService.Zoom;
        PanXLabelText.Text = $"{_videoFxService.PanX:+0.00;-0.00;0.00}";
        PanYLabelText.Text = $"{_videoFxService.PanY:+0.00;-0.00;0.00}";
        ZoomLabelText.Text = $"{_videoFxService.Zoom:+0.00;-0.00;0.00}×";
        _isUpdatingVideoUi = false;
        _mpv.ShowOsd($"Pan: ({_videoFxService.PanX:F2}, {_videoFxService.PanY:F2}) Zoom: {_videoFxService.Zoom:F2}x");
    }

    private void SelectShaderPresetInUi(string preset)
    {
        _isUpdatingVideoUi = true;
        foreach (var item in ShaderPresetComboBox.Items.OfType<ComboBoxItem>())
        {
            if (item.Tag is string tag && string.Equals(tag, preset, StringComparison.OrdinalIgnoreCase))
            {
                ShaderPresetComboBox.SelectedItem = item;
                break;
            }
        }
        _isUpdatingVideoUi = false;
    }

    private void SelectVideoRendererInUi(string renderer)
    {
        _isUpdatingVideoUi = true;
        foreach (var item in VideoRendererComboBox.Items.OfType<ComboBoxItem>())
        {
            if (item.Tag is string tag && string.Equals(tag, renderer, StringComparison.OrdinalIgnoreCase))
            {
                VideoRendererComboBox.SelectedItem = item;
                break;
            }
        }
        _isUpdatingVideoUi = false;
    }

    private void SelectToneMappingInUi(string algorithm)
    {
        _isUpdatingVideoUi = true;
        SelectComboTag(ToneMappingComboBox, algorithm);
        _isUpdatingVideoUi = false;
    }

    private static void SelectComboTag(ComboBox combo, string? tagValue)
    {
        if (combo == null || string.IsNullOrEmpty(tagValue)) return;
        foreach (var item in combo.Items.OfType<ComboBoxItem>())
        {
            if (item.Tag is string tag && string.Equals(tag, tagValue, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedItem = item;
                return;
            }
        }
    }

    // ──────────────────────────────────────────────────────────────────
    // Watch History & Favorites
    // ──────────────────────────────────────────────────────────────────

    private void WireHistoryDrawerEvents()
    {
        HistorySearchBox.TextChanged += (s, e) => RefreshHistoryUI();

        HistoryFilterAllButton.Click += (s, e) =>
        {
            _historyFilterFavoritesOnly = false;
            UpdateHistoryFilterUi();
            RefreshHistoryUI();
        };

        HistoryFilterFavButton.Click += (s, e) =>
        {
            _historyFilterFavoritesOnly = true;
            UpdateHistoryFilterUi();
            RefreshHistoryUI();
        };

        HistoryListView.ItemClick += (s, e) =>
        {
            if (e.ClickedItem is HistoryItem item)
            {
                OpenFile(item.FilePathOrUrl, item.PositionSeconds);
            }
        };

        ToggleFavoriteButton.Click += (s, e) =>
        {
            if (HistoryListView.SelectedItem is HistoryItem item)
            {
                bool fav = _historyService.ToggleFavorite(item.FilePathOrUrl);
                RefreshHistoryUI();
                ShowToast(fav ? $"Added to Favorites: {item.Title}" : $"Removed from Favorites: {item.Title}");
            }
            else
            {
                ShowToast("Select an item in history to favorite", InfoBarSeverity.Warning);
            }
        };

        ClearHistoryButton.Click += (s, e) =>
        {
            _historyService.Clear(keepFavorites: true);
            RefreshHistoryUI();
            ShowToast("History cleared (Favorites preserved)");
        };

        _historyService.HistoryChanged += () =>
        {
            DispatcherQueue.TryEnqueue(RefreshHistoryUI);
        };
    }

    private void RefreshHistoryUI()
    {
        string? filter = HistorySearchBox?.Text;
        var items = _historyService.GetHistory(filter, _historyFilterFavoritesOnly, _historyTimeScope);
        if (HistoryListView != null)
        {
            HistoryListView.ItemsSource = items;
        }
        if (HistorySummaryText != null)
        {
            double totalSec = _historyService.GetTotalWatchedSeconds();
            var ts = TimeSpan.FromSeconds(totalSec);
            HistorySummaryText.Text = $"{items.Count} item(s) • Total Watch Time: {(int)ts.TotalHours}h {ts.Minutes}m";
        }
    }

    private void UpdateHistoryFilterUi()
    {
        var activeBg = GetThemeBrush("AnitaleSecondaryBrush");
        var trans = new SolidColorBrush(Colors.Transparent);
        var activeText = GetThemeBrush("AnitaleSecondaryTextBrush");
        var inactiveText = GetThemeBrush("AnitaleTextSecondaryBrush");

        HistoryFilterAllButton.Background = !_historyFilterFavoritesOnly ? activeBg : trans;
        HistoryFilterAllButton.Foreground = !_historyFilterFavoritesOnly ? activeText : inactiveText;

        HistoryFilterFavButton.Background = _historyFilterFavoritesOnly ? activeBg : trans;
        HistoryFilterFavButton.Foreground = _historyFilterFavoritesOnly ? activeText : inactiveText;
    }

}
