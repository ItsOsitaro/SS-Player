using System.IO;
using System.Text;
using SSPlayer.Models;
using SSPlayer.Services;
using Xunit;

namespace SSPlayer.Tests;

public sealed class PlaylistServiceTests : IDisposable
{
    private readonly string _tempDir;

    public PlaylistServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "SSPlayer_PlaylistTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, true);
            }
        }
        catch
        {
            // Ignore cleanup
        }
    }

    [Fact]
    public void AddFile_AddsPlaylistItemCorrectly()
    {
        var service = new PlaylistService();
        var item = service.AddFile("C:\\Videos\\movie.mp4");

        Assert.Single(service.Items);
        Assert.Equal("movie", item.Title);
        Assert.Equal("C:\\Videos\\movie.mp4", item.FilePathOrUrl);
        Assert.False(item.IsStream);
        Assert.Equal(0, service.CurrentIndex);
    }

    [Fact]
    public void AddFile_NetworkStream_RecognizedAsStream()
    {
        var service = new PlaylistService();
        var item = service.AddFile("http://example.com/live/stream.m3u8");

        Assert.Single(service.Items);
        Assert.True(item.IsStream);
        Assert.Equal("http://example.com/live/stream.m3u8", item.FilePathOrUrl);
    }

    [Fact]
    public void LoadM3u_StandardExtinfAndUrls_ParsesCorrectly()
    {
        var service = new PlaylistService();
        string m3uContent = "#EXTM3U\r\n" +
                            "#EXTINF:-1 tvg-id=\"1\" tvg-name=\"News 24\",News 24 HD\r\n" +
                            "http://stream.example.com/news.m3u8\r\n" +
                            "#EXTINF:120,Sample Local Video\r\n" +
                            "sample.mp4\r\n";

        string filePath = Path.Combine(_tempDir, "playlist.m3u");
        File.WriteAllText(filePath, m3uContent, Encoding.UTF8);

        int count = service.LoadM3u(filePath);

        Assert.Equal(2, count);
        Assert.Equal(2, service.Items.Count);

        Assert.Equal("News 24 HD", service.Items[0].Title);
        Assert.Equal("http://stream.example.com/news.m3u8", service.Items[0].FilePathOrUrl);
        Assert.True(service.Items[0].IsStream);

        Assert.Equal("Sample Local Video", service.Items[1].Title);
        Assert.Equal(Path.Combine(_tempDir, "sample.mp4"), service.Items[1].FilePathOrUrl);
        Assert.False(service.Items[1].IsStream);
    }

    [Fact]
    public void LoadM3u_WithUtf8BomAndLfLineEndings_ParsesAccurately()
    {
        var service = new PlaylistService();
        string m3uContent = "#EXTM3U\n" +
                            "#EXTINF:-1,فیلم ایرانی ۱۰۸۰\n" +
                            "persian_movie.mkv\n" +
                            "#EXTINF:-1,Français 4K\n" +
                            "french_movie.mp4\n";

        string filePath = Path.Combine(_tempDir, "bom_playlist.m3u8");
        // Write UTF-8 with BOM
        using (var writer = new StreamWriter(filePath, false, new UTF8Encoding(true)))
        {
            writer.Write(m3uContent);
        }

        int count = service.LoadM3u(filePath);

        Assert.Equal(2, count);
        Assert.Equal("فیلم ایرانی ۱۰۸۰", service.Items[0].Title);
        Assert.Equal("Français 4K", service.Items[1].Title);
    }

    [Fact]
    public void RepeatModes_OffAllOne_FunctionCorrectly()
    {
        var service = new PlaylistService();
        service.AddFile("track1.mp3");
        service.AddFile("track2.mp3");

        // RepeatMode = Off: at last item, GetNext() returns null
        service.RepeatMode = PlaylistRepeatMode.Off;
        service.CurrentIndex = 1;
        Assert.Null(service.GetNext());

        // RepeatMode = All: at last item, GetNext() wraps to first
        service.RepeatMode = PlaylistRepeatMode.All;
        service.CurrentIndex = 1;
        var next = service.GetNext();
        Assert.NotNull(next);
        Assert.Equal(0, service.CurrentIndex);
        Assert.Equal("track1", next!.Title);

        // RepeatMode = One: always returns current item
        service.RepeatMode = PlaylistRepeatMode.One;
        service.CurrentIndex = 1;
        var loopOne = service.GetNext();
        Assert.NotNull(loopOne);
        Assert.Equal(1, service.CurrentIndex);
        Assert.Equal("track2", loopOne!.Title);
    }

    [Fact]
    public void Shuffle_RandomSelection_PicksItems()
    {
        var service = new PlaylistService();
        service.AddFile("track1.mp3");
        service.AddFile("track2.mp3");
        service.AddFile("track3.mp3");

        service.IsShuffle = true;
        service.CurrentIndex = 0;

        var nextItem = service.GetNext();
        Assert.NotNull(nextItem);
        Assert.NotEqual(0, service.CurrentIndex);
    }

    [Fact]
    public void AutoLoadFolderSiblings_NaturalSorting_OrdersEpisodesCorrectly()
    {
        var service = new PlaylistService();

        // Create dummy video files in temp dir with non-zero-padded numbers
        string ep1 = Path.Combine(_tempDir, "Show.S01E1.mkv");
        string ep2 = Path.Combine(_tempDir, "Show.S01E2.mkv");
        string ep10 = Path.Combine(_tempDir, "Show.S01E10.mkv");
        string subtitle = Path.Combine(_tempDir, "Show.S01E1.srt"); // Should be ignored

        File.WriteAllText(ep1, "dummy");
        File.WriteAllText(ep2, "dummy");
        File.WriteAllText(ep10, "dummy");
        File.WriteAllText(subtitle, "dummy");

        int count = service.AutoLoadFolderSiblings(ep2);

        Assert.Equal(3, count);
        Assert.Equal(3, service.Items.Count);

        // Natural sort order: E1, E2, E10 (not E1, E10, E2)
        Assert.Equal("Show.S01E1", service.Items[0].Title);
        Assert.Equal("Show.S01E2", service.Items[1].Title);
        Assert.Equal("Show.S01E10", service.Items[2].Title);

        // CurrentIndex should point to ep2 (index 1)
        Assert.Equal(1, service.CurrentIndex);
        Assert.Equal(ep2, service.CurrentItem?.FilePathOrUrl);
    }

    [Fact]
    public void SavedPlaylists_CreateListAddAndDelete_RoundTripsM3u8()
    {
        var service = new PlaylistService();
        string playlistsDir = Path.Combine(_tempDir, "saved_playlists");
        string track1 = Path.Combine(_tempDir, "song1.mp3");
        string track2 = Path.Combine(_tempDir, "song2.flac");

        var created = service.CreateOrSavePlaylist("Anime: OST*", new[] { track1 }, playlistsDir);
        Assert.True(File.Exists(created.FilePath));
        Assert.Equal(1, created.TrackCount);

        bool added = service.AddFileToSavedPlaylist(created.FilePath, track2);
        Assert.True(added);

        // Adding duplicate should keep count at 2
        service.AddFileToSavedPlaylist(created.FilePath, track2);

        var list = service.ListSavedPlaylists(playlistsDir);
        Assert.Single(list);
        Assert.Equal(2, list[0].TrackCount);

        service.Clear();
        int loaded = service.LoadM3u(created.FilePath);
        Assert.Equal(2, loaded);

        Assert.True(service.DeleteSavedPlaylist(created.FilePath));
        Assert.Empty(service.ListSavedPlaylists(playlistsDir));
    }

    [Fact]
    public void LyricsService_ReadAudioMetadata_UsesSidecarCoverAndHandlesMissingSafely()
    {
        var lyrics = new LyricsService();
        var missing = lyrics.ReadAudioMetadata(Path.Combine(_tempDir, "nonexistent.mp3"), _tempDir);
        Assert.Null(missing.Title);
        Assert.Null(missing.CoverPath);

        string audioFile = Path.Combine(_tempDir, "track.mp3");
        string coverFile = Path.Combine(_tempDir, "track.jpg");
        File.WriteAllText(audioFile, "not-a-real-mp3");
        File.WriteAllText(coverFile, "fake-jpg");

        var meta = lyrics.ReadAudioMetadata(audioFile, _tempDir);
        Assert.Equal(coverFile, meta.CoverPath);
    }
}
