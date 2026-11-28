using System;
using System.IO;
using System.Text;
using SSPlayer.Services;
using Xunit;

namespace SSPlayer.Tests;

public sealed class SubtitleServiceTests : IDisposable
{
    private readonly string _tempDir;

    public SubtitleServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "SSPlayer_SubTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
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
    public void FixPersianPunctuation_ReplacesArabicCharsWithPersianEquivalents()
    {
        // Arabic Kaf (\u0643) and Arabic Yeh (\u064A)
        string input = "يک کتاب عربي و فارسي";
        string output = SubtitleService.FixPersianPunctuation(input);

        // Should replace Arabic Yeh with Persian Yeh (\u06CC) and Arabic Kaf with Persian Keheh (\u06A9)
        Assert.DoesNotContain("\u0643", output);
        Assert.DoesNotContain("\u064A", output);
        Assert.Contains("\u06A9", output);
        Assert.Contains("\u06CC", output);
    }

    [Fact]
    public void FixPersianPunctuation_FixesPersianQuestionMarkAndComma()
    {
        string input = "سلام، حال شما چطوره؟ بله، خوبم.";
        string output = SubtitleService.FixPersianPunctuation(input);

        Assert.Contains("؟", output);
        Assert.Contains("،", output);
    }

    [Fact]
    public void FixPersianBytes_WithValidUtf8_DoesNotConvert()
    {
        string original = "این یک زیرنویس آزمایشی به زبان فارسی است.";
        byte[] utf8Bytes = Encoding.UTF8.GetBytes(original);

        var (text, wasConverted) = SubtitleService.FixPersianBytes(utf8Bytes);

        Assert.False(wasConverted);
        Assert.Contains("این یک زیرنویس آزمایشی", text);
    }

    [Fact]
    public void FixPersianBytes_WithCp1256_ConvertsCleanlyToUtf8()
    {
        var cp1256 = Encoding.GetEncoding(1256);
        string persianText = "سلام دنیا! این متن با کدپیج ۱۲۵۶ ذخیره شده است.";
        byte[] cp1256Bytes = cp1256.GetBytes(persianText);

        var (text, wasConverted) = SubtitleService.FixPersianBytes(cp1256Bytes);

        Assert.True(wasConverted);
        Assert.Contains("سلام دنیا", text);
    }

    [Fact]
    public void FixPersianFile_WithCp1256Srt_GeneratesUtf8SrtFileWithBom()
    {
        var cp1256 = Encoding.GetEncoding(1256);
        string srtContent = "1\r\n00:00:01,000 --> 00:00:04,000\r\nسلام، چطوری؟\r\n";
        byte[] cp1256Bytes = cp1256.GetBytes(srtContent);

        string inputPath = Path.Combine(_tempDir, "episode01.srt");
        File.WriteAllBytes(inputPath, cp1256Bytes);

        var (outputPath, wasConverted) = SubtitleService.FixPersianFile(inputPath);

        Assert.True(wasConverted);
        Assert.True(File.Exists(outputPath));
        Assert.NotEqual(inputPath, outputPath);
        Assert.EndsWith("_utf8.srt", outputPath);

        // Verify UTF-8 BOM is present
        byte[] outputBytes = File.ReadAllBytes(outputPath);
        Assert.True(outputBytes.Length >= 3);
        Assert.Equal(0xEF, outputBytes[0]);
        Assert.Equal(0xBB, outputBytes[1]);
        Assert.Equal(0xBF, outputBytes[2]);

        string readBack = File.ReadAllText(outputPath, Encoding.UTF8);
        Assert.Contains("سلام، چطوری؟", readBack);
    }

    [Fact]
    public void DiscoverSubtitles_FindsMatchingFilesAndSubfolders()
    {
        string moviePath = Path.Combine(_tempDir, "Inception.2010.1080p.mkv");
        File.WriteAllText(moviePath, "dummy video container");

        // Same directory subtitles
        string sub1 = Path.Combine(_tempDir, "Inception.2010.1080p.srt");
        string sub2 = Path.Combine(_tempDir, "Inception.2010.1080p.fa.ass");
        File.WriteAllText(sub1, "1\r\n00:00:01,000 --> 00:00:02,000\r\nHi\r\n");
        File.WriteAllText(sub2, "[Script Info]\r\n");

        // Subdirectory 'Subs'
        string subsDir = Path.Combine(_tempDir, "Subs");
        Directory.CreateDirectory(subsDir);
        string sub3 = Path.Combine(subsDir, "Inception.2010.1080p.en.srt");
        File.WriteAllText(sub3, "1\r\n00:00:01,000 --> 00:00:02,000\r\nHello\r\n");

        var discovered = SubtitleService.DiscoverSubtitles(moviePath);

        Assert.NotNull(discovered);
        Assert.Equal(3, discovered.Count);
        Assert.Contains(sub1, discovered);
        Assert.Contains(sub2, discovered);
        Assert.Contains(sub3, discovered);
    }

    [Fact]
    public void FixPersianBytes_WithNonPersianUtf8_DoesNotCorrupt()
    {
        string frenchSpanish = "Café ♪ ¿Qué pasa, señor?";
        byte[] utf8Bytes = Encoding.UTF8.GetBytes(frenchSpanish);

        var (text, wasConverted) = SubtitleService.FixPersianBytes(utf8Bytes);

        Assert.False(wasConverted);
        Assert.Equal(frenchSpanish, text);
    }

    [Fact]
    public void FixPersianPunctuation_PreservesAssAndHtmlTags()
    {
        string input = @"{\pos(100,200)}<i>سلام, چطوری?</i>";
        string output = SubtitleService.FixPersianPunctuation(input);

        Assert.Contains(@"{\pos(100,200)}", output);
        Assert.Contains("سلام\u060C چطوری\u061F", output);
    }

    [Fact]
    public void DiscoverSubtitles_WithMultipleVideos_IgnoresUnrelatedSubsInSubfolder()
    {
        string movieA = Path.Combine(_tempDir, "MovieA.mkv");
        string movieB = Path.Combine(_tempDir, "MovieB.mkv");
        File.WriteAllText(movieA, "video A");
        File.WriteAllText(movieB, "video B");

        string subsDir = Path.Combine(_tempDir, "Subs");
        Directory.CreateDirectory(subsDir);
        string subA = Path.Combine(subsDir, "MovieA.en.srt");
        string subB = Path.Combine(subsDir, "MovieB.en.srt");
        File.WriteAllText(subA, "A");
        File.WriteAllText(subB, "B");

        var discovered = SubtitleService.DiscoverSubtitles(movieA);

        Assert.Contains(subA, discovered);
        Assert.DoesNotContain(subB, discovered);
    }
}
