using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using SSPlayer.Models;
using Xunit;

namespace SSPlayer.Tests;

public sealed class AnitaleThemeTests
{
    private static readonly XNamespace PresNs = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace XNs = "http://schemas.microsoft.com/winfx/2006/xaml";

    private static string ResolveRepoFile(params string[] parts)
    {
        var dir = AppContext.BaseDirectory;
        for (int i = 0; i < 9; i++)
        {
            string candidate = Path.Combine(new[] { dir }.Concat(parts).ToArray());
            if (File.Exists(candidate))
                return candidate;
            dir = Directory.GetParent(dir)?.FullName ?? dir;
        }
        throw new FileNotFoundException($"Could not locate {Path.Combine(parts)}");
    }

    private static (Dictionary<string, string> light, Dictionary<string, string> dark) LoadThemeTokens()
    {
        string path = ResolveRepoFile("Themes", "AnitaleTheme.xaml");
        var doc = XDocument.Load(path);
        var dicts = doc.Root!
            .Element(PresNs + "ResourceDictionary.ThemeDictionaries")!
            .Elements(PresNs + "ResourceDictionary")
            .ToDictionary(
                e => e.Attribute(XNs + "Key")!.Value,
                e => e.Elements()
                    .Where(x => x.Attribute(XNs + "Key") != null)
                    .ToDictionary(
                        x => x.Attribute(XNs + "Key")!.Value,
                        x => x.Attribute("Color")?.Value ?? x.Value));

        return (dicts["Light"], dicts["Dark"]);
    }

    private static double ContrastRatio(string hex1, string hex2)
    {
        static double RelLum(string hex)
        {
            string c = hex.TrimStart('#');
            if (c.Length == 8) c = c[2..];
            double Linear(int v)
            {
                double s = v / 255.0;
                return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
            }
            double r = Linear(Convert.ToInt32(c[..2], 16));
            double g = Linear(Convert.ToInt32(c[2..4], 16));
            double b = Linear(Convert.ToInt32(c[4..6], 16));
            return 0.2126 * r + 0.7152 * g + 0.0722 * b;
        }

        double l1 = RelLum(hex1);
        double l2 = RelLum(hex2);
        double hi = Math.Max(l1, l2);
        double lo = Math.Min(l1, l2);
        return (hi + 0.05) / (lo + 0.05);
    }

    [Fact]
    public void AppXaml_MergesAnitaleThemeAfterXamlControlsResources()
    {
        string appXaml = File.ReadAllText(ResolveRepoFile("App.xaml"));
        int xcrIdx = appXaml.IndexOf("XamlControlsResources", StringComparison.Ordinal);
        int anitaleIdx = appXaml.IndexOf("Themes/AnitaleTheme.xaml", StringComparison.Ordinal);
        Assert.True(xcrIdx >= 0);
        Assert.True(anitaleIdx > xcrIdx);
    }

    [Fact]
    public void AnitaleTheme_DefinesExactSakuraAndNightPlumTokensWithWcagContrast()
    {
        var (light, dark) = LoadThemeTokens();

        // Exact Sakura & Ink Light colors
        Assert.Equal("#FFD1375C", light["AnitalePrimaryColor"]);
        Assert.Equal("#FFFAF5F9", light["AnitaleBackgroundColor"]);
        Assert.Equal("#FF2F1D2B", light["AnitaleTextPrimaryColor"]);
        Assert.Equal("#FFF0D7E4", light["AnitaleBorderColor"]);

        // Exact Night Plum Dark colors
        Assert.Equal("#FFFE7791", dark["AnitalePrimaryColor"]);
        Assert.Equal("#FF190F17", dark["AnitaleBackgroundColor"]);
        Assert.Equal("#FFF0E4EB", dark["AnitaleTextPrimaryColor"]);
        Assert.Equal("#FF422E3D", dark["AnitaleBorderColor"]);

        // Primary & Secondary text legibility (WCAG AA >= 4.5 for primary, >= 4.0 for secondary)
        Assert.True(ContrastRatio(light["AnitaleBackgroundColor"], light["AnitaleTextPrimaryColor"]) >= 12.0);
        Assert.True(ContrastRatio(light["AnitaleCardColor"], light["AnitaleTextSecondaryColor"]) >= 4.5);
        Assert.True(ContrastRatio(light["AnitalePrimaryColor"], light["AnitaleOnPrimaryColor"]) >= 4.5);

        Assert.True(ContrastRatio(dark["AnitaleBackgroundColor"], dark["AnitaleTextPrimaryColor"]) >= 12.0);
        Assert.True(ContrastRatio(dark["AnitaleCardColor"], dark["AnitaleTextSecondaryColor"]) >= 4.5);
        Assert.True(ContrastRatio(dark["AnitalePrimaryColor"], dark["AnitaleOnPrimaryColor"]) >= 6.0);
    }

    [Fact]
    public void PlayerConfig_DefaultsAccentToAnitale()
    {
        var cfg = new PlayerConfig();
        Assert.Equal("Anitale", cfg.AccentColorHex);
    }

    [Fact]
    public void PlayerConfig_DefaultsUiStyleToWindows11()
    {
        var cfg = new PlayerConfig();
        Assert.Equal("Windows11", cfg.UiStyle);
    }

    [Fact]
    public void PlayerConfig_DefaultsVideoCategoryFoldersToEmptyCategories()
    {
        var cfg = new PlayerConfig();
        Assert.NotNull(cfg.VideoCategoryFolders);
        foreach (string key in new[] { "Movies", "TvShows", "AnimeMovies", "AnimeTvShows", "Other" })
        {
            Assert.True(cfg.VideoCategoryFolders.ContainsKey(key));
            Assert.Empty(cfg.VideoCategoryFolders[key]);
        }
    }

    [Fact]
    public void AnitaleTheme_DefinesSidebarTokens()
    {
        var (light, dark) = LoadThemeTokens();
        Assert.True(light.ContainsKey("AnitaleSidebarColor"));
        Assert.True(dark.ContainsKey("AnitaleSidebarColor"));
        Assert.True(light.ContainsKey("AnitaleSidebarBrush"));
        Assert.True(dark.ContainsKey("AnitaleSidebarBrush"));
    }
}
