using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using WinRT.Interop;
using Win32 = SSPlayer.Helpers.Win32Interop;

namespace SSPlayer.Helpers;

/// <summary>
/// Owned borderless WinUI 3 floating card displayed in the bottom-right corner
/// during the final seconds of an episode to announce and trigger Up Next.
/// </summary>
public sealed class NextEpisodeOverlayWindow : Window
{
    private readonly IntPtr _hwnd;
    private readonly IntPtr _ownerHwnd;
    private readonly TextBlock _countdownText;
    private readonly TextBlock _nextTitleText;
    private readonly Button _playBtn;
    private readonly Button _cancelBtn;
    private readonly Border _rootCard;

    public bool IsVisibleOnScreen { get; private set; }
    public event Action? PlayNowClicked;
    public event Action? CancelClicked;

    public NextEpisodeOverlayWindow(IntPtr ownerHwnd)
    {
        _ownerHwnd = ownerHwnd;
        Title = "SSPlayerNextEpisode";
        _hwnd = WindowNative.GetWindowHandle(this);

        var winId = Win32.GetWindowIdFromWindow(_hwnd);
        var appWin = AppWindow.GetFromWindowId(winId);
        appWin.IsShownInSwitchers = false;

        if (appWin.Presenter is OverlappedPresenter presenter)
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
            appWin.TitleBar.ButtonBackgroundColor = Colors.Transparent;
            appWin.TitleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
        }

        if (_ownerHwnd != IntPtr.Zero)
        {
            Win32.SetWindowLongPtr(_hwnd, Win32.GWLP_HWNDPARENT, _ownerHwnd);
        }

        _countdownText = new TextBlock
        {
            Text = "Up Next in 10s",
            FontSize = 11,
            FontWeight = Microsoft.UI.Text.FontWeights.Bold
        };

        _nextTitleText = new TextBlock
        {
            Text = string.Empty,
            FontSize = 13,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        _playBtn = new Button
        {
            Content = "Play Now",
            Padding = new Thickness(12, 4, 12, 4),
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(0),
            FontSize = 11,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold
        };
        _playBtn.Click += (s, e) => PlayNowClicked?.Invoke();

        _cancelBtn = new Button
        {
            Content = "Cancel",
            Padding = new Thickness(10, 4, 10, 4),
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(1),
            FontSize = 11
        };
        _cancelBtn.Click += (s, e) =>
        {
            HideCard();
            CancelClicked?.Invoke();
        };

        var btnRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 6, 0, 0) };
        btnRow.Children.Add(_playBtn);
        btnRow.Children.Add(_cancelBtn);

        var stack = new StackPanel { Spacing = 3 };
        stack.Children.Add(_countdownText);
        stack.Children.Add(_nextTitleText);
        stack.Children.Add(btnRow);

        _rootCard = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(14, 10, 14, 10),
            Child = stack
        };
        Content = _rootCard;
        ApplyTheme(ElementTheme.Dark);

        Win32.ShowWindow(_hwnd, 0);
    }

    public void ApplyTheme(ElementTheme theme)
    {
        AnitaleThemeHelper.ApplyContentTheme(this, theme);
        _rootCard.Background = AnitaleThemeHelper.GetBrush(theme, "AnitaleCardBrush");
        _rootCard.BorderBrush = AnitaleThemeHelper.GetBrush(theme, "AnitaleBorderBrush");
        _countdownText.Foreground = AnitaleThemeHelper.GetBrush(theme, "AnitalePrimaryBrush");
        _nextTitleText.Foreground = AnitaleThemeHelper.GetBrush(theme, "AnitaleTextPrimaryBrush");
        _playBtn.Background = AnitaleThemeHelper.GetBrush(theme, "AnitalePrimaryBrush");
        _playBtn.Foreground = AnitaleThemeHelper.GetBrush(theme, "AnitaleOnPrimaryBrush");
        _cancelBtn.Background = AnitaleThemeHelper.GetBrush(theme, "AnitaleSecondaryBrush");
        _cancelBtn.Foreground = AnitaleThemeHelper.GetBrush(theme, "AnitaleSecondaryTextBrush");
        _cancelBtn.BorderBrush = AnitaleThemeHelper.GetBrush(theme, "AnitaleBorderBrush");
    }

    public void ShowCountdown(string nextTitle, int secondsRemaining, int mainRight, int mainBottom, double dpiScale)
    {
        if (dpiScale <= 0) dpiScale = 1.0;
        _countdownText.Text = $"Up Next in {Math.Max(0, secondsRemaining)}s";
        _nextTitleText.Text = nextTitle;

        int w = DpiHelper.ToPhysical(296, dpiScale);
        int h = DpiHelper.ToPhysical(96, dpiScale);
        int x = mainRight - w - DpiHelper.ToPhysical(22, dpiScale);
        int y = mainBottom - h - DpiHelper.ToPhysical(115, dpiScale);

        Win32.SetWindowPos(_hwnd, new IntPtr(-1), x, y, w, h, Win32.SWP_NOACTIVATE | Win32.SWP_SHOWWINDOW);
        IsVisibleOnScreen = true;
    }

    public void HideCard()
    {
        if (IsVisibleOnScreen)
        {
            Win32.ShowWindow(_hwnd, 0);
            IsVisibleOnScreen = false;
        }
    }
}
