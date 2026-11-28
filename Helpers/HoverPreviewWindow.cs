using System;
using System.IO;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using WinRT.Interop;
using Win32 = SSPlayer.Helpers.Win32Interop;

namespace SSPlayer.Helpers;

/// <summary>
/// A sleek, borderless, owned WinUI 3 popup window for Seekbar Hover Previews.
/// Floats strictly above Win32 libmpv video (zero Airspace clipping) in both windowed
/// and fullscreen modes, showing a crisp frame thumbnail and formatted timestamp.
/// </summary>
public sealed class HoverPreviewWindow : Window
{
    private readonly IntPtr _hwnd;
    private readonly AppWindow _appWindow;
    private readonly IntPtr _mainHwnd;

    private readonly Border _rootCard;
    private readonly Border _imageClipBorder;
    private readonly FontIcon _placeholderIcon;
    private readonly Border _timePillBorder;
    private readonly Image _previewImage;
    private readonly StackPanel _placeholderPanel;
    private readonly TextBlock _timeText;

    private string? _currentShownPath;

    public HoverPreviewWindow(IntPtr mainHwnd)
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
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(4)
        };

        var mainGrid = new Grid();

        // 1. Image Thumbnail
        _previewImage = new Image
        {
            Stretch = Stretch.UniformToFill,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch
        };

        _imageClipBorder = new Border
        {
            CornerRadius = new CornerRadius(8),
            Child = _previewImage
        };
        mainGrid.Children.Add(_imageClipBorder);

        // 2. Placeholder when image is generating or unavailable
        _placeholderPanel = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            Spacing = 4,
            Visibility = Visibility.Visible
        };
        _placeholderIcon = new FontIcon
        {
            Glyph = "\uE714", // Video camera glyph
            FontSize = 20,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        _placeholderPanel.Children.Add(_placeholderIcon);
        mainGrid.Children.Add(_placeholderPanel);

        // 3. Timestamp Pill (Bottom Center)
        _timePillBorder = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 6),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(6, 2, 6, 2)
        };
        _timeText = new TextBlock
        {
            Text = "00:00",
            FontSize = 11,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            FontFamily = new FontFamily("Consolas, Segoe UI")
        };
        _timePillBorder.Child = _timeText;
        mainGrid.Children.Add(_timePillBorder);

        _rootCard.Child = mainGrid;
        Content = _rootCard;
        ApplyTheme(ElementTheme.Dark);

        // Hide initially
        Win32.ShowWindow(_hwnd, Win32.SW_HIDE);
    }

    public void ApplyTheme(ElementTheme theme)
    {
        AnitaleThemeHelper.ApplyContentTheme(this, theme);
        _rootCard.Background = AnitaleThemeHelper.GetBrush(theme, "AnitaleCardBrush");
        _rootCard.BorderBrush = AnitaleThemeHelper.GetBrush(theme, "AnitaleBorderBrush");
        _imageClipBorder.Background = AnitaleThemeHelper.GetBrush(theme, "AnitaleMutedSurfaceBrush");
        _placeholderIcon.Foreground = AnitaleThemeHelper.GetBrush(theme, "AnitaleTextSecondaryBrush");
        _timePillBorder.Background = AnitaleThemeHelper.GetBrush(theme, "AnitaleSecondaryBrush");
        _timePillBorder.BorderBrush = AnitaleThemeHelper.GetBrush(theme, "AnitaleBorderBrush");
        _timeText.Foreground = AnitaleThemeHelper.GetBrush(theme, "AnitaleSecondaryTextBrush");
    }

    /// <summary>
    /// Displays or updates the hover preview at the specified screen position and timestamp.
    /// </summary>
    public void ShowPreview(string? imagePath, double timestamp, int screenX, int screenY, double dpiScale)
    {
        if (dpiScale <= 0) dpiScale = 1.0;

        _timeText.Text = FormatTime(timestamp);

        if (!string.IsNullOrEmpty(imagePath) && File.Exists(imagePath))
        {
            if (_currentShownPath != imagePath)
            {
                try
                {
                    var bitmap = new BitmapImage(new Uri(imagePath));
                    _previewImage.Source = bitmap;
                    _placeholderPanel.Visibility = Visibility.Collapsed;
                    _currentShownPath = imagePath;
                }
                catch
                {
                    _previewImage.Source = null;
                    _placeholderPanel.Visibility = Visibility.Visible;
                }
            }
        }
        else
        {
            _previewImage.Source = null;
            _placeholderPanel.Visibility = Visibility.Visible;
            _currentShownPath = null;
        }

        int w = (int)Math.Round(180 * dpiScale);
        int h = (int)Math.Round(120 * dpiScale);
        int x = screenX - (w / 2);
        int y = screenY - h - (int)Math.Round(14 * dpiScale);

        // Keep inside the active monitor bounds (supports multi-monitor & negative coords)
        var mi = new Win32.MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<Win32.MONITORINFO>() };
        IntPtr hMon = Win32.MonitorFromWindow(_mainHwnd, Win32.MONITOR_DEFAULTTONEAREST);
        if (Win32.GetMonitorInfo(hMon, ref mi))
        {
            int minX = mi.rcMonitor.Left + 8;
            int maxX = mi.rcMonitor.Right - w - 8;
            int minY = mi.rcMonitor.Top + 8;
            int maxY = mi.rcMonitor.Bottom - h - 8;
            x = Math.Clamp(x, minX, Math.Max(minX, maxX));
            y = Math.Clamp(y, minY, Math.Max(minY, maxY));
        }

        Win32.SetWindowPos(_hwnd, IntPtr.Zero, x, y, w, h,
            Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE | Win32.SWP_SHOWWINDOW);
    }

    /// <summary>
    /// Hot-updates the thumbnail image once background worker finishes extracting.
    /// </summary>
    public void UpdateImage(string imagePath)
    {
        if (string.IsNullOrEmpty(imagePath) || !File.Exists(imagePath)) return;

        try
        {
            var bitmap = new BitmapImage(new Uri(imagePath));
            _previewImage.Source = bitmap;
            _placeholderPanel.Visibility = Visibility.Collapsed;
            _currentShownPath = imagePath;
        }
        catch
        {
            // Ignore load failure
        }
    }

    public void HidePreview()
    {
        Win32.ShowWindow(_hwnd, Win32.SW_HIDE);
        _previewImage.Source = null;
        _currentShownPath = null;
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
