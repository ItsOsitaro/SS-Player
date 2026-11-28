using System;
using System.Collections.Generic;

namespace SSPlayer.Services;

/// <summary>
/// Provides localized UI strings for English ("en") and Persian ("fa") with RTL detection.
/// </summary>
public sealed class LocalizationService
{
    public static IReadOnlyList<string> SupportedLanguages { get; } = new[] { "en", "fa" };

    private static readonly IReadOnlyDictionary<string, string> EnglishStrings =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["AppName"] = "SS Player",
            ["OpenFile"] = "Open File",
            ["OpenFolder"] = "Open Folder",
            ["OpenStream"] = "Open Stream URL",
            ["Settings"] = "Settings",
            ["About"] = "About",
            ["Playlist"] = "Playlist",
            ["Subtitles"] = "Subtitles",
            ["Audio"] = "Audio",
            ["Video"] = "Video",
            ["Bookmarks"] = "Bookmarks",
            ["Stats"] = "Statistics",
            ["History"] = "History",
            ["MediaWall"] = "Media Wall",
            ["Home"] = "Home",
            ["Search"] = "Search",
            ["Play"] = "Play",
            ["Pause"] = "Pause",
            ["Stop"] = "Stop",
            ["Previous"] = "Previous",
            ["Next"] = "Next",
            ["Mute"] = "Mute",
            ["Unmute"] = "Unmute",
            ["Fullscreen"] = "Fullscreen",
            ["ExitFullscreen"] = "Exit Fullscreen",
            ["SkipIntro"] = "Skip Intro",
            ["NoMediaTitle"] = "No Media Loaded",
            ["ContinueWatching"] = "Continue Watching",
            ["ClearHistory"] = "Clear History",
            ["ClearBookmarks"] = "Clear Bookmarks",
            ["AddBookmark"] = "Add Bookmark",
            ["Language"] = "Language",
            ["English"] = "English",
            ["Persian"] = "Persian (فارسی)",
            ["Theme"] = "Theme",
            ["General"] = "General",
            ["Shortcuts"] = "Keyboard Shortcuts",
            ["Backup"] = "Backup & Restore",
            ["ExportBackup"] = "Export Backup",
            ["ImportBackup"] = "Import Backup",
            ["NetworkShares"] = "Network Shares",
            ["AddShare"] = "Add Share",
            ["RemoveShare"] = "Remove Share",
            ["Epg"] = "TV Guide (EPG)",
            ["NowPlaying"] = "Now Playing",
            ["Lyrics"] = "Lyrics",
            ["NoLyrics"] = "No lyrics found",
            ["Speed"] = "Playback Speed",
            ["Volume"] = "Volume",
            ["AspectRatio"] = "Aspect Ratio",
            ["Shaders"] = "Shaders",
            ["Screenshot"] = "Screenshot",
            ["PictureInPicture"] = "Picture-in-Picture",
            ["AlwaysOnTop"] = "Always on Top",
            ["Repeat"] = "Repeat",
            ["Shuffle"] = "Shuffle",
            ["SubtitleTrack"] = "Subtitle Track",
            ["AudioTrack"] = "Audio Track",
            ["VideoTrack"] = "Video Track",
            ["HardwareDecoding"] = "Hardware Decoding",
            ["CheckForUpdates"] = "Check for Updates",
            ["Version"] = "Version",
            ["Rescan"] = "Rescan",
            ["Filter"] = "Filter",
            ["Cancel"] = "Cancel",
            ["Close"] = "Close",
            ["Save"] = "Save",
            ["Delete"] = "Delete",
            ["Add"] = "Add",
            ["Remove"] = "Remove",
            ["Refresh"] = "Refresh",
            ["Browse"] = "Browse",
            ["Loading"] = "Loading...",
            ["Error"] = "Error",
            ["Success"] = "Success",
            ["EmptyList"] = "Nothing to show"
        };

    private static readonly IReadOnlyDictionary<string, string> PersianStrings =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["AppName"] = "اس‌اس پلیر",
            ["OpenFile"] = "باز کردن فایل",
            ["OpenFolder"] = "باز کردن پوشه",
            ["OpenStream"] = "باز کردن لینک پخش",
            ["Settings"] = "تنظیمات",
            ["About"] = "درباره برنامه",
            ["Playlist"] = "فهرست پخش",
            ["Subtitles"] = "زیرنویس",
            ["Audio"] = "صدا",
            ["Video"] = "تصویر",
            ["Bookmarks"] = "نشانک‌ها",
            ["Stats"] = "آمار پخش",
            ["History"] = "تاریخچه",
            ["MediaWall"] = "دیوار رسانه",
            ["Home"] = "خانه",
            ["Search"] = "جستجو",
            ["Play"] = "پخش",
            ["Pause"] = "توقف موقت",
            ["Stop"] = "توقف",
            ["Previous"] = "قبلی",
            ["Next"] = "بعدی",
            ["Mute"] = "بی‌صدا",
            ["Unmute"] = "وصل صدا",
            ["Fullscreen"] = "تمام‌صفحه",
            ["ExitFullscreen"] = "خروج از تمام‌صفحه",
            ["SkipIntro"] = "رد کردن تیتراژ",
            ["NoMediaTitle"] = "رسانه‌ای بارگذاری نشده است",
            ["ContinueWatching"] = "ادامه تماشا",
            ["ClearHistory"] = "پاک کردن تاریخچه",
            ["ClearBookmarks"] = "پاک کردن نشانک‌ها",
            ["AddBookmark"] = "افزودن نشانک",
            ["Language"] = "زبان",
            ["English"] = "انگلیسی (English)",
            ["Persian"] = "فارسی",
            ["Theme"] = "پوسته",
            ["General"] = "عمومی",
            ["Shortcuts"] = "کلیدهای میانبر",
            ["Backup"] = "پشتیبان‌گیری و بازیابی",
            ["ExportBackup"] = "تهیه نسخه پشتیبان",
            ["ImportBackup"] = "بازیابی نسخه پشتیبان",
            ["NetworkShares"] = "پوشه‌های شبکه",
            ["AddShare"] = "افزودن مسیر شبکه",
            ["RemoveShare"] = "حذف مسیر شبکه",
            ["Epg"] = "راهنمای برنامه‌ها (EPG)",
            ["NowPlaying"] = "در حال پخش",
            ["Lyrics"] = "متن آهنگ",
            ["NoLyrics"] = "متن آهنگ یافت نشد",
            ["Speed"] = "سرعت پخش",
            ["Volume"] = "بلندی صدا",
            ["AspectRatio"] = "نسبت تصویر",
            ["Shaders"] = "شیدرها",
            ["Screenshot"] = "گرفتن عکس از صفحه",
            ["PictureInPicture"] = "تصویر در تصویر",
            ["AlwaysOnTop"] = "همیشه در بالا",
            ["Repeat"] = "تکرار",
            ["Shuffle"] = "پخش تصادفی",
            ["SubtitleTrack"] = "مسیر زیرنویس",
            ["AudioTrack"] = "مسیر صدا",
            ["VideoTrack"] = "مسیر تصویر",
            ["HardwareDecoding"] = "رمزگشایی سخت‌افزاری",
            ["CheckForUpdates"] = "بررسی به‌روزرسانی",
            ["Version"] = "نسخه",
            ["Rescan"] = "اسکن مجدد",
            ["Filter"] = "فیلتر",
            ["Cancel"] = "انصراف",
            ["Close"] = "بستن",
            ["Save"] = "ذخیره",
            ["Delete"] = "حذف",
            ["Add"] = "افزودن",
            ["Remove"] = "حذف",
            ["Refresh"] = "تازه‌سازی",
            ["Browse"] = "انتخاب مسیر",
            ["Loading"] = "در حال بارگذاری...",
            ["Error"] = "خطا",
            ["Success"] = "موفق",
            ["EmptyList"] = "موردی برای نمایش وجود ندارد"
        };

    public static bool IsRtl(string? lang) =>
        string.Equals(lang, "fa", StringComparison.OrdinalIgnoreCase);

    public string GetString(string? lang, string key)
    {
        if (string.IsNullOrWhiteSpace(key))
            return string.Empty;

        if (IsPersian(lang) && PersianStrings.TryGetValue(key, out string? faValue))
            return faValue;

        if (EnglishStrings.TryGetValue(key, out string? enValue))
            return enValue;

        return key;
    }

    public bool TryGetString(string? lang, string key, out string value)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            value = string.Empty;
            return false;
        }

        if (IsPersian(lang) && PersianStrings.TryGetValue(key, out string? faValue))
        {
            value = faValue;
            return true;
        }

        if (EnglishStrings.TryGetValue(key, out string? enValue))
        {
            value = enValue;
            return true;
        }

        value = key;
        return false;
    }

    public IReadOnlyDictionary<string, string> GetAllStrings(string? lang) =>
        IsPersian(lang) ? PersianStrings : EnglishStrings;

    private static bool IsPersian(string? lang) =>
        string.Equals(lang, "fa", StringComparison.OrdinalIgnoreCase) ||
        (lang is not null && lang.StartsWith("fa-", StringComparison.OrdinalIgnoreCase));
}
