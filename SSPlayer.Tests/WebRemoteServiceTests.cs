using System;
using System.Net.Http;
using System.Threading.Tasks;
using SSPlayer.Services;
using Xunit;

namespace SSPlayer.Tests;

public sealed class WebRemoteServiceTests : IDisposable
{
    private readonly WebRemoteService _service;
    private readonly int _testPort = 18765;

    public WebRemoteServiceTests()
    {
        _service = new WebRemoteService(_testPort);
    }

    public void Dispose()
    {
        _service.Dispose();
    }

    [Fact]
    public void GetLocalIpAddresses_ReturnsAtLeastOneIp()
    {
        var ips = WebRemoteService.GetLocalIpAddresses();
        Assert.NotNull(ips);
        Assert.NotEmpty(ips);
    }

    [Fact]
    public async Task StartAndHttpRequests_ServesHtmlAndStatus()
    {
        bool started = _service.Start();
        Assert.True(started);
        Assert.True(_service.IsRunning);

        _service.GetStatusCallback = () => new
        {
            title = "Test Video",
            pos = 42.0,
            dur = 120.0,
            paused = false
        };
        _service.GetDetailsCallback = () => new
        {
            audioTracks = new[] { new { id = 1, title = "English", lang = "eng", codec = "aac", selected = true, external = false } },
            subTracks = new[] { new { id = 2, title = "Persian", lang = "fa", codec = "subrip", selected = true, external = true } },
            chapters = new[] { new { index = 0, title = "Intro", time = 0.0 } },
            playlist = new[] { new { index = 0, title = "Test Video", duration = 120.0, isCurrent = true } }
        };
        _service.GetCoverArtCallback = () => new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

        string lastCmd = string.Empty;
        string? lastVal = null;
        _service.OnCommandReceived = (cmd, val) =>
        {
            lastCmd = cmd;
            lastVal = val;
        };

        using var client = new HttpClient();
        string baseUri = $"http://127.0.0.1:{_testPort}";

        // 1. GET / (Modern Mobile Studio Remote HTML) & /manifest.json
        string html = await client.GetStringAsync($"{baseUri}/");
        Assert.Contains("SS Player", html);
        Assert.Contains("<!DOCTYPE html>", html);
        Assert.Contains("gesturePad", html);
        Assert.Contains("pinSheet", html);
        Assert.Contains("bottom-nav", html);
        Assert.Contains("subMirror", html);

        string manifest = await client.GetStringAsync($"{baseUri}/manifest.json");
        Assert.Contains("SS Player Remote", manifest);

        // 2. GET /api/status & /api/cover & /api/details
        string statusJson = await client.GetStringAsync($"{baseUri}/api/status");
        Assert.Contains("Test Video", statusJson);
        Assert.Contains("42", statusJson);

        var coverRes = await client.GetAsync($"{baseUri}/api/cover");
        Assert.Equal(System.Net.HttpStatusCode.OK, coverRes.StatusCode);
        Assert.Equal("image/png", coverRes.Content.Headers.ContentType?.MediaType);

        string detailsJson = await client.GetStringAsync($"{baseUri}/api/details");
        Assert.Contains("Persian", detailsJson);
        Assert.Contains("Intro", detailsJson);

        // 3. GET /api/command?cmd=seek&val=65
        string cmdResp = await client.GetStringAsync($"{baseUri}/api/command?cmd=seek&val=65");
        Assert.Contains("\"ok\":true", cmdResp);
        Assert.Equal("seek", lastCmd);
        Assert.Equal("65", lastVal);

        // 4. PIN Enforcement across /api/auth, /api/details, and /api/command
        _service.Pin = "1234";
        var authFail = await client.GetAsync($"{baseUri}/api/auth?pin=0000");
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, authFail.StatusCode);

        var authOk = await client.GetAsync($"{baseUri}/api/auth?pin=1234");
        Assert.Equal(System.Net.HttpStatusCode.OK, authOk.StatusCode);

        var detailsUnauth = await client.GetAsync($"{baseUri}/api/details");
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, detailsUnauth.StatusCode);

        var unauthRes = await client.GetAsync($"{baseUri}/api/command?cmd=pause");
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, unauthRes.StatusCode);

        var authRes = await client.GetAsync($"{baseUri}/api/command?cmd=pause&pin=1234");
        Assert.Equal(System.Net.HttpStatusCode.OK, authRes.StatusCode);
        Assert.Equal("pause", lastCmd);

        _service.Stop();
        Assert.False(_service.IsRunning);
    }
}
