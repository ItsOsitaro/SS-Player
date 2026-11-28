using System;
using System.IO;
using System.Threading.Tasks;
using SSPlayer.Models;
using SSPlayer.Services;
using Xunit;

namespace SSPlayer.Tests;

public sealed class ThumbnailServiceTests : IDisposable
{
    private readonly string _tempDir;
    private readonly ThumbnailService _service;
    private readonly BookmarkService _bookmarkService;

    public ThumbnailServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "SSPlayer_ThumbTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _service = new ThumbnailService(_tempDir);
        _bookmarkService = new BookmarkService(_tempDir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
            // Ignore temp dir cleanup errors
        }
    }

    [Fact]
    public void GetCacheKey_IsDeterministicAndLowerCaseHex()
    {
        string key1 = ThumbnailService.GetCacheKey("C:\\Videos\\Sample.mp4", 42.4);
        string key2 = ThumbnailService.GetCacheKey("C:\\Videos\\Sample.mp4", 42.1);
        string keyDiffTime = ThumbnailService.GetCacheKey("C:\\Videos\\Sample.mp4", 60.0);
        string keyDiffPath = ThumbnailService.GetCacheKey("C:\\Videos\\Other.mp4", 42.0);

        Assert.NotNull(key1);
        Assert.NotEmpty(key1);
        // Rounded to nearest second: 42.4 and 42.1 both round to 42
        Assert.Equal(key1, key2);
        Assert.NotEqual(key1, keyDiffTime);
        Assert.NotEqual(key1, keyDiffPath);
        Assert.Equal(key1, key1.ToLowerInvariant());
    }

    [Fact]
    public void GetFileHash_IsDeterministic()
    {
        string hash1 = ThumbnailService.GetFileHash("D:\\Media\\Movie.mkv");
        string hash2 = ThumbnailService.GetFileHash("d:\\media\\movie.mkv");
        string hash3 = ThumbnailService.GetFileHash("D:\\Media\\Movie2.mkv");

        Assert.Equal(hash1, hash2);
        Assert.NotEqual(hash1, hash3);
    }

    [Fact]
    public void FindCachedThumbnail_ReturnsNullWhenFileDoesNotExist()
    {
        string? result = _service.FindCachedThumbnail("NonExistentVideo.mp4", 10.0);
        Assert.Null(result);

        string? cwResult = _service.FindCachedThumbnail("NonExistentVideo.mp4");
        Assert.Null(cwResult);
    }

    [Fact]
    public void FindCachedThumbnail_ReturnsPathWhenFileExistsOnDisk()
    {
        string videoPath = "C:\\Movies\\SciFi.mkv";
        string key = ThumbnailService.GetCacheKey(videoPath, 15.0);
        string thumbFile = Path.Combine(_service.ThumbsDirectory, $"{key}.jpg");
        File.WriteAllBytes(thumbFile, new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }); // dummy JPEG header

        string? found = _service.FindCachedThumbnail(videoPath, 15.0);
        Assert.NotNull(found);
        Assert.Equal(thumbFile, found);
    }

    [Fact]
    public async Task SaveContinueWatchingThumbnailAsync_DirectScreenshotAction_SavesAndReturnsPath()
    {
        string videoPath = "C:\\Anime\\Ep01.mp4";
        string? saved = await _service.SaveContinueWatchingThumbnailAsync(
            videoPath,
            120.0,
            destPath =>
            {
                File.WriteAllBytes(destPath, new byte[] { 1, 2, 3 });
                return true;
            });

        Assert.NotNull(saved);
        Assert.True(File.Exists(saved));
        Assert.Contains("cw_", saved);
    }

    [Fact]
    public void BookmarkService_PreservesThumbnailPathOnSave()
    {
        string videoPath = "C:\\Series\\Episode01.mkv";
        string thumbPath = "C:\\AppData\\SS Player\\thumbs\\cw_123.jpg";

        _bookmarkService.SaveBookmark(videoPath, "Episode 01", 150.0, 1400.0, thumbPath);

        var bookmarks = _bookmarkService.LoadBookmarks();
        Assert.Single(bookmarks);
        Assert.Equal(thumbPath, bookmarks[0].ThumbnailPath);

        // Update without thumbnail path retains existing thumbnail path
        _bookmarkService.SaveBookmark(videoPath, "Episode 01", 200.0, 1400.0);
        var updated = _bookmarkService.LoadBookmarks();
        Assert.Single(updated);
        Assert.Equal(thumbPath, updated[0].ThumbnailPath);
    }

    [Theory]
    [InlineData(0, "0 KB/s")]
    [InlineData(-100, "0 KB/s")]
    [InlineData(512 * 1024, "512 KB/s")]
    [InlineData(1024 * 1024, "1.0 MB/s")]
    [InlineData(5.5 * 1024 * 1024, "5.5 MB/s")]
    public void FormatNetworkSpeed_FormatsCorrectly(double bytesPerSec, string expected)
    {
        string formatted = ThumbnailService.FormatNetworkSpeed(bytesPerSec);
        Assert.Equal(expected, formatted);
    }

    [Theory]
    [InlineData(0.0, "0.0s")]
    [InlineData(14.52, "14.5s")]
    [InlineData(60.0, "60.0s")]
    public void FormatBufferDuration_FormatsCorrectly(double seconds, string expected)
    {
        string formatted = ThumbnailService.FormatBufferDuration(seconds);
        Assert.Equal(expected, formatted);
    }
}
