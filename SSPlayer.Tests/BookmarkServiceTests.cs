using System.IO;
using SSPlayer.Services;
using Xunit;

namespace SSPlayer.Tests;

public sealed class BookmarkServiceTests : IDisposable
{
    private readonly string _tempFolder;

    public BookmarkServiceTests()
    {
        _tempFolder = Path.Combine(Path.GetTempPath(), "SSPlayer_BookmarkTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempFolder);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempFolder))
            {
                Directory.Delete(_tempFolder, true);
            }
        }
        catch
        {
            // Ignore cleanup
        }
    }

    [Fact]
    public void SaveBookmark_AtomicPersistence_LoadsSavedBookmark()
    {
        var service = new BookmarkService(_tempFolder);
        string moviePath = "C:\\Movies\\Interstellar.2014.mkv";

        service.SaveBookmark(moviePath, "Interstellar", 1200.5, 7200.0);

        var bookmarks = service.LoadBookmarks();
        Assert.Single(bookmarks);
        Assert.Equal("Interstellar", bookmarks[0].Title);
        Assert.Equal(1200.5, bookmarks[0].PositionSeconds);
        Assert.Equal(7200.0, bookmarks[0].DurationSeconds);
        Assert.Equal(moviePath, bookmarks[0].FilePathOrUrl);

        // Verify the file was written atomically and no .tmp is left
        Assert.True(File.Exists(service.FilePath));
        Assert.False(File.Exists(service.FilePath + ".tmp"));
    }

    [Fact]
    public void SaveBookmark_SkipTinyOrCompletedProgress()
    {
        var service = new BookmarkService(_tempFolder);

        // Position < 5s should not be saved
        service.SaveBookmark("video1.mp4", "Video 1", 3.0, 1000.0);
        Assert.Empty(service.LoadBookmarks());

        // Position > 95% should not be saved / should clear
        service.SaveBookmark("video2.mp4", "Video 2", 960.0, 1000.0);
        Assert.Empty(service.LoadBookmarks());
    }

    [Fact]
    public void CustomBookmarks_AddAndRetrieve_WorksCorrectly()
    {
        var service = new BookmarkService(_tempFolder);
        string path = "video.mp4";

        var cb1 = service.AddCustomBookmark(path, 150.0, "Scene 1");
        var cb2 = service.AddCustomBookmark(path, 450.0, "Scene 2");

        var allCustom = service.LoadCustomBookmarks(path);
        Assert.Equal(2, allCustom.Count);
        Assert.Equal(150.0, allCustom[0].PositionSeconds);
        Assert.Equal("Scene 1", allCustom[0].Label);
        Assert.Equal(450.0, allCustom[1].PositionSeconds);
        Assert.Equal("Scene 2", allCustom[1].Label);

        // Remove one
        service.RemoveCustomBookmark(cb1.Id);
        var remaining = service.LoadCustomBookmarks(path);
        Assert.Single(remaining);
        Assert.Equal(cb2.Id, remaining[0].Id);
    }

    [Fact]
    public void CorruptedFile_SafelyRecoversWithEmptyStore()
    {
        var service = new BookmarkService(_tempFolder);
        // Write corrupted non-JSON data
        File.WriteAllText(service.FilePath, "<<not json garbage data>>");

        var bookmarks = service.LoadBookmarks();
        Assert.Empty(bookmarks);

        // Now save a valid bookmark and ensure it overwrites cleanly
        service.SaveBookmark("new.mp4", "New", 100.0, 500.0);
        var updated = service.LoadBookmarks();
        Assert.Single(updated);
        Assert.Equal("New", updated[0].Title);
    }
}
