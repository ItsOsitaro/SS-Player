using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace SSPlayer.Helpers;

/// <summary>
/// Shared helper for resolving and switching theme-aware brushes across
/// the default Windows 11 Media Player skin and the selectable Anitale
/// ("Sakura &amp; Ink" Light / "Night Plum" Dark) skin.
/// </summary>
internal static class AnitaleThemeHelper
{
    public static ElementTheme CurrentTheme { get; set; } = ElementTheme.Dark;
    public static string ActiveUiStyle { get; private set; } = "Windows11";

    public static bool IsWindows11Style(string? uiStyle = null)
        => !string.Equals(uiStyle ?? ActiveUiStyle, "Anitale", StringComparison.OrdinalIgnoreCase);

    public static Brush GetBrush(ElementTheme theme, string key)
    {
        string themeKey = theme == ElementTheme.Light ? "Light" : "Dark";
        foreach (var merged in Application.Current.Resources.MergedDictionaries)
        {
            if (merged.ThemeDictionaries.TryGetValue(themeKey, out object? dictObj) &&
                dictObj is ResourceDictionary rd &&
                rd.TryGetValue(key, out object? val) &&
                val is Brush brush)
            {
                return brush;
            }
        }

        if (Application.Current.Resources.TryGetValue(key, out object? fallback) && fallback is Brush fb)
            return fb;

        return new SolidColorBrush(Colors.Transparent);
    }

    public static Windows.UI.Color GetColor(ElementTheme theme, string key, Windows.UI.Color fallback)
    {
        string themeKey = theme == ElementTheme.Light ? "Light" : "Dark";
        foreach (var merged in Application.Current.Resources.MergedDictionaries)
        {
            if (merged.ThemeDictionaries.TryGetValue(themeKey, out object? dictObj) &&
                dictObj is ResourceDictionary rd &&
                rd.TryGetValue(key, out object? val) &&
                val is Windows.UI.Color color)
            {
                return color;
            }
        }
        return fallback;
    }

    public static void ApplyContentTheme(Window window, ElementTheme theme)
    {
        if (window.Content is FrameworkElement fe)
        {
            fe.RequestedTheme = theme;
        }
    }

    /// <summary>
    /// Returns the circular Play/Pause outer ring gradient brush matching Windows 11 Media Player
    /// (warm orange-coral to magenta) or the Anitale Sakura-Crimson ring.
    /// </summary>
    public static LinearGradientBrush GetPlayRingGradient(string? uiStyle = null)
    {
        bool win11 = IsWindows11Style(uiStyle);
        var stops = new GradientStopCollection();
        if (win11)
        {
            stops.Add(new GradientStop { Color = Hex("#FFF56B33"), Offset = 0.0 });
            stops.Add(new GradientStop { Color = Hex("#FFDE415B"), Offset = 0.5 });
            stops.Add(new GradientStop { Color = Hex("#FFBE2781"), Offset = 1.0 });
        }
        else
        {
            stops.Add(new GradientStop { Color = Hex("#FFFE7791"), Offset = 0.0 });
            stops.Add(new GradientStop { Color = Hex("#FFD1375C"), Offset = 0.55 });
            stops.Add(new GradientStop { Color = Hex("#FF8C1D43"), Offset = 1.0 });
        }

        return new LinearGradientBrush
        {
            StartPoint = new Windows.Foundation.Point(0.1, 0.0),
            EndPoint = new Windows.Foundation.Point(0.9, 1.0),
            GradientStops = stops
        };
    }

    /// <summary>
    /// Updates both Light and Dark ThemeDictionaries in memory so XAML {ThemeResource}
    /// bindings reflect either the native Windows 11 Media Player palette or the Anitale palette.
    /// </summary>
    public static void ApplySkin(string? uiStyle)
    {
        ActiveUiStyle = IsWindows11Style(uiStyle) ? "Windows11" : "Anitale";
        bool win11 = IsWindows11Style(ActiveUiStyle);

        foreach (var merged in Application.Current.Resources.MergedDictionaries)
        {
            if (merged.ThemeDictionaries.TryGetValue("Light", out object? lightObj)
                && lightObj is ResourceDictionary lightDict
                && lightDict.ContainsKey("AnitalePrimaryColor"))
            {
                ApplyPaletteToDictionary(lightDict, win11, isLight: true);
            }

            if (merged.ThemeDictionaries.TryGetValue("Dark", out object? darkObj)
                && darkObj is ResourceDictionary darkDict
                && darkDict.ContainsKey("AnitalePrimaryColor"))
            {
                ApplyPaletteToDictionary(darkDict, win11, isLight: false);
            }
        }
    }

    private static void ApplyPaletteToDictionary(ResourceDictionary rd, bool win11, bool isLight)
    {
        if (win11)
        {
            if (isLight)
            {
                SetToken(rd, "AnitaleBackground", "#FFF9F9F9");
                SetToken(rd, "AnitaleSidebar", "#FFF3F3F3");
                SetToken(rd, "AnitaleCard", "#FFFFFFFF");
                SetToken(rd, "AnitaleMutedSurface", "#FFF0F0F0");
                SetToken(rd, "AnitaleControlSurface", "#FFEBEBEB");
                SetToken(rd, "AnitaleSecondary", "#FFEEEEEE");
                SetToken(rd, "AnitaleAccentTint", "#FFFCEBE4");
                SetToken(rd, "AnitaleTextPrimary", "#FF1A1A1A");
                SetToken(rd, "AnitaleTextSecondary", "#FF616161");
                SetToken(rd, "AnitaleSecondaryText", "#FF1A1A1A");
                SetToken(rd, "AnitaleAccentText", "#FFC4421A");
                SetToken(rd, "AnitaleBorder", "#FFE4E4E4");
                SetToken(rd, "AnitaleInputBorder", "#FFD0D0D0");
                SetToken(rd, "AnitalePrimary", "#FFE05324");
                SetToken(rd, "AnitalePrimaryHover", "#FFC9461B");
                SetToken(rd, "AnitalePrimaryPressed", "#FFB03B14");
                SetToken(rd, "AnitaleOnPrimary", "#FFFFFFFF");
                SetBrushColor(rd, "AnitaleDockBrush", "#FFF3F3F3");
                SetBrushColor(rd, "AnitaleViewportBackdropBrush", "#FFF9F9F9");
                SetBrushColor(rd, "AnitaleSelectionBrush", "#24E05324");
                SetBrushColor(rd, "TextControlBackground", "#FFFFFFFF");
                SetBrushColor(rd, "TextControlBackgroundPointerOver", "#FFF7F7F7");
                SetBrushColor(rd, "TextControlBackgroundFocused", "#FFFFFFFF");
                SetBrushColor(rd, "SliderTrackFill", "#FFD4D4D4");
                SetBrushColor(rd, "SliderTrackFillPointerOver", "#FFBDBDBD");
                SetBrushColor(rd, "ListViewItemBackgroundSelected", "#1EE05324");
                SetBrushColor(rd, "ListViewItemBackgroundSelectedPointerOver", "#2EE05324");
                SetBrushColor(rd, "NavigationViewDefaultPaneBackground", "#FFF3F3F3");
                SetBrushColor(rd, "NavigationViewExpandedPaneBackground", "#FFF3F3F3");
            }
            else
            {
                // Exact Windows 11 Media Player Dark Palette
                SetToken(rd, "AnitaleBackground", "#FF272727");
                SetToken(rd, "AnitaleSidebar", "#FF202020");
                SetToken(rd, "AnitaleCard", "#FF2E2E2E");
                SetToken(rd, "AnitaleMutedSurface", "#FF333333");
                SetToken(rd, "AnitaleControlSurface", "#FF363636");
                SetToken(rd, "AnitaleSecondary", "#FF343434");
                SetToken(rd, "AnitaleAccentTint", "#FF3A2823");
                SetToken(rd, "AnitaleTextPrimary", "#FFFFFFFF");
                SetToken(rd, "AnitaleTextSecondary", "#FFADADAD");
                SetToken(rd, "AnitaleSecondaryText", "#FFFFFFFF");
                SetToken(rd, "AnitaleAccentText", "#FFFF9B76");
                SetToken(rd, "AnitaleBorder", "#FF353535");
                SetToken(rd, "AnitaleInputBorder", "#FF464646");
                SetToken(rd, "AnitalePrimary", "#FFF2673A");
                SetToken(rd, "AnitalePrimaryHover", "#FFF57D56");
                SetToken(rd, "AnitalePrimaryPressed", "#FFD95429");
                SetToken(rd, "AnitaleOnPrimary", "#FFFFFFFF");
                SetBrushColor(rd, "AnitaleDockBrush", "#FF1E1E1E");
                SetBrushColor(rd, "AnitaleViewportBackdropBrush", "#FF000000");
                SetBrushColor(rd, "AnitaleSelectionBrush", "#29F2673A");
                SetBrushColor(rd, "TextControlBackground", "#FF2C2C2C");
                SetBrushColor(rd, "TextControlBackgroundPointerOver", "#FF323232");
                SetBrushColor(rd, "TextControlBackgroundFocused", "#FF202020");
                SetBrushColor(rd, "SliderTrackFill", "#FF545454");
                SetBrushColor(rd, "SliderTrackFillPointerOver", "#FF686868");
                SetBrushColor(rd, "ListViewItemBackgroundSelected", "#24F2673A");
                SetBrushColor(rd, "ListViewItemBackgroundSelectedPointerOver", "#34F2673A");
                SetBrushColor(rd, "NavigationViewDefaultPaneBackground", "#FF202020");
                SetBrushColor(rd, "NavigationViewExpandedPaneBackground", "#FF202020");
            }
        }
        else
        {
            if (isLight)
            {
                // Sakura & Ink (Light)
                SetToken(rd, "AnitaleBackground", "#FFFAF5F9");
                SetToken(rd, "AnitaleSidebar", "#FFFFFFFF");
                SetToken(rd, "AnitaleCard", "#FFFFFFFF");
                SetToken(rd, "AnitaleMutedSurface", "#FFF3EAF0");
                SetToken(rd, "AnitaleControlSurface", "#FFF3EAF0");
                SetToken(rd, "AnitaleSecondary", "#FFF3E0EC");
                SetToken(rd, "AnitaleAccentTint", "#FFFBD3E6");
                SetToken(rd, "AnitaleTextPrimary", "#FF2F1D2B");
                SetToken(rd, "AnitaleTextSecondary", "#FF796572");
                SetToken(rd, "AnitaleSecondaryText", "#FF84253F");
                SetToken(rd, "AnitaleAccentText", "#FF811838");
                SetToken(rd, "AnitaleBorder", "#FFF0D7E4");
                SetToken(rd, "AnitaleInputBorder", "#FFEACADB");
                SetToken(rd, "AnitalePrimary", "#FFD1375C");
                SetToken(rd, "AnitalePrimaryHover", "#FFAA345C");
                SetToken(rd, "AnitalePrimaryPressed", "#FF8C1D43");
                SetToken(rd, "AnitaleOnPrimary", "#FFFAFCFC");
                SetBrushColor(rd, "AnitaleDockBrush", "#F5FFFFFF");
                SetBrushColor(rd, "AnitaleViewportBackdropBrush", "#FFFAF5F9");
                SetBrushColor(rd, "AnitaleSelectionBrush", "#3DD1375C");
                SetBrushColor(rd, "TextControlBackground", "#FFFFFFFF");
                SetBrushColor(rd, "TextControlBackgroundPointerOver", "#FFFAF5F9");
                SetBrushColor(rd, "TextControlBackgroundFocused", "#FFFFFFFF");
                SetBrushColor(rd, "SliderTrackFill", "#FFF0D7E4");
                SetBrushColor(rd, "SliderTrackFillPointerOver", "#FFEACADB");
                SetBrushColor(rd, "ListViewItemBackgroundSelected", "#2ED1375C");
                SetBrushColor(rd, "ListViewItemBackgroundSelectedPointerOver", "#3DD1375C");
                SetBrushColor(rd, "NavigationViewDefaultPaneBackground", "#FFFFFFFF");
                SetBrushColor(rd, "NavigationViewExpandedPaneBackground", "#FFFFFFFF");
            }
            else
            {
                // Night Plum (Dark)
                SetToken(rd, "AnitaleBackground", "#FF190F17");
                SetToken(rd, "AnitaleSidebar", "#FF261923");
                SetToken(rd, "AnitaleCard", "#FF261923");
                SetToken(rd, "AnitaleMutedSurface", "#FF2D1F2A");
                SetToken(rd, "AnitaleControlSurface", "#FF3B2636");
                SetToken(rd, "AnitaleSecondary", "#FF342230");
                SetToken(rd, "AnitaleAccentTint", "#FF422637");
                SetToken(rd, "AnitaleTextPrimary", "#FFF0E4EB");
                SetToken(rd, "AnitaleTextSecondary", "#FFBA95A7");
                SetToken(rd, "AnitaleSecondaryText", "#FFEAC4D8");
                SetToken(rd, "AnitaleAccentText", "#FFF5DDE8");
                SetToken(rd, "AnitaleBorder", "#FF422E3D");
                SetToken(rd, "AnitaleInputBorder", "#FF453040");
                SetToken(rd, "AnitalePrimary", "#FFFE7791");
                SetToken(rd, "AnitalePrimaryHover", "#FFE8577A");
                SetToken(rd, "AnitalePrimaryPressed", "#FFD1375C");
                SetToken(rd, "AnitaleOnPrimary", "#FF30020E");
                SetBrushColor(rd, "AnitaleDockBrush", "#EE261923");
                SetBrushColor(rd, "AnitaleViewportBackdropBrush", "#FF190F17");
                SetBrushColor(rd, "AnitaleSelectionBrush", "#3DFE7791");
                SetBrushColor(rd, "TextControlBackground", "#FF261923");
                SetBrushColor(rd, "TextControlBackgroundPointerOver", "#FF2D1F2A");
                SetBrushColor(rd, "TextControlBackgroundFocused", "#FF261923");
                SetBrushColor(rd, "SliderTrackFill", "#FF422E3D");
                SetBrushColor(rd, "SliderTrackFillPointerOver", "#FF453040");
                SetBrushColor(rd, "ListViewItemBackgroundSelected", "#3DFE7791");
                SetBrushColor(rd, "ListViewItemBackgroundSelectedPointerOver", "#4DFE7791");
                SetBrushColor(rd, "NavigationViewDefaultPaneBackground", "#FF261923");
                SetBrushColor(rd, "NavigationViewExpandedPaneBackground", "#FF261923");
            }
        }

        // Synchronize WinUI 3 system theme override brushes inside the same dictionary
        SyncSystemOverrides(rd);
    }

    private static void SyncSystemOverrides(ResourceDictionary rd)
    {
        CopyColorToBrushes(rd, "AnitaleBackgroundColor",
            "ApplicationPageBackgroundThemeBrush");
        CopyColorToBrushes(rd, "AnitaleCardColor",
            "CardBackgroundFillColorDefaultBrush", "LayerFillColorDefaultBrush",
            "ContentDialogBackground", "FlyoutPresenterBackground", "MenuFlyoutPresenterBackground");
        CopyColorToBrushes(rd, "AnitaleMutedSurfaceColor",
            "CardBackgroundFillColorSecondaryBrush");
        CopyColorToBrushes(rd, "AnitaleBorderColor",
            "CardStrokeColorDefaultBrush", "DividerStrokeColorDefaultBrush",
            "ContentDialogBorderBrush", "MenuFlyoutPresenterBorderBrush");
        CopyColorToBrushes(rd, "AnitaleInputBorderColor",
            "ControlStrokeColorDefaultBrush", "TextControlBorderBrush");
        CopyColorToBrushes(rd, "AnitaleTextPrimaryColor",
            "TextFillColorPrimaryBrush", "TextControlForeground",
            "TextControlForegroundPointerOver", "TextControlForegroundFocused");
        CopyColorToBrushes(rd, "AnitaleTextSecondaryColor",
            "TextFillColorSecondaryBrush", "TextControlPlaceholderForeground");
        CopyColorToBrushes(rd, "AnitalePrimaryColor",
            "AccentFillColorDefaultBrush", "FocusStrokeColorOuterBrush",
            "TextControlBorderBrushFocused", "NavigationViewSelectionIndicatorForeground",
            "AccentButtonBackground", "ButtonBackgroundPressed",
            "ToggleSwitchFillOn", "SliderTrackValueFill", "SliderThumbBackground",
            "ProgressBarForeground", "CheckBoxCheckBackgroundFillChecked",
            "ListViewItemSelectionIndicatorBrush", "AccentTextFillColorPrimaryBrush");
        CopyColorToBrushes(rd, "AnitalePrimaryHoverColor",
            "AccentFillColorSecondaryBrush", "TextControlBorderBrushPointerOver",
            "ToggleSwitchFillOnPointerOver", "SliderTrackValueFillPointerOver",
            "SliderThumbBackgroundPointerOver", "CheckBoxCheckBackgroundFillCheckedPointerOver");
        CopyColorToBrushes(rd, "AnitalePrimaryPressedColor",
            "AccentFillColorTertiaryBrush", "ToggleSwitchFillOnPressed",
            "SliderTrackValueFillPressed", "SliderThumbBackgroundPressed");
        CopyColorToBrushes(rd, "AnitaleOnPrimaryColor",
            "TextOnAccentFillColorPrimaryBrush");

        if (rd.TryGetValue("AnitalePrimaryColor", out object? primObj) && primObj is Windows.UI.Color primColor)
        {
            rd["SystemAccentColor"] = primColor;
        }
    }

    public static void SetBrushSafe(ResourceDictionary rd, string brushKey, Windows.UI.Color color)
    {
        if (rd.TryGetValue(brushKey, out object? brushObj) && brushObj is SolidColorBrush sb)
        {
            try
            {
                sb.Color = color;
                return;
            }
            catch (UnauthorizedAccessException)
            {
                // XBF-compiled brushes can be sealed/immutable in Release; replace entry with mutable brush
            }
        }
        rd[brushKey] = new SolidColorBrush(color);
    }

    private static void SetToken(ResourceDictionary rd, string prefix, string hex)
    {
        var color = Hex(hex);
        rd[prefix + "Color"] = color;
        SetBrushSafe(rd, prefix + "Brush", color);
    }

    private static void SetBrushColor(ResourceDictionary rd, string brushKey, string hex)
    {
        if (rd.ContainsKey(brushKey))
        {
            SetBrushSafe(rd, brushKey, Hex(hex));
        }
    }

    private static void CopyColorToBrushes(ResourceDictionary rd, string colorKey, params string[] brushKeys)
    {
        if (!rd.TryGetValue(colorKey, out object? colorObj) || colorObj is not Windows.UI.Color color)
            return;

        foreach (string key in brushKeys)
        {
            if (rd.ContainsKey(key))
            {
                SetBrushSafe(rd, key, color);
            }
        }
    }

    private static Windows.UI.Color Hex(string raw)
    {
        string c = raw.Trim().TrimStart('#');
        if (c.Length == 6) c = "FF" + c;
        byte a = Convert.ToByte(c[..2], 16);
        byte r = Convert.ToByte(c[2..4], 16);
        byte g = Convert.ToByte(c[4..6], 16);
        byte b = Convert.ToByte(c[6..8], 16);
        return Windows.UI.Color.FromArgb(a, r, g, b);
    }
}
