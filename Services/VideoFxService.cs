using System.Globalization;
using SSPlayer.Mpv;

namespace SSPlayer.Services;

/// <summary>
/// Manages video color adjustments (brightness, contrast, saturation, gamma, hue),
/// rotation, zoom, and aspect ratio overrides via libmpv properties.
/// </summary>
public sealed class VideoFxService
{
    private readonly MpvEngine _mpv;

    public int Brightness { get; private set; } = 0;
    public int Contrast { get; private set; } = 0;
    public int Saturation { get; private set; } = 0;
    public int Gamma { get; private set; } = 0;
    public int Hue { get; private set; } = 0;
    public int Rotation { get; private set; } = 0;
    public double Zoom { get; private set; } = 0.0;
    public double PanX { get; private set; } = 0.0;
    public double PanY { get; private set; } = 0.0;
    public string CurrentAspectRatio { get; private set; } = "-1";
    public string CurrentRenderer { get; private set; } = "gpu";
    public string CurrentToneMapping { get; private set; } = "auto";
    public string CurrentHwdec { get; private set; } = "auto-safe";
    public bool IsDeinterlaceEnabled { get; private set; } = false;
    public bool IsSmoothMotionEnabled { get; private set; } = false;
    public string BlackBarCropPreset { get; private set; } = "Off";
    public string Stereoscopic3DMode { get; private set; } = "off";
    public int Warmth { get; private set; } = 0;

    public static readonly string[] ValidRenderers = { "gpu", "gpu-next" };
    public static readonly string[] ValidToneMappings = { "auto", "bt.2390", "reinhard", "hable", "clip" };
    public static readonly string[] ValidHwdecs = { "auto-safe", "d3d11va", "nvdec", "auto-copy", "no" };

    public static readonly string[] AspectRatioOptions = { "-1", "16:9", "4:3", "21:9", "1:1" };
    public static readonly string[] AspectRatioLabels = { "Auto (Original)", "16:9 (Widescreen)", "4:3 (Classic)", "21:9 (Ultrawide)", "1:1 (Square)" };

    public VideoFxService(MpvEngine mpv)
    {
        _mpv = mpv;
    }

    public void SetBrightness(int value)
    {
        Brightness = Math.Clamp(value, -100, 100);
        if (_mpv.IsReady) _mpv.SetProperty("brightness", Brightness.ToString());
    }

    public void SetContrast(int value)
    {
        Contrast = Math.Clamp(value, -100, 100);
        if (_mpv.IsReady) _mpv.SetProperty("contrast", Contrast.ToString());
    }

    public void SetSaturation(int value)
    {
        Saturation = Math.Clamp(value, -100, 100);
        if (_mpv.IsReady) _mpv.SetProperty("saturation", Saturation.ToString());
    }

    public void SetGamma(int value)
    {
        Gamma = Math.Clamp(value, -100, 100);
        if (_mpv.IsReady) _mpv.SetProperty("gamma", Gamma.ToString());
    }

    public void SetHue(int value)
    {
        Hue = Math.Clamp(value, -100, 100);
        if (_mpv.IsReady) _mpv.SetProperty("hue", Hue.ToString());
    }

    public void ResetColors()
    {
        Brightness = 0;
        Contrast = 0;
        Saturation = 0;
        Gamma = 0;
        Hue = 0;
        if (_mpv.IsReady)
        {
            _mpv.SetProperty("brightness", "0");
            _mpv.SetProperty("contrast", "0");
            _mpv.SetProperty("saturation", "0");
            _mpv.SetProperty("gamma", "0");
            _mpv.SetProperty("hue", "0");
        }
    }

    public void SetRotation(int degrees)
    {
        Rotation = degrees switch
        {
            90 => 90,
            180 => 180,
            270 => 270,
            _ => 0
        };
        if (_mpv.IsReady) _mpv.SetProperty("video-rotate", Rotation.ToString());
    }

    public void SetZoom(double zoom)
    {
        Zoom = Math.Clamp(zoom, -1.0, 3.0);
        if (_mpv.IsReady)
        {
            _mpv.SetProperty("video-zoom", Zoom.ToString("F2", CultureInfo.InvariantCulture));
        }
    }

    public void AdjustZoom(double delta)
    {
        SetZoom(Zoom + delta);
    }

    public void SetPan(double panX, double panY)
    {
        PanX = Math.Clamp(panX, -1.0, 1.0);
        PanY = Math.Clamp(panY, -1.0, 1.0);
        if (_mpv.IsReady)
        {
            _mpv.SetProperty("video-pan-x", PanX.ToString("F3", CultureInfo.InvariantCulture));
            _mpv.SetProperty("video-pan-y", PanY.ToString("F3", CultureInfo.InvariantCulture));
        }
    }

    public void AdjustPanX(double delta)
    {
        SetPan(PanX + delta, PanY);
    }

    public void AdjustPanY(double delta)
    {
        SetPan(PanX, PanY + delta);
    }

    public void ResetPanAndScan()
    {
        Zoom = 0.0;
        PanX = 0.0;
        PanY = 0.0;
        if (_mpv.IsReady)
        {
            _mpv.SetProperty("video-zoom", "0");
            _mpv.SetProperty("video-pan-x", "0");
            _mpv.SetProperty("video-pan-y", "0");
        }
    }

    public void SetAspectRatio(string ratio)
    {
        CurrentAspectRatio = ratio;
        if (_mpv.IsReady)
        {
            _mpv.SetProperty("video-aspect-override", ratio);
        }
    }

    public string CycleAspectRatio()
    {
        int currentIndex = Array.IndexOf(AspectRatioOptions, CurrentAspectRatio);
        int nextIndex = (currentIndex + 1) % AspectRatioOptions.Length;
        SetAspectRatio(AspectRatioOptions[nextIndex]);
        return AspectRatioLabels[nextIndex];
    }

    public void SetVideoRenderer(string renderer)
    {
        string normalized = Array.Exists(ValidRenderers, r => string.Equals(r, renderer, StringComparison.OrdinalIgnoreCase))
            ? renderer.ToLowerInvariant()
            : "gpu";
        CurrentRenderer = normalized;
        if (_mpv.IsReady)
        {
            _mpv.SetProperty("vo", normalized);
        }
    }

    public void SetToneMapping(string algorithm)
    {
        string normalized = Array.Exists(ValidToneMappings, a => string.Equals(a, algorithm, StringComparison.OrdinalIgnoreCase))
            ? algorithm.ToLowerInvariant()
            : "auto";
        CurrentToneMapping = normalized;
        if (_mpv.IsReady)
        {
            _mpv.SetProperty("tone-mapping", normalized);
        }
    }

    public void SetHardwareDecoding(string mode)
    {
        string normalized = Array.Exists(ValidHwdecs, m => string.Equals(m, mode, StringComparison.OrdinalIgnoreCase))
            ? mode.ToLowerInvariant()
            : "auto-safe";
        CurrentHwdec = normalized;
        if (_mpv.IsReady)
        {
            _mpv.SetProperty("hwdec", normalized);
        }
    }

    public void SetDeinterlace(bool enabled)
    {
        IsDeinterlaceEnabled = enabled;
        if (_mpv.IsReady)
        {
            _mpv.SetProperty("deinterlace", enabled ? "yes" : "no");
        }
    }

    public void SetSmoothMotion(bool enabled)
    {
        IsSmoothMotionEnabled = enabled;
        if (_mpv.IsReady)
        {
            _mpv.SetProperty("video-sync", enabled ? "display-resample" : "audio");
            _mpv.SetProperty("interpolation", enabled ? "yes" : "no");
            if (enabled)
            {
                _mpv.SetProperty("tscale", "oversample");
            }
        }
    }

    public void SetBlackBarCrop(string preset)
    {
        BlackBarCropPreset = preset switch
        {
            "2.35:1" => "2.35:1",
            "16:9" => "16:9",
            "4:3" => "4:3",
            "1:1" => "1:1",
            _ => "Off"
        };
        ApplyVideoFilters();
    }

    public void Set3DMode(string mode)
    {
        Stereoscopic3DMode = mode?.Trim().ToLowerInvariant() switch
        {
            "sbs2d" => "sbs2d",
            "tab2d" => "tab2d",
            _ => "off"
        };
        ApplyVideoFilters();
    }

    public void SetWarmth(int warmth)
    {
        Warmth = Math.Clamp(warmth, 0, 100);
        ApplyVideoFilters();
    }

    public string BuildVideoFilterGraph()
    {
        var filters = new List<string>();

        if (Stereoscopic3DMode == "sbs2d")
            filters.Add("stereo3d=sbsl:ml");
        else if (Stereoscopic3DMode == "tab2d")
            filters.Add("stereo3d=abl:ml");

        string? cropFilter = BlackBarCropPreset switch
        {
            "2.35:1" => "crop=iw:iw/2.35",
            "16:9" => "crop=ih*16/9:ih",
            "4:3" => "crop=ih*4/3:ih",
            "1:1" => "crop=min(iw\\,ih):min(iw\\,ih)",
            _ => null
        };
        if (cropFilter != null) filters.Add(cropFilter);

        if (Warmth > 0)
        {
            double rs = (Warmth / 100.0) * 0.22;
            double bs = -(Warmth / 100.0) * 0.30;
            filters.Add($"colorbalance=rs={rs.ToString("F2", CultureInfo.InvariantCulture)}:bs={bs.ToString("F2", CultureInfo.InvariantCulture)}");
        }

        return filters.Count > 0 ? string.Join(",", filters) : string.Empty;
    }

    public void ApplyVideoFilters()
    {
        if (_mpv.IsReady)
        {
            _mpv.SetProperty("vf", BuildVideoFilterGraph());
        }
    }
}
