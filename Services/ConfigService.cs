using System.IO;
using System.Text;
using System.Text.Json;
using SSPlayer.Models;

namespace SSPlayer.Services;

/// <summary>
/// Thread-safe configuration service with atomic file writes and 500ms debounce saving.
/// </summary>
public sealed class ConfigService : IDisposable
{
    private static readonly string DefaultFolder = AppPaths.DataDirectory;

    public string ConfigDirectory { get; }
    public string ConfigFilePath { get; }

    public PlayerConfig Config { get; private set; }

    private readonly object _lock = new();
    private System.Threading.Timer? _debounceTimer;
    private bool _isDirty = false;
    private bool _disposed = false;

    public ConfigService(string? customFolder = null)
    {
        ConfigDirectory = customFolder ?? DefaultFolder;
        ConfigFilePath = Path.Combine(ConfigDirectory, "config.json");

        EnsureDirectory();
        Config = LoadConfig();
    }

    private void EnsureDirectory()
    {
        try
        {
            if (!Directory.Exists(ConfigDirectory))
            {
                Directory.CreateDirectory(ConfigDirectory);
            }
        }
        catch
        {
            // Ignore directory creation errors
        }
    }

    public PlayerConfig LoadConfig()
    {
        lock (_lock)
        {
            if (!File.Exists(ConfigFilePath))
            {
                return new PlayerConfig();
            }

            try
            {
                string json = File.ReadAllText(ConfigFilePath, Encoding.UTF8);
                if (string.IsNullOrWhiteSpace(json))
                {
                    return new PlayerConfig();
                }

                var loaded = JsonSerializer.Deserialize<PlayerConfig>(json);
                if (loaded == null) return new PlayerConfig();

                // Migrate legacy invalid SubtitleSize default (48.0 -> 1.0 scale)
                if (loaded.SubtitleSize > 3.0 || loaded.SubtitleSize < 0.5)
                {
                    loaded.SubtitleSize = 1.0;
                }
                if (loaded.EqualizerBands == null || loaded.EqualizerBands.Length != 10)
                {
                    loaded.EqualizerBands = new double[10];
                }
                return loaded;
            }
            catch
            {
                // On corrupted config, safely return default without throwing
                return new PlayerConfig();
            }
        }
    }

    /// <summary>
    /// Notify that settings changed. Queues an atomic write with 500ms debounce.
    /// </summary>
    public void SaveDebounced()
    {
        lock (_lock)
        {
            _isDirty = true;
            if (_debounceTimer == null)
            {
                _debounceTimer = new System.Threading.Timer(_ =>
                {
                    SaveImmediate();
                }, null, 500, System.Threading.Timeout.Infinite);
            }
            else
            {
                _debounceTimer.Change(500, System.Threading.Timeout.Infinite);
            }
        }
    }

    /// <summary>
    /// Immediately perform an atomic write of the current configuration.
    /// </summary>
    public void SaveImmediate()
    {
        lock (_lock)
        {
            _isDirty = false;
            EnsureDirectory();

            string tempPath = ConfigFilePath + ".tmp";
            try
            {
                string json = JsonSerializer.Serialize(Config, new JsonSerializerOptions
                {
                    WriteIndented = true
                });

                File.WriteAllText(tempPath, json, Encoding.UTF8);
                File.Move(tempPath, ConfigFilePath, overwrite: true);
            }
            catch
            {
                // Clean up leftover temp file on error
                try
                {
                    if (File.Exists(tempPath))
                    {
                        File.Delete(tempPath);
                    }
                }
                catch
                {
                    // Ignore cleanup error
                }
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        lock (_lock)
        {
            _debounceTimer?.Dispose();
            _debounceTimer = null;

            if (_isDirty)
            {
                SaveImmediate();
            }
        }
    }
}
