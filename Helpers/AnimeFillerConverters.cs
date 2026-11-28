using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;
using SSPlayer.Models;

namespace SSPlayer.Helpers;

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        return value is true ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language)
    {
        return value is Visibility.Visible;
    }
}

public sealed class FillerKindToBackgroundConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is not AnimeFillerKind kind)
            return new SolidColorBrush(Colors.Transparent);

        return kind switch
        {
            AnimeFillerKind.Canon => AnitaleThemeHelper.GetBrush(AnitaleThemeHelper.CurrentTheme, "AnitaleCanonSoftBrush"),
            AnimeFillerKind.Filler => AnitaleThemeHelper.GetBrush(AnitaleThemeHelper.CurrentTheme, "AnitaleFillerSoftBrush"),
            AnimeFillerKind.Mixed => AnitaleThemeHelper.GetBrush(AnitaleThemeHelper.CurrentTheme, "AnitaleMixedSoftBrush"),
            AnimeFillerKind.Recap => AnitaleThemeHelper.GetBrush(AnitaleThemeHelper.CurrentTheme, "AnitaleRecapSoftBrush"),
            _ => new SolidColorBrush(Colors.Transparent)
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language)
        => throw new NotSupportedException();
}

public sealed class FillerKindToForegroundConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is not AnimeFillerKind kind)
            return new SolidColorBrush(Colors.Transparent);

        return kind switch
        {
            AnimeFillerKind.Canon => AnitaleThemeHelper.GetBrush(AnitaleThemeHelper.CurrentTheme, "AnitaleCanonBrush"),
            AnimeFillerKind.Filler => AnitaleThemeHelper.GetBrush(AnitaleThemeHelper.CurrentTheme, "AnitaleFillerBrush"),
            AnimeFillerKind.Mixed => AnitaleThemeHelper.GetBrush(AnitaleThemeHelper.CurrentTheme, "AnitaleMixedBrush"),
            AnimeFillerKind.Recap => AnitaleThemeHelper.GetBrush(AnitaleThemeHelper.CurrentTheme, "AnitaleRecapBrush"),
            _ => new SolidColorBrush(Colors.Transparent)
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language)
        => throw new NotSupportedException();
}
