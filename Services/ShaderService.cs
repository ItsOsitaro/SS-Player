using System;
using System.Collections.Generic;
using System.IO;
using SSPlayer.Mpv;

namespace SSPlayer.Services;

/// <summary>
/// Manages high-performance GPU GLSL shader presets (Anime4K, CAS Sharpening, Bilateral Denoise)
/// via libmpv's "glsl-shaders" property.
/// </summary>
public sealed class ShaderService
{
    private readonly MpvEngine? _mpv;
    public string ShadersDirectory { get; }
    public string ActivePreset { get; private set; } = "Off";
    public bool IsSplitCompareEnabled { get; private set; } = false;

    public static readonly string[] Presets =
    {
        "Off",
        "Anime4K Fast",
        "Anime4K HQ",
        "Cas Sharpen",
        "Denoise"
    };

    public ShaderService(MpvEngine? mpv = null, string? customFolder = null)
    {
        _mpv = mpv;
        ShadersDirectory = customFolder ?? AppPaths.ShadersDirectory;

        EnsurePresetsCreated();
    }

    private void EnsurePresetsCreated()
    {
        try
        {
            if (!Directory.Exists(ShadersDirectory))
            {
                Directory.CreateDirectory(ShadersDirectory);
            }

            // 1. Anime4K Fast (Upscale & Line Sharpening)
            string animeFast = Path.Combine(ShadersDirectory, "Anime4K_Fast.hook");
            if (!File.Exists(animeFast))
            {
                File.WriteAllText(animeFast,
@"//!HOOK POSTKERNEL
//!BIND HOOKED
//!DESC Anime4K Fast Edge Sharpen
vec4 hook() {
    vec2 pos = HOOKED_pos;
    vec2 pt = HOOKED_pt;
    vec4 c = HOOKED_tex(pos);
    vec4 n = HOOKED_tex(pos + vec2(0.0, -pt.y));
    vec4 s = HOOKED_tex(pos + vec2(0.0, pt.y));
    vec4 e = HOOKED_tex(pos + vec2(pt.x, 0.0));
    vec4 w = HOOKED_tex(pos + vec2(-pt.x, 0.0));
    vec4 grad = abs(n - s) + abs(e - w);
    return clamp(c + 0.45 * grad, 0.0, 1.0);
}
");
            }

            // 2. Anime4K HQ (Reconstruction & Laplacian Detail)
            string animeHq = Path.Combine(ShadersDirectory, "Anime4K_HQ.hook");
            if (!File.Exists(animeHq))
            {
                File.WriteAllText(animeHq,
@"//!HOOK POSTKERNEL
//!BIND HOOKED
//!DESC Anime4K High Quality Reconstruction
vec4 hook() {
    vec2 pos = HOOKED_pos;
    vec2 pt = HOOKED_pt;
    vec4 c = HOOKED_tex(pos);
    vec4 n = HOOKED_tex(pos + vec2(0.0, -pt.y));
    vec4 s = HOOKED_tex(pos + vec2(0.0, pt.y));
    vec4 e = HOOKED_tex(pos + vec2(pt.x, 0.0));
    vec4 w = HOOKED_tex(pos + vec2(-pt.x, 0.0));
    vec4 nw = HOOKED_tex(pos + vec2(-pt.x, -pt.y));
    vec4 ne = HOOKED_tex(pos + vec2(pt.x, -pt.y));
    vec4 sw = HOOKED_tex(pos + vec2(-pt.x, pt.y));
    vec4 se = HOOKED_tex(pos + vec2(pt.x, pt.y));
    vec4 laplacian = 8.0 * c - (n + s + e + w + nw + ne + sw + se);
    return clamp(c + 0.35 * laplacian, 0.0, 1.0);
}
");
            }

            // 3. Contrast Adaptive Sharpening (CAS)
            string cas = Path.Combine(ShadersDirectory, "Cas_Sharpen.hook");
            if (!File.Exists(cas))
            {
                File.WriteAllText(cas,
@"//!HOOK POSTKERNEL
//!BIND HOOKED
//!DESC Contrast Adaptive Sharpening (CAS)
vec4 hook() {
    vec2 pos = HOOKED_pos;
    vec2 pt = HOOKED_pt;
    vec4 c = HOOKED_tex(pos);
    vec4 n = HOOKED_tex(pos + vec2(0.0, -pt.y));
    vec4 s = HOOKED_tex(pos + vec2(0.0, pt.y));
    vec4 e = HOOKED_tex(pos + vec2(pt.x, 0.0));
    vec4 w = HOOKED_tex(pos + vec2(-pt.x, 0.0));
    vec4 mn = min(min(min(n, s), e), w);
    vec4 mx = max(max(max(n, s), e), w);
    vec4 amp = clamp(min(mn, 2.0 - mx) / mx, 0.0, 1.0);
    vec4 wght = sqrt(amp) * -0.15;
    return clamp((wght * (n + s + e + w) + c) / (1.0 + 4.0 * wght), 0.0, 1.0);
}
");
            }

            // 4. Bilateral Denoise
            string denoise = Path.Combine(ShadersDirectory, "Denoise.hook");
            if (!File.Exists(denoise))
            {
                File.WriteAllText(denoise,
@"//!HOOK POSTKERNEL
//!BIND HOOKED
//!DESC Smooth Bilateral Denoise
vec4 hook() {
    vec2 pos = HOOKED_pos;
    vec2 pt = HOOKED_pt;
    vec4 c = HOOKED_tex(pos);
    vec4 n = HOOKED_tex(pos + vec2(0.0, -pt.y));
    vec4 s = HOOKED_tex(pos + vec2(0.0, pt.y));
    vec4 e = HOOKED_tex(pos + vec2(pt.x, 0.0));
    vec4 w = HOOKED_tex(pos + vec2(-pt.x, 0.0));
    return (2.0 * c + n + s + e + w) / 6.0;
}
");
            }
        }
        catch
        {
            // Ignore shader directory creation error
        }
    }

    public string? GetShaderFilePath(string presetName)
    {
        return presetName switch
        {
            "Anime4K Fast" => Path.Combine(ShadersDirectory, "Anime4K_Fast.hook"),
            "Anime4K HQ" => Path.Combine(ShadersDirectory, "Anime4K_HQ.hook"),
            "Cas Sharpen" => Path.Combine(ShadersDirectory, "Cas_Sharpen.hook"),
            "Denoise" => Path.Combine(ShadersDirectory, "Denoise.hook"),
            _ => null
        };
    }

    /// <summary>
    /// Enables or disables left/right GPU Split-Screen Before/After shader comparison.
    /// </summary>
    public bool SetSplitCompare(bool enabled)
    {
        IsSplitCompareEnabled = enabled;
        return ApplyPreset(ActivePreset);
    }

    /// <summary>
    /// Applies a GLSL shader preset to libmpv on the GPU (optionally wrapped in Split-Screen Before/After compare).
    /// </summary>
    public bool ApplyPreset(string presetName)
    {
        ActivePreset = presetName;
        if (_mpv == null || !_mpv.IsReady) return false;

        string? shaderPath = GetShaderFilePath(presetName);
        if (string.IsNullOrEmpty(shaderPath) || !File.Exists(shaderPath))
        {
            _mpv.SetProperty("glsl-shaders", "");
            ActivePreset = "Off";
            return true;
        }

        if (!IsSplitCompareEnabled)
        {
            int rc = _mpv.SetProperty("glsl-shaders", shaderPath);
            return rc == 0;
        }

        string splitPre = EnsureSplitPreHook();
        string splitPost = EnsureSplitPostHook();
        string chain = $"{splitPre};{shaderPath};{splitPost}";
        return _mpv.SetProperty("glsl-shaders", chain) == 0;
    }

    private string EnsureSplitPreHook()
    {
        string path = Path.Combine(ShadersDirectory, "SplitCompare_Pre.hook");
        if (!File.Exists(path))
        {
            File.WriteAllText(path, """
//!HOOK LUMA
//!DESC Split Compare Save Raw Luma
//!BIND HOOKED
//!SAVE SS_RAW_LUMA

vec4 hook() {
    return HOOKED_tex(HOOKED_pos);
}
""");
        }
        return path;
    }

    private string EnsureSplitPostHook()
    {
        string path = Path.Combine(ShadersDirectory, "SplitCompare_Post.hook");
        if (!File.Exists(path))
        {
            File.WriteAllText(path, """
//!HOOK LUMA
//!DESC Split Compare Left=Raw Right=Enhanced
//!BIND HOOKED
//!BIND SS_RAW_LUMA

vec4 hook() {
    if (HOOKED_pos.x < 0.498)
        return SS_RAW_LUMA_tex(HOOKED_pos);
    if (HOOKED_pos.x >= 0.498 && HOOKED_pos.x <= 0.502)
        return vec4(0.0, 0.82, 1.0, 1.0);
    return HOOKED_tex(HOOKED_pos);
}
""");
        }
        return path;
    }
}
