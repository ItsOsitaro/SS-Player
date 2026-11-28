using System;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using WinRT.Interop;
using Win32 = SSPlayer.Helpers.Win32Interop;

namespace SSPlayer.Helpers;

/// <summary>
/// A compact, owned borderless pill window that floats above the CompactOverlay (PiP)
/// window when the user hovers over it, providing instant Play/Pause and Exit PiP controls.
/// </summary>
public sealed class MiniPlayerOverlayWindow : Window
{
    private readonly IntPtr _hwnd;
    private readonly AppWindow _appWindow;
    private readonly IntPtr _mainHwnd;

    private readonly Border _rootCard;
    private readonly Button _playPauseButton;
    private readonly FontIcon _playPauseIcon;
    private readonly Button _prevButton;
    private readonly Button _nextButton;
    private readonly Button _exitPipButton;

    // Callbacks
    public Action? OnPlayPauseClicked { get; set; }
    public Action? OnPrevClicked { get; set; }
    public Action? OnNextClicked { get; set; }
    public Action? OnExitPipClicked { get; set; }
    public Action? OnActivity { get; set; }

    public MiniPlayerOverlayWindow(IntPtr mainHwnd)
    {
        _mainHwnd = mainHwnd;
        _hwnd = WindowNative.GetWindowHandle(this);
        var windowId = Win32.GetWindowIdFromWindow(_hwnd);
        _appWindow = AppWindow.GetFromWindowId(windowId);

        // Make window owned by main window so it stays on top and minimizes with parent
        Win32.SetWindowLongPtr(_hwnd, Win32.GWLP_HWNDPARENT, _mainHwnd);

        // Borderless chrome: completely remove borders and native caption buttons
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

        // ── UI Composition ─────────────────────────────────────────────
        _rootCard = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(22),
            Padding = new Thickness(8, 4, 8, 4)
        };

        var stack = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Spacing = 6
        };

        // Previous
        _prevButton = new Button
        {
            Width = 32,
            Height = 32,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(16),
            Background = new SolidColorBrush(Colors.Transparent),
            BorderBrush = new SolidColorBrush(Colors.Transparent)
        };
        _prevButton.Content = new FontIcon { Glyph = "\uE892", FontSize = 12 };
        ToolTipService.SetToolTip(_prevButton, "Previous Track");
        _prevButton.Click += (s, e) => { OnActivity?.Invoke(); OnPrevClicked?.Invoke(); };

        // Play / Pause
        _playPauseButton = new Button
        {
            Width = 34,
            Height = 34,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(17),
            BorderBrush = new SolidColorBrush(Colors.Transparent)
        };
        _playPauseIcon = new FontIcon { Glyph = "\uE768", FontSize = 14 };
        _playPauseButton.Content = _playPauseIcon;
        ToolTipService.SetToolTip(_playPauseButton, "Play / Pause (Space)");
        _playPauseButton.Click += (s, e) => { OnActivity?.Invoke(); OnPlayPauseClicked?.Invoke(); };

        // Next
        _nextButton = new Button
        {
            Width = 32,
            Height = 32,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(16),
            Background = new SolidColorBrush(Colors.Transparent),
            BorderBrush = new SolidColorBrush(Colors.Transparent)
        };
        _nextButton.Content = new FontIcon { Glyph = "\uE893", FontSize = 12 };
        ToolTipService.SetToolTip(_nextButton, "Next Track");
        _nextButton.Click += (s, e) => { OnActivity?.Invoke(); OnNextClicked?.Invoke(); };

        // Exit PiP (Restore to window)
        _exitPipButton = new Button
        {
            Width = 32,
            Height = 32,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(16),
            Background = new SolidColorBrush(Colors.Transparent),
            BorderBrush = new SolidColorBrush(Colors.Transparent)
        };
        _exitPipButton.Content = new FontIcon { Glyph = "\uE740", FontSize = 13 };
        ToolTipService.SetToolTip(_exitPipButton, "Exit Mini-Player / Restore (Ctrl+M)");
        _exitPipButton.Click += (s, e) => { OnActivity?.Invoke(); OnExitPipClicked?.Invoke(); };

        stack.Children.Add(_prevButton);
        stack.Children.Add(_playPauseButton);
        stack.Children.Add(_nextButton);
        stack.Children.Add(_exitPipButton);

        _rootCard.Child = stack;
        Content = _rootCard;

        _rootCard.PointerMoved += (s, e) => OnActivity?.Invoke();
        ApplyTheme(ElementTheme.Dark);

        // Hide initially
        Win32.ShowWindow(_hwnd, Win32.SW_HIDE);
    }

    public void ApplyTheme(ElementTheme theme)
    {
        AnitaleThemeHelper.ApplyContentTheme(this, theme);
        _rootCard.Background = AnitaleThemeHelper.GetBrush(theme, "AnitaleDockBrush");
        _rootCard.BorderBrush = AnitaleThemeHelper.GetBrush(theme, "AnitaleBorderBrush");
        var textBrush = AnitaleThemeHelper.GetBrush(theme, "AnitaleTextPrimaryBrush");
        _prevButton.Foreground = textBrush;
        _nextButton.Foreground = textBrush;
        _exitPipButton.Foreground = textBrush;
        _playPauseButton.Background = AnitaleThemeHelper.GetBrush(theme, "AnitalePrimaryBrush");
        _playPauseButton.Foreground = AnitaleThemeHelper.GetBrush(theme, "AnitaleOnPrimaryBrush");
    }

    public void UpdatePlayback(bool isPaused)
    {
        _playPauseIcon.Glyph = isPaused ? "\uE768" : "\uE769";
    }

    public void ShowOverlay(int pipX, int pipY, int pipWidth, int pipHeight, double dpiScale)
    {
        if (dpiScale <= 0) dpiScale = 1.0;
        int w = (int)Math.Round(166 * dpiScale);
        int h = (int)Math.Round(44 * dpiScale);
        int x = pipX + (pipWidth - w) / 2;
        int y = pipY + pipHeight - h - (int)Math.Round(12 * dpiScale);

        Win32.SetWindowPos(_hwnd, IntPtr.Zero, x, y, w, h,
            Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE | Win32.SWP_SHOWWINDOW);
    }

    public void HideOverlay()
    {
        Win32.ShowWindow(_hwnd, Win32.SW_HIDE);
    }
}
