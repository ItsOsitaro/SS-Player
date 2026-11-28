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
    // ──────────────────────────────────────────────────────────────────
    // Native WinUI 3 Context Menu
    // ──────────────────────────────────────────────────────────────────

    private void BuildVideoContextMenu()
    {
        _videoContextMenu = new MenuFlyout();

        var openFileItem = new MenuFlyoutItem { Text = "Open File... (Ctrl+O)" };
        openFileItem.Click += (s, e) => PickAndOpenFile();
        _videoContextMenu.Items.Add(openFileItem);

        var openUrlItem = new MenuFlyoutItem { Text = "Open URL / Stream... (Ctrl+U)" };
        openUrlItem.Click += (s, e) => ShowStreamUrlDialog();
        _videoContextMenu.Items.Add(openUrlItem);

        _videoContextMenu.Items.Add(new MenuFlyoutSeparator());

        var playlistItem = new MenuFlyoutItem { Text = "Playlist (F6 / Ctrl+L)" };
        playlistItem.Click += (s, e) => ToggleDrawerTab(0);
        _videoContextMenu.Items.Add(playlistItem);

        var subItem = new MenuFlyoutItem { Text = "Subtitles & RTL (V / Alt+H)" };
        subItem.Click += (s, e) => ToggleDrawerTab(1);
        _videoContextMenu.Items.Add(subItem);

        var audioItem = new MenuFlyoutItem { Text = "Audio & 10-Band EQ (Shift+E / Ctrl+A)" };
        audioItem.Click += (s, e) => ToggleDrawerTab(2);
        _videoContextMenu.Items.Add(audioItem);

        var videoFxItem = new MenuFlyoutItem { Text = "Video Color FX & Aspect (Q..O / A)" };
        videoFxItem.Click += (s, e) => ToggleDrawerTab(3);
        _videoContextMenu.Items.Add(videoFxItem);

        var historyItem = new MenuFlyoutItem { Text = "History & Favorites (Ctrl+H)" };
        historyItem.Click += (s, e) => ToggleDrawerTab(6);
        _videoContextMenu.Items.Add(historyItem);

        _videoContextMenu.Items.Add(new MenuFlyoutSeparator());

        // Speed Submenu
        var speedSub = new MenuFlyoutSubItem { Text = "Playback Speed" };
        foreach (var spd in new[] { "0.5", "0.75", "1.0", "1.25", "1.5", "2.0" })
        {
            var mi = new MenuFlyoutItem { Text = $"{spd}×", Tag = spd };
            mi.Click += (s, e) =>
            {
                if (double.TryParse(spd, NumberStyles.Number, CultureInfo.InvariantCulture, out double val))
                    SetPlaybackSpeed(val);
            };
            speedSub.Items.Add(mi);
        }
        _videoContextMenu.Items.Add(speedSub);

        // Aspect Ratio Submenu
        var aspectSub = new MenuFlyoutSubItem { Text = "Aspect Ratio" };
        for (int i = 0; i < VideoFxService.AspectRatioOptions.Length; i++)
        {
            string ratio = VideoFxService.AspectRatioOptions[i];
            string label = VideoFxService.AspectRatioLabels[i];
            var mi = new MenuFlyoutItem { Text = label, Tag = ratio };
            mi.Click += (s, e) =>
            {
                _videoFxService.SetAspectRatio(ratio);
                ShowToast($"Aspect Ratio: {label}");
            };
            aspectSub.Items.Add(mi);
        }
        _videoContextMenu.Items.Add(aspectSub);

        _videoContextMenu.Items.Add(new MenuFlyoutSeparator());

        var abLoopItem = new MenuFlyoutItem { Text = "A-B Repeat Loop (L / \\)" };
        abLoopItem.Click += (s, e) => ToggleAbLoop();
        _videoContextMenu.Items.Add(abLoopItem);

        var screenshotItem = new MenuFlyoutItem { Text = "Take Screenshot (Ctrl+E / S)" };
        screenshotItem.Click += (s, e) => TakeScreenshot();
        _videoContextMenu.Items.Add(screenshotItem);

        var sheetItem = new MenuFlyoutItem { Text = "Save 4×4 Thumbnail Sheet (Ctrl+Alt+E)" };
        sheetItem.Click += (s, e) => SaveThumbnailSheet();
        _videoContextMenu.Items.Add(sheetItem);

        var autoFitItem = new MenuFlyoutItem { Text = "Auto-Fit Window (Ctrl+0 / 5)" };
        autoFitItem.Click += (s, e) => AutoFitWindow();
        _videoContextMenu.Items.Add(autoFitItem);

        var prevChapItem = new MenuFlyoutItem { Text = "Previous Chapter (Shift+PageUp)" };
        prevChapItem.Click += (s, e) => { _mpv.PreviousChapter(); _mpv.ShowOsd("Chapter: Previous"); };
        _videoContextMenu.Items.Add(prevChapItem);

        var nextChapItem = new MenuFlyoutItem { Text = "Next Chapter (Shift+PageDown)" };
        nextChapItem.Click += (s, e) => { _mpv.NextChapter(); _mpv.ShowOsd("Chapter: Next"); };
        _videoContextMenu.Items.Add(nextChapItem);

        var themeItem = new MenuFlyoutItem { Text = "Toggle Theme (Mica / OLED)" };
        themeItem.Click += (s, e) => ToggleTheme();
        _videoContextMenu.Items.Add(themeItem);

        var miniPlayerItem = new MenuFlyoutItem { Text = "Mini-Player / PiP (Ctrl+M)" };
        miniPlayerItem.Click += (s, e) => ToggleMiniPlayer();
        _videoContextMenu.Items.Add(miniPlayerItem);

        var fsItem = new MenuFlyoutItem { Text = "Fullscreen (Enter / F)" };
        fsItem.Click += (s, e) => ToggleFullscreen();
        _videoContextMenu.Items.Add(fsItem);

        _videoContextMenu.Items.Add(new MenuFlyoutSeparator());

        var quitItem = new MenuFlyoutItem { Text = "Quit (Alt+F4)" };
        quitItem.Click += (s, e) => Application.Current.Exit();
        _videoContextMenu.Items.Add(quitItem);
    }

    private void ShowVideoContextMenu(int screenX, int screenY)
    {
        var pt = new Win32.POINT { X = screenX, Y = screenY };
        Win32.ScreenToClient(_mainHwnd, ref pt);
        double scale = DpiHelper.GetDpiScale(this);
        double dipX = pt.X / scale;
        double dipY = pt.Y / scale;

        _videoContextMenu.ShowAt(RootGrid, new FlyoutShowOptions
        {
            Position = new Windows.Foundation.Point(dipX, dipY)
        });
    }

    // ──────────────────────────────────────────────────────────────────
    // Subclassed Video HWND Mouse Handling
    // ──────────────────────────────────────────────────────────────────

    private void OnVideoMouseMessage(uint msg, int x, int y, int wheelDelta)
    {
        if (_isKidLocked && msg != Win32.WM_MOUSEMOVE)
        {
            return;
        }

        switch (msg)
        {
            case Win32.WM_MOUSEMOVE:
                if (_layoutController.IsFullscreen)
                {
                    DispatcherQueue.TryEnqueue(WakeFullscreenHud);
                }
                else if (_layoutController.IsMiniPlayer)
                {
                    DispatcherQueue.TryEnqueue(WakeMiniPlayerOverlay);
                }
                break;

            case Win32.WM_MOUSEWHEEL:
                DispatcherQueue.TryEnqueue(() =>
                {
                    double scale = DpiHelper.GetDpiScaleForHwnd(_mainHwnd);
                    int logicalW = (int)Math.Max(300, VideoViewport.ActualWidth > 0 ? VideoViewport.ActualWidth : 900);
                    int logicalX = (int)(x / Math.Max(0.5, scale));

                    // Left 1/3 zone adjusts Brightness; center/right adjusts Volume
                    if (logicalX < logicalW / 3)
                    {
                        int newB = Math.Clamp(_videoFxService.Brightness + (wheelDelta > 0 ? 5 : -5), -100, 100);
                        BrightnessSlider.Value = newB;
                        _videoFxService.SetBrightness(newB);
                        _configService.Config.Brightness = newB;
                        _configService.SaveDebounced();
                        _mpv.ShowOsd($"Brightness: {newB:+0;-0;0}");
                    }
                    else
                    {
                        if (wheelDelta > 0)
                            VolumeSlider.Value = Math.Min(VolumeSlider.Value + 5, 200);
                        else
                            VolumeSlider.Value = Math.Max(VolumeSlider.Value - 5, 0);

                        _mpv.ShowOsd($"Volume: {(int)VolumeSlider.Value}%");
                    }
                });
                break;

            case Win32.WM_MOUSEHWHEEL:
                DispatcherQueue.TryEnqueue(() =>
                {
                    int step = wheelDelta > 0 ? 5 : -5;
                    _mpv.SeekRelative(step);
                    _mpv.ShowOsd(step > 0 ? $"+{step}s" : $"{step}s");
                });
                break;

            case Win32.WM_LBUTTONDOWN:
                DispatcherQueue.TryEnqueue(() =>
                {
                    _holdSpeedTimer.Stop();
                    _holdSpeedTimer.Start();
                });
                break;

            case Win32.WM_LBUTTONUP:
                DispatcherQueue.TryEnqueue(() =>
                {
                    _holdSpeedTimer.Stop();
                    if (_isHolding2xSpeed)
                    {
                        _isHolding2xSpeed = false;
                        SetPlaybackSpeed(_savedSpeedBeforeHold, notify: false);
                        _mpv.ShowOsd($"Speed: {_savedSpeedBeforeHold:0.##}×");
                        return;
                    }
                    if (_ignoreNextLButtonUp)
                    {
                        _ignoreNextLButtonUp = false;
                        return;
                    }
                    _singleClickTimer.Stop();
                    _singleClickTimer.Start();
                });
                break;

            case Win32.WM_LBUTTONDBLCLK:
                DispatcherQueue.TryEnqueue(() =>
                {
                    _holdSpeedTimer.Stop();
                    if (_isHolding2xSpeed)
                    {
                        _isHolding2xSpeed = false;
                        SetPlaybackSpeed(_savedSpeedBeforeHold, notify: false);
                    }
                    _ignoreNextLButtonUp = true;
                    _singleClickTimer.Stop();
                    ToggleFullscreen();
                });
                break;

            case Win32.WM_RBUTTONUP:
                DispatcherQueue.TryEnqueue(() => ShowVideoContextMenu(x, y));
                break;
        }
    }

    private void OnVideoFilesDropped(string[] paths)
    {
        DispatcherQueue.TryEnqueue(() => HandleDroppedFilePaths(paths));
    }

    // ──────────────────────────────────────────────────────────────────
    // Conflict-Free Keyboard Shortcuts & Drag-and-Drop
    // ──────────────────────────────────────────────────────────────────

    private void OnRootKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (_isDialogOpen) return;

        // Ignore bare modifier presses
        if (e.Key is VirtualKey.Control or VirtualKey.LeftControl or VirtualKey.RightControl
            or VirtualKey.Shift or VirtualKey.LeftShift or VirtualKey.RightShift
            or VirtualKey.Menu or VirtualKey.LeftMenu or VirtualKey.RightMenu
            or VirtualKey.LeftWindows or VirtualKey.RightWindows)
        {
            return;
        }

        // Let text input controls & open dropdowns handle their own keys
        var focused = Content?.XamlRoot != null ? FocusManager.GetFocusedElement(Content.XamlRoot) : null;
        if (focused is TextBox or PasswordBox or RichEditBox or AutoSuggestBox)
            return;
        if (focused is ComboBox cb && cb.IsDropDownOpen)
            return;

        if (e.Key == VirtualKey.Escape)
        {
            if (_layoutController.IsFullscreen)
            {
                ToggleFullscreen();
                e.Handled = true;
            }
            else if (_layoutController.IsMiniPlayer)
            {
                ToggleMiniPlayer();
                e.Handled = true;
            }
            else if (PlaylistColumn.Width.Value > 0)
            {
                CloseDrawer();
                e.Handled = true;
            }
            return;
        }

        bool isCtrl = (InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control) & Windows.UI.Core.CoreVirtualKeyStates.Down) != 0;
        bool isShift = (InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift) & Windows.UI.Core.CoreVirtualKeyStates.Down) != 0;
        bool isAlt = (InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Menu) & Windows.UI.Core.CoreVirtualKeyStates.Down) != 0;

        if (_isKidLocked)
        {
            if (isCtrl && isShift && e.Key == VirtualKey.L)
            {
                ToggleKidLock();
            }
            e.Handled = true;
            return;
        }

        // Dynamic PotPlayer / Custom Keybinding Resolution via PreviewKeyDown so focused
        // buttons and sliders never intercept Space (Play/Pause) or Enter (Fullscreen).
        string gesture = KeybindingService.FormatKeyGesture(e.Key, isCtrl, isShift, isAlt);
        string? actionId = _keybindingService.GetActionForGesture(gesture);
        if (!string.IsNullOrEmpty(actionId) && ExecuteAction(actionId))
        {
            e.Handled = true;
            return;
        }

        // Never allow bare Enter or Space to click a previously focused UI button/slider
        if ((e.Key is VirtualKey.Enter or VirtualKey.Space) && !isCtrl && !isShift && !isAlt)
        {
            e.Handled = true;
        }
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.AcceptedOperation = DataPackageOperation.Link;
        if (e.DragUIOverride != null)
        {
            e.DragUIOverride.Caption = "Play / Load in SS Player";
            e.DragUIOverride.IsContentVisible = true;
        }
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            var items = await e.DataView.GetStorageItemsAsync();
            var paths = items.OfType<StorageFile>().Select(f => f.Path).ToArray();
            HandleDroppedFilePaths(paths);
        }
    }

    private void HandleDroppedFilePaths(string[] paths)
    {
        if (paths == null || paths.Length == 0) return;

        string firstPath = paths[0];
        string ext = Path.GetExtension(firstPath).ToLowerInvariant();
        if (ext is ".srt" or ".ass" or ".ssa" or ".vtt" or ".sub")
        {
            _subtitleService.AddExternalSubtitle(firstPath);
            RefreshSubtitleDrawerUI();
            ShowToast($"Loaded subtitle: {Path.GetFileName(firstPath)}");
            return;
        }

        if (!string.IsNullOrWhiteSpace(_currentLoadedPath) &&
            ext is ".mp3" or ".m4a" or ".aac" or ".flac" or ".wav" or ".ogg")
        {
            _audioService.AddExternalAudio(firstPath);
            RefreshAudioDrawerUI();
            ShowToast($"Loaded audio track: {Path.GetFileName(firstPath)}");
            return;
        }

        if (ext is ".m3u" or ".m3u8")
        {
            int added = _playlistService.LoadM3u(firstPath);
            UpdatePlaylistView();
            ShowToast($"Loaded {added} IPTV channels");
            OpenDrawerTab(0);
            return;
        }

        // Single file drop vs multiple files drop
        if (paths.Length == 1)
        {
            var item = _playlistService.AddFile(firstPath);
            _playlistService.CurrentIndex = _playlistService.Items.IndexOf(item);
            UpdatePlaylistView();
            OpenFile(firstPath, autoLoadFolder: true);
        }
        else
        {
            int firstNewIndex = _playlistService.Items.Count;
            _playlistService.AddFiles(paths);
            if (firstNewIndex < _playlistService.Items.Count)
            {
                _playlistService.CurrentIndex = firstNewIndex;
            }
            UpdatePlaylistView();
            OpenFile(firstPath, autoLoadFolder: false);
        }
    }

    // ──────────────────────────────────────────────────────────────────
    // Custom Keybindings & Settings
    // ──────────────────────────────────────────────────────────────────

    private async void ShowKeybindingsDialog()
    {
        KeybindingsDialog.XamlRoot = Content.XamlRoot;
        KeybindingsSearchBox.Text = string.Empty;
        _pendingRebindActionId = null;
        RebindBarBorder.Visibility = Visibility.Collapsed;
        RefreshKeybindingsUI();

        KeybindingsSearchBox.TextChanged -= OnKeybindingsSearchTextChanged;
        KeybindingsSearchBox.TextChanged += OnKeybindingsSearchTextChanged;
        ResetKeybindingsButton.Click -= OnResetKeybindingsClick;
        ResetKeybindingsButton.Click += OnResetKeybindingsClick;

        KeybindingsListView.ItemClick -= OnKeybindingRowClicked;
        KeybindingsListView.ItemClick += OnKeybindingRowClicked;
        RebindShortcutBox.PreviewKeyDown -= OnRebindShortcutPreviewKeyDown;
        RebindShortcutBox.PreviewKeyDown += OnRebindShortcutPreviewKeyDown;
        ApplyKeybindingButton.Click -= OnApplyKeybindingClick;
        ApplyKeybindingButton.Click += OnApplyKeybindingClick;
        ResetSelectedKeybindingButton.Click -= OnResetSelectedKeybindingClick;
        ResetSelectedKeybindingButton.Click += OnResetSelectedKeybindingClick;

        await ShowContentDialogSafeAsync(KeybindingsDialog);
    }

    private void OnKeybindingRowClicked(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is KeybindingAction action)
        {
            _pendingRebindActionId = action.ActionId;
            RebindActionLabel.Text = $"Rebind: {action.Name}";
            RebindShortcutBox.Text = action.CurrentGesture;
            RebindBarBorder.Visibility = Visibility.Visible;
            RebindShortcutBox.Focus(FocusState.Programmatic);
        }
    }

    private void OnRebindShortcutPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key is VirtualKey.Control or VirtualKey.LeftControl or VirtualKey.RightControl
            or VirtualKey.Shift or VirtualKey.LeftShift or VirtualKey.RightShift
            or VirtualKey.Menu or VirtualKey.LeftMenu or VirtualKey.RightMenu)
        {
            e.Handled = true;
            return;
        }

        bool isCtrl = (InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control) & Windows.UI.Core.CoreVirtualKeyStates.Down) != 0;
        bool isShift = (InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift) & Windows.UI.Core.CoreVirtualKeyStates.Down) != 0;
        bool isAlt = (InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Menu) & Windows.UI.Core.CoreVirtualKeyStates.Down) != 0;

        if (_isKidLocked)
        {
            if (isCtrl && isShift && e.Key == VirtualKey.L)
            {
                ToggleKidLock();
            }
            e.Handled = true;
            return;
        }

        string gesture = KeybindingService.FormatKeyGesture(e.Key, isCtrl, isShift, isAlt);
        if (!string.IsNullOrEmpty(gesture))
        {
            RebindShortcutBox.Text = gesture;
        }
        e.Handled = true;
    }

    private void OnApplyKeybindingClick(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_pendingRebindActionId)) return;
        string gesture = RebindShortcutBox.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(gesture)) return;

        _keybindingService.SetBinding(_pendingRebindActionId, gesture);
        RefreshKeybindingsUI(KeybindingsSearchBox.Text);
        ShowToast($"Shortcut updated: {gesture}");
    }

    private void OnResetSelectedKeybindingClick(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_pendingRebindActionId)) return;
        _keybindingService.ResetBinding(_pendingRebindActionId);
        RefreshKeybindingsUI(KeybindingsSearchBox.Text);
        var updated = _keybindingService.GetAllActions().FirstOrDefault(a => a.ActionId == _pendingRebindActionId);
        if (updated != null)
        {
            RebindShortcutBox.Text = updated.CurrentGesture;
        }
        ShowToast("Shortcut reset to default");
    }

    private void OnKeybindingsSearchTextChanged(object sender, TextChangedEventArgs e)
    {
        RefreshKeybindingsUI(KeybindingsSearchBox.Text);
    }

    private void OnResetKeybindingsClick(object sender, RoutedEventArgs e)
    {
        _keybindingService.ResetAllToDefaults();
        _pendingRebindActionId = null;
        RebindBarBorder.Visibility = Visibility.Collapsed;
        RefreshKeybindingsUI();
        ShowToast("All shortcuts reset to defaults");
    }

    private void RefreshKeybindingsUI(string? filter = null)
    {
        var actions = _keybindingService.GetAllActions();
        if (!string.IsNullOrWhiteSpace(filter))
        {
            actions = actions.Where(a =>
                a.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                a.Category.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                a.CurrentGesture.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToList();
        }
        KeybindingsListView.ItemsSource = actions;
    }

    private bool ExecuteAction(string actionId)
    {
        switch (actionId)
        {
            case "PlayPause":
                _mpv.CyclePause();
                _mpv.ShowOsd(_currentPaused ? "Play" : "Pause");
                return true;
            case "ToggleFullscreen":
                ToggleFullscreen();
                return true;
            case "ToggleMiniPlayer":
                ToggleMiniPlayer();
                return true;
            case "SeekForward5":
                _mpv.SeekRelative(+5);
                _mpv.ShowOsd($"Seek: {FormatTime(_currentPos)} / {FormatTime(_currentDur)}");
                return true;
            case "SeekBackward5":
                _mpv.SeekRelative(-5);
                _mpv.ShowOsd($"Seek: {FormatTime(_currentPos)} / {FormatTime(_currentDur)}");
                return true;
            case "SeekForward30":
                _mpv.SeekRelative(+30);
                _mpv.ShowOsd($"Seek: {FormatTime(_currentPos)} / {FormatTime(_currentDur)}");
                return true;
            case "SeekBackward30":
                _mpv.SeekRelative(-30);
                _mpv.ShowOsd($"Seek: {FormatTime(_currentPos)} / {FormatTime(_currentDur)}");
                return true;
            case "SeekForward60":
                _mpv.SeekRelative(+60);
                _mpv.ShowOsd($"+1m • {FormatTime(_currentPos)} / {FormatTime(_currentDur)}");
                return true;
            case "SeekBackward60":
                _mpv.SeekRelative(-60);
                _mpv.ShowOsd($"-1m • {FormatTime(_currentPos)} / {FormatTime(_currentDur)}");
                return true;
            case "SeekForward300":
                _mpv.SeekRelative(+300);
                _mpv.ShowOsd($"+5m • {FormatTime(_currentPos)} / {FormatTime(_currentDur)}");
                return true;
            case "SeekBackward300":
                _mpv.SeekRelative(-300);
                _mpv.ShowOsd($"-5m • {FormatTime(_currentPos)} / {FormatTime(_currentDur)}");
                return true;
            case "JumpToStart":
                if (_mpv.IsReady && !string.IsNullOrEmpty(_currentLoadedPath))
                {
                    _mpv.Seek(0);
                    _mpv.ShowOsd("0:00");
                }
                return true;
            case "JumpToTime":
                _ = ShowJumpToTimeDialogAsync();
                return true;
            case "SkipIntro":
                SkipIntro();
                return true;
            case "VolumeUp":
                VolumeSlider.Value = Math.Min(VolumeSlider.Value + 5, 200);
                _mpv.ShowOsd($"Volume: {(int)VolumeSlider.Value}%");
                return true;
            case "VolumeDown":
                VolumeSlider.Value = Math.Max(VolumeSlider.Value - 5, 0);
                _mpv.ShowOsd($"Volume: {(int)VolumeSlider.Value}%");
                return true;
            case "Mute":
                _mpv.CycleMute();
                return true;
            case "SpeedUp":
                AdjustPlaybackSpeed(+0.1);
                return true;
            case "SpeedDown":
                AdjustPlaybackSpeed(-0.1);
                return true;
            case "SpeedReset":
                SetPlaybackSpeed(1.0);
                return true;
            case "AbLoop":
                ToggleAbLoop();
                return true;
            case "Screenshot":
                TakeScreenshot();
                return true;
            case "ThumbnailSheet":
                SaveThumbnailSheet();
                return true;
            case "NextChapter":
                _mpv.NextChapter();
                _mpv.ShowOsd("Chapter: Next");
                ShowToast("Next Chapter");
                return true;
            case "PrevChapter":
                _mpv.PreviousChapter();
                _mpv.ShowOsd("Chapter: Previous");
                ShowToast("Previous Chapter");
                return true;
            case "FrameForward":
                FrameForwardStep();
                return true;
            case "FrameBack":
                FrameBackStep();
                return true;
            case "SubDelayPlus":
                _subtitleService.AdjustDelay(+0.5);
                UpdateSubDelayLabel();
                _mpv.ShowOsd($"Sub Sync: {_subtitleService.DelaySeconds:+0.0;-0.0;0.0}s");
                return true;
            case "SubDelayMinus":
                _subtitleService.AdjustDelay(-0.5);
                UpdateSubDelayLabel();
                _mpv.ShowOsd($"Sub Sync: {_subtitleService.DelaySeconds:+0.0;-0.0;0.0}s");
                return true;
            case "SubDelayReset":
                _subtitleService.ResetDelay();
                UpdateSubDelayLabel();
                _mpv.ShowOsd("Sub Sync: Reset (0.0s)");
                return true;
            case "ToggleSubtitlesVisible":
                ToggleSubtitlesVisibility();
                return true;
            case "SubPosUp":
                AdjustSubtitlePosition(-2);
                return true;
            case "SubPosDown":
                AdjustSubtitlePosition(+2);
                return true;
            case "SubSizeUp":
                AdjustSubtitleScale(+0.1);
                return true;
            case "SubSizeDown":
                AdjustSubtitleScale(-0.1);
                return true;
            case "AddBookmark":
                AddCurrentTimeBookmark();
                return true;
            case "CycleAspectRatio":
                string ratio = _videoFxService.CycleAspectRatio();
                ShowToast($"Aspect Ratio: {ratio}");
                return true;
            case "RotateVideo":
                int nextRot = (_videoFxService.Rotation + 90) % 360;
                _videoFxService.SetRotation(nextRot);
                _mpv.ShowOsd($"Rotate: {nextRot}°");
                ShowToast($"Rotation: {nextRot}°");
                return true;
            case "AutoFit":
                AutoFitWindow();
                return true;
            case "WindowSize50":
                ResizeWindowScale(0.5);
                return true;
            case "WindowSize100":
                ResizeWindowScale(1.0);
                return true;
            case "WindowSize150":
                ResizeWindowScale(1.5);
                return true;
            case "WindowSize200":
                ResizeWindowScale(2.0);
                return true;
            case "ResetVideoColors":
                ResetAllColorFx();
                return true;
            case "BrightnessDown":
                AdjustColorFx("brightness", -5);
                return true;
            case "BrightnessUp":
                AdjustColorFx("brightness", +5);
                return true;
            case "ContrastDown":
                AdjustColorFx("contrast", -5);
                return true;
            case "ContrastUp":
                AdjustColorFx("contrast", +5);
                return true;
            case "SaturationDown":
                AdjustColorFx("saturation", -5);
                return true;
            case "SaturationUp":
                AdjustColorFx("saturation", +5);
                return true;
            case "HueDown":
                AdjustColorFx("hue", -5);
                return true;
            case "HueUp":
                AdjustColorFx("hue", +5);
                return true;
            case "ToggleAlwaysOnTop":
                ToggleAlwaysOnTop();
                return true;
            case "OpenFile":
                PickAndOpenFile();
                return true;
            case "OpenUrl":
                ShowStreamUrlDialog();
                return true;
            case "OpenSettings":
                ShowSettingsDialog();
                return true;
            case "StopPlayback":
                StopPlayback();
                return true;
            case "TogglePlaylist":
                ToggleDrawerTab(0);
                return true;
            case "ToggleSubtitles":
                ToggleDrawerTab(1);
                return true;
            case "ToggleAudio":
                ToggleDrawerTab(2);
                return true;
            case "ToggleBookmarks":
                ToggleDrawerTab(4);
                return true;
            case "ToggleStats":
                ToggleDrawerTab(5);
                return true;
            case "ToggleHistory":
                ToggleDrawerTab(6);
                return true;
            case "PanUp":
                _videoFxService.AdjustPanY(-0.05);
                UpdatePanScanUi();
                return true;
            case "PanDown":
                _videoFxService.AdjustPanY(+0.05);
                UpdatePanScanUi();
                return true;
            case "PanLeft":
                _videoFxService.AdjustPanX(-0.05);
                UpdatePanScanUi();
                return true;
            case "PanRight":
                _videoFxService.AdjustPanX(+0.05);
                UpdatePanScanUi();
                return true;
            case "ZoomIn":
                _videoFxService.AdjustZoom(+0.05);
                UpdatePanScanUi();
                return true;
            case "ZoomOut":
                _videoFxService.AdjustZoom(-0.05);
                UpdatePanScanUi();
                return true;
            case "PanReset":
                _videoFxService.ResetPanAndScan();
                UpdatePanScanUi();
                return true;
            case "CommandPalette":
                ShowCommandPaletteDialog();
                return true;
            case "ToggleKidLock":
                ToggleKidLock();
                return true;
            case "ToggleCompare":
                ToggleCompareVideoFile();
                return true;
            case "ToggleIncognito":
                ToggleIncognitoMode();
                return true;
            case "ClipboardPlay":
                PasteAndPlayClipboard();
                return true;
            case "CycleSubtitle":
                ExecuteCycleSubtitle();
                return true;
            case "CycleAudio":
                ExecuteCycleAudio();
                return true;
            case "Previous":
                PlayPrevious();
                return true;
            case "Next":
                PlayNext();
                return true;
        }
        return false;
    }

    private void ExecuteCycleSubtitle()
    {
        _subtitleService.RefreshTracks();
        if (_subtitleService.SubtitleTracks.Count == 0) return;
        int cur = int.TryParse(_mpv.GetProperty("sid"), out int sId) ? sId : 0;
        int idx = _subtitleService.SubtitleTracks.FindIndex(t => t.Id == cur);
        int nextId = (idx + 1 < _subtitleService.SubtitleTracks.Count) ? _subtitleService.SubtitleTracks[idx + 1].Id : 0;
        _subtitleService.SetPrimarySubtitle(nextId);
        ShowToast(nextId > 0 ? $"Subtitle: #{nextId}" : "Subtitle: Off");
    }

    private void ExecuteCycleAudio()
    {
        _audioService.RefreshTracks();
        if (_audioService.AudioTracks.Count == 0) return;
        int cur = int.TryParse(_mpv.GetProperty("aid"), out int aId) ? aId : 0;
        int idx = _audioService.AudioTracks.FindIndex(t => t.Id == cur);
        int nextIdx = (idx + 1) % _audioService.AudioTracks.Count;
        _audioService.SetAudioTrack(_audioService.AudioTracks[nextIdx].Id);
        ShowToast($"Audio: #{_audioService.AudioTracks[nextIdx].Id}");
    }

    private void ToggleSubtitlesVisibility()
    {
        if (!_mpv.IsReady) return;
        string? cur = _mpv.GetProperty("sub-visibility");
        bool currentlyVisible = !string.Equals(cur, "no", StringComparison.OrdinalIgnoreCase);
        bool nextVisible = !currentlyVisible;
        _mpv.SetProperty("sub-visibility", nextVisible ? "yes" : "no");
        _mpv.ShowOsd(nextVisible ? "Subtitles: Shown" : "Subtitles: Hidden");
        ShowToast(nextVisible ? "Subtitles Shown" : "Subtitles Hidden");
    }

    private void AdjustSubtitleScale(double delta)
    {
        double next = Math.Clamp(Math.Round(_subtitleService.FontScale + delta, 2), 0.5, 3.0);
        SubScaleSlider.Value = next;
        _subtitleService.SetScale(next);
        _mpv.ShowOsd($"Sub Size: {next:0.00}×");
    }

    private void AdjustSubtitlePosition(int delta)
    {
        int next = Math.Clamp(_subtitleService.Position + delta, 0, 150);
        SubPosSlider.Value = next;
        _subtitleService.SetPosition(next);
        _mpv.ShowOsd($"Sub Position: {next}");
    }

    private void AdjustColorFx(string channel, int delta)
    {
        switch (channel)
        {
            case "brightness":
            {
                int val = Math.Clamp(_videoFxService.Brightness + delta, -100, 100);
                BrightnessSlider.Value = val;
                _mpv.ShowOsd($"Brightness: {val:+0;-0;0}");
                break;
            }
            case "contrast":
            {
                int val = Math.Clamp(_videoFxService.Contrast + delta, -100, 100);
                ContrastSlider.Value = val;
                _mpv.ShowOsd($"Contrast: {val:+0;-0;0}");
                break;
            }
            case "saturation":
            {
                int val = Math.Clamp(_videoFxService.Saturation + delta, -100, 100);
                SaturationSlider.Value = val;
                _mpv.ShowOsd($"Saturation: {val:+0;-0;0}");
                break;
            }
            case "hue":
            {
                int val = Math.Clamp(_videoFxService.Hue + delta, -100, 100);
                HueSlider.Value = val;
                _mpv.ShowOsd($"Hue: {val:+0;-0;0}");
                break;
            }
        }
    }

    private void ResetAllColorFx()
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
        _mpv.ShowOsd("Color FX: Reset");
        ShowToast("Color FX reset to default");
    }

    private async Task ShowJumpToTimeDialogAsync()
    {
        if (!_mpv.IsReady || string.IsNullOrWhiteSpace(_currentLoadedPath) || Content?.XamlRoot == null)
            return;

        var inputBox = new TextBox
        {
            PlaceholderText = "e.g. 12:30 or 1:05:10 or 90",
            Text = FormatTime(_currentPos)
        };
        inputBox.SelectAll();

        var dialog = new ContentDialog
        {
            Title = "Go to Timestamp (G)",
            Content = inputBox,
            PrimaryButtonText = "Jump",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = Content.XamlRoot
        };

        if (await ShowContentDialogSafeAsync(dialog) == ContentDialogResult.Primary)
        {
            if (TryParseTimestampSeconds(inputBox.Text, out double seconds))
            {
                if (_currentDur > 0)
                    seconds = Math.Clamp(seconds, 0, _currentDur);
                _mpv.Seek(seconds);
                _mpv.ShowOsd($"Jump: {FormatTime(seconds)}");
            }
            else
            {
                ShowToast("Invalid time format (use mm:ss, hh:mm:ss, or seconds)", InfoBarSeverity.Warning);
            }
        }
    }

    private static bool TryParseTimestampSeconds(string? text, out double seconds)
    {
        seconds = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;

        string s = text.Trim();
        if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double rawSec) && rawSec >= 0)
        {
            seconds = rawSec;
            return true;
        }

        var parts = s.Split(':', StringSplitOptions.TrimEntries);
        if (parts.Length == 2 &&
            int.TryParse(parts[0], out int mins) && mins >= 0 &&
            double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double sec2) && sec2 >= 0)
        {
            seconds = mins * 60.0 + sec2;
            return true;
        }

        if (parts.Length == 3 &&
            int.TryParse(parts[0], out int hrs) && hrs >= 0 &&
            int.TryParse(parts[1], out int m3) && m3 >= 0 &&
            double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double s3) && s3 >= 0)
        {
            seconds = hrs * 3600.0 + m3 * 60.0 + s3;
            return true;
        }

        return false;
    }

}
