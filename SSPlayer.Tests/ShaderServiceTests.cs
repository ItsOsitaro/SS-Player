using System;
using System.IO;
using SSPlayer.Services;
using Xunit;

namespace SSPlayer.Tests;

public sealed class ShaderServiceTests : IDisposable
{
    private readonly string _tempDir;
    private readonly ShaderService _service;

    public ShaderServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "SSPlayer_ShaderTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _service = new ShaderService(mpv: null, customFolder: _tempDir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
            // Ignore temp dir cleanup errors
        }
    }

    [Fact]
    public void ShaderFiles_AreCreatedOnInitialization()
    {
        string[] expectedFiles = new[]
        {
            "Anime4K_Fast.hook",
            "Anime4K_HQ.hook",
            "Cas_Sharpen.hook",
            "Denoise.hook"
        };

        foreach (var file in expectedFiles)
        {
            string fullPath = Path.Combine(_tempDir, file);
            Assert.True(File.Exists(fullPath), $"Expected shader file {file} to exist in {_tempDir}");
            string content = File.ReadAllText(fullPath);
            Assert.Contains("//!HOOK", content);
        }
    }

    [Theory]
    [InlineData("Anime4K Fast", "Anime4K_Fast.hook")]
    [InlineData("Anime4K HQ", "Anime4K_HQ.hook")]
    [InlineData("Cas Sharpen", "Cas_Sharpen.hook")]
    [InlineData("Denoise", "Denoise.hook")]
    public void GetShaderFilePath_ReturnsCorrectPathForValidPresets(string preset, string expectedFileName)
    {
        string? path = _service.GetShaderFilePath(preset);
        Assert.NotNull(path);
        Assert.Equal(Path.Combine(_tempDir, expectedFileName), path);
    }

    [Theory]
    [InlineData("Off")]
    [InlineData("None")]
    [InlineData("InvalidPreset")]
    [InlineData("")]
    public void GetShaderFilePath_ReturnsNullForOffOrInvalidPresets(string preset)
    {
        string? path = _service.GetShaderFilePath(preset);
        Assert.Null(path);
    }

    [Fact]
    public void ApplyPreset_UpdatesActivePresetProperty()
    {
        _service.ApplyPreset("Anime4K Fast");
        Assert.Equal("Anime4K Fast", _service.ActivePreset);

        _service.ApplyPreset("Off");
        Assert.Equal("Off", _service.ActivePreset);
    }
}
