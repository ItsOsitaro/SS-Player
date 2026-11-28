using System.Globalization;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using SSPlayer.Models;
using WinRT.Interop;
using Win32 = SSPlayer.Helpers.Win32Interop;

namespace SSPlayer.Helpers;

/// <summary>
/// A sleek, borderless, owned WinUI 3 floating HUD window shown in Fullscreen mode.
/// Generously sized at 700x96 DIPs with OverlappedPresenter borders and titlebar removed,
/// floating above libmpv video with zero native caption buttons.
/// </summary>
public sealed class FullscreenHudWindow : Window
{
    private readonly IntPtr _hwnd;
    private readonly AppWindow _appWindow;
    private readonly IntPtr _mainHwnd;

    // Controls
    private readonly Border _rootCard;
    private readonly Border _divider;
    private readonly Border _speedBadge;
    private readonly TextBlock _elapsedText;
    private readonly Slider _seekSlider;
    private readonly ProgressBar _hudBufferProgressBar;
    private readonly TextBlock _totalText;
    private readonly Button _prevButton;
    private readonly Button _playPauseButton;
    private readonly FontIcon _playPauseIcon;
    private readonly Button _nextButton;
    private readonly Button _stopButton;
    private readonly Button _skipIntroButton;
    private readonly FontIcon _volumeIcon;
    private readonly Slider _volumeSlider;
    private readonly TextBlock _volumeLabel;
    private readonly TextBlock _speedText;
    private readonly Button _exitFsButton;
    private readonly Canvas _hudChapterMarksCanvas;
    private ElementTheme _activeTheme = ElementTheme.Dark;

    private bool _isSeeking = false;
    private bool _isUserVolume = false;
    private bool _showRemainingTime = false;
    private double _lastPosition = 0;
    private double _lastDuration = 0;
    private List<MpvChapter>? _lastChapters;

    // Callbacks
    public Action? OnPlayPauseClicked { get; set; }
    public Action? OnPrevClicked { get; set; }
    public Action? OnNextClicked { get; set; }
    public Action? OnStopClicked { get; set; }
    public Action? OnSkipIntroClicked { get; set; }
    public Action<double>? OnSeekRequested { get; set; }
    public Action<int>? OnSeekRelativeRequested { get; set; }
    public Action<double, int, int>? OnSeekbarHover { get; set; }
    public Action? OnSeekbarHoverEnd { get; set; }
    public Action<int>? OnVolumeChanged { get; set; }
    public Action? OnExitFullscreenClicked { get; set; }
    public Action? OnActivity { get; set; }
    public Action? OnToggleRemainingTimeRequested { get; set; }
    public Action<KeyRoutedEventArgs>? OnHudKeyDown { get; set; }

    public FullscreenHudWindow(IntPtr mainHwnd)
    {
        _mainHwnd = mainHwnd;
        _hwnd = WindowNative.GetWindowHandle(this);
        var windowId = Win32.GetWindowIdFromWindow(_hwnd);
        _appWindow = AppWindow.GetFromWindowId(windowId);

        // Make window owned by main window so it stays on top and minimizes with parent
        Win32.SetWindowLongPtr(_hwnd, Win32.GWLP_HWNDPARENT, _mainHwnd);

        // Borderless chrome: completely remove borders and native caption buttons (— □ ✕)
        if (_appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsResizable = false;
            presenter.IsMinimizable = false;
            presenter.IsMaximizable = false;
            presenter.IsAlwaysOnTop = true;
        }

        ExtendsContentIntoTitleBar = true;
        if (AppWindowTitleBar.IsCustomizationSupported())
        {
            _appWindow.TitleBar.ButtonBackgroundColor = Colors.Transparent;
            _appWindow.TitleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
        }

        // ── Construct HUD UI ───────────────────────────────────────────
        _rootCard = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(16, 10, 16, 10)
        };

        var mainGrid = new Grid();
        mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Row 0: Seek row
        mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Row 1: Controls row

        // Seek Row
        var seekGrid = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        seekGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(58) });
        seekGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        seekGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(58) });

        _elapsedText = new TextBlock
        {
            Text = "00:00",
            FontSize = 11,
            Opacity = 0.85,
            FontFamily = new FontFamily("Consolas, Segoe UI"),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        Grid.SetColumn(_elapsedText, 0);

        var seekContainer = new Grid { Margin = new Thickness(8, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        _hudBufferProgressBar = new ProgressBar
        {
            Minimum = 0,
            Maximum = 100,
            Value = 0,
            Height = 3,
            Margin = new Thickness(10, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            IsHitTestVisible = false,
            Opacity = 0.35,
            Background = new SolidColorBrush(Colors.Transparent)
        };
        _hudChapterMarksCanvas = new Canvas { IsHitTestVisible = false, Height = 12, VerticalAlignment = VerticalAlignment.Center };

        _seekSlider = new Slider
        {
            Minimum = 0,
            Maximum = 100,
            Value = 0,
            VerticalAlignment = VerticalAlignment.Center
        };
        _seekSlider.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((s, e) => _isSeeking = true), true);
        _seekSlider.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((s, e) =>
        {
            if (_isSeeking)
            {
                OnSeekRequested?.Invoke(_seekSlider.Value);
                _isSeeking = false;
            }
        }), true);
        _seekSlider.PointerCaptureLost += (s, e) =>
        {
            if (_isSeeking)
            {
                OnSeekRequested?.Invoke(_seekSlider.Value);
                _isSeeking = false;
            }
        };
        _seekSlider.SizeChanged += (s, e) =>
        {
            if (_lastChapters != null && _lastDuration > 0)
            {
                UpdateChapters(_lastChapters, _lastDuration);
            }
        };

        // Mouse wheel seek on HUD Seekbar
        _seekSlider.PointerWheelChanged += (s, e) =>
        {
            var props = e.GetCurrentPoint(_seekSlider).Properties;
            int delta = props.MouseWheelDelta;
            if (delta > 0)
                OnSeekRelativeRequested?.Invoke(5);
            else if (delta < 0)
                OnSeekRelativeRequested?.Invoke(-5);
            e.Handled = true;
            OnActivity?.Invoke();
        };

        // Hover Preview on HUD Seekbar
        _seekSlider.PointerEntered += (s, e) => OnActivity?.Invoke();
        _seekSlider.PointerMoved += (s, e) =>
        {
            OnActivity?.Invoke();
            if (_lastDuration <= 0) return;

            var pt = e.GetCurrentPoint(_seekSlider);
            double w = _seekSlider.ActualWidth;
            if (w <= 0) return;

            double ratio = Math.Clamp(pt.Position.X / w, 0.0, 1.0);
            double hoverSec = ratio * _lastDuration;

            var transform = _seekSlider.TransformToVisual(null);
            var winPt = transform.TransformPoint(pt.Position);
            double scale = DpiHelper.GetDpiScaleForHwnd(_hwnd);
            if (scale <= 0) scale = 1.0;

            Win32.POINT clientPt = new Win32.POINT
            {
                X = (int)Math.Round(winPt.X * scale),
                Y = (int)Math.Round(winPt.Y * scale)
            };
            Win32.ClientToScreen(_hwnd, ref clientPt);

            OnSeekbarHover?.Invoke(hoverSec, clientPt.X, clientPt.Y);
        };
        _seekSlider.PointerExited += (s, e) =>
        {
            OnSeekbarHoverEnd?.Invoke();
        };

        seekContainer.Children.Add(_hudBufferProgressBar);
        seekContainer.Children.Add(_hudChapterMarksCanvas);
        seekContainer.Children.Add(_seekSlider);
        Grid.SetColumn(seekContainer, 1);

        _totalText = new TextBlock
        {
            Text = "00:00",
            FontSize = 11,
            Opacity = 0.85,
            FontFamily = new FontFamily("Consolas, Segoe UI"),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = true
        };
        _totalText.PointerPressed += (s, e) =>
        {
            OnToggleRemainingTimeRequested?.Invoke();
        };
        Grid.SetColumn(_totalText, 2);

        seekGrid.Children.Add(_elapsedText);
        seekGrid.Children.Add(seekContainer);
        seekGrid.Children.Add(_totalText);
        Grid.SetRow(seekGrid, 0);
        mainGrid.Children.Add(seekGrid);

        // Controls Row
        var ctrlGrid = new Grid();
        ctrlGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ctrlGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ctrlGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // Left controls (Prev, Play/Pause circle, Next, Stop, Volume)
        var leftStack = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center
        };

        // Prev Button
        _prevButton = new Button
        {
            Width = 28,
            Height = 28,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(14),
            BorderThickness = new Thickness(1),
            Content = new FontIcon { Glyph = "\uE892", FontSize = 12 }
        };
        ToolTipService.SetToolTip(_prevButton, "Previous");
        _prevButton.Click += (s, e) => OnPrevClicked?.Invoke();
        leftStack.Children.Add(_prevButton);

        // Prominent Play/Pause Accent Circle Button (36x36)
        _playPauseButton = new Button
        {
            Width = 36,
            Height = 36,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(18),
            BorderBrush = new SolidColorBrush(Colors.Transparent)
        };
        ToolTipService.SetToolTip(_playPauseButton, "Play / Pause (Space)");
        _playPauseIcon = new FontIcon { Glyph = "\uE768", FontSize = 14 };
        _playPauseButton.Content = _playPauseIcon;
        _playPauseButton.Click += (s, e) => OnPlayPauseClicked?.Invoke();
        leftStack.Children.Add(_playPauseButton);

        // Next Button
        _nextButton = new Button
        {
            Width = 28,
            Height = 28,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(14),
            BorderThickness = new Thickness(1),
            Content = new FontIcon { Glyph = "\uE893", FontSize = 12 }
        };
        ToolTipService.SetToolTip(_nextButton, "Next");
        _nextButton.Click += (s, e) => OnNextClicked?.Invoke();
        leftStack.Children.Add(_nextButton);

        // Stop Button
        _stopButton = new Button
        {
            Width = 28,
            Height = 28,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(14),
            BorderThickness = new Thickness(1),
            Content = new FontIcon { Glyph = "\uE71A", FontSize = 12 }
        };
        ToolTipService.SetToolTip(_stopButton, "Stop");
        _stopButton.Click += (s, e) => OnStopClicked?.Invoke();
        leftStack.Children.Add(_stopButton);

        // Skip Intro Button (+85s)
        _skipIntroButton = new Button
        {
            Padding = new Thickness(6, 2, 6, 2),
            Height = 28,
            CornerRadius = new CornerRadius(14),
            BorderThickness = new Thickness(1)
        };
        var skipStack = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3 };
        skipStack.Children.Add(new FontIcon { Glyph = "\uED3C", FontSize = 10 });
        skipStack.Children.Add(new TextBlock { Text = "Intro", FontSize = 10, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        _skipIntroButton.Content = skipStack;
        ToolTipService.SetToolTip(_skipIntroButton, "Skip Intro (+85s / Shift+Right)");
        _skipIntroButton.Click += (s, e) => OnSkipIntroClicked?.Invoke();
        leftStack.Children.Add(_skipIntroButton);

        // Divider
        _divider = new Border
        {
            Width = 1,
            Height = 16,
            Margin = new Thickness(4, 0, 4, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        leftStack.Children.Add(_divider);

        // Volume controls
        _volumeIcon = new FontIcon { Glyph = "\uE767", FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
        leftStack.Children.Add(_volumeIcon);

        _volumeSlider = new Slider
        {
            Minimum = 0,
            Maximum = 200,
            Value = 100,
            Width = 85,
            VerticalAlignment = VerticalAlignment.Center
        };
        _volumeSlider.ValueChanged += (s, e) =>
        {
            if (_isUserVolume)
            {
                OnVolumeChanged?.Invoke((int)e.NewValue);
            }
            if (_volumeLabel != null)
            {
                _volumeLabel.Text = $"{(int)e.NewValue}%";
            }
        };
        leftStack.Children.Add(_volumeSlider);

        _volumeLabel = new TextBlock
        {
            Text = "100%",
            FontSize = 10,
            Opacity = 0.85,
            FontFamily = new FontFamily("Consolas, Segoe UI"),
            Width = 34,
            VerticalAlignment = VerticalAlignment.Center
        };
        leftStack.Children.Add(_volumeLabel);

        Grid.SetColumn(leftStack, 0);
        ctrlGrid.Children.Add(leftStack);

        // Right controls (Speed, Exit Fullscreen)
        var rightStack = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };

        _speedBadge = new Border
        {
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(6, 2, 6, 2),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center
        };
        _speedText = new TextBlock
        {
            Text = "1.0×",
            FontSize = 11,
            FontFamily = new FontFamily("Consolas, Segoe UI"),
            VerticalAlignment = VerticalAlignment.Center
        };
        _speedBadge.Child = _speedText;
        rightStack.Children.Add(_speedBadge);

        _exitFsButton = new Button
        {
            Height = 30,
            Padding = new Thickness(10, 4, 10, 4),
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1)
        };
        ToolTipService.SetToolTip(_exitFsButton, "Exit Fullscreen (Escape / F)");
        var exitStack = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        exitStack.Children.Add(new FontIcon { Glyph = "\uE73F", FontSize = 12 });
        exitStack.Children.Add(new TextBlock { Text = "Exit Fullscreen", FontSize = 11 });
        _exitFsButton.Content = exitStack;
        _exitFsButton.Click += (s, e) => OnExitFullscreenClicked?.Invoke();
        rightStack.Children.Add(_exitFsButton);

        Grid.SetColumn(rightStack, 2);
        ctrlGrid.Children.Add(rightStack);

        Grid.SetRow(ctrlGrid, 1);
        mainGrid.Children.Add(ctrlGrid);

        _rootCard.Child = mainGrid;
        Content = _rootCard;

        // Wake timer on pointer moved over HUD & intercept PreviewKeyDown before HUD controls steal Space/Enter
        _rootCard.PointerMoved += (s, e) => OnActivity?.Invoke();
        _rootCard.AddHandler(UIElement.PreviewKeyDownEvent, new KeyEventHandler((s, e) =>
        {
            OnHudKeyDown?.Invoke(e);
        }), true);
        ApplyTheme(_activeTheme);

        // Initial sizing & hide
        double initialScale = DpiHelper.GetDpiScaleForHwnd(_mainHwnd);
        if (initialScale <= 0) initialScale = 1.0;
        int initW = (int)Math.Round(700 * initialScale);
        int initH = (int)Math.Round(96 * initialScale);
        Win32.SetWindowPos(_hwnd, IntPtr.Zero, 0, 0, initW, initH,
            Win32.SWP_NOMOVE | Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE);

        Win32.ShowWindow(_hwnd, Win32.SW_HIDE);
    }

    // ── State Sync ─────────────────────────────────────────────────────

    public void ApplyTheme(ElementTheme theme)
    {
        _activeTheme = theme;
        AnitaleThemeHelper.ApplyContentTheme(this, theme);

        _rootCard.Background = AnitaleThemeHelper.GetBrush(theme, "AnitaleDockBrush");
        _rootCard.BorderBrush = AnitaleThemeHelper.GetBrush(theme, "AnitaleBorderBrush");

        var textBrush = AnitaleThemeHelper.GetBrush(theme, "AnitaleTextPrimaryBrush");
        var primaryBrush = AnitaleThemeHelper.GetBrush(theme, "AnitalePrimaryBrush");
        var onPrimaryBrush = AnitaleThemeHelper.GetBrush(theme, "AnitaleOnPrimaryBrush");
        var secondaryBrush = AnitaleThemeHelper.GetBrush(theme, "AnitaleSecondaryBrush");
        var secondaryTextBrush = AnitaleThemeHelper.GetBrush(theme, "AnitaleSecondaryTextBrush");
        var borderBrush = AnitaleThemeHelper.GetBrush(theme, "AnitaleBorderBrush");

        _elapsedText.Foreground = textBrush;
        _totalText.Foreground = textBrush;
        _hudBufferProgressBar.Foreground = primaryBrush;
        _seekSlider.Foreground = primaryBrush;
        _volumeSlider.Foreground = primaryBrush;
        _volumeIcon.Foreground = textBrush;
        _volumeLabel.Foreground = textBrush;
        _divider.Background = borderBrush;

        _playPauseButton.Background = primaryBrush;
        _playPauseButton.Foreground = onPrimaryBrush;

        foreach (var btn in new[] { _prevButton, _nextButton, _stopButton, _skipIntroButton, _exitFsButton })
        {
            btn.Background = secondaryBrush;
            btn.Foreground = secondaryTextBrush;
            btn.BorderBrush = borderBrush;
        }

        _speedBadge.Background = secondaryBrush;
        _speedBadge.BorderBrush = borderBrush;
        _speedText.Foreground = secondaryTextBrush;
    }

    public void UpdatePlayback(bool isPaused, double position, double duration)
    {
        _lastPosition = position;
        _lastDuration = duration;
        _playPauseIcon.Glyph = isPaused ? "\uE768" : "\uE769";

        if (!_isSeeking && duration > 0)
        {
            _isSeeking = true;
            _seekSlider.Maximum = duration;
            _seekSlider.Value = position;
            _isSeeking = false;
        }

        _elapsedText.Text = FormatTime(position);

        if (_showRemainingTime && duration > 0)
        {
            double rem = Math.Max(0, duration - position);
            _totalText.Text = "-" + FormatTime(rem);
        }
        else
        {
            _totalText.Text = FormatTime(duration);
        }
    }

    public void SetShowRemainingTime(bool showRemaining)
    {
        _showRemainingTime = showRemaining;
        if (_showRemainingTime && _lastDuration > 0)
        {
            double rem = Math.Max(0, _lastDuration - _lastPosition);
            _totalText.Text = "-" + FormatTime(rem);
        }
        else
        {
            _totalText.Text = FormatTime(_lastDuration);
        }
    }

    public void UpdateChapters(List<MpvChapter> chapters, double duration)
    {
        _lastChapters = chapters;
        _hudChapterMarksCanvas.Children.Clear();
        if (chapters == null || chapters.Count == 0 || duration <= 0) return;

        double sliderWidth = _seekSlider.ActualWidth;
        if (sliderWidth <= 0) sliderWidth = 560; // Approximate fallback width

        foreach (var ch in chapters)
        {
            if (ch.TimeSeconds <= 0 || ch.TimeSeconds >= duration) continue;
            double x = (ch.TimeSeconds / duration) * sliderWidth;

            var tick = new Rectangle
            {
                Width = 2,
                Height = 8,
                Fill = AnitaleThemeHelper.GetBrush(_activeTheme, "AnitaleTextSecondaryBrush"),
                RadiusX = 1,
                RadiusY = 1,
                VerticalAlignment = VerticalAlignment.Center
            };
            Canvas.SetLeft(tick, Math.Max(0, x - 1));
            Canvas.SetTop(tick, 2);
            _hudChapterMarksCanvas.Children.Add(tick);
        }
    }

    public void UpdateBuffer(double position, double cacheDuration, double duration)
    {
        if (duration <= 0)
        {
            _hudBufferProgressBar.Value = 0;
            return;
        }

        double bufferedEnd = Math.Min(duration, position + cacheDuration);
        _hudBufferProgressBar.Maximum = duration;
        _hudBufferProgressBar.Value = bufferedEnd;
    }

    public void UpdateVolume(int volume)
    {
        _isUserVolume = false;
        _volumeSlider.Value = Math.Clamp(volume, 0, 200);
        _volumeLabel.Text = $"{volume}%";
        if (volume == 0) _volumeIcon.Glyph = "\uE74F";
        else if (volume < 50) _volumeIcon.Glyph = "\uE993";
        else if (volume < 100) _volumeIcon.Glyph = "\uE994";
        else _volumeIcon.Glyph = "\uE767";
        _isUserVolume = true;
    }

    public void UpdateSpeed(string speed)
    {
        _speedText.Text = $"{speed}×";
    }

    // ── Visibility & Placement ─────────────────────────────────────────

    public void ShowHud()
    {
        Win32.ShowWindow(_hwnd, Win32.SW_SHOW);
    }

    public void HideHud()
    {
        Win32.ShowWindow(_hwnd, Win32.SW_HIDE);
    }

    public void RepositionBottomCenter(int monitorLeft, int monitorTop, int screenWidth, int screenHeight, double dpiScale)
    {
        if (dpiScale <= 0) dpiScale = 1.0;
        int w = (int)Math.Round(700 * dpiScale);
        int h = (int)Math.Round(96 * dpiScale);
        int x = monitorLeft + (screenWidth - w) / 2;
        int y = monitorTop + screenHeight - h - (int)Math.Round(32 * dpiScale);

        Win32.SetWindowPos(_hwnd, IntPtr.Zero, x, y, w, h,
            Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE | Win32.SWP_SHOWWINDOW);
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
