namespace SSPlayer.Models;

/// <summary>
/// Persistent application settings model for SS Player.
/// </summary>
public sealed class PlayerConfig
{
    public int Volume { get; set; } = 100;
    public double Speed { get; set; } = 1.0;
    public string SubtitleFont { get; set; } = "Tahoma";
    public double SubtitleSize { get; set; } = 1.0;
    public int SubtitlePosition { get; set; } = 100;
    public string SubtitleColor { get; set; } = "#FFFFFFFF";
    public bool SubtitleBox { get; set; } = false;
    public string Theme { get; set; } = "Default";
    public string UiStyle { get; set; } = "Windows11";
    public string RepeatMode { get; set; } = "Off";
    public bool Shuffle { get; set; } = false;
    public int? LastWindowX { get; set; }
    public int? LastWindowY { get; set; }
    public int LastWindowWidth { get; set; } = 1200;
    public int LastWindowHeight { get; set; } = 680;
    public string HardwareDecoding { get; set; } = "auto-safe";
    public bool HdrPassthrough { get; set; } = true;
    public bool Deinterlace { get; set; } = false;
    public bool SmoothMotion { get; set; } = false;
    public int SkipIntroSeconds { get; set; } = 85;
    public bool AudioPitchCorrection { get; set; } = true;
    public bool NightMode { get; set; } = false;
    public bool DialogueNormalization { get; set; } = false;
    public string AudioChannels { get; set; } = "auto";
    public string ResumeBehavior { get; set; } = "AutoResume";
    public bool MinimizeToTray { get; set; } = false;
    public bool DiscordRichPresence { get; set; } = false;
    public double[] EqualizerBands { get; set; } = new double[10];
    public int Brightness { get; set; } = 0;
    public int Contrast { get; set; } = 0;
    public int Saturation { get; set; } = 0;
    public int Gamma { get; set; } = 0;
    public int Hue { get; set; } = 0;
    public string ActiveShaderPreset { get; set; } = "Off";
    public string VideoRenderer { get; set; } = "gpu";
    public string ToneMapping { get; set; } = "auto";
    public string YtdlQuality { get; set; } = "bestvideo+bestaudio/best";
    public string SubdlApiKey { get; set; } = string.Empty;
    public bool WebRemoteEnabled { get; set; } = false;
    public int WebRemotePort { get; set; } = 8765;
    public string WebRemotePin { get; set; } = string.Empty;
    public string Language { get; set; } = "en";
    public string AccentColorHex { get; set; } = "Anitale";
    public bool AmbilightEnabled { get; set; } = false;
    public bool CleanScreenshot { get; set; } = false;
    public bool CleanMediaTitles { get; set; } = true;
    public bool GaplessAudio { get; set; } = true;
    public bool CrossfeedEnabled { get; set; } = false;
    public int Warmth { get; set; } = 0;
    public string BlackBarCropPreset { get; set; } = "Off";
    public string Stereoscopic3DMode { get; set; } = "off";
    public bool SilenceSkipEnabled { get; set; } = false;
    public bool AutoPauseOnAudioDisconnect { get; set; } = true;
    public bool BatterySaverOptimization { get; set; } = true;
    public bool GamepadEnabled { get; set; } = false;
    public bool WebhookEnabled { get; set; } = false;
    public string WebhookUrl { get; set; } = string.Empty;
    public string TmdbApiKey { get; set; } = string.Empty;
    public List<string> MediaLibraryFolders { get; set; } = new();
    public Dictionary<string, List<string>> VideoCategoryFolders { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Movies"] = new(),
        ["TvShows"] = new(),
        ["AnimeMovies"] = new(),
        ["AnimeTvShows"] = new(),
        ["Other"] = new()
    };
    public string EpgUrl { get; set; } = string.Empty;
    public string TranslationEndpoint { get; set; } = string.Empty;
    public double SecondarySubtitleSize { get; set; } = 0.85;
    public string SecondarySubtitleColor { get; set; } = "#FFFFE600";
    public string AssOverrideMode { get; set; } = "no";
}
