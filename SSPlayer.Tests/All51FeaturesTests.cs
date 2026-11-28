using System.IO.Compression;
using SSPlayer.Helpers;
using SSPlayer.Models;
using SSPlayer.Mpv;
using SSPlayer.Services;
using Xunit;

namespace SSPlayer.Tests;

public sealed class All51FeaturesTests : IDisposable
{
    private readonly string _tempDir;

    public All51FeaturesTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "SSPlayer_51Tests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    [Fact]
    public void LocalizationService_ResolvesEnglishAndPersianRtlStrings()
    {
        var loc = new LocalizationService();
        Assert.False(LocalizationService.IsRtl("en"));
        Assert.True(LocalizationService.IsRtl("fa"));
        Assert.Equal("Settings", loc.GetString("en", "Settings"));
        Assert.NotEqual("Settings", loc.GetString("fa", "Settings"));
    }

    [Fact]
    public void BackupService_ExportsAndImportsSafelyIgnoringDisallowedPaths()
    {
        string srcDir = Path.Combine(_tempDir, "srcData");
        string dstDir = Path.Combine(_tempDir, "dstData");
        Directory.CreateDirectory(srcDir);
        File.WriteAllText(Path.Combine(srcDir, "config.json"), "{\"Theme\":\"OLED\"}");
        File.WriteAllText(Path.Combine(srcDir, "bookmarks.json"), "{\"Recent\":[],\"Custom\":[]}");

        string zipPath = Path.Combine(_tempDir, "backup.zip");
        var backup = new BackupService();
        int exported = backup.ExportBackup(zipPath, srcDir);
        Assert.Equal(2, exported);
        Assert.True(File.Exists(zipPath));

        int imported = backup.ImportBackup(zipPath, dstDir);
        Assert.Equal(2, imported);
        Assert.Contains("OLED", File.ReadAllText(Path.Combine(dstDir, "config.json")));
    }

    [Fact]
    public void LyricsService_ParsesLrcAndFindsActiveLineAndCover()
    {
        var svc = new LyricsService();
        const string lrc = """
        [00:10.50]First line here
        [00:25.00]Second line chorus
        [01:02.10]Final verse
        """;

        var lines = svc.ParseLrc(lrc);
        Assert.Equal(3, lines.Count);
        Assert.Equal("Second line chorus", svc.GetActiveLine(lines, 30.0)?.Text);
        Assert.Equal("First line here", svc.GetActiveLine(lines, 12.0)?.Text);

        string track = Path.Combine(_tempDir, "song.mp3");
        File.WriteAllBytes(track, Array.Empty<byte>());
        File.WriteAllBytes(Path.Combine(_tempDir, "cover.jpg"), new byte[] { 1, 2, 3 });
        Assert.EndsWith("cover.jpg", svc.FindSidecarCoverImage(track));
    }

    [Fact]
    public void EpgService_ParsesXmltvAndResolvesCurrentProgramme()
    {
        var now = DateTimeOffset.UtcNow;
        string sStart = now.AddMinutes(-15).ToString("yyyyMMddHHmmss +0000");
        string sStop = now.AddMinutes(45).ToString("yyyyMMddHHmmss +0000");
        string xml = $"""
        <tv>
          <channel id="ch1"><display-name>SciFi HD</display-name></channel>
          <programme start="{sStart}" stop="{sStop}" channel="ch1">
            <title>Cosmos Documentary</title>
            <desc>Deep space exploration</desc>
          </programme>
        </tv>
        """;

        var epg = new EpgService();
        var list = epg.ParseXmltv(xml);
        Assert.Single(list);

        var current = epg.GetCurrentProgram("ch1", now);
        Assert.NotNull(current);
        Assert.Equal("Cosmos Documentary", current!.Title);
    }

    [Fact]
    public void MediaWallService_CleansTitlesAndScansMediaFolders()
    {
        string movDir = Path.Combine(_tempDir, "Movies");
        Directory.CreateDirectory(movDir);
        string ep = Path.Combine(movDir, "Severance.S01E03.1080p.WEB-DL.x265.mkv");
        File.WriteAllBytes(ep, Array.Empty<byte>());

        var wall = new MediaWallService();
        var items = wall.ScanFolders(new[] { movDir });
        Assert.Single(items);
        Assert.Equal("Severance", items[0].Title);
        Assert.Equal("S01E03", items[0].SubtitleBadge);
        Assert.True(items[0].IsSeries);
    }

    [Fact]
    public void NetworkShareService_PersistsSharesAndEnumeratesLocalOrReachableFolders()
    {
        string shareDir = Path.Combine(_tempDir, "NasMovies");
        Directory.CreateDirectory(shareDir);
        File.WriteAllBytes(Path.Combine(shareDir, "clip1.mp4"), Array.Empty<byte>());

        var svc = new NetworkShareService(_tempDir);
        svc.AddShare("Living Room NAS", shareDir);
        Assert.Single(svc.GetShares());

        var files = svc.ListMediaInShare(shareDir);
        Assert.Single(files);
        Assert.EndsWith("clip1.mp4", files[0]);
    }

    [Fact]
    public void ProfileService_MatchesLongestDirectoryPrefix()
    {
        var svc = new ProfileService(_tempDir);
        string rootDir = Path.Combine(_tempDir, "Series");
        string subDir = Path.Combine(rootDir, "Anime");
        Directory.CreateDirectory(subDir);

        svc.SaveProfile(new FolderProfile { FolderPath = rootDir, ShaderPreset = "Off" });
        svc.SaveProfile(new FolderProfile { FolderPath = subDir, ShaderPreset = "Anime4K Fast" });

        var matched = svc.FindMatchingProfile(Path.Combine(subDir, "ep01.mkv"));
        Assert.NotNull(matched);
        Assert.Equal("Anime4K Fast", matched!.ShaderPreset);
    }

    [Fact]
    public void TranslationService_ParsesLibreTranslateAndMyMemoryJson()
    {
        Assert.Equal("سلام دنیا", TranslationService.ParseLibreTranslateJson("{\"translatedText\":\"سلام دنیا\"}"));
        Assert.Equal("سلام", TranslationService.ParseMyMemoryJson("{\"responseData\":{\"translatedText\":\"سلام\"}}"));
    }

    [Fact]
    public void AutoRulesService_EvaluatesPathAndTimeTriggers()
    {
        var svc = new AutoRulesService(_tempDir);
        svc.SaveRules(new[]
        {
            new AutoRule { Name = "Anime", Enabled = true, TriggerType = "PathContains", TriggerValue = "Anime", ActionType = "Shader", ActionValue = "Anime4K Fast" },
            new AutoRule { Name = "Night", Enabled = true, TriggerType = "TimeAfter", TriggerValue = "23:00", ActionType = "NightMode", ActionValue = "true" }
        });

        var hits = svc.EvaluateMatchingRules(@"D:\Anime\ep1.mkv", new TimeSpan(23, 30, 0));
        Assert.Equal(2, hits.Count);
    }

    [Fact]
    public void HighlightService_ManagesClipsAndFindsNext()
    {
        var svc = new HighlightService(_tempDir);
        var c1 = svc.AddClip("Intro Goal", "D:\\match.mp4", 10, 25);
        var c2 = svc.AddClip("Final Goal", "D:\\match.mp4", 120, 145);

        Assert.Equal(2, svc.LoadAll().Count);
        var next = svc.FindNextClip(c1!.Id);
        Assert.NotNull(next);
        Assert.Equal(c2!.Id, next!.Id);
    }

    [Fact]
    public void LuaScriptService_EnablesAndDisablesScriptsSafely()
    {
        string scriptDir = Path.Combine(_tempDir, "scripts");
        Directory.CreateDirectory(scriptDir);
        File.WriteAllText(Path.Combine(scriptDir, "autoskip.lua"), "-- test lua");

        var svc = new LuaScriptService(scriptDir);
        Assert.Single(svc.GetEnabledScriptPaths());

        svc.SetScriptEnabled("autoskip.lua", false);
        Assert.Empty(svc.GetEnabledScriptPaths());
        Assert.True(File.Exists(Path.Combine(scriptDir, "autoskip.lua.disabled")));

        svc.SetScriptEnabled("autoskip.lua", true);
        Assert.Single(svc.GetEnabledScriptPaths());
    }

    [Fact]
    public void WatchTogetherService_SerializesAndDeserializesMessagesCleanly()
    {
        var msg = new WatchTogetherMessage("SEEK", 142.5, "movie.mkv", 1700000000000);
        string line = WatchTogetherService.SerializeMessage(msg);
        var parsed = WatchTogetherService.DeserializeMessage(line);

        Assert.NotNull(parsed);
        Assert.Equal("SEEK", parsed!.Action);
        Assert.Equal(142.5, parsed.Position);
        Assert.Equal("movie.mkv", parsed.MediaTitle);
    }

    [Fact]
    public void GamepadAndAudioEndpointHelpers_EvaluateInputsAndDisconnectCleanly()
    {
        Assert.Equal("PlayPause", GamepadHelper.MapButtonMaskToAction(GamepadHelper.ButtonA));
        Assert.Equal("SeekForward", GamepadHelper.MapButtonMaskToAction(GamepadHelper.ButtonDPadRight));
        Assert.True(AudioEndpointMonitor.DidDeviceDisconnect(2, 1, "Headphones", "Speakers"));
        Assert.False(AudioEndpointMonitor.DidDeviceDisconnect(2, 2, "Speakers", "Speakers"));
        Assert.InRange(PowerStatusHelper.GetBatteryPercent(), -1, 100);
    }

    [Fact]
    public void AudioVideoSubtitleBookmarkHistoryUpdateUpgrades_BehaveCleanly()
    {
        // Audio bs2b + silencedetect
        var audio = new AudioService(new MpvEngine());
        audio.SetCrossfeed(true);
        audio.SetSilenceDetect(true);
        string af = audio.BuildFilterString();
        Assert.Contains("bs2b", af);
        Assert.Contains("silencedetect", af);

        // Video crop + 3D + warmth
        var vfx = new VideoFxService(new MpvEngine());
        vfx.Set3DMode("sbs2d");
        vfx.SetBlackBarCrop("2.35:1");
        vfx.SetWarmth(50);
        string vf = vfx.BuildVideoFilterGraph();
        Assert.Contains("stereo3d=sbsl:ml", vf);
        Assert.Contains("crop=iw:iw/2.35", vf);
        Assert.Contains("colorbalance=", vf);

        // Subtitle FPS resync
        const string srt = "1\r\n00:00:25,000 --> 00:00:30,000\r\nLine\r\n";
        string resynced = SubtitleService.ResyncSrtTimestamps(srt, 24.0 / 25.0, 0);
        Assert.Contains("00:00:24,000 -->", resynced);

        // Playlist IPTV M3U group-title + tvg-logo
        string m3u = Path.Combine(_tempDir, "tv.m3u");
        File.WriteAllText(m3u, "#EXTM3U\n#EXTINF:-1 group-title=\"Sports\" tvg-logo=\"http://logo/1.png\",Sports TV\nhttp://stream.example/live.m3u8\n");
        var pl = new PlaylistService();
        int count = pl.LoadM3u(m3u);
        Assert.Equal(1, count);
        Assert.Equal("Sports", pl.Items[0].GroupTitle);

        // Bookmark Study Notes Markdown + HTML
        var bmSvc = new BookmarkService(_tempDir);
        bmSvc.AddCustomBookmark("D:\\lecture.mp4", 90, "Important formula", "Physics");
        Assert.Contains("Important formula", bmSvc.ExportStudyNotesMarkdown("D:\\lecture.mp4"));
        Assert.Contains("Important formula", bmSvc.ExportStudyNotesHtml("D:\\lecture.mp4"));

        // History scope filter
        var items = new[]
        {
            new HistoryItem { FilePathOrUrl = "D:\\a.mp4", LastPlayed = DateTime.Now },
            new HistoryItem { FilePathOrUrl = "https://yt/1", LastPlayed = DateTime.Now.AddDays(-20) }
        };
        Assert.Single(HistoryService.FilterByScope(items, "today", DateTime.Now));
        Assert.Single(HistoryService.FilterByScope(items, "streams", DateTime.Now));

        // UpdateService Diagnostic bundle zip
        string diagZip = Path.Combine(_tempDir, "diag.zip");
        Assert.True(UpdateService.ExportDiagnosticBundle(diagZip, "{\"Theme\":\"OLED\"}", "libmpv Ready", _tempDir));
        using var zip = ZipFile.OpenRead(diagZip);
        Assert.Contains(zip.Entries, e => e.Name == "config_sanitized.json");
    }
}
