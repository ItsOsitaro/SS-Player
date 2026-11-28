using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using SSPlayer.Models;
using SSPlayer.Services;
using Xunit;

namespace SSPlayer.Tests;

public sealed class AnitaleFillerTests
{
    private sealed class MockHttpHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;
        public List<Uri> RequestedUris { get; } = new();

        public MockHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        {
            _responder = responder;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri != null)
                RequestedUris.Add(request.RequestUri);
            return Task.FromResult(_responder(request));
        }
    }

    private static string CreateTempDir()
    {
        string path = Path.Combine(Path.GetTempPath(), "SSPlayer_AnitaleTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    [Theory]
    [InlineData("[SubsPlease] Naruto - 026 (1080p).mkv", "Naruto", 26, null)]
    [InlineData("One.Piece.E1015.1080p.WEB-DL.mkv", "One Piece", 1015, null)]
    [InlineData("Attack on Titan S03E04.mp4", "Attack on Titan", 4, 3)]
    [InlineData("Bleach - EP064.mkv", "Bleach", 64, null)]
    [InlineData("Mob Psycho 100 - 05 [1080p].mkv", "Mob Psycho 100", 5, null)]
    [InlineData("Frieren_Beyond_Journeys_End_Ep_12_x265.mkv", "Frieren Beyond Journeys End", 12, null)]
    [InlineData(@"D:\Anime\Naruto Shippuden\Season 1\026.mkv", "Naruto Shippuden", 26, 1)]
    [InlineData(@"D:\Downloads\Death Note\Episodes\E19.mkv", "Death Note", 19, null)]
    public void AnimeTitleParser_ExtractsTitleAndEpisodeAccurately(
        string input,
        string expectedTitle,
        int expectedEpisode,
        int? expectedSeason)
    {
        var result = AnimeTitleParser.Parse(input);

        Assert.True(result.IsValid);
        Assert.Equal(expectedTitle, result.AnimeTitle);
        Assert.Equal(expectedEpisode, result.EpisodeNumber);
        Assert.Equal(expectedSeason, result.SeasonNumber);
    }

    [Theory]
    [InlineData("The.Batman.2022.1080p.BluRay.mkv")]
    [InlineData("Inception (2010) [1080p].mkv")]
    [InlineData("random_vacation_clip.mp4")]
    [InlineData("")]
    public void AnimeTitleParser_RejectsMoviesWithYearAndNonEpisodicFiles(string input)
    {
        var result = AnimeTitleParser.Parse(input);
        Assert.False(result.IsValid);
    }

    [Fact]
    public async Task AnitaleFillerService_LookupCachesWholeSeriesAcrossEpisodesAndDisk()
    {
        string tempDir = CreateTempDir();
        try
        {
            const string lookupPayload = """
            {
              "ok": true,
              "show": {
                "slug": "naruto",
                "malId": 20,
                "title": "Naruto",
                "titleFa": "ناروتو",
                "fillerPercent": 41
              },
              "episode": {
                "number": 26,
                "title": "Special Report: Live from the Forest of Death!",
                "titleFa": "گزارش ویژه",
                "kind": "recap"
              },
              "episodes": [
                { "number": 25, "title": "The Tenth Question", "titleFa": "", "kind": "canon" },
                { "number": 26, "title": "Special Report: Live from the Forest of Death!", "titleFa": "گزارش ویژه", "kind": "recap" },
                { "number": 27, "title": "Chunin Exam Stage 2", "titleFa": "", "kind": "mixed" },
                { "number": 97, "title": "Kidnapped! Naruto's Hot Spring Adventure!", "titleFa": "", "kind": "filler" }
              ]
            }
            """;

            var handler = new MockHttpHandler(req =>
            {
                if (req.RequestUri!.AbsolutePath == "/api/fillers/lookup")
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(lookupPayload, Encoding.UTF8, "application/json")
                    };

                return new HttpResponseMessage(HttpStatusCode.NotFound);
            });

            var http = new HttpClient(handler);
            var service = new AnitaleFillerService(http, cacheDirectory: tempDir);

            // Episode 26 hits network once
            var ep26 = await service.GetEpisodeFillerAsync("[SubsPlease] Naruto - 026 (1080p).mkv");
            Assert.NotNull(ep26);
            Assert.Equal(AnimeFillerKind.Recap, ep26!.Kind);
            Assert.Equal("خلاصه", ep26.BadgeLabel);
            Assert.Contains("ناروتو", ep26.TooltipText);
            Assert.Single(handler.RequestedUris);

            // Episode 97 from the same show uses in-memory cache with 0 additional HTTP requests
            var ep97 = await service.GetEpisodeFillerAsync("Naruto - E97.mkv");
            Assert.NotNull(ep97);
            Assert.Equal(AnimeFillerKind.Filler, ep97!.Kind);
            Assert.Equal("فیلر", ep97.BadgeLabel);
            Assert.Single(handler.RequestedUris);

            // Allow background disk save task to settle
            await Task.Delay(250);

            // Fresh service instance pointing at the same disk cache still resolves with 0 HTTP requests
            var secondHandler = new MockHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            var coldService = new AnitaleFillerService(new HttpClient(secondHandler), cacheDirectory: tempDir);

            var ep25 = await coldService.GetEpisodeFillerAsync("Naruto - 025.mkv");
            var ep27 = coldService.TryGetCachedEpisodeFiller("Naruto - 027.mkv");

            Assert.NotNull(ep25);
            Assert.Equal(AnimeFillerKind.Canon, ep25!.Kind);
            Assert.Equal("کانن", ep25.BadgeLabel);

            Assert.NotNull(ep27);
            Assert.Equal(AnimeFillerKind.Mixed, ep27!.Kind);
            Assert.Equal("ترکیبی", ep27.BadgeLabel);
            Assert.Empty(secondHandler.RequestedUris);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task AnitaleFillerService_FallsBackToSearchAndRangesWhenLookupUnavailable()
    {
        string tempDir = CreateTempDir();
        try
        {
            const string searchPayload = """
            {
              "ok": true,
              "items": [
                {
                  "slug": "bleach",
                  "malId": 269,
                  "title": "Bleach",
                  "titleFa": "بلیچ",
                  "fillerPercent": 45,
                  "ranges": {
                    "canon": [ { "start": 1, "end": 32 } ],
                    "filler": [ { "start": 64, "end": 108 } ],
                    "mixed": [ { "start": 33, "end": 33 } ],
                    "recap": []
                  }
                }
              ]
            }
            """;

            var handler = new MockHttpHandler(req =>
            {
                if (req.RequestUri!.AbsolutePath == "/api/fillers/lookup")
                    return new HttpResponseMessage(HttpStatusCode.NotFound);

                if (req.RequestUri.AbsolutePath == "/api/fillers")
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(searchPayload, Encoding.UTF8, "application/json")
                    };

                // Simulate detail endpoint missing so summary ranges must classify
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            });

            var service = new AnitaleFillerService(new HttpClient(handler), cacheDirectory: tempDir);

            var ep64 = await service.GetEpisodeFillerAsync("Bleach - EP064.mkv");
            var ep33 = await service.GetEpisodeFillerAsync("Bleach - 033.mkv");

            Assert.NotNull(ep64);
            Assert.Equal(AnimeFillerKind.Filler, ep64!.Kind);
            Assert.Equal("فیلر", ep64.BadgeLabel);

            Assert.NotNull(ep33);
            Assert.Equal(AnimeFillerKind.Mixed, ep33!.Kind);
            Assert.Equal("ترکیبی", ep33.BadgeLabel);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task AnitaleFillerService_DegradesSilentlyWhenOfflineOrNotFound()
    {
        string tempDir = CreateTempDir();
        try
        {
            var offlineHandler = new MockHttpHandler(_ => throw new HttpRequestException("Network down"));
            var service = new AnitaleFillerService(new HttpClient(offlineHandler), cacheDirectory: tempDir);

            var result = await service.GetEpisodeFillerAsync("Naruto - 001.mkv");
            Assert.Null(result);

            // Immediate retry respects transient backoff without spamming network
            var retry = await service.GetEpisodeFillerAsync("Naruto - 002.mkv");
            Assert.Null(retry);
            Assert.Single(offlineHandler.RequestedUris);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void PlaylistItem_TracksFillerInfoAndNotifiesBindings()
    {
        var item = new PlaylistItem
        {
            Title = "Naruto - 026",
            FilePathOrUrl = @"D:\Anime\Naruto - 026.mkv"
        };

        var notified = new List<string>();
        item.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != null) notified.Add(e.PropertyName);
        };

        Assert.False(item.HasFillerBadge);

        item.SetFillerInfo(new AnimeEpisodeFillerInfo
        {
            AnimeTitle = "Naruto",
            EpisodeNumber = 26,
            Kind = AnimeFillerKind.Filler,
            FillerPercent = 41
        });

        Assert.True(item.HasFillerBadge);
        Assert.Equal("فیلر", item.FillerBadgeText);
        Assert.Contains("فیلر", item.FillerTooltip);
        Assert.Contains(nameof(PlaylistItem.HasFillerBadge), notified);

        item.SetFillerInfo(null);
        Assert.False(item.HasFillerBadge);
        Assert.Equal(string.Empty, item.FillerBadgeText);
        Assert.Null(item.FillerTooltip);
    }

    [Fact]
    public void AnitaleTheme_DefinesExactFillerBadgeColorsInLightAndDark()
    {
        var dir = AppContext.BaseDirectory;
        string? themePath = null;
        for (int i = 0; i < 9; i++)
        {
            string candidate = Path.Combine(dir, "Themes", "AnitaleTheme.xaml");
            if (File.Exists(candidate))
            {
                themePath = candidate;
                break;
            }
            dir = Directory.GetParent(dir)?.FullName ?? dir;
        }
        Assert.NotNull(themePath);

        XNamespace pres = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var doc = XDocument.Load(themePath!);
        var dicts = new Dictionary<string, Dictionary<string, string>>();
        foreach (var rd in doc.Root!.Element(pres + "ResourceDictionary.ThemeDictionaries")!.Elements(pres + "ResourceDictionary"))
        {
            string key = rd.Attribute(x + "Key")!.Value;
            var map = new Dictionary<string, string>();
            foreach (var el in rd.Elements())
            {
                var k = el.Attribute(x + "Key")?.Value;
                if (k != null)
                    map[k] = el.Attribute("Color")?.Value ?? el.Value.Trim();
            }
            dicts[key] = map;
        }

        Assert.Equal("#FF007742", dicts["Light"]["AnitaleCanonColor"]);
        Assert.Equal("#FFE4F9EA", dicts["Light"]["AnitaleCanonSoftColor"]);
        Assert.Equal("#FFD1375C", dicts["Light"]["AnitaleFillerColor"]);
        Assert.Equal("#FFFBD3E6", dicts["Light"]["AnitaleFillerSoftColor"]);
        Assert.Equal("#FF7E4F04", dicts["Light"]["AnitaleMixedColor"]);
        Assert.Equal("#FFFFEED1", dicts["Light"]["AnitaleMixedSoftColor"]);
        Assert.Equal("#FF3549AC", dicts["Light"]["AnitaleRecapColor"]);
        Assert.Equal("#FFEDEFFE", dicts["Light"]["AnitaleRecapSoftColor"]);

        Assert.Equal("#FF6CD092", dicts["Dark"]["AnitaleCanonColor"]);
        Assert.Equal("#FF193825", dicts["Dark"]["AnitaleCanonSoftColor"]);
        Assert.Equal("#FFFE7791", dicts["Dark"]["AnitaleFillerColor"]);
        Assert.Equal("#FF422637", dicts["Dark"]["AnitaleFillerSoftColor"]);
        Assert.Equal("#FFECB668", dicts["Dark"]["AnitaleMixedColor"]);
        Assert.Equal("#FF3F2C10", dicts["Dark"]["AnitaleMixedSoftColor"]);
        Assert.Equal("#FFA2BAFF", dicts["Dark"]["AnitaleRecapColor"]);
        Assert.Equal("#FF262B47", dicts["Dark"]["AnitaleRecapSoftColor"]);
    }
}
