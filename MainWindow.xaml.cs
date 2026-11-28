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
    private readonly MainViewModel _vm;
    private readonly MpvEngine _mpv;
    private readonly BookmarkService _bookmarkService;
    private readonly PlaylistService _playlistService;
    private readonly SubtitleService _subtitleService;
    private readonly AudioService _audioService;
    private readonly VideoFxService _videoFxService;
    private readonly ConfigService _configService;
    private readonly SmtcService _smtcService;
    private readonly ThumbnailService _thumbnailService;
    private readonly ShaderService _shaderService;
    private readonly HistoryService _historyService;
    private readonly KeybindingService _keybindingService;
    private readonly WebRemoteService _webRemoteService;
    private readonly SkipIntroService _skipIntroService;
    private readonly OnlineSubtitleService _onlineSubtitleService;
    private readonly UpdateService _updateService;
    private readonly DiscordRpcService _discordRpcService;
    private readonly LocalizationService _localizationService = new();
    private readonly BackupService _backupService = new();
    private readonly LyricsService _lyricsService = new();
    private readonly EpgService _epgService = new();
    private readonly MediaWallService _mediaWallService = new();
    private readonly NetworkShareService _networkShareService = new();
    private readonly ProfileService _profileService = new();
    private readonly TranslationService _translationService = new();
    private readonly AutoRulesService _autoRulesService = new();
    private readonly HighlightService _highlightService = new();
    private readonly LuaScriptService _luaScriptService = new();
    private readonly WebhookService _webhookService = new();
    private readonly WatchTogetherService _watchTogetherService = new();
    private readonly WhisperService _whisperService = new();
    private readonly AnitaleFillerService _anitaleFillerService = new();
    private CancellationTokenSource? _fillerLookupCts;
    private AnimeEpisodeFillerInfo? _currentEpisodeFiller;
    private readonly TaskbarProgressHelper _taskbarProgress;
    private readonly TrayIconHelper _trayIcon;
    private readonly GamepadHelper _gamepadHelper = new();
    private readonly AudioEndpointMonitor _audioEndpointMonitor = new(startImmediately: true);
    private readonly WindowLayoutController _layoutController = new();
    private bool _forceQuit = false;
    private bool _isIncognito = false;
    private bool _isKidLocked = false;
    private bool _showSmpteTimecode = false;
    private bool _isRecordingStream = false;
    private bool _isSilenceAccelerated = false;
    private bool _isAudioOnlyMedia = false;
    private bool _isPlayingHighlightReel = false;
    private string? _activeHighlightId;
    private string _comparePathA = string.Empty;
    private string _comparePathB = string.Empty;
    private string _activeSubtitleTrackTempForExport = string.Empty;
    private List<LyricLine> _activeLyrics = new();
    private string _nextEpisodeDismissedPath = string.Empty;
    private double _savedSpeedBeforeHold = 1.0;
    private bool _isHolding2xSpeed = false;
    private string _historyTimeScope = "all";
    private string _playlistGroupFilter = "ALL";
    private readonly Queue<double> _bitrateSamples = new();
    private readonly object _webCoverLock = new();
    private string? _webCoverSourcePath;
    private byte[]? _webCoverBytes;
    private NextEpisodeOverlayWindow? _nextEpisodeWindow;
    private readonly DispatcherTimer _holdSpeedTimer = new() { Interval = TimeSpan.FromMilliseconds(420) };
    private CancellationTokenSource? _sponsorBlockCts;
    private IReadOnlyList<SponsorSegment> _sponsorSegments = Array.Empty<SponsorSegment>();
    private bool _historyFilterFavoritesOnly = false;

    private readonly DispatcherTimer _playbackTimer;
    private readonly DispatcherTimer _toastTimer;
    private readonly DispatcherTimer _hudAutoHideTimer;
    private readonly DispatcherTimer _miniPlayerOverlayTimer;
    private readonly DispatcherTimer _singleClickTimer;
    private readonly DispatcherTimer _sleepTimer;

    private double _currentPos = 0;
    private double _currentDur = 0;
    private double _lastCacheDuration = 0;
    private bool _currentPaused = false;
    private bool _showRemainingTime = false;
    private bool _isCursorHidden = false;

    private IntPtr _videoHwnd = IntPtr.Zero;
    private readonly IntPtr _mainHwnd;
    private AppWindow _appWindow = null!;
    private FullscreenHudWindow? _hudWindow;
    private HoverPreviewWindow? _hoverPreviewWindow;
    private MiniPlayerOverlayWindow? _miniPlayerOverlayWindow;
    private ToastOverlayWindow? _toastWindow;
    private CancellationTokenSource? _hoverPreviewCts;
    private MenuFlyout _videoContextMenu = null!;

    private bool _isSeeking = false;
    private bool _cliHandled = false;
    private bool _isClosing = false;
    private bool _ignoreNextLButtonUp = false;
    private bool _isApplyingConfig = false;
    private bool _isDialogOpen = false;
    private int _bookmarkTickCounter = 0;
    private string? _pendingRebindActionId;
    private bool _isResizingDrawer = false;
    private double _drawerResizeStartX = 0;
    private double _drawerResizeStartWidth = 0;
    private string _currentLoadedPath = string.Empty;
    private double _currentSpeed = 1.0;

    // Multi-Tab Drawer State (0: List, 1: Subs, 2: Audio, 3: Video, 4: Bookmarks, 5: Stats)
    private int _activeDrawerTab = 0;
    private bool _isUpdatingSubUi = false;
    private bool _isUpdatingAudioUi = false;
    private bool _isUpdatingEqUi = false;
    private bool _isUpdatingVideoUi = false;

    // A-B Repeat Loop State (0: Off, 1: A set, 2: A-B active)
    private int _abLoopState = 0;
    private double _abLoopPosA = 0.0;
    private double _abLoopPosB = 0.0;

    // Sleep Timer State
    private DateTime? _sleepTargetTime = null;
    private bool _sleepAtEof = false;
    private bool _sleepActionIsSuspend = false;

    // 10-Band EQ Controls Array for fast indexing
    private Slider[] _eqSliders = null!;
    private TextBlock[] _eqLabels = null!;

    public MainWindow()
    {
        // Load persisted skin BEFORE InitializeComponent() so all initial {ThemeResource}
        // lookups bind directly to the active palette without mutating sealed XBF brushes
        _configService = new ConfigService();
        AnitaleThemeHelper.ApplySkin(_configService.Config.UiStyle);

        InitializeComponent();

        // ── Window chrome & Anitale TitleBar ───────────────────────────
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        SystemBackdrop = null;

        _mainHwnd = WindowNative.GetWindowHandle(this);
        var windowId = Win32.GetWindowIdFromWindow(_mainHwnd);
        _appWindow = AppWindow.GetFromWindowId(windowId);

        string icoPath = Path.Combine(AppContext.BaseDirectory, "assets", "icon.ico");
        if (File.Exists(icoPath))
        {
            _appWindow.SetIcon(icoPath);
            Win32.ApplyWindowIcons(_mainHwnd, icoPath);
        }

        ApplySafeWindowPlacement(null, null, _layoutController.RestoreWidth, _layoutController.RestoreHeight);

        RootGrid.ActualThemeChanged += (_, _) => OnActualThemeChanged();
        ApplyTitleBarColors();

        _appWindow.Changed += (s, args) =>
        {
            if (args.DidSizeChange)
            {
                UpdateTitleBarInsets();
            }
        };
        UpdateTitleBarInsets();

        // ── Services & Engine ──────────────────────────────────────────
        _vm = new MainViewModel();
        _mpv = new MpvEngine();
        _vm.PlayRequested += (s, path) => DispatcherQueue.TryEnqueue(() => OpenFile(path));
        _vm.PauseRequested += (s, e) => DispatcherQueue.TryEnqueue(() => _mpv.CyclePause());
        _vm.StopRequested += (s, e) => DispatcherQueue.TryEnqueue(() => StopPlayback());
        _bookmarkService = new BookmarkService();
        _playlistService = new PlaylistService();
        _subtitleService = new SubtitleService(_mpv);
        _audioService = new AudioService(_mpv);
        _videoFxService = new VideoFxService(_mpv);
        _thumbnailService = new ThumbnailService(headlessFrameFallback: MpvEngine.TryExtractThumbnailFrame);
        _shaderService = new ShaderService(_mpv);
        _historyService = new HistoryService();
        _keybindingService = new KeybindingService();
        _skipIntroService = new SkipIntroService();
        _onlineSubtitleService = new OnlineSubtitleService();
        _updateService = new UpdateService();
        _discordRpcService = new DiscordRpcService();
        _taskbarProgress = new TaskbarProgressHelper(_mainHwnd);
        _taskbarProgress.PrevClicked += () => DispatcherQueue.TryEnqueue(PlayPrevious);
        _taskbarProgress.PlayPauseClicked += () => DispatcherQueue.TryEnqueue(() => _mpv.CyclePause());
        _taskbarProgress.NextClicked += () => DispatcherQueue.TryEnqueue(PlayNext);

        _trayIcon = new TrayIconHelper(_mainHwnd);
        _trayIcon.ShowRequested += () => DispatcherQueue.TryEnqueue(RestoreFromTray);
        _trayIcon.PlayPauseRequested += () => DispatcherQueue.TryEnqueue(() => _mpv.CyclePause());
        _trayIcon.NextRequested += () => DispatcherQueue.TryEnqueue(PlayNext);
        _trayIcon.QuitRequested += () => DispatcherQueue.TryEnqueue(() =>
        {
            _forceQuit = true;
            Close();
        });
        _webRemoteService = new WebRemoteService(_configService.Config.WebRemotePort);
        _webRemoteService.GetStatusCallback = BuildWebRemoteStatusSnapshot;
        _webRemoteService.GetDetailsCallback = BuildWebRemoteDetailsSnapshot;
        _webRemoteService.GetCoverArtCallback = GetWebRemoteCoverBytes;
        _webRemoteService.OnCommandReceived = (cmd, val) =>
        {
            DispatcherQueue.TryEnqueue(() => HandleWebRemoteCommand(cmd, val));
        };

        _sleepTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _sleepTimer.Tick += OnSleepTimerTick;
        _smtcService = new SmtcService(_mainHwnd);
        _smtcService.PlayRequested += () => DispatcherQueue.TryEnqueue(() => _mpv.Play());
        _smtcService.PauseRequested += () => DispatcherQueue.TryEnqueue(() => _mpv.Pause());
        _smtcService.NextRequested += () => DispatcherQueue.TryEnqueue(() => PlayNext());
        _smtcService.PreviousRequested += () => DispatcherQueue.TryEnqueue(() => PlayPrevious());
        _smtcService.StopRequested += () => DispatcherQueue.TryEnqueue(() => StopPlayback());

        App.FileActivatedFromPipe += OnFileActivatedFromPipe;
        RootGrid.DataContext = _vm;

        // Initialize EQ arrays
        InitEqControlArrays();

        // ── Initialize mpv ─────────────────────────────────────────────
        bool mpvReady = _mpv.TryInitialize(out string mpvError);
        if (!mpvReady)
        {
            MpvErrorBar.Message = mpvError;
            MpvErrorBar.IsOpen = true;
        }

        // ── Event-Driven libmpv Hookup ─────────────────────────────────
        _mpv.PositionChanged += OnMpvPositionChanged;
        _mpv.DurationChanged += OnMpvDurationChanged;
        _mpv.PauseChanged += OnMpvPauseChanged;
        _mpv.EofReached += OnMpvEofReached;
        _mpv.FileLoaded += OnMpvFileLoaded;
        _mpv.VideoReconfig += OnMpvVideoReconfig;
        _mpv.TrackListChanged += OnMpvTrackListChanged;
        _mpv.ChapterListChanged += OnMpvChapterListChanged;
        _mpv.CacheDurationChanged += OnCacheDurationChanged;
        _mpv.LogMessageReceived += OnMpvLogSilenceHandler;

        ChapterMarksCanvas.SizeChanged += (s, e) => RenderChapterMarks();

        // ── Overlay Auto-Hide Timers (Windows are lazy-created on demand) ──
        _miniPlayerOverlayTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        _miniPlayerOverlayTimer.Tick += (s, e) =>
        {
            _miniPlayerOverlayTimer.Stop();
            _miniPlayerOverlayWindow?.HideOverlay();
        };

        _hudAutoHideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        _hudAutoHideTimer.Tick += (s, e) =>
        {
            _hudAutoHideTimer.Stop();
            _hudWindow?.HideHud();
            if (_layoutController.IsFullscreen)
            {
                EnsureCursorHidden();
            }
        };

        // ── Single Click Debounce Timer ────────────────────────────────
        _singleClickTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
        _singleClickTimer.Tick += (s, e) =>
        {
            _singleClickTimer.Stop();
            _mpv.CyclePause();
        };

        // ── Toast Timer ────────────────────────────────────────────────
        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _toastTimer.Tick += (s, e) =>
        {
            if (FeedbackInfoBar != null) FeedbackInfoBar.IsOpen = false;
            _toastWindow?.HideToast();
            _toastTimer.Stop();
        };

        // ── Native WinUI 3 Context Menu ────────────────────────────────
        BuildVideoContextMenu();

        // ── Wire UI Controls ───────────────────────────────────────────
        WireTitleBarEvents();
        WireHomeDashboardEvents();
        WireDrawerEvents();
        WireSubtitleDrawerEvents();
        WireAudioDrawerEvents();
        WireVideoDrawerEvents();
        WireBookmarkDrawerEvents();
        WireStatsDrawerEvents();
        WireTransportControlEvents();
        WireExtendedEvents();

        // ── Apply Persistent Config ────────────────────────────────────
        ApplyConfigSettings();

        // ── Periodic Bookmark Autosave Timer (5s) ──────────────────────
        _playbackTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _playbackTimer.Tick += PlaybackTimer_Tick;
        _playbackTimer.Start();

        // ── Drag & Drop ────────────────────────────────────────────────
        RootGrid.AllowDrop = true;
        RootGrid.DragOver += OnDragOver;
        RootGrid.Drop += OnDrop;

        // ── Keyboard Shortcuts (Tunneling PreviewKeyDown so Space/Enter/Arrows always obey PotPlayer hotkeys) ──
        RootGrid.AddHandler(UIElement.PreviewKeyDownEvent, new KeyEventHandler(OnRootKeyDown), true);

        // ── Window Lifecycle ───────────────────────────────────────────
        RootGrid.Loaded += OnRootGridLoaded;
        Activated += OnWindowActivated;
        Closed += OnWindowClosed;

        // ── Initial State ──────────────────────────────────────────────
        RefreshHomeDashboard();
    }

    private void ApplySafeWindowPlacement(int? savedX, int? savedY, int savedW, int savedH)
    {
        if (_appWindow == null) return;

        var mi = new Win32.MONITORINFO { cbSize = Marshal.SizeOf<Win32.MONITORINFO>() };
        IntPtr hMon = Win32.MonitorFromWindow(_mainHwnd, Win32.MONITOR_DEFAULTTONEAREST);

        int workLeft = 0, workTop = 0, workW = 1920, workH = 1032;
        if (Win32.GetMonitorInfo(hMon, ref mi))
        {
            workLeft = mi.rcWork.Left;
            workTop = mi.rcWork.Top;
            workW = mi.rcWork.Right - mi.rcWork.Left;
            workH = mi.rcWork.Bottom - mi.rcWork.Top;
        }

        var bounds = WindowLayoutController.CalculateWindowPlacement(savedX, savedY, savedW, savedH, workLeft, workTop, workW, workH);
        _layoutController.InitializeSize(bounds.Width, bounds.Height);
        _appWindow.MoveAndResize(new Windows.Graphics.RectInt32(bounds.X, bounds.Y, bounds.Width, bounds.Height));
    }

    private void UpdateTitleBarInsets()
    {
        if (!AppWindowTitleBar.IsCustomizationSupported()) return;
        double scale = DpiHelper.GetDpiScaleForHwnd(_mainHwnd);
        if (scale <= 0) scale = 1.0;
        int rightInset = _appWindow.TitleBar.RightInset;
        double rightMargin = rightInset > 0 ? (rightInset / scale) : 148;
        TitleBarRightButtons.Margin = new Thickness(0, 0, rightMargin, 0);
    }

    private void InitEqControlArrays()
    {
        _eqSliders = new Slider[]
        {
            EqSlider0, EqSlider1, EqSlider2, EqSlider3, EqSlider4,
            EqSlider5, EqSlider6, EqSlider7, EqSlider8, EqSlider9
        };

        _eqLabels = new TextBlock[]
        {
            EqLabel0, EqLabel1, EqLabel2, EqLabel3, EqLabel4,
            EqLabel5, EqLabel6, EqLabel7, EqLabel8, EqLabel9
        };
    }

    // ──────────────────────────────────────────────────────────────────
    // Event Wiring Helpers
    // ──────────────────────────────────────────────────────────────────

    private void WireTitleBarEvents()
    {
        MiniPlayerButton.Click += (s, e) => ToggleMiniPlayer();
        AboutButton.Click += (s, e) => ShowAboutDialog();

        // LAN Web Remote settings controls inside PageSettings
        WebRemoteToggle.Toggled += (s, e) =>
        {
            if (_isApplyingConfig || _isLoadingSettingsPage) return;

            if (WebRemoteToggle.IsOn)
            {
                _webRemoteService.Pin = WebRemotePinBox.Text?.Trim() ?? string.Empty;
                bool started = _webRemoteService.Start(_configService.Config.WebRemotePort);
                if (started)
                {
                    _configService.Config.WebRemoteEnabled = true;
                    _configService.SaveDebounced();
                    WebRemoteUrlText.Text = _webRemoteService.GetPrimaryUrl();
                    ShowToast($"Web Remote running: {WebRemoteUrlText.Text}");
                }
                else
                {
                    WebRemoteToggle.IsOn = false;
                    ShowToast("Failed to start Web Remote server", InfoBarSeverity.Error);
                }
            }
            else
            {
                _webRemoteService.Stop();
                _configService.Config.WebRemoteEnabled = false;
                _configService.SaveDebounced();
                ShowToast("Web Remote stopped");
            }
        };

        WebRemotePinBox.TextChanged += (s, e) =>
        {
            if (_isApplyingConfig || _isLoadingSettingsPage) return;
            string pin = WebRemotePinBox.Text?.Trim() ?? string.Empty;
            _webRemoteService.Pin = pin;
            _configService.Config.WebRemotePin = pin;
            _configService.SaveDebounced();
        };

        CopyWebRemoteUrlButton.Click += (s, e) =>
        {
            var dp = new DataPackage();
            dp.SetText(WebRemoteUrlText.Text);
            Clipboard.SetContent(dp);
            ShowToast("Web Remote URL copied to clipboard!");
        };
    }

    private void WireHomeDashboardEvents()
    {
        WireWin11ShellEvents();
        WireInlineSettingsEvents();
        VideoViewport.Loaded += (s, e) => CreateVideoChildWindow();
        VideoViewport.SizeChanged += (s, e) => PositionVideoWindow();
        VideoViewport.DoubleTapped += (s, e) => ToggleFullscreen();
    }

    private void ApplyConfigSettings()
    {
        _isApplyingConfig = true;
        try
        {
            var cfg = _configService.Config;

            // Volume
            VolumeSlider.Value = Math.Clamp(cfg.Volume, 0, 200);

            // Playback Speed
            SetPlaybackSpeed(cfg.Speed, notify: false);

            // Subtitle Settings
            _subtitleService.FontName = cfg.SubtitleFont;
            _subtitleService.FontScale = cfg.SubtitleSize;
            _subtitleService.Position = cfg.SubtitlePosition;
            _subtitleService.SubColor = cfg.SubtitleColor;
            _subtitleService.IsOpaqueBox = cfg.SubtitleBox;
            _subtitleService.SetFont(cfg.SubtitleFont);
            _subtitleService.SetScale(cfg.SubtitleSize);
            _subtitleService.SetPosition(cfg.SubtitlePosition);
            _subtitleService.SetColor(cfg.SubtitleColor);
            _subtitleService.SetOpaqueBox(cfg.SubtitleBox);

            // Drawer Controls Sync
            SubScaleSlider.Value = Math.Clamp(cfg.SubtitleSize, 0.5, 3.0);
            SubScaleLabelText.Text = $"{SubScaleSlider.Value:F2}×";
            SubPosSlider.Value = Math.Clamp(cfg.SubtitlePosition, 0, 150);
            SubPosLabelText.Text = SubPosSlider.Value.ToString();
            SubOpaqueBoxToggle.IsOn = cfg.SubtitleBox;

            foreach (var item in SubFontComboBox.Items.OfType<ComboBoxItem>())
            {
                if (item.Tag is string tag && string.Equals(tag, cfg.SubtitleFont, StringComparison.OrdinalIgnoreCase))
                {
                    SubFontComboBox.SelectedItem = item;
                    break;
                }
            }

            // Audio EQ, Night Mode & Pitch Correction
            _isUpdatingEqUi = true;
            if (cfg.EqualizerBands != null && cfg.EqualizerBands.Length == 10)
            {
                for (int i = 0; i < 10; i++)
                {
                    double g = Math.Clamp(cfg.EqualizerBands[i], -12.0, 12.0);
                    _audioService.EqualizerBands[i] = g;
                    _eqSliders[i].Value = g;
                    _eqLabels[i].Text = $"{g:+0.0;-0.0;0} dB";
                }
            }
            _isUpdatingEqUi = false;
            _audioService.SetNightMode(cfg.NightMode);
            NightModeToggle.IsOn = cfg.NightMode;
            _audioService.SetLoudnorm(cfg.DialogueNormalization);
            LoudnormToggle.IsOn = cfg.DialogueNormalization;
            _audioService.SetPitchCorrection(cfg.AudioPitchCorrection);
            PitchCorrectionToggle.IsOn = cfg.AudioPitchCorrection;
            _audioService.SetAudioChannels(cfg.AudioChannels);
            SelectComboTag(AudioChannelsComboBox, _audioService.CurrentChannels);

            // Video Color FX, Renderer, HDR Tone Mapping & Decoding
            _videoFxService.SetBrightness(cfg.Brightness);
            _videoFxService.SetContrast(cfg.Contrast);
            _videoFxService.SetSaturation(cfg.Saturation);
            _videoFxService.SetGamma(cfg.Gamma);
            _videoFxService.SetHue(cfg.Hue);
            _videoFxService.SetVideoRenderer(cfg.VideoRenderer);
            SelectVideoRendererInUi(cfg.VideoRenderer);
            _videoFxService.SetToneMapping(cfg.ToneMapping);
            SelectToneMappingInUi(cfg.ToneMapping);
            _videoFxService.SetHardwareDecoding(cfg.HardwareDecoding);
            SelectComboTag(HwdecComboBox, _videoFxService.CurrentHwdec);
            _videoFxService.SetDeinterlace(cfg.Deinterlace);
            DeinterlaceToggle.IsOn = cfg.Deinterlace;
            _videoFxService.SetSmoothMotion(cfg.SmoothMotion);
            SmoothMotionToggle.IsOn = cfg.SmoothMotion;

            // Repeat & Shuffle
            if (Enum.TryParse<PlaylistRepeatMode>(cfg.RepeatMode, out var rMode))
            {
                _playlistService.RepeatMode = rMode;
                UpdateRepeatUi();
            }
            _playlistService.IsShuffle = cfg.Shuffle;
            UpdateShuffleUi();

            // Window position & size restore (strictly clamped & centered within active monitor work area)
            ApplySafeWindowPlacement(cfg.LastWindowX, cfg.LastWindowY, cfg.LastWindowWidth, cfg.LastWindowHeight);

            // UI Skin & Color Theme (Windows 11 Media Player default or Anitale Sakura/Night Plum)
            AnitaleThemeHelper.ApplySkin(cfg.UiStyle);
            SetTheme(cfg.Theme);

            // GPU Shader Preset
            _shaderService.ApplyPreset(cfg.ActiveShaderPreset);
            SelectShaderPresetInUi(cfg.ActiveShaderPreset);

            // Stream Quality
            if (!string.IsNullOrEmpty(cfg.YtdlQuality))
            {
                _mpv.SetProperty("ytdl-format", cfg.YtdlQuality);
                foreach (var item in StreamQualityComboBox.Items.OfType<ComboBoxItem>())
                {
                    if (item.Tag is string tag && string.Equals(tag, cfg.YtdlQuality, StringComparison.OrdinalIgnoreCase))
                    {
                        StreamQualityComboBox.SelectedItem = item;
                        break;
                    }
                }
            }

            // Web Remote & Extended Services
            _webRemoteService.Pin = cfg.WebRemotePin ?? string.Empty;
            WebRemotePinBox.Text = _webRemoteService.Pin;
            SubdlApiKeyBox.Text = cfg.SubdlApiKey ?? string.Empty;
            _discordRpcService.IsEnabled = cfg.DiscordRichPresence;
            _trayIcon.SetVisible(cfg.MinimizeToTray);

            ApplyLocalization(cfg.Language);
            ApplyAccentColor(cfg.AccentColorHex);

            _audioService.SetCrossfeed(cfg.CrossfeedEnabled);
            CrossfeedToggle.IsOn = cfg.CrossfeedEnabled;
            _audioService.SetGaplessAudio(cfg.GaplessAudio);
            GaplessAudioToggle.IsOn = cfg.GaplessAudio;
            _audioService.SetSilenceDetect(cfg.SilenceSkipEnabled);
            SilenceSkipToggle.IsOn = cfg.SilenceSkipEnabled;

            _videoFxService.SetWarmth(cfg.Warmth);
            WarmthSlider.Value = cfg.Warmth;
            WarmthLabelText.Text = $"{cfg.Warmth}%";
            _videoFxService.SetBlackBarCrop(cfg.BlackBarCropPreset);
            SelectComboTag(BlackBarCropComboBox, _videoFxService.BlackBarCropPreset);
            _videoFxService.Set3DMode(cfg.Stereoscopic3DMode);
            SelectComboTag(Mode3DComboBox, _videoFxService.Stereoscopic3DMode);

            _subtitleService.SetAssOverrideMode(cfg.AssOverrideMode);
            SelectComboTag(AssOverrideComboBox, cfg.AssOverrideMode);
            SecondarySubSizeSlider.Value = cfg.SecondarySubtitleSize;
            SecondarySubScaleLabel.Text = $"{cfg.SecondarySubtitleSize:0.00}×";
            SelectComboTag(SecondarySubColorComboBox, cfg.SecondarySubtitleColor);
            _subtitleService.SetSecondaryStyle(cfg.SecondarySubtitleSize, cfg.SecondarySubtitleColor);

            _gamepadHelper.IsEnabled = cfg.GamepadEnabled;
            _webhookService.IsEnabled = cfg.WebhookEnabled;
            _webhookService.EndpointUrl = cfg.WebhookUrl ?? string.Empty;

            if (cfg.BatterySaverOptimization && Helpers.PowerStatusHelper.IsOnBattery())
            {
                _shaderService.ApplyPreset("Off");
                _videoFxService.SetSmoothMotion(false);
            }

            foreach (var scriptPath in _luaScriptService.GetEnabledScriptPaths())
            {
                _mpv.LoadLuaScript(scriptPath);
            }
            LuaScriptsSummaryText.Text = $"{_luaScriptService.GetEnabledScriptPaths().Count} Lua script(s) loaded from {AppPaths.ScriptsDirectory}";

            if (!string.IsNullOrWhiteSpace(cfg.EpgUrl))
            {
                _ = _epgService.LoadFromUrlAsync(cfg.EpgUrl);
            }

            RefreshHighlightsUI();

            WebRemoteToggle.IsOn = cfg.WebRemoteEnabled;
            if (cfg.WebRemoteEnabled)
            {
                _webRemoteService.Start(cfg.WebRemotePort);
                WebRemoteUrlText.Text = _webRemoteService.GetPrimaryUrl();
            }
            else
            {
                var ips = WebRemoteService.GetLocalIpAddresses();
                WebRemoteUrlText.Text = $"http://{ips[0]}:{cfg.WebRemotePort}/";
            }

            LoadInlineSettingsState();
        }
        finally
        {
            _isApplyingConfig = false;
        }
    }

    private Brush GetThemeBrush(string key) => AnitaleThemeHelper.GetBrush(RootGrid.ActualTheme, key);

    private Windows.UI.Color GetThemeColor(string key, Windows.UI.Color fallback) =>
        AnitaleThemeHelper.GetColor(RootGrid.ActualTheme, key, fallback);

    private void ApplyTitleBarColors()
    {
        if (!AppWindowTitleBar.IsCustomizationSupported()) return;

        bool win11 = AnitaleThemeHelper.IsWindows11Style(_configService?.Config.UiStyle);
        var titleBar = _appWindow.TitleBar;
        if (RootGrid.ActualTheme == ElementTheme.Light)
        {
            var bg = win11 ? Windows.UI.Color.FromArgb(255, 249, 249, 249) : Windows.UI.Color.FromArgb(255, 250, 245, 249);
            var fg = win11 ? Windows.UI.Color.FromArgb(255, 26, 26, 26) : Windows.UI.Color.FromArgb(255, 47, 29, 43);
            var secFg = win11 ? Windows.UI.Color.FromArgb(255, 97, 97, 97) : Windows.UI.Color.FromArgb(255, 121, 101, 114);
            var hoverBg = win11 ? Windows.UI.Color.FromArgb(255, 234, 234, 234) : Windows.UI.Color.FromArgb(255, 251, 211, 230);
            var pressBg = win11 ? Windows.UI.Color.FromArgb(255, 224, 224, 224) : Windows.UI.Color.FromArgb(255, 243, 224, 236);

            titleBar.BackgroundColor = bg;
            titleBar.InactiveBackgroundColor = bg;
            titleBar.ForegroundColor = fg;
            titleBar.InactiveForegroundColor = secFg;
            titleBar.ButtonBackgroundColor = Colors.Transparent;
            titleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
            titleBar.ButtonForegroundColor = fg;
            titleBar.ButtonInactiveForegroundColor = secFg;
            titleBar.ButtonHoverBackgroundColor = hoverBg;
            titleBar.ButtonHoverForegroundColor = fg;
            titleBar.ButtonPressedBackgroundColor = pressBg;
            titleBar.ButtonPressedForegroundColor = fg;
        }
        else
        {
            var bg = win11 ? Windows.UI.Color.FromArgb(255, 39, 39, 39) : Windows.UI.Color.FromArgb(255, 25, 15, 23);
            var fg = win11 ? Windows.UI.Color.FromArgb(255, 255, 255, 255) : Windows.UI.Color.FromArgb(255, 240, 228, 235);
            var secFg = win11 ? Windows.UI.Color.FromArgb(255, 173, 173, 173) : Windows.UI.Color.FromArgb(255, 186, 149, 167);
            var hoverBg = win11 ? Windows.UI.Color.FromArgb(255, 54, 54, 54) : Windows.UI.Color.FromArgb(255, 66, 38, 55);
            var pressBg = win11 ? Windows.UI.Color.FromArgb(255, 45, 45, 45) : Windows.UI.Color.FromArgb(255, 52, 34, 48);

            titleBar.BackgroundColor = bg;
            titleBar.InactiveBackgroundColor = bg;
            titleBar.ForegroundColor = fg;
            titleBar.InactiveForegroundColor = secFg;
            titleBar.ButtonBackgroundColor = Colors.Transparent;
            titleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
            titleBar.ButtonForegroundColor = fg;
            titleBar.ButtonInactiveForegroundColor = secFg;
            titleBar.ButtonHoverBackgroundColor = hoverBg;
            titleBar.ButtonHoverForegroundColor = fg;
            titleBar.ButtonPressedBackgroundColor = pressBg;
            titleBar.ButtonPressedForegroundColor = fg;
        }
    }

    private void OnActualThemeChanged()
    {
        AnitaleThemeHelper.CurrentTheme = RootGrid.ActualTheme;
        if (_configService != null)
        {
            AnitaleThemeHelper.ApplySkin(_configService.Config.UiStyle);
        }
        ApplyTitleBarColors();

        var bgBrush = GetThemeBrush("AnitaleBackgroundBrush");
        var dockBrush = GetThemeBrush("AnitaleDockBrush");
        var sidebarBrush = GetThemeBrush("AnitaleSidebarBrush");
        RootGrid.Background = bgBrush;
        AppTitleBar.Background = bgBrush;
        HomeDashboardGrid.Background = bgBrush;
        ShellPagesHost.Background = bgBrush;
        SidebarBorder.Background = sidebarBrush;
        AudioModePanel.Background = bgBrush;
        ControlDockBorder.Background = dockBrush;
        PlaylistDrawerBorder.Background = dockBrush;
        PlayPauseRingBorder.BorderBrush = AnitaleThemeHelper.GetPlayRingGradient(_configService?.Config.UiStyle);

        if (_configService != null)
        {
            ApplyAccentColor(_configService.Config.AccentColorHex);
        }
        UpdateShellChromeForMode();
        UpdateSidebarNavSelectionVisuals();
        UpdateTabButtonStyles();
        UpdateHistoryFilterUi();
        UpdateShuffleUi();
        UpdateRepeatUi();
        UpdateVolumeBadgeColors((int)VolumeSlider.Value);
        UpdateIncognitoVisual();
        UpdateKidLockVisual();
        UpdateRecordStreamVisual();
        UpdateAnimeFillerBadgeUi(_currentEpisodeFiller);
        RefreshPlaylistFillerBadgeThemes();

        if (HomeDashboardGrid.Visibility == Visibility.Visible)
        {
            RefreshActiveShellPage();
        }

        var activeTheme = RootGrid.ActualTheme;
        _hudWindow?.ApplyTheme(activeTheme);
        _miniPlayerOverlayWindow?.ApplyTheme(activeTheme);
        _hoverPreviewWindow?.ApplyTheme(activeTheme);
        _nextEpisodeWindow?.ApplyTheme(activeTheme);
        _toastWindow?.ApplyTheme(activeTheme);
    }

    private void ToggleTheme()
    {
        string newTheme = RootGrid.ActualTheme == ElementTheme.Dark ? "Light" : "Dark";
        SetTheme(newTheme);
        ShowToast($"Theme: {newTheme}");
    }

    public void SetTheme(string theme)
    {
        if (!_isApplyingConfig)
        {
            _configService.Config.Theme = theme;
            _configService.SaveDebounced();
        }

        ElementTheme target = theme?.Trim().ToUpperInvariant() switch
        {
            "LIGHT" or "SAKURA" => ElementTheme.Light,
            "DARK" or "NIGHTPLUM" or "OLED" => ElementTheme.Dark,
            _ => ElementTheme.Default
        };

        RootGrid.RequestedTheme = target;
        if (Content is FrameworkElement fe && !ReferenceEquals(fe, RootGrid))
        {
            fe.RequestedTheme = target;
        }
        OnActualThemeChanged();
    }

    private void ShowSettingsDialog()
    {
        NavigateToShellPage("Settings");
    }

    // ──────────────────────────────────────────────────────────────────
    // Win32 Video Child Window & Subclassing (Airspace Safe)
    // ──────────────────────────────────────────────────────────────────

    // ──────────────────────────────────────────────────────────────────
    // Window Activation & CLI Args
    // ──────────────────────────────────────────────────────────────────

    private void OnRootGridLoaded(object sender, RoutedEventArgs e)
    {
        if (_cliHandled || _isClosing) return;
        _cliHandled = true;

        // Enqueue after the initial Loaded layout pass completes so VideoViewport, TitleBar,
        // and ControlBar are fully measured and attached to XamlRoot before opening media.
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal, HandleCliStartupArguments);
    }

    private void HandleCliStartupArguments()
    {
        if (_isClosing) return;

        var cmdArgs = Environment.GetCommandLineArgs();
        if (cmdArgs.Length >= 3 && string.Equals(cmdArgs[1], "--enqueue", StringComparison.OrdinalIgnoreCase))
        {
            string enqueuePath = cmdArgs[2].Trim().Trim('"');
            if (File.Exists(enqueuePath) || enqueuePath.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                var item = _playlistService.AddFile(enqueuePath);
                if (_playlistService.CurrentIndex < 0) _playlistService.CurrentIndex = 0;
                OpenFile(enqueuePath, autoLoadFolder: false);
                UpdatePlaylistView();
            }
        }
        else if (cmdArgs.Length >= 2)
        {
            string filePath = cmdArgs[1].Trim().Trim('"');
            if (File.Exists(filePath) || filePath.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                var item = _playlistService.AddFile(filePath);
                _playlistService.CurrentIndex = _playlistService.Items.IndexOf(item);
                OpenFile(filePath, autoLoadFolder: File.Exists(filePath));
            }
        }
    }

    private void OnWindowActivated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState == WindowActivationState.Deactivated)
        {
            EnsureCursorVisible();
        }
    }

    private void OnFileActivatedFromPipe(string path)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            Win32.ShowWindow(_mainHwnd, Win32.SW_RESTORE);
            Win32.SetForegroundWindow(_mainHwnd);
            if (string.IsNullOrWhiteSpace(path) || path == "ACTIVATE") return;

            if (path.StartsWith("ENQUEUE|", StringComparison.OrdinalIgnoreCase))
            {
                string target = path["ENQUEUE|".Length..];
                if (!string.IsNullOrWhiteSpace(target))
                {
                    var added = _playlistService.AddFile(target);
                    UpdatePlaylistView();
                    ShowToast($"Added to playlist: {added.Title}");
                    if (HomeDashboardGrid.Visibility == Visibility.Visible)
                    {
                        _playlistService.CurrentIndex = _playlistService.Items.IndexOf(added);
                        OpenFile(target, autoLoadFolder: false);
                    }
                }
                return;
            }

            OpenFile(path, autoLoadFolder: File.Exists(path));
        });
    }

    private void RestoreFromTray()
    {
        Win32.ShowWindow(_mainHwnd, Win32.SW_RESTORE);
        Win32.SetForegroundWindow(_mainHwnd);
        PositionVideoWindow();
    }

    private void OnWindowClosed(object sender, WindowEventArgs args)
    {
        if (!_forceQuit && _configService.Config.MinimizeToTray)
        {
            args.Handled = true;
            _trayIcon.SetVisible(true);
            _mpv.Pause();
            Win32.ShowWindow(_mainHwnd, 0);
            return;
        }

        _isClosing = true;
        EnsureCursorVisible();
        App.FileActivatedFromPipe -= OnFileActivatedFromPipe;
        SaveCurrentBookmark(captureThumbnail: true);
        _historyService.Flush();

        if (!_layoutController.IsFullscreen && !_layoutController.IsMiniPlayer && _appWindow != null &&
            _appWindow.Presenter is OverlappedPresenter p && p.State == OverlappedPresenterState.Restored &&
            _appWindow.Size.Width >= 640 && _appWindow.Size.Height >= 400)
        {
            _configService.Config.LastWindowX = _appWindow.Position.X;
            _configService.Config.LastWindowY = _appWindow.Position.Y;
            _configService.Config.LastWindowWidth = _appWindow.Size.Width;
            _configService.Config.LastWindowHeight = _appWindow.Size.Height;
        }

        _configService.SaveImmediate();
        _configService.Dispose();
        _webRemoteService?.Dispose();

        _hoverPreviewCts?.Cancel();
        _sponsorBlockCts?.Cancel();
        _fillerLookupCts?.Cancel();
        _hoverPreviewWindow?.Close();
        _toastWindow?.Close();
        _miniPlayerOverlayTimer?.Stop();
        _miniPlayerOverlayWindow?.Close();
        _smtcService?.Dispose();
        _taskbarProgress?.Dispose();
        _trayIcon?.Dispose();
        _gamepadHelper?.Dispose();
        _audioEndpointMonitor?.Dispose();
        _watchTogetherService?.Dispose();
        _nextEpisodeWindow?.Close();
        _discordRpcService?.ClearPresence();
        _discordRpcService?.Dispose();
        _hudWindow?.Close();
        Win32.DetachVideoMouseHook(_videoHwnd);
        _mpv.Dispose();
        App.ReleaseSingleInstance();
    }

    // ──────────────────────────────────────────────────────────────────
    // Helpers
    // ──────────────────────────────────────────────────────────────────

    private async Task<ContentDialogResult> ShowContentDialogSafeAsync(ContentDialog dialog)
    {
        dialog.RequestedTheme = RootGrid.RequestedTheme;
        dialog.FlowDirection = RootGrid.FlowDirection;
        _isDialogOpen = true;
        bool wasVideoVisible = HomeDashboardGrid.Visibility != Visibility.Visible && _videoHwnd != IntPtr.Zero;
        if (wasVideoVisible)
        {
            // Temporarily hide Win32 child HWND so ContentDialog is never clipped by Airspace
            Win32.ShowChildWindow(_videoHwnd, false);
        }

        try
        {
            return await dialog.ShowAsync();
        }
        finally
        {
            _isDialogOpen = false;
            if (wasVideoVisible)
            {
                PositionVideoWindow();
            }
        }
    }

    private void ShowToast(string message, InfoBarSeverity severity = InfoBarSeverity.Informational)
    {
        EnsureToastWindow().ShowToast(message, severity);

        _toastTimer?.Stop();
        _toastTimer?.Start();
    }

    // Settings is now inline inside PageSettings (MainWindow.Shell.cs)

    private async void ShowAboutDialog()
    {
        AboutDialog.XamlRoot = Content.XamlRoot;
        string modeLabel = AppPaths.IsPortableMode ? "Portable Mode" : "Standard %AppData% Mode";
        AboutVersionText.Text = $"Version {UpdateService.GetAppVersion()} — WinUI 3 + libmpv ({modeLabel})";
        string libmpvPath = Path.Combine(AppContext.BaseDirectory, "libmpv-2.dll");
        AboutDiagnosticsText.Text = UpdateService.BuildDiagnosticsReport(
            _mpv.IsReady,
            File.Exists(libmpvPath) ? libmpvPath : null,
            ResolveYtDlpPath(),
            _thumbnailService.HasFfmpeg,
            _shaderService.ShadersDirectory);
        AboutUpdateStatusText.Text = "Ready.";

        AboutCheckUpdatesButton.Click -= OnAboutCheckUpdatesClick;
        AboutCheckUpdatesButton.Click += OnAboutCheckUpdatesClick;
        AboutUpdateYtdlpButton.Click -= OnUpdateYtDlpClick;
        AboutUpdateYtdlpButton.Click += OnUpdateYtDlpClick;

        await ShowContentDialogSafeAsync(AboutDialog);
    }

    private async void OnAboutCheckUpdatesClick(object sender, RoutedEventArgs e)
    {
        AboutCheckUpdatesButton.IsEnabled = false;
        AboutUpdateStatusText.Text = "Checking for updates...";
        try
        {
            var info = await _updateService.CheckForUpdatesAsync();
            AboutUpdateStatusText.Text = info.Message;
        }
        finally
        {
            AboutCheckUpdatesButton.IsEnabled = true;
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

}
