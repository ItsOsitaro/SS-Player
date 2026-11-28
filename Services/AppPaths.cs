using System.IO;

namespace SSPlayer.Services;

/// <summary>
/// Central application data & runtime path resolver.
/// Automatically switches to Portable Mode when a "portable_data" folder exists next to the executable.
/// </summary>
public static class AppPaths
{
    public static bool IsPortableMode { get; } = DetectPortableMode();

    public static string BaseDirectory => AppContext.BaseDirectory;

    public static string DataDirectory { get; } = IsPortableMode
        ? Path.Combine(AppContext.BaseDirectory, "portable_data")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SS Player");

    public static string ThumbsDirectory => Path.Combine(DataDirectory, "thumbs");
    public static string AudioCoversDirectory => Path.Combine(DataDirectory, "audio_covers");
    public static string PlaylistsDirectory => Path.Combine(DataDirectory, "playlists");
    public static string LogsDirectory => Path.Combine(DataDirectory, "logs");
    public static string ShadersDirectory => Path.Combine(DataDirectory, "shaders");
    public static string ScriptsDirectory => Path.Combine(DataDirectory, "scripts");
    public static string SubsDirectory => Path.Combine(DataDirectory, "subs");

    private static bool DetectPortableMode()
    {
        try
        {
            string portableDir = Path.Combine(AppContext.BaseDirectory, "portable_data");
            return Directory.Exists(portableDir);
        }
        catch
        {
            return false;
        }
    }

    public static void EnsureDirectory(string dir)
    {
        if (!string.IsNullOrWhiteSpace(dir) && !Directory.Exists(dir))
        {
            Directory.CreateDirectory(dir);
        }
    }
}
