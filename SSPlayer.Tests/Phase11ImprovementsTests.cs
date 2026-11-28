using System.Buffers.Binary;
using System.Text;
using SSPlayer.Mpv;
using SSPlayer.Services;
using Xunit;

namespace SSPlayer.Tests;

public sealed class Phase11ImprovementsTests
{
    [Fact]
    public void WindowPlacement_FirstLaunch_CentersWithinWorkAreaWithSafeMargin()
    {
        var b = WindowLayoutController.CalculateWindowPlacement(
            savedX: null, savedY: null, savedW: 1280, savedH: 720,
            workLeft: 0, workTop: 0, workW: 1366, workH: 728);

        Assert.True(b.Width <= (int)(1366 * 0.85));
        Assert.True(b.Height <= (int)(728 * 0.85));
        Assert.True(b.X > 0);
        Assert.True(b.Y > 0);
        Assert.True(b.X + b.Width <= 1366);
        Assert.True(b.Y + b.Height <= 728);
    }

    [Fact]
    public void WindowPlacement_OffScreenCoordinates_SnapsCenteredIntoWorkArea()
    {
        // Simulates unplugged secondary monitor at X=3800
        var b = WindowLayoutController.CalculateWindowPlacement(
            savedX: 3800, savedY: 200, savedW: 1200, savedH: 680,
            workLeft: 0, workTop: 0, workW: 1920, workH: 1032);

        Assert.Equal((1920 - 1200) / 2, b.X);
        Assert.Equal((1032 - 680) / 2, b.Y);
        Assert.Equal(1200, b.Width);
        Assert.Equal(680, b.Height);
    }

    [Fact]
    public void WindowPlacement_OversizedEdgeWindow_ClampsStrictlyInsideTaskbarBounds()
    {
        // Window pushed toward bottom-right edge with oversized dimensions
        var b = WindowLayoutController.CalculateWindowPlacement(
            savedX: 1100, savedY: 600, savedW: 1920, savedH: 1080,
            workLeft: 0, workTop: 0, workW: 1366, workH: 728);

        Assert.Equal(1366, b.Width);
        Assert.Equal(728, b.Height);
        Assert.Equal(0, b.X);
        Assert.Equal(0, b.Y);
        Assert.True(b.Y + b.Height <= 728);
    }

    [Fact]
    public void AudioService_ParsesOutputDevicesAndChannels()
    {
        const string json = """
        [
          {"name":"auto","description":"Autoselect device"},
          {"name":"wasapi/{123}","description":"Speakers (Realtek Audio)"}
        ]
        """;

        var devices = AudioService.ParseAudioDevicesJson(json);
        Assert.Equal(2, devices.Count);
        Assert.Equal("Speakers (Realtek Audio)", devices[1].Description);

        var audio = new AudioService(new MpvEngine());
        audio.SetAudioChannels("Stereo");
        Assert.Equal("stereo", audio.CurrentChannels);
        audio.SetAudioChannels("invalid");
        Assert.Equal("auto", audio.CurrentChannels);
    }

    [Fact]
    public void VideoFxService_ConfiguresHwdecDeinterlaceAndSmoothMotion()
    {
        var vfx = new VideoFxService(new MpvEngine());
        vfx.SetHardwareDecoding("D3D11VA");
        Assert.Equal("d3d11va", vfx.CurrentHwdec);

        vfx.SetDeinterlace(true);
        Assert.True(vfx.IsDeinterlaceEnabled);

        vfx.SetSmoothMotion(true);
        Assert.True(vfx.IsSmoothMotionEnabled);
    }

    [Fact]
    public void SubtitleService_ParsesAndSearchesSrtAndAssDialogueCues()
    {
        const string srt = """
        1
        00:01:05,200 --> 00:01:08,000
        <i>Hello there</i>, my friend!

        2
        00:02:10,000 --> 00:02:12,500
        We need to leave now.
        """;

        var cues = SubtitleService.ParseSubtitleCues(srt);
        Assert.Equal(2, cues.Count);
        Assert.Equal("Hello there, my friend!", cues[0].Text);
        Assert.Equal("1:05", cues[0].TimestampLabel);

        var hits = SubtitleService.SearchCues(cues, "friend");
        Assert.Single(hits);
        Assert.Equal(65.0, hits[0].StartSeconds);

        const string ass = "Dialogue: 0,0:03:20.50,0:03:23.00,Default,,0,0,0,,{\\an8}Look over there!";
        var assCues = SubtitleService.ParseSubtitleCues(ass);
        Assert.Single(assCues);
        Assert.Equal("Look over there!", assCues[0].Text);
        Assert.Equal(200.0, assCues[0].StartSeconds);
    }

    [Fact]
    public void PlaylistService_ParsesYtdlpPlaylistJson()
    {
        Assert.True(PlaylistService.IsYtdlpPlaylistOrSearchUrl("https://www.youtube.com/playlist?list=PL12345"));
        Assert.True(PlaylistService.IsYtdlpPlaylistOrSearchUrl("ytsearch10:lofi beats"));
        Assert.False(PlaylistService.IsYtdlpPlaylistOrSearchUrl("D:\\Videos\\clip.mp4"));

        const string json = """
        {
          "entries": [
            {"id": "vid1", "title": "Episode One", "duration": 620},
            {"webpage_url": "https://www.youtube.com/watch?v=vid2", "title": "Episode Two", "duration": 710}
          ]
        }
        """;

        var items = PlaylistService.ParseYtdlpPlaylistJson(json);
        Assert.Equal(2, items.Count);
        Assert.Equal("https://www.youtube.com/watch?v=vid1", items[0].FilePathOrUrl);
        Assert.Equal("Episode Two", items[1].Title);
        Assert.True(items[1].IsStream);
    }

    [Fact]
    public void DiscordRpcService_EncodesIpcFrameHeaderCorrectly()
    {
        string body = "{\"v\":1}";
        byte[] frame = DiscordRpcService.BuildFrameBytes(0, body);

        Assert.Equal(8 + body.Length, frame.Length);
        Assert.Equal(0, BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(0, 4)));
        Assert.Equal(body.Length, BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(4, 4)));
        Assert.Equal(body, Encoding.UTF8.GetString(frame, 8, body.Length));
    }
}
