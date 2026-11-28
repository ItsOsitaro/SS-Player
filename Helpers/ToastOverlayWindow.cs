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
/// A lightweight, borderless, owned WinUI 3 toast pill window.
/// Floats above Win32 libmpv video (bypassing Airspace clipping) with SWP_NOACTIVATE
/// so transient notifications never steal keyboard or mouse focus.
/// </summary>
public sealed class ToastOverlayWindow : Window
{
    private readonly IntPtr _hwnd;
    private readonly AppWindow _appWindow;
    private readonly IntPtr _mainHwnd;

    private readonly Border _rootBorder;
    private readonly FontIcon _icon;
    private readonly TextBlock _messageText;
    private ElementTheme _activeTheme = ElementTheme.Dark;
    private InfoBarSeverity _lastSeverity = InfoBarSeverity.Informational;

    public ToastOverlayWindow(IntPtr mainHwnd)
    {
        _mainHwnd = mainHwnd;
        _hwnd = WindowNative.GetWindowHandle(this);
        var windowId = Win32.GetWindowIdFromWindow(_hwnd);
        _appWindow = AppWindow.GetFromWindowId(windowId);

        Win32.SetWindowLongPtr(_hwnd, Win32.GWLP_HWNDPARENT, _mainHwnd);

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

        _icon = new FontIcon
        {
            Glyph = "\uE946",
            FontSize = 14,
            Foreground = AnitaleThemeHelper.GetBrush(_activeTheme, "AnitalePrimaryBrush"),
            VerticalAlignment = VerticalAlignment.Center
        };

        _messageText = new TextBlock
        {
            Text = string.Empty,
            FontSize = 12,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = AnitaleThemeHelper.GetBrush(_activeTheme, "AnitaleTextPrimaryBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            MaxWidth = 420
        };

        var stack = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        stack.Children.Add(_icon);
        stack.Children.Add(_messageText);

        _rootBorder = new Border
        {
            Background = AnitaleThemeHelper.GetBrush(_activeTheme, "AnitaleCardBrush"),
            BorderBrush = AnitaleThemeHelper.GetBrush(_activeTheme, "AnitaleBorderBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(14, 8, 14, 8),
            Child = stack
        };

        Content = _rootBorder;
        Win32.ShowWindow(_hwnd, Win32.SW_HIDE);
    }

    public void ApplyTheme(ElementTheme theme)
    {
        _activeTheme = theme;
        AnitaleThemeHelper.ApplyContentTheme(this, theme);
        _rootBorder.Background = AnitaleThemeHelper.GetBrush(theme, "AnitaleCardBrush");
        _messageText.Foreground = AnitaleThemeHelper.GetBrush(theme, "AnitaleTextPrimaryBrush");
        ApplySeverityVisuals(_lastSeverity);
    }

    private void ApplySeverityVisuals(InfoBarSeverity severity)
    {
        switch (severity)
        {
            case InfoBarSeverity.Error:
                _icon.Glyph = "\uEA39";
                _icon.Foreground = AnitaleThemeHelper.GetBrush(_activeTheme, "AnitaleDangerBrush");
                _rootBorder.BorderBrush = AnitaleThemeHelper.GetBrush(_activeTheme, "AnitaleDangerBrush");
                break;
            case InfoBarSeverity.Warning:
                _icon.Glyph = "\uE7BA";
                _icon.Foreground = AnitaleThemeHelper.GetBrush(_activeTheme, "AnitaleWarningBrush");
                _rootBorder.BorderBrush = AnitaleThemeHelper.GetBrush(_activeTheme, "AnitaleWarningBrush");
                break;
            default:
                _icon.Glyph = "\uE946";
                _icon.Foreground = AnitaleThemeHelper.GetBrush(_activeTheme, "AnitalePrimaryBrush");
                _rootBorder.BorderBrush = AnitaleThemeHelper.GetBrush(_activeTheme, "AnitaleBorderBrush");
                break;
        }
    }

    public void ShowToast(string message, InfoBarSeverity severity)
    {
        _messageText.Text = message;
        _lastSeverity = severity;
        ApplySeverityVisuals(severity);

        double scale = DpiHelper.GetDpiScaleForHwnd(_mainHwnd);
        if (scale <= 0) scale = 1.0;

        // Estimate width cleanly based on text length
        double estLogicalW = Math.Clamp(72 + message.Length * 7.2, 180, 480);
        int w = (int)Math.Round(estLogicalW * scale);
        int h = (int)Math.Round(38 * scale);

        Win32.GetWindowRect(_mainHwnd, out Win32.RECT mainRect);
        int mainW = mainRect.Right - mainRect.Left;
        int x = mainRect.Left + Math.Max(0, (mainW - w) / 2);
        int y = mainRect.Top + (int)Math.Round(52 * scale);

        Win32.SetWindowPos(_hwnd, IntPtr.Zero, x, y, w, h,
            Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE | Win32.SWP_SHOWWINDOW);
    }

    public void HideToast()
    {
        Win32.ShowWindow(_hwnd, Win32.SW_HIDE);
    }
}
