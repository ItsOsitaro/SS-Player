using System;
using System.IO;
using SSPlayer.Services;
using Windows.System;
using Xunit;

namespace SSPlayer.Tests;

public sealed class KeybindingServiceTests : IDisposable
{
    private readonly string _tempDir;
    private readonly KeybindingService _service;

    public KeybindingServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "SSPlayer_KeybindingTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _service = new KeybindingService(_tempDir);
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
    public void DefaultActions_AreLoadedCorrectly()
    {
        var actions = _service.GetAllActions();
        Assert.NotEmpty(actions);

        Assert.Equal("PlayPause", _service.GetActionForGesture("Space"));
        Assert.Equal("ToggleFullscreen", _service.GetActionForGesture("F"));
        Assert.Equal("ToggleFullscreen", _service.GetActionForGesture("Enter"));
        Assert.Equal("ToggleMiniPlayer", _service.GetActionForGesture("Ctrl+M"));
        Assert.Equal("VolumeUp", _service.GetActionForGesture("Up"));
        Assert.Equal("Mute", _service.GetActionForGesture("M"));

        // PotPlayer hotkeys & OEM formatting
        Assert.Equal("ToggleFullscreen", _service.GetActionForGesture("Alt+Enter"));
        Assert.Equal("StopPlayback", _service.GetActionForGesture("F4"));
        Assert.Equal("OpenSettings", _service.GetActionForGesture("F5"));
        Assert.Equal("TogglePlaylist", _service.GetActionForGesture("F6"));
        Assert.Equal("ToggleAlwaysOnTop", _service.GetActionForGesture("F8"));
        Assert.Equal("SpeedUp", _service.GetActionForGesture("C"));
        Assert.Equal("SpeedDown", _service.GetActionForGesture("X"));
        Assert.Equal("SpeedReset", _service.GetActionForGesture("Z"));
        Assert.Equal("SubDelayMinus", _service.GetActionForGesture("Comma"));
        Assert.Equal("SubDelayPlus", _service.GetActionForGesture("Period"));
        Assert.Equal("SubDelayReset", _service.GetActionForGesture("Slash"));
        Assert.Equal("ToggleSubtitlesVisible", _service.GetActionForGesture("Alt+H"));
        Assert.Equal("JumpToStart", _service.GetActionForGesture("Home"));
        Assert.Equal("JumpToTime", _service.GetActionForGesture("G"));
        Assert.Equal("Previous", _service.GetActionForGesture("PageUp"));
        Assert.Equal("Next", _service.GetActionForGesture("PageDown"));
        Assert.Equal("PrevChapter", _service.GetActionForGesture("Shift+PageUp"));
        Assert.Equal("NextChapter", _service.GetActionForGesture("Shift+PageDown"));
        Assert.Equal("SeekBackward60", _service.GetActionForGesture("Shift+Left"));
        Assert.Equal("SeekForward60", _service.GetActionForGesture("Shift+Right"));
        Assert.Equal("SeekBackward300", _service.GetActionForGesture("Ctrl+Alt+Left"));
        Assert.Equal("SeekForward300", _service.GetActionForGesture("Ctrl+Alt+Right"));
        Assert.Equal("WindowSize50", _service.GetActionForGesture("Alt+1"));
        Assert.Equal("WindowSize100", _service.GetActionForGesture("Alt+2"));
        Assert.Equal("WindowSize150", _service.GetActionForGesture("Alt+3"));
        Assert.Equal("WindowSize200", _service.GetActionForGesture("Alt+4"));
        Assert.Equal("RotateVideo", _service.GetActionForGesture("Alt+R"));
        Assert.Equal("ResetVideoColors", _service.GetActionForGesture("Q"));
        Assert.Equal("AddBookmark", _service.GetActionForGesture("P"));
    }

    [Fact]
    public void DefaultActions_HaveZeroDuplicateGestures()
    {
        var seen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var act in _service.GetAllActions())
        {
            foreach (var part in act.DefaultGesture.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                Assert.False(seen.TryGetValue(part, out var existing),
                    $"Duplicate PotPlayer shortcut '{part}' mapped to both '{existing}' and '{act.ActionId}'");
                seen[part] = act.ActionId;
            }
        }
    }

    [Fact]
    public void FormatKeyGesture_FormatsModifiersAndKey()
    {
        string g1 = KeybindingService.FormatKeyGesture(VirtualKey.O, ctrl: true, shift: false, alt: false);
        Assert.Equal("Ctrl+O", g1);

        string g2 = KeybindingService.FormatKeyGesture(VirtualKey.S, ctrl: true, shift: true, alt: false);
        Assert.Equal("Ctrl+Shift+S", g2);

        string g3 = KeybindingService.FormatKeyGesture(VirtualKey.Space, ctrl: false, shift: false, alt: false);
        Assert.Equal("Space", g3);

        string g4 = KeybindingService.FormatKeyGesture(VirtualKey.NumberPad8, ctrl: false, shift: false, alt: false);
        Assert.Equal("NumPad8", g4);

        Assert.Equal("Comma", KeybindingService.FormatKeyGesture((VirtualKey)188, false, false, false));
        Assert.Equal("Period", KeybindingService.FormatKeyGesture((VirtualKey)190, false, false, false));
        Assert.Equal("Slash", KeybindingService.FormatKeyGesture((VirtualKey)191, false, false, false));
    }

    [Fact]
    public void SetBinding_CustomizesAction_AndPersists()
    {
        _service.SetBinding("PlayPause", "P");
        Assert.Equal("PlayPause", _service.GetActionForGesture("P"));

        // Space should no longer match if overridden
        Assert.Null(_service.GetActionForGesture("Space"));

        // Reset
        _service.ResetBinding("PlayPause");
        Assert.Equal("PlayPause", _service.GetActionForGesture("Space"));
    }

    [Fact]
    public void ResetAllToDefaults_RestoresOriginalShortcuts()
    {
        _service.SetBinding("Mute", "Ctrl+Alt+M");
        _service.SetBinding("SpeedUp", "PageUp");

        Assert.Equal("Mute", _service.GetActionForGesture("Ctrl+Alt+M"));

        _service.ResetAllToDefaults();

        Assert.Equal("Mute", _service.GetActionForGesture("M"));
        Assert.Equal("SpeedUp", _service.GetActionForGesture("]"));
    }
}
