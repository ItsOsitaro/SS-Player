using System.IO;
using System.Text;
using System.Text.Json;

namespace SSPlayer.Services;

/// <summary>
/// Per-folder playback profile overriding subtitle, audio, shader, and color settings.
/// </summary>
public sealed class FolderProfile
{
    public string FolderPath { get; set; } = string.Empty;
    public string SubtitleFont { get; set; } = "Tahoma";
    public double SubtitleSize { get; set; } = 1.0;
    public double SubtitleDelay { get; set; } = 0.0;
    public double AudioDelay { get; set; } = 0.0;
    public string ShaderPreset { get; set; } = "Off";
    public bool NightMode { get; set; } = false;
    public bool DialogueNormalization { get; set; } = false;
    public bool SmoothMotion { get; set; } = false;
    public int Brightness { get; set; } = 0;
    public int Contrast { get; set; } = 0;
}

/// <summary>
/// Thread-safe persistence and longest-prefix matching for per-folder playback profiles.
/// </summary>
public sealed class ProfileService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public string FolderPath { get; }
    public string FilePath { get; }

    private readonly object _lock = new();

    public ProfileService(string? customFolder = null)
    {
        FolderPath = customFolder ?? AppPaths.DataDirectory;
        FilePath = Path.Combine(FolderPath, "profiles.json");
        EnsureDirectory();
    }

    private void EnsureDirectory()
    {
        try
        {
            AppPaths.EnsureDirectory(FolderPath);
        }
        catch
        {
            // Ignore directory creation errors
        }
    }

    public List<FolderProfile> LoadAll()
    {
        lock (_lock)
        {
            return ReadAllInternal();
        }
    }

    public void SaveProfile(FolderProfile profile)
    {
        if (profile == null || string.IsNullOrWhiteSpace(profile.FolderPath))
            return;

        string normalizedFolder = NormalizePath(profile.FolderPath);
        if (string.IsNullOrEmpty(normalizedFolder))
            return;

        lock (_lock)
        {
            var profiles = ReadAllInternal();
            profiles.RemoveAll(p => string.Equals(
                NormalizePath(p.FolderPath),
                normalizedFolder,
                StringComparison.OrdinalIgnoreCase));

            profiles.Add(new FolderProfile
            {
                FolderPath = normalizedFolder,
                SubtitleFont = string.IsNullOrWhiteSpace(profile.SubtitleFont) ? "Tahoma" : profile.SubtitleFont,
                SubtitleSize = profile.SubtitleSize,
                SubtitleDelay = profile.SubtitleDelay,
                AudioDelay = profile.AudioDelay,
                ShaderPreset = string.IsNullOrWhiteSpace(profile.ShaderPreset) ? "Off" : profile.ShaderPreset,
                NightMode = profile.NightMode,
                DialogueNormalization = profile.DialogueNormalization,
                SmoothMotion = profile.SmoothMotion,
                Brightness = Math.Clamp(profile.Brightness, -100, 100),
                Contrast = Math.Clamp(profile.Contrast, -100, 100)
            });

            WriteAllInternal(profiles);
        }
    }

    public bool RemoveProfile(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath))
            return false;

        string normalizedFolder = NormalizePath(folderPath);
        if (string.IsNullOrEmpty(normalizedFolder))
            return false;

        lock (_lock)
        {
            var profiles = ReadAllInternal();
            int removed = profiles.RemoveAll(p => string.Equals(
                NormalizePath(p.FolderPath),
                normalizedFolder,
                StringComparison.OrdinalIgnoreCase));

            if (removed > 0)
            {
                WriteAllInternal(profiles);
                return true;
            }

            return false;
        }
    }

    public FolderProfile? FindMatchingProfile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return null;

        string normalizedFile = NormalizePath(filePath);
        if (string.IsNullOrEmpty(normalizedFile))
            return null;

        lock (_lock)
        {
            var profiles = ReadAllInternal();
            FolderProfile? bestMatch = null;
            int bestLength = -1;

            foreach (var profile in profiles)
            {
                string prefix = NormalizePath(profile.FolderPath);
                if (string.IsNullOrEmpty(prefix))
                    continue;

                if (IsPathUnderPrefix(normalizedFile, prefix) && prefix.Length > bestLength)
                {
                    bestLength = prefix.Length;
                    bestMatch = profile;
                }
            }

            return bestMatch;
        }
    }

    private List<FolderProfile> ReadAllInternal()
    {
        if (!File.Exists(FilePath))
            return new List<FolderProfile>();

        try
        {
            string json = File.ReadAllText(FilePath, Encoding.UTF8);
            if (string.IsNullOrWhiteSpace(json))
                return new List<FolderProfile>();

            return JsonSerializer.Deserialize<List<FolderProfile>>(json) ?? new List<FolderProfile>();
        }
        catch
        {
            return new List<FolderProfile>();
        }
    }

    private void WriteAllInternal(List<FolderProfile> profiles)
    {
        string tempPath = FilePath + ".tmp";
        try
        {
            EnsureDirectory();
            string json = JsonSerializer.Serialize(profiles, JsonOptions);
            File.WriteAllText(tempPath, json, Encoding.UTF8);
            File.Move(tempPath, FilePath, overwrite: true);
        }
        catch
        {
            try
            {
                if (File.Exists(tempPath))
                    File.Delete(tempPath);
            }
            catch
            {
                // Ignore temp cleanup failure
            }
        }
    }

    private static string NormalizePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return string.Empty;

        string normalized = path.Trim().Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);
        return Path.TrimEndingDirectorySeparator(normalized);
    }

    private static bool IsPathUnderPrefix(string candidatePath, string normalizedPrefix)
    {
        if (string.Equals(candidatePath, normalizedPrefix, StringComparison.OrdinalIgnoreCase))
            return true;

        string prefixWithSeparator = normalizedPrefix.EndsWith(Path.DirectorySeparatorChar)
            ? normalizedPrefix
            : normalizedPrefix + Path.DirectorySeparatorChar;

        return candidatePath.StartsWith(prefixWithSeparator, StringComparison.OrdinalIgnoreCase);
    }
}
