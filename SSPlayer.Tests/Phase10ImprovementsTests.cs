using SSPlayer.Models;
using SSPlayer.Mpv;
using SSPlayer.Services;
using Xunit;

namespace SSPlayer.Tests;

public sealed class Phase10ImprovementsTests
{
    [Fact]
    public void WindowLayoutController_TransitionsAndRestoresDrawerCleanly()
    {
        var ctrl = new WindowLayoutController();
        ctrl.InitializeSize(1600, 900);

        bool enterFs = ctrl.ToggleFullscreen(isDrawerCurrentlyOpen: true, 1600, 900, out bool restoreOnEnter);
        Assert.True(enterFs);
        Assert.False(restoreOnEnter);
        Assert.True(ctrl.IsFullscreen);

        // Cross-transition straight from Fullscreen to Mini-Player keeps initial normal size & drawer state
        bool enterPip = ctrl.ToggleMiniPlayer(isDrawerCurrentlyOpen: false, 1920, 1080, out _);
        Assert.True(enterPip);
        Assert.True(ctrl.IsMiniPlayer);
        Assert.False(ctrl.IsFullscreen);
        Assert.Equal(1600, ctrl.RestoreWidth);
        Assert.Equal(900, ctrl.RestoreHeight);

        bool stayInPip = ctrl.ToggleMiniPlayer(isDrawerCurrentlyOpen: false, 480, 270, out bool restoreOnExit);
        Assert.False(stayInPip);
        Assert.True(restoreOnExit);
        Assert.Equal(WindowViewMode.Normal, ctrl.Mode);
    }

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("https://youtu.be/abc123XYZ_9?t=42", "abc123XYZ_9")]
    [InlineData("https://www.youtube.com/shorts/Z1234567890", "Z1234567890")]
    [InlineData("D:\\Videos\\movie.mkv", null)]
    public void SkipIntroService_ExtractsYouTubeVideoId(string url, string? expectedId)
    {
        Assert.Equal(expectedId, SkipIntroService.TryExtractYouTubeVideoId(url));
    }

    [Fact]
    public void SkipIntroService_MatchesIntroChapterAndIgnoresNormalChapters()
    {
        var chapters = new List<MpvChapter>
        {
            new() { Index = 0, Title = "Prologue", TimeSeconds = 0 },
            new() { Index = 1, Title = "Opening (OP 1)", TimeSeconds = 60 },
            new() { Index = 2, Title = "Operation Rescue", TimeSeconds = 150 },
            new() { Index = 3, Title = "Ending", TimeSeconds = 1320 }
        };

        // Inside Opening chapter -> jumps to 150s
        double? skipFromOp = SkipIntroService.FindChapterSkipTarget(75.0, chapters);
        Assert.Equal(150.0, skipFromOp);

        // Inside "Operation Rescue" -> does NOT match "op" substring falsely
        double? skipFromNormal = SkipIntroService.FindChapterSkipTarget(200.0, chapters);
        Assert.Null(skipFromNormal);
    }

    [Fact]
    public void SkipIntroService_ParsesAndMatchesSponsorBlockJson()
    {
        const string json = """
        [
          {"segment": [12.5, 48.0], "category": "sponsor"},
          {"segment": [120.0, 155.0], "category": "intro"}
        ]
        """;

        var segments = SkipIntroService.ParseSponsorBlockJson(json);
        Assert.Equal(2, segments.Count);

        var hit = SkipIntroService.FindSponsorBlockSkipTarget(20.0, segments);
        Assert.NotNull(hit);
        Assert.Equal(48.0, hit!.EndTime);
        Assert.Equal("sponsor", hit.Category);

        Assert.Null(SkipIntroService.FindSponsorBlockSkipTarget(80.0, segments));
    }

    [Fact]
    public void AudioService_ComposesEqNightModeAndLoudnormFilters()
    {
        var audio = new AudioService(new MpvEngine());
        Assert.Equal(string.Empty, audio.BuildFilterString());

        audio.SetBandGain(0, 4.0);
        audio.SetNightMode(true);
        audio.SetLoudnorm(true);

        string af = audio.BuildFilterString();
        Assert.Contains("equalizer=f=31", af);
        Assert.Contains("acompressor=", af);
        Assert.Contains("loudnorm=", af);
    }

    [Fact]
    public void VideoFxService_NormalizesRendererAndToneMapping()
    {
        var vfx = new VideoFxService(new MpvEngine());

        vfx.SetVideoRenderer("GPU-NEXT");
        Assert.Equal("gpu-next", vfx.CurrentRenderer);

        vfx.SetVideoRenderer("invalid-vo");
        Assert.Equal("gpu", vfx.CurrentRenderer);

        vfx.SetToneMapping("BT.2390");
        Assert.Equal("bt.2390", vfx.CurrentToneMapping);

        vfx.SetToneMapping("unknown");
        Assert.Equal("auto", vfx.CurrentToneMapping);
    }

    [Fact]
    public void OnlineSubtitleService_ParsesSeriesAndMovieFilenames()
    {
        var series = OnlineSubtitleService.ParseSearchQuery(@"D:\Series\Breaking.Bad.S02E05.1080p.BluRay.x264.mkv");
        Assert.Equal("Breaking Bad", series.Title);
        Assert.Equal(2, series.Season);
        Assert.Equal(5, series.Episode);

        var movie = OnlineSubtitleService.ParseSearchQuery(@"C:\Movies\Inception.2010.2160p.WEB-DL.HEVC.mp4");
        Assert.Equal("Inception", movie.Title);
        Assert.Equal(2010, movie.Year);
        Assert.Null(movie.Season);
    }

    [Fact]
    public void OnlineSubtitleService_ParsesPodnapisiXmlAndSubdlJson()
    {
        const string xml = """
        <results>
          <subtitle>
            <pid>987654</pid>
            <release>Inception.2010.1080p</release>
            <languageName>Persian</languageName>
          </subtitle>
        </results>
        """;

        var podResults = OnlineSubtitleService.ParsePodnapisiXml(xml);
        Assert.Single(podResults);
        Assert.Equal("Podnapisi", podResults[0].Provider);
        Assert.Contains("987654/download", podResults[0].DownloadUrl);

        const string subdlJson = """
        {
          "status": true,
          "subtitles": [
            { "release_name": "Severance.S01E01.WEB-DL", "language": "FA", "url": "/subtitle/112233.zip" }
          ]
        }
        """;

        var subdlResults = OnlineSubtitleService.ParseSubdlJson(subdlJson);
        Assert.Single(subdlResults);
        Assert.Equal("SubDL", subdlResults[0].Provider);
        Assert.Equal("https://dl.subdl.com/subtitle/112233.zip", subdlResults[0].DownloadUrl);
    }

    [Fact]
    public void UpdateService_ComparesVersionsAndParsesGitHubRelease()
    {
        Assert.True(UpdateService.IsNewerVersion("v1.2.0", "1.0.0"));
        Assert.False(UpdateService.IsNewerVersion("v1.0.0", "1.0.0"));

        const string ghJson = """
        {
          "tag_name": "v1.3.0",
          "html_url": "https://github.com/example/ss-player/releases/tag/v1.3.0"
        }
        """;
        var info = UpdateService.ParseGitHubReleaseJson(ghJson, "1.0.0");
        Assert.NotNull(info);
        Assert.True(info!.IsNewer);
        Assert.Equal("v1.3.0", info.TagName);
    }
}
