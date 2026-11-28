using System.IO;
using SSPlayer.Services;
using Xunit;

namespace SSPlayer.Tests;

public sealed class ConfigServiceTests : IDisposable
{
    private readonly string _tempFolder;

    public ConfigServiceTests()
    {
        _tempFolder = Path.Combine(Path.GetTempPath(), "SSPlayer_ConfigTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempFolder);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempFolder))
            {
                Directory.Delete(_tempFolder, true);
            }
        }
        catch
        {
            // Ignore cleanup
        }
    }

    [Fact]
    public void DefaultConfig_HasCorrectInitialValues()
    {
        using var service = new ConfigService(_tempFolder);
        var cfg = service.Config;

        Assert.Equal(100, cfg.Volume);
        Assert.Equal(1.0, cfg.Speed);
        Assert.Equal("Tahoma", cfg.SubtitleFont);
        Assert.Equal(1.0, cfg.SubtitleSize);
        Assert.Equal("Default", cfg.Theme);
        Assert.Equal("Off", cfg.RepeatMode);
        Assert.False(cfg.Shuffle);
        Assert.Equal("auto-safe", cfg.HardwareDecoding);
        Assert.True(cfg.HdrPassthrough);
    }

    [Fact]
    public void SaveImmediate_PersistsAndLoadsConfigAtomically()
    {
        using (var service1 = new ConfigService(_tempFolder))
        {
            service1.Config.Volume = 140;
            service1.Config.Speed = 1.25;
            service1.Config.SubtitleFont = "Vazirmatn";
            service1.Config.SubtitleSize = 1.35;
            service1.Config.RepeatMode = "All";
            service1.Config.Shuffle = true;
            service1.SaveImmediate();

            Assert.True(File.Exists(service1.ConfigFilePath));
            Assert.False(File.Exists(service1.ConfigFilePath + ".tmp"));
        }

        // Reload in new instance
        using (var service2 = new ConfigService(_tempFolder))
        {
            var cfg = service2.Config;
            Assert.Equal(140, cfg.Volume);
            Assert.Equal(1.25, cfg.Speed);
            Assert.Equal("Vazirmatn", cfg.SubtitleFont);
            Assert.Equal(1.35, cfg.SubtitleSize);
            Assert.Equal("All", cfg.RepeatMode);
            Assert.True(cfg.Shuffle);
        }
    }

    [Fact]
    public void LegacySubtitleSize_Over3_MigratesToDefault1()
    {
        string filePath = Path.Combine(_tempFolder, "config.json");
        File.WriteAllText(filePath, "{\"SubtitleSize\": 48.0}");

        using var service = new ConfigService(_tempFolder);
        Assert.Equal(1.0, service.Config.SubtitleSize);
    }

    [Fact]
    public void CorruptedConfig_LoadsDefaultWithoutCrashing()
    {
        string filePath = Path.Combine(_tempFolder, "config.json");
        File.WriteAllText(filePath, "{ corrupt json ... invalid syntax");

        using var service = new ConfigService(_tempFolder);
        var cfg = service.Config;

        Assert.NotNull(cfg);
        Assert.Equal(100, cfg.Volume);
        Assert.Equal(1.0, cfg.Speed);
    }
}
