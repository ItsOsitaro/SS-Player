using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using SSPlayer.Models;
using Windows.System;

namespace SSPlayer.Services;

/// <summary>
/// Manages user-configurable keyboard shortcuts for SS Player.
/// Persists customized keybindings to %AppData%\SS Player\keybindings.json.
/// </summary>
public sealed class KeybindingService
{
    public string FolderPath { get; }
    public string FilePath { get; }

    private readonly object _lock = new();
    private readonly List<KeybindingAction> _actions = new();
    private readonly Dictionary<string, string> _customBindings = new(StringComparer.OrdinalIgnoreCase);

    public event Action? KeybindingsChanged;

    public KeybindingService(string? customFolder = null)
    {
        FolderPath = customFolder ?? AppPaths.DataDirectory;
        FilePath = Path.Combine(FolderPath, "keybindings.json");

        try
        {
            if (!Directory.Exists(FolderPath))
            {
                Directory.CreateDirectory(FolderPath);
            }
        }
        catch
        {
            // Ignore directory creation errors
        }

        InitDefaultActions();
        LoadCustomBindings();
    }

    private void InitDefaultActions()
    {
        _actions.Clear();

        // Playback (PotPlayer standard)
        AddDef("PlayPause", "Play / Pause", "Playback", "Space");
        AddDef("ToggleFullscreen", "Toggle Fullscreen", "Playback", "Enter, Alt+Enter, F, F11");
        AddDef("StopPlayback", "Stop Playback", "Playback", "F4, Ctrl+S");
        AddDef("ToggleMiniPlayer", "Mini-Player / PiP", "Playback", "Ctrl+M");
        AddDef("SpeedUp", "Speed +0.1x (PotPlayer: C)", "Playback", "C, ]");
        AddDef("SpeedDown", "Speed -0.1x (PotPlayer: X)", "Playback", "X, [");
        AddDef("SpeedReset", "Reset Speed 1.0x (PotPlayer: Z)", "Playback", "Z, Back");
        AddDef("AbLoop", "Toggle A-B Repeat Loop", "Playback", "L, Backslash");

        // Navigation (PotPlayer standard)
        AddDef("SeekForward5", "Seek Forward 5s", "Navigation", "Right");
        AddDef("SeekBackward5", "Seek Backward 5s", "Navigation", "Left");
        AddDef("SeekForward30", "Seek Forward 30s", "Navigation", "Ctrl+Right");
        AddDef("SeekBackward30", "Seek Backward 30s", "Navigation", "Ctrl+Left");
        AddDef("SeekForward60", "Seek Forward 1 min", "Navigation", "Shift+Right");
        AddDef("SeekBackward60", "Seek Backward 1 min", "Navigation", "Shift+Left");
        AddDef("SeekForward300", "Seek Forward 5 min", "Navigation", "Ctrl+Alt+Right");
        AddDef("SeekBackward300", "Seek Backward 5 min", "Navigation", "Ctrl+Alt+Left");
        AddDef("JumpToStart", "Jump to Beginning", "Navigation", "Home");
        AddDef("JumpToTime", "Go to Timestamp", "Navigation", "G");
        AddDef("SkipIntro", "Skip Intro (+85s)", "Navigation", "Alt+Right, K");
        AddDef("Next", "Next File in Playlist", "Navigation", "PageDown");
        AddDef("Previous", "Previous File in Playlist", "Navigation", "PageUp");
        AddDef("NextChapter", "Next Chapter", "Navigation", "Shift+PageDown");
        AddDef("PrevChapter", "Previous Chapter", "Navigation", "Shift+PageUp");
        AddDef("FrameForward", "Next Video Frame", "Navigation", "E, Shift+F");
        AddDef("FrameBack", "Previous Video Frame", "Navigation", "D");

        // Audio (PotPlayer standard)
        AddDef("VolumeUp", "Volume Up (+5%)", "Audio", "Up");
        AddDef("VolumeDown", "Volume Down (-5%)", "Audio", "Down");
        AddDef("Mute", "Toggle Mute", "Audio", "M");
        AddDef("CycleAudio", "Cycle Audio Track", "Audio", "Alt+A");

        // Subtitles (PotPlayer standard)
        AddDef("SubDelayPlus", "Subtitle Sync +0.5s (.)", "Subtitles", "Period");
        AddDef("SubDelayMinus", "Subtitle Sync -0.5s (,)", "Subtitles", "Comma");
        AddDef("SubDelayReset", "Reset Subtitle Sync (/)", "Subtitles", "Slash");
        AddDef("ToggleSubtitlesVisible", "Show / Hide Subtitles", "Subtitles", "Alt+H");
        AddDef("CycleSubtitle", "Cycle Subtitle Track", "Subtitles", "Alt+L, Alt+S");
        AddDef("SubPosUp", "Move Subtitle Up", "Subtitles", "Alt+Up");
        AddDef("SubPosDown", "Move Subtitle Down", "Subtitles", "Alt+Down");
        AddDef("SubSizeUp", "Increase Subtitle Size", "Subtitles", "Alt+PageUp");
        AddDef("SubSizeDown", "Decrease Subtitle Size", "Subtitles", "Alt+PageDown");

        // Pan, Scan & Video FX (PotPlayer standard)
        AddDef("PanUp", "Pan Up", "Pan & Scan", "NumPad8");
        AddDef("PanDown", "Pan Down", "Pan & Scan", "NumPad2");
        AddDef("PanLeft", "Pan Left", "Pan & Scan", "NumPad4");
        AddDef("PanRight", "Pan Right", "Pan & Scan", "NumPad6");
        AddDef("ZoomIn", "Zoom In (+0.05x)", "Pan & Scan", "Add, NumPad9");
        AddDef("ZoomOut", "Zoom Out (-0.05x)", "Pan & Scan", "Subtract, NumPad1");
        AddDef("PanReset", "Reset Pan & Zoom", "Pan & Scan", "NumPad5");
        AddDef("CycleAspectRatio", "Cycle Aspect Ratio", "Video", "A, Ctrl+F5");
        AddDef("RotateVideo", "Rotate Video 90°", "Video", "Alt+R");
        AddDef("AutoFit", "Auto-Fit Window", "Video", "Ctrl+0, 0, Num0, 5");
        AddDef("WindowSize50", "Window Size 50%", "Video", "Alt+1");
        AddDef("WindowSize100", "Window Size 100%", "Video", "Alt+2");
        AddDef("WindowSize150", "Window Size 150%", "Video", "Alt+3");
        AddDef("WindowSize200", "Window Size 200%", "Video", "Alt+4");
        AddDef("ResetVideoColors", "Reset Color FX", "Video", "Q");
        AddDef("BrightnessDown", "Brightness -5", "Video", "W");
        AddDef("BrightnessUp", "Brightness +5", "Video", "Shift+W");
        AddDef("ContrastDown", "Contrast -5", "Video", "R");
        AddDef("ContrastUp", "Contrast +5", "Video", "T");
        AddDef("SaturationDown", "Saturation -5", "Video", "Y");
        AddDef("SaturationUp", "Saturation +5", "Video", "U");
        AddDef("HueDown", "Hue -5", "Video", "I");
        AddDef("HueUp", "Hue +5", "Video", "O");

        // Tools & Views (PotPlayer standard)
        AddDef("Screenshot", "Take Screenshot", "Tools", "Ctrl+E, S");
        AddDef("ThumbnailSheet", "Save 4x4 Thumbnail Sheet", "Tools", "Ctrl+Alt+E, Ctrl+Shift+S");
        AddDef("AddBookmark", "Add Timestamp Bookmark", "Tools", "P, B");
        AddDef("ToggleAlwaysOnTop", "Toggle Always On Top", "Tools", "Shift+T, Ctrl+T, F8");
        AddDef("OpenFile", "Open File", "Tools", "Ctrl+O, F3");
        AddDef("OpenUrl", "Open URL / Stream", "Tools", "Ctrl+U");
        AddDef("OpenSettings", "Open Preferences / Settings", "Tools", "F5");
        AddDef("TogglePlaylist", "Toggle Playlist Drawer", "Views", "F6, Ctrl+L");
        AddDef("ToggleSubtitles", "Toggle Subtitles Drawer", "Views", "V");
        AddDef("ToggleAudio", "Toggle Audio & EQ Drawer", "Views", "Shift+E, Ctrl+A");
        AddDef("ToggleBookmarks", "Toggle Bookmarks & Chapters", "Views", "H");
        AddDef("ToggleStats", "Toggle Technical Stats", "Views", "Tab");
        AddDef("ToggleHistory", "Toggle History & Favorites", "Views", "Ctrl+H");
        AddDef("CommandPalette", "Command Palette", "Tools", "Ctrl+P");
        AddDef("ToggleKidLock", "Lock Controls / Kid Mode", "Tools", "Ctrl+Shift+L");
        AddDef("ToggleCompare", "Toggle A/B Video Compare", "Tools", "Ctrl+Shift+C");
        AddDef("ToggleIncognito", "Incognito Mode", "Tools", "Ctrl+Shift+I");
        AddDef("ClipboardPlay", "Play URL/Path from Clipboard", "Tools", "Ctrl+V, Ctrl+Shift+V");
    }

    private void AddDef(string id, string name, string cat, string defaultGesture)
    {
        _actions.Add(new KeybindingAction
        {
            ActionId = id,
            Name = name,
            Category = cat,
            DefaultGesture = defaultGesture
        });
    }

    private void LoadCustomBindings()
    {
        lock (_lock)
        {
            _customBindings.Clear();
            if (!File.Exists(FilePath)) return;

            try
            {
                string json = File.ReadAllText(FilePath);
                var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
                if (dict != null)
                {
                    foreach (var kvp in dict)
                    {
                        _customBindings[kvp.Key] = kvp.Value;
                    }
                }
            }
            catch
            {
                // Fall back to defaults
            }

            // Apply custom bindings to action list
            foreach (var act in _actions)
            {
                if (_customBindings.TryGetValue(act.ActionId, out string? custom) && !string.IsNullOrWhiteSpace(custom))
                {
                    act.CustomGesture = custom.Trim();
                }
                else
                {
                    act.CustomGesture = null;
                }
            }
        }
    }

    private void SaveInternal()
    {
        try
        {
            string json = JsonSerializer.Serialize(_customBindings, new JsonSerializerOptions { WriteIndented = true });
            string tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch
        {
            // Ignore background save errors
        }
    }

    public List<KeybindingAction> GetAllActions()
    {
        lock (_lock)
        {
            return _actions.Select(a => new KeybindingAction
            {
                ActionId = a.ActionId,
                Name = a.Name,
                Category = a.Category,
                DefaultGesture = a.DefaultGesture,
                CustomGesture = a.CustomGesture
            }).ToList();
        }
    }

    public void SetBinding(string actionId, string gesture)
    {
        if (string.IsNullOrWhiteSpace(actionId)) return;

        lock (_lock)
        {
            var act = _actions.FirstOrDefault(a => string.Equals(a.ActionId, actionId, StringComparison.OrdinalIgnoreCase));
            if (act == null) return;

            string clean = gesture.Trim();
            if (string.Equals(clean, act.DefaultGesture, StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty(clean))
            {
                act.CustomGesture = null;
                _customBindings.Remove(act.ActionId);
            }
            else
            {
                act.CustomGesture = clean;
                _customBindings[act.ActionId] = clean;
            }

            SaveInternal();
        }

        KeybindingsChanged?.Invoke();
    }

    public void ResetBinding(string actionId)
    {
        SetBinding(actionId, string.Empty);
    }

    public void ResetAllToDefaults()
    {
        lock (_lock)
        {
            _customBindings.Clear();
            foreach (var act in _actions)
            {
                act.CustomGesture = null;
            }
            SaveInternal();
        }

        KeybindingsChanged?.Invoke();
    }

    public string? GetActionForGesture(string gesture)
    {
        if (string.IsNullOrWhiteSpace(gesture)) return null;

        string normalized = gesture.Trim();
        lock (_lock)
        {
            foreach (var act in _actions)
            {
                string target = act.CurrentGesture;
                var parts = target.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                foreach (var part in parts)
                {
                    if (string.Equals(part, normalized, StringComparison.OrdinalIgnoreCase))
                    {
                        return act.ActionId;
                    }
                }
            }
        }

        return null;
    }

    public static string FormatKeyGesture(VirtualKey key, bool ctrl, bool shift, bool alt)
    {
        var parts = new List<string>(4);
        if (ctrl) parts.Add("Ctrl");
        if (alt) parts.Add("Alt");
        if (shift) parts.Add("Shift");

        string keyStr = KeyToString(key);
        if (!string.IsNullOrEmpty(keyStr))
        {
            parts.Add(keyStr);
        }

        return string.Join("+", parts);
    }

    private static string KeyToString(VirtualKey key)
    {
        return key switch
        {
            VirtualKey.Space => "Space",
            VirtualKey.Enter => "Enter",
            VirtualKey.Escape => "Esc",
            VirtualKey.Tab => "Tab",
            VirtualKey.Back => "Back",
            VirtualKey.Left => "Left",
            VirtualKey.Right => "Right",
            VirtualKey.Up => "Up",
            VirtualKey.Down => "Down",
            VirtualKey.PageUp => "PageUp",
            VirtualKey.PageDown => "PageDown",
            VirtualKey.Number0 => "0",
            VirtualKey.Number1 => "1",
            VirtualKey.Number2 => "2",
            VirtualKey.Number3 => "3",
            VirtualKey.Number4 => "4",
            VirtualKey.Number5 => "5",
            VirtualKey.Number6 => "6",
            VirtualKey.Number7 => "7",
            VirtualKey.Number8 => "8",
            VirtualKey.Number9 => "9",
            VirtualKey.NumberPad0 => "Num0",
            VirtualKey.NumberPad1 => "NumPad1",
            VirtualKey.NumberPad2 => "NumPad2",
            VirtualKey.NumberPad3 => "NumPad3",
            VirtualKey.NumberPad4 => "NumPad4",
            VirtualKey.NumberPad5 => "NumPad5",
            VirtualKey.NumberPad6 => "NumPad6",
            VirtualKey.NumberPad7 => "NumPad7",
            VirtualKey.NumberPad8 => "NumPad8",
            VirtualKey.NumberPad9 => "NumPad9",
            VirtualKey.Home => "Home",
            VirtualKey.End => "End",
            VirtualKey.Insert => "Insert",
            VirtualKey.Delete => "Delete",
            VirtualKey.Multiply => "Multiply",
            VirtualKey.Divide => "Divide",
            VirtualKey.Add => "Add",
            VirtualKey.Subtract => "Subtract",
            (VirtualKey)186 => "Semicolon",
            (VirtualKey)187 => "Plus",
            (VirtualKey)188 => "Comma",
            (VirtualKey)189 => "Minus",
            (VirtualKey)190 => "Period",
            (VirtualKey)191 => "Slash",
            (VirtualKey)192 => "Grave",
            (VirtualKey)219 => "[",
            (VirtualKey)220 => "Backslash",
            (VirtualKey)221 => "]",
            (VirtualKey)222 => "Quote",
            _ => key.ToString()
        };
    }
}
