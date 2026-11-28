using System;
using System.IO;
using SSPlayer.Services;
using Xunit;

namespace SSPlayer.Tests;

public sealed class HistoryServiceTests : IDisposable
{
    private readonly string _tempDir;
    private readonly HistoryService _service;

    public HistoryServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "SSPlayer_HistoryTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _service = new HistoryService(_tempDir);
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
    public void AddOrUpdate_AddsNewItem_AndUpdatesExisting()
    {
        _service.AddOrUpdate("C:\\Videos\\Movie1.mkv", 45.0, 120.0, "Movie 1");
        Assert.Equal(1, _service.Count);

        var items = _service.GetHistory();
        Assert.Single(items);
        Assert.Equal("Movie 1", items[0].Title);
        Assert.Equal(45.0, items[0].PositionSeconds);
        Assert.Equal(120.0, items[0].DurationSeconds);
        Assert.Equal(1, items[0].PlaybackCount);

        // Update with new position
        _service.AddOrUpdate("C:\\Videos\\Movie1.mkv", 90.0, 120.0);
        Assert.Equal(1, _service.Count);
        items = _service.GetHistory();
        Assert.Equal(90.0, items[0].PositionSeconds);
        Assert.Equal(2, items[0].PlaybackCount);
    }

    [Fact]
    public void ToggleFavorite_StarsAndUnstarsItem()
    {
        string path = "C:\\Videos\\Anime01.mp4";
        _service.AddOrUpdate(path, 10.0, 1400.0, "Anime 01");

        bool fav = _service.ToggleFavorite(path);
        Assert.True(fav);
        Assert.Equal(1, _service.FavoriteCount);

        var favs = _service.GetHistory(favoritesOnly: true);
        Assert.Single(favs);
        Assert.True(favs[0].IsFavorite);

        bool unfav = _service.ToggleFavorite(path);
        Assert.False(unfav);
        Assert.Equal(0, _service.FavoriteCount);
    }

    [Fact]
    public void Clear_WithKeepFavoritesTrue_PreservesFavorites()
    {
        _service.AddOrUpdate("C:\\Videos\\Fav1.mp4", 10.0, 100.0, "Fav 1");
        _service.ToggleFavorite("C:\\Videos\\Fav1.mp4");

        _service.AddOrUpdate("C:\\Videos\\Normal1.mp4", 20.0, 100.0, "Normal 1");
        _service.AddOrUpdate("C:\\Videos\\Normal2.mp4", 30.0, 100.0, "Normal 2");

        Assert.Equal(3, _service.Count);
        Assert.Equal(1, _service.FavoriteCount);

        _service.Clear(keepFavorites: true);

        Assert.Equal(1, _service.Count);
        Assert.Equal(1, _service.FavoriteCount);
        Assert.Equal("Fav 1", _service.GetHistory()[0].Title);
    }

    [Fact]
    public void Search_FiltersByTitleOrPath()
    {
        _service.AddOrUpdate("C:\\Videos\\Interstellar.2014.mkv", 100.0, 7200.0, "Interstellar");
        _service.AddOrUpdate("C:\\Videos\\Inception.2010.mkv", 50.0, 6000.0, "Inception");
        _service.AddOrUpdate("C:\\Videos\\TheMatrix.1999.mkv", 120.0, 5400.0, "The Matrix");

        var results = _service.GetHistory(filter: "cep");
        Assert.Single(results);
        Assert.Equal("Inception", results[0].Title);

        var results2 = _service.GetHistory(filter: "matrix");
        Assert.Single(results2);
        Assert.Equal("The Matrix", results2[0].Title);
    }

    [Fact]
    public void UpdateProgress_UpdatesPositionWithoutInflatingPlaybackCount()
    {
        string path = "C:\\Videos\\Doc.mkv";
        _service.AddOrUpdate(path, 0.0, 600.0, "Doc");
        _service.UpdateProgress(path, 150.0, 600.0);
        _service.UpdateProgress(path, 300.0, 600.0, persistNow: true);

        var item = _service.GetHistory()[0];
        Assert.Equal(300.0, item.PositionSeconds);
        Assert.Equal(1, item.PlaybackCount);
    }
}
