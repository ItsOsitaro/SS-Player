using System.Globalization;
using System.Text.Json;
using SSPlayer.Models;
using SSPlayer.Mpv;

namespace SSPlayer.Services;

public sealed record AudioOutputDevice(string Name, string Description);

/// <summary>
/// Manages audio tracks, external audio files, output device/channels, sync delay, 10-band equalizer, night mode, and loudnorm.
/// </summary>
public sealed class AudioService
{
    private readonly MpvEngine _mpv;

    public List<MediaTrack> AudioTracks { get; } = new();
    public string CurrentAudioDevice { get; private set; } = "auto";
    public string CurrentChannels { get; private set; } = "auto";
    public double DelaySeconds { get; private set; } = 0.0;
    public double[] EqualizerBands { get; } = new double[10]; // 31Hz to 16kHz
    public bool IsNightModeEnabled { get; private set; } = false;
    public bool IsLoudnormEnabled { get; private set; } = false;
    public bool IsCrossfeedEnabled { get; private set; } = false;
    public bool IsGaplessEnabled { get; private set; } = true;
    public bool IsSilenceDetectEnabled { get; private set; } = false;
    public bool IsPitchCorrectionEnabled { get; private set; } = true;

    public static readonly int[] Frequencies = { 31, 62, 125, 250, 500, 1000, 2000, 4000, 8000, 16000 };
    public static readonly string[] BandLabels = { "31Hz", "62Hz", "125Hz", "250Hz", "500Hz", "1kHz", "2kHz", "4kHz", "8kHz", "16kHz" };

    public AudioService(MpvEngine mpv)
    {
        _mpv = mpv;
    }

    /// <summary>
    /// Scans libmpv track-list and populates AudioTracks.
    /// </summary>
    public void RefreshTracks()
    {
        AudioTracks.Clear();
        if (!_mpv.IsReady) return;

        string? countStr = _mpv.GetProperty("track-list/count");
        if (int.TryParse(countStr, out int count))
        {
            for (int i = 0; i < count; i++)
            {
                string? type = _mpv.GetProperty($"track-list/{i}/type");
                if (type == "audio")
                {
                    string? idStr = _mpv.GetProperty($"track-list/{i}/id");
                    int.TryParse(idStr, out int id);
                    string title = _mpv.GetProperty($"track-list/{i}/title") ?? string.Empty;
                    string lang = _mpv.GetProperty($"track-list/{i}/lang") ?? string.Empty;
                    string codec = _mpv.GetProperty($"track-list/{i}/codec") ?? string.Empty;
                    bool selected = _mpv.GetProperty($"track-list/{i}/selected") == "yes";
                    bool external = _mpv.GetProperty($"track-list/{i}/external") == "yes";

                    AudioTracks.Add(new MediaTrack
                    {
                        Id = id,
                        Type = "audio",
                        Title = title,
                        Lang = lang,
                        Codec = codec,
                        IsSelected = selected,
                        IsExternal = external
                    });
                }
            }
        }
    }

    /// <summary>
    /// Sets active audio track. Pass null or <= 0 to mute/disable ("no").
    /// </summary>
    public void SetAudioTrack(int? trackId)
    {
        if (!_mpv.IsReady) return;
        string val = (trackId.HasValue && trackId.Value > 0) ? trackId.Value.ToString() : "no";
        _mpv.SetProperty("aid", val);
    }

    /// <summary>
    /// Loads an external audio file and selects it.
    /// </summary>
    public void AddExternalAudio(string filePath)
    {
        if (!_mpv.IsReady || string.IsNullOrWhiteSpace(filePath)) return;
        _mpv.Command("audio-add", filePath, "select");
        RefreshTracks();
    }

    /// <summary>
    /// Sets audio sync delay in seconds (e.g. +0.100 or -0.100).
    /// </summary>
    public void SetDelay(double delaySeconds)
    {
        DelaySeconds = Math.Round(delaySeconds, 3);
        if (_mpv.IsReady)
        {
            _mpv.SetProperty("audio-delay", DelaySeconds.ToString("F3", CultureInfo.InvariantCulture));
        }
    }

    public void AdjustDelay(double delta)
    {
        SetDelay(DelaySeconds + delta);
    }

    public void ResetDelay()
    {
        SetDelay(0.0);
    }

    /// <summary>
    /// Sets gain in dB (-12 to +12) for a specific frequency band (0 to 9).
    /// </summary>
    public void SetBandGain(int bandIndex, double gainDb)
    {
        if (bandIndex < 0 || bandIndex >= EqualizerBands.Length) return;
        EqualizerBands[bandIndex] = Math.Clamp(gainDb, -12.0, 12.0);
        ApplyFilters();
    }

    /// <summary>
    /// Resets all 10 equalizer bands to 0 dB.
    /// </summary>
    public void ResetEqualizer()
    {
        for (int i = 0; i < EqualizerBands.Length; i++)
            EqualizerBands[i] = 0.0;
        ApplyFilters();
    }

    /// <summary>
    /// Applies a predefined equalizer curve.
    /// </summary>
    public void ApplyPreset(string preset)
    {
        double[] gains = preset.Trim().ToLowerInvariant() switch
        {
            "bass boost" => new double[] { 6.0, 5.0, 4.0, 2.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0 },
            "vocal clarity" => new double[] { -2.0, -1.0, 0.0, 2.0, 4.0, 4.0, 3.0, 1.0, 0.0, -1.0 },
            "cinema" => new double[] { 4.0, 3.0, 1.0, -1.0, 0.0, 1.0, 2.0, 3.0, 4.0, 4.0 },
            "headphones" => new double[] { 3.0, 2.0, 0.0, 0.0, 0.0, 0.0, 1.0, 2.0, 3.0, 3.0 },
            _ => new double[10] // Flat
        };

        for (int i = 0; i < 10; i++)
            EqualizerBands[i] = gains[i];

        ApplyFilters();
    }

    public static IReadOnlyList<AudioOutputDevice> ParseAudioDevicesJson(string? json)
    {
        var list = new List<AudioOutputDevice>();
        if (string.IsNullOrWhiteSpace(json)) return list;

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;

            foreach (var el in doc.RootElement.EnumerateArray())
            {
                string name = el.TryGetProperty("name", out var n) ? (n.GetString() ?? string.Empty) : string.Empty;
                string desc = el.TryGetProperty("description", out var d) ? (d.GetString() ?? name) : name;
                if (!string.IsNullOrWhiteSpace(name))
                {
                    list.Add(new AudioOutputDevice(name, desc));
                }
            }
        }
        catch
        {
            // Ignore malformed JSON
        }

        return list;
    }

    public IReadOnlyList<AudioOutputDevice> GetAudioDevices()
    {
        if (!_mpv.IsReady) return Array.Empty<AudioOutputDevice>();
        return ParseAudioDevicesJson(_mpv.GetProperty("audio-device-list"));
    }

    public void SetAudioDevice(string deviceName)
    {
        string normalized = string.IsNullOrWhiteSpace(deviceName) ? "auto" : deviceName;
        CurrentAudioDevice = normalized;
        if (_mpv.IsReady)
        {
            _mpv.SetProperty("audio-device", normalized);
        }
    }

    public void SetAudioChannels(string channels)
    {
        string normalized = channels?.Trim().ToLowerInvariant() switch
        {
            "stereo" => "stereo",
            "5.1" => "5.1",
            "mono" => "mono",
            _ => "auto"
        };
        CurrentChannels = normalized;
        if (_mpv.IsReady)
        {
            _mpv.SetProperty("audio-channels", normalized);
        }
    }

    /// <summary>
    /// Enables or disables Night Mode (acompressor dynamic range compression).
    /// </summary>
    public void SetNightMode(bool enabled)
    {
        IsNightModeEnabled = enabled;
        ApplyFilters();
    }

    /// <summary>
    /// Enables or disables EBU R128 loudness normalization (dialogue boost).
    /// </summary>
    public void SetLoudnorm(bool enabled)
    {
        IsLoudnormEnabled = enabled;
        ApplyFilters();
    }

    /// <summary>
    /// Enables or disables audio pitch correction on speed changes.
    /// </summary>
    public void SetPitchCorrection(bool enabled)
    {
        IsPitchCorrectionEnabled = enabled;
        if (_mpv.IsReady)
        {
            _mpv.SetProperty("audio-pitch-correction", enabled ? "yes" : "no");
        }
    }

    /// <summary>
    /// Enables or disables headphone crossfeed (bs2b) for reduced stereo listening fatigue.
    /// </summary>
    public void SetCrossfeed(bool enabled)
    {
        IsCrossfeedEnabled = enabled;
        ApplyFilters();
    }

    /// <summary>
    /// Enables or disables gapless audio playback and playlist prefetching.
    /// </summary>
    public void SetGaplessAudio(bool enabled)
    {
        IsGaplessEnabled = enabled;
        if (_mpv.IsReady)
        {
            _mpv.SetProperty("gapless-audio", enabled ? "yes" : "no");
            _mpv.SetProperty("prefetch-playlist", enabled ? "yes" : "no");
        }
    }

    /// <summary>
    /// Enables or disables Smart Silence Detection in FFmpeg audio filter graph.
    /// </summary>
    public void SetSilenceDetect(bool enabled)
    {
        IsSilenceDetectEnabled = enabled;
        _mpv.SetLogLevel(enabled ? "info" : "warn");
        ApplyFilters();
    }

    /// <summary>
    /// Builds the composite FFmpeg audio filter graph combining 10-band EQ, Night Mode, Loudnorm, Crossfeed, and Silence Detect.
    /// </summary>
    public string BuildFilterString()
    {
        bool hasEq = EqualizerBands.Any(g => Math.Abs(g) > 0.05);
        var filters = new List<string>();

        if (hasEq)
        {
            for (int i = 0; i < Frequencies.Length; i++)
            {
                string gainStr = EqualizerBands[i].ToString("F1", CultureInfo.InvariantCulture);
                filters.Add($"equalizer=f={Frequencies[i]}:t=q:w=1:g={gainStr}");
            }
        }

        if (IsNightModeEnabled)
        {
            // FFmpeg acompressor: smooth out high peaks and lift quiet dialogue
            filters.Add("acompressor=threshold=-24dB:ratio=6:attack=20:release=250");
        }

        if (IsLoudnormEnabled)
        {
            filters.Add("loudnorm=I=-16:TP=-1.5:LRA=11");
        }

        if (IsCrossfeedEnabled)
        {
            filters.Add("bs2b");
        }

        if (IsSilenceDetectEnabled)
        {
            filters.Add("silencedetect=noise=-35dB:d=1.2");
        }

        return filters.Count > 0 ? string.Join(",", filters) : string.Empty;
    }

    /// <summary>
    /// Rebuilds FFmpeg audio filter string and pushes to libmpv "af" property.
    /// </summary>
    public void ApplyFilters()
    {
        if (!_mpv.IsReady) return;
        _mpv.SetProperty("af", BuildFilterString());
    }
}
