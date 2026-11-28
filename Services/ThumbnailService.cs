using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SSPlayer.Services;

/// <summary>
/// High-performance asynchronous thumbnail extraction service.
/// Uses a low-priority background worker (ffmpeg or active mpv screenshots) to extract
/// Seekbar hover preview frames, Continue Watching scene thumbnails, and 4x4 contact sheets.
/// </summary>
public sealed class ThumbnailService
{
    public string ThumbsDirectory { get; }
    public bool HasFfmpeg => !string.IsNullOrEmpty(_ffmpegPath);

    private readonly string? _ffmpegPath;
    private readonly Func<string, double, string, CancellationToken, bool>? _headlessFrameFallback;
    private readonly SemaphoreSlim _extractLock = new(2, 2);
    private readonly ConcurrentDictionary<string, string> _memoryCache = new(StringComparer.OrdinalIgnoreCase);

    public ThumbnailService(
        string? customFolder = null,
        Func<string, double, string, CancellationToken, bool>? headlessFrameFallback = null)
    {
        ThumbsDirectory = customFolder ?? AppPaths.ThumbsDirectory;
        _headlessFrameFallback = headlessFrameFallback;

        try
        {
            if (!Directory.Exists(ThumbsDirectory))
            {
                Directory.CreateDirectory(ThumbsDirectory);
            }
        }
        catch
        {
            // Ignore directory creation issues
        }

        _ffmpegPath = ResolveFfmpegPath();
    }

    private static string? ResolveFfmpegPath()
    {
        // 1. Check next to executable
        string localPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ffmpeg.exe");
        if (File.Exists(localPath)) return localPath;

        // 2. Search PATH environment variable
        string? pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrEmpty(pathEnv))
        {
            foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                try
                {
                    string candidate = Path.Combine(dir.Trim('"', ' '), "ffmpeg.exe");
                    if (File.Exists(candidate))
                    {
                        return candidate;
                    }
                }
                catch
                {
                    // Ignore invalid paths in PATH
                }
            }
        }

        return null;
    }

    public static string GetCacheKey(string filePath, double timeSeconds)
    {
        using var md5 = MD5.Create();
        string raw = $"{filePath.Trim().ToLowerInvariant()}_{Math.Round(timeSeconds, 0)}";
        byte[] bytes = md5.ComputeHash(Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    public static string GetFileHash(string filePath)
    {
        using var md5 = MD5.Create();
        byte[] bytes = md5.ComputeHash(Encoding.UTF8.GetBytes(filePath.Trim().ToLowerInvariant()));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    /// <summary>
    /// Looks up an already cached thumbnail path on disk or in memory.
    /// </summary>
    public string? FindCachedThumbnail(string filePath, double timeSeconds = -1)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return null;

        if (timeSeconds >= 0)
        {
            string key = GetCacheKey(filePath, timeSeconds);
            if (_memoryCache.TryGetValue(key, out string? cached) && File.Exists(cached))
                return cached;

            string diskPath = Path.Combine(ThumbsDirectory, $"{key}.jpg");
            if (File.Exists(diskPath))
            {
                _memoryCache[key] = diskPath;
                return diskPath;
            }
        }
        else
        {
            // Continue Watching scene thumbnail
            string cwKey = $"cw_{GetFileHash(filePath)}";
            if (_memoryCache.TryGetValue(cwKey, out string? cached) && File.Exists(cached))
                return cached;

            string cwDisk = Path.Combine(ThumbsDirectory, $"{cwKey}.jpg");
            if (File.Exists(cwDisk))
            {
                _memoryCache[cwKey] = cwDisk;
                return cwDisk;
            }
        }

        return null;
    }

    /// <summary>
    /// Asynchronously extracts a single preview frame at the specified timestamp.
    /// Returns the absolute path to the generated or cached JPEG thumbnail.
    /// </summary>
    public async Task<string?> GetThumbnailAsync(string filePath, double timeSeconds, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return null;

        // Fast path: memory or disk cache
        string? existing = FindCachedThumbnail(filePath, timeSeconds);
        if (existing != null) return existing;

        if (string.IsNullOrEmpty(_ffmpegPath) && _headlessFrameFallback == null) return null;

        string key = GetCacheKey(filePath, timeSeconds);
        string destPath = Path.Combine(ThumbsDirectory, $"{key}.jpg");

        await _extractLock.WaitAsync(cancellationToken);
        try
        {
            if (File.Exists(destPath) && new FileInfo(destPath).Length > 0)
            {
                _memoryCache[key] = destPath;
                return destPath;
            }

            if (string.IsNullOrEmpty(_ffmpegPath))
            {
                if (_headlessFrameFallback != null &&
                    _headlessFrameFallback(filePath, timeSeconds, destPath, cancellationToken) &&
                    File.Exists(destPath) && new FileInfo(destPath).Length > 0)
                {
                    _memoryCache[key] = destPath;
                    PruneHoverCacheIfNeeded();
                    return destPath;
                }
                return null;
            }

            var psi = new ProcessStartInfo
            {
                FileName = _ffmpegPath,
                Arguments = $"-ss {timeSeconds.ToString("0.00", CultureInfo.InvariantCulture)} -noaccurate_seek -i \"{filePath}\" -frames:v 1 -update 1 -vf \"scale=240:-1\" -q:v 3 -y \"{destPath}\"",
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = false,
                RedirectStandardError = false
            };

            using var proc = Process.Start(psi);
            if (proc != null)
            {
                try { proc.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }

                using var timeoutCts = new CancellationTokenSource(2500);
                using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

                try
                {
                    await proc.WaitForExitAsync(linkedCts.Token);
                }
                catch (OperationCanceledException)
                {
                    // Kill ffmpeg immediately on cancel/timeout so orphan processes do not accumulate
                    try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { }
                    throw;
                }

                if (File.Exists(destPath) && new FileInfo(destPath).Length > 0)
                {
                    _memoryCache[key] = destPath;
                    PruneHoverCacheIfNeeded();
                    return destPath;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Request was cancelled or timed out
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[ThumbnailService] Error extracting thumbnail: {ex.Message}");
        }
        finally
        {
            _extractLock.Release();
        }

        return null;
    }

    /// <summary>
    /// Saves a real scene thumbnail for Continue Watching cards.
    /// Can optionally use a direct screenshot callback (e.g. from active libmpv) for 0ms overhead.
    /// </summary>
    public async Task<string?> SaveContinueWatchingThumbnailAsync(
        string filePath,
        double timeSeconds,
        Func<string, bool>? directScreenshotAction = null)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return null;

        string cwKey = $"cw_{GetFileHash(filePath)}";
        string destPath = Path.Combine(ThumbsDirectory, $"{cwKey}.jpg");

        // 1. Try direct active screenshot callback (e.g. active libmpv instance)
        if (directScreenshotAction != null)
        {
            try
            {
                bool ok = directScreenshotAction(destPath);
                if (ok && File.Exists(destPath) && new FileInfo(destPath).Length > 0)
                {
                    _memoryCache[cwKey] = destPath;
                    return destPath;
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[ThumbnailService] Direct screenshot failed: {ex.Message}");
            }
        }

        // 2. Fall back to background ffmpeg or headless libmpv extraction
        if (!string.IsNullOrEmpty(_ffmpegPath) || _headlessFrameFallback != null)
        {
            await _extractLock.WaitAsync();
            try
            {
                if (!string.IsNullOrEmpty(_ffmpegPath))
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = _ffmpegPath,
                        Arguments = $"-ss {timeSeconds.ToString("0.00", CultureInfo.InvariantCulture)} -noaccurate_seek -i \"{filePath}\" -frames:v 1 -update 1 -vf \"scale=240:-1\" -q:v 3 -y \"{destPath}\"",
                        CreateNoWindow = true,
                        UseShellExecute = false,
                        RedirectStandardOutput = false,
                        RedirectStandardError = false
                    };

                    using var proc = Process.Start(psi);
                    if (proc != null)
                    {
                        try { proc.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
                        await proc.WaitForExitAsync();
                        if (File.Exists(destPath) && new FileInfo(destPath).Length > 0)
                        {
                            _memoryCache[cwKey] = destPath;
                            return destPath;
                        }
                    }
                }
                else if (_headlessFrameFallback != null &&
                         _headlessFrameFallback(filePath, timeSeconds, destPath, CancellationToken.None) &&
                         File.Exists(destPath) && new FileInfo(destPath).Length > 0)
                {
                    _memoryCache[cwKey] = destPath;
                    return destPath;
                }
            }
            catch
            {
                // Fallback failed
            }
            finally
            {
                _extractLock.Release();
            }
        }

        return null;
    }

    /// <summary>
    /// Generates a 4x4 (16-frame) thumbnail contact sheet with video timestamps
    /// and saves it to Pictures\SS Player\.
    /// </summary>
    public async Task<string?> GenerateContactSheetAsync(string filePath, double durationSeconds, string? customOutputFolder = null)
    {
        if (string.IsNullOrWhiteSpace(filePath) || durationSeconds <= 0) return null;
        if (string.IsNullOrEmpty(_ffmpegPath)) return null;

        string outFolder = customOutputFolder ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            "SS Player");

        try
        {
            if (!Directory.Exists(outFolder))
            {
                Directory.CreateDirectory(outFolder);
            }
        }
        catch
        {
            // Ignore directory create issues
        }

        string rawName = Path.GetFileNameWithoutExtension(filePath);
        string safeName = string.Join("_", rawName.Split(Path.GetInvalidFileNameChars()));
        string timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
        string outputPath = Path.Combine(outFolder, $"SSPlayer_Sheet_{safeName}_{timestamp}.jpg");

        // Use Windows Segoe UI font for time labels if available
        string fontArg = "";
        string segoeFont = @"C:\Windows\Fonts\segoeui.ttf";
        if (File.Exists(segoeFont))
        {
            fontArg = ",drawtext=fontfile='C\\:/Windows/Fonts/segoeui.ttf':text='%{pts\\:hms}':fontsize=18:fontcolor=white:box=1:boxcolor=black@0.6:boxborderw=4:x=10:y=h-th-10";
        }

        double rate = 16.0 / Math.Max(1.0, durationSeconds);
        string filter = $"fps={rate.ToString("0.0000", CultureInfo.InvariantCulture)},scale=320:180{fontArg},tile=4x4";

        var psi = new ProcessStartInfo
        {
            FileName = _ffmpegPath,
            Arguments = $"-i \"{filePath}\" -vf \"{filter}\" -frames:v 1 -update 1 -q:v 2 -y \"{outputPath}\"",
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = false,
            RedirectStandardError = false
        };

        try
        {
            using var proc = Process.Start(psi);
            if (proc != null)
            {
                try { proc.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
                using var cts = new CancellationTokenSource(15000);
                await proc.WaitForExitAsync(cts.Token);

                if (File.Exists(outputPath) && new FileInfo(outputPath).Length > 0)
                {
                    return outputPath;
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[ThumbnailService] Error generating contact sheet: {ex.Message}");
        }

        return null;
    }

    /// <summary>
    /// Exports an A-B slice of a video to MP4, Lossless Copy, Subtitle Burn-in MP4, or GIF using ffmpeg.
    /// </summary>
    public async Task<string?> ExportClipAsync(
        string filePath,
        double startSec,
        double endSec,
        bool isGif,
        string? customOutputFolder = null,
        bool losslessCopy = false,
        string? burnSubtitlePath = null)
    {
        if (string.IsNullOrEmpty(_ffmpegPath) || !File.Exists(filePath) || endSec <= startSec)
            return null;

        string outFolder = customOutputFolder ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
            "SS Player Clips");

        if (!Directory.Exists(outFolder))
        {
            Directory.CreateDirectory(outFolder);
        }

        string ext = isGif ? ".gif" : ".mp4";
        string baseName = Path.GetFileNameWithoutExtension(filePath);
        string timeStamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
        string outputPath = Path.Combine(outFolder, $"{baseName}_clip_{timeStamp}{ext}");

        string startStr = startSec.ToString("0.00", CultureInfo.InvariantCulture);
        string durationStr = (endSec - startSec).ToString("0.00", CultureInfo.InvariantCulture);

        string args;
        if (isGif)
        {
            args = $"-ss {startStr} -t {durationStr} -i \"{filePath}\" -vf \"fps=15,scale=480:-1:flags=lanczos,split[s0][s1];[s0]palettegen[p];[s1][p]paletteuse\" -y \"{outputPath}\"";
        }
        else if (losslessCopy && string.IsNullOrWhiteSpace(burnSubtitlePath))
        {
            args = $"-ss {startStr} -t {durationStr} -i \"{filePath}\" -c copy -avoid_negative_ts make_zero -y \"{outputPath}\"";
        }
        else if (!string.IsNullOrWhiteSpace(burnSubtitlePath) && File.Exists(burnSubtitlePath))
        {
            string escapedSub = burnSubtitlePath.Replace("\\", "/").Replace(":", "\\:").Replace("'", "\\'");
            args = $"-ss {startStr} -t {durationStr} -i \"{filePath}\" -vf \"subtitles='{escapedSub}'\" -c:v libx264 -preset fast -crf 22 -c:a aac -b:a 192k -avoid_negative_ts make_zero -y \"{outputPath}\"";
        }
        else
        {
            args = $"-ss {startStr} -t {durationStr} -i \"{filePath}\" -c:v libx264 -preset fast -crf 22 -c:a aac -b:a 192k -avoid_negative_ts make_zero -y \"{outputPath}\"";
        }

        var psi = new ProcessStartInfo
        {
            FileName = _ffmpegPath,
            Arguments = args,
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = false,
            RedirectStandardError = false
        };

        try
        {
            using var proc = Process.Start(psi);
            if (proc != null)
            {
                try { proc.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
                using var cts = new CancellationTokenSource(60000); // 1 minute max for clip export
                await proc.WaitForExitAsync(cts.Token);

                if (File.Exists(outputPath) && new FileInfo(outputPath).Length > 0)
                {
                    return outputPath;
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[ThumbnailService] Error exporting clip: {ex.Message}");
        }

        return null;
    }

    /// <summary>
    /// Formats network transfer speed into human-readable string (e.g. "850 KB/s" or "3.4 MB/s").
    /// </summary>
    public static string FormatNetworkSpeed(double bytesPerSec)
    {
        if (bytesPerSec <= 0) return "0 KB/s";
        if (bytesPerSec < 1024 * 1024)
            return $"{bytesPerSec / 1024.0:F0} KB/s";
        return $"{bytesPerSec / (1024.0 * 1024.0):F1} MB/s";
    }

    private int _pruneCounter = 0;

    /// <summary>
    /// Keeps hover preview cache bounded (max 300 files), preserving Continue Watching thumbnails (cw_*).
    /// </summary>
    public void PruneHoverCacheIfNeeded(int maxFiles = 300)
    {
        if (Interlocked.Increment(ref _pruneCounter) % 25 != 0) return;

        try
        {
            if (!Directory.Exists(ThumbsDirectory)) return;
            var hoverFiles = new DirectoryInfo(ThumbsDirectory)
                .EnumerateFiles("*.jpg")
                .Where(f => !f.Name.StartsWith("cw_", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(f => f.LastAccessTimeUtc)
                .ToList();

            if (hoverFiles.Count <= maxFiles) return;

            foreach (var old in hoverFiles.Skip(maxFiles))
            {
                try { old.Delete(); } catch { }
            }
        }
        catch
        {
            // Ignore cleanup issues
        }
    }

    /// <summary>
    /// Formats buffer duration (e.g. "14.5s").
    /// </summary>
    public static string FormatBufferDuration(double seconds)
    {
        if (seconds < 0) seconds = 0;
        return $"{seconds:F1}s";
    }

    public async Task<string?> RepairMediaContainerAsync(string inputPath, string? outputPath = null, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(_ffmpegPath) || !File.Exists(inputPath))
            return null;

        string ext = Path.GetExtension(inputPath);
        string dest = outputPath ?? Path.Combine(
            Path.GetDirectoryName(inputPath) ?? "",
            $"{Path.GetFileNameWithoutExtension(inputPath)}_repaired{ext}");

        var psi = new ProcessStartInfo
        {
            FileName = _ffmpegPath,
            Arguments = $"-fflags +genpts -i \"{inputPath}\" -c copy -avoid_negative_ts make_zero -y \"{dest}\"",
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = false,
            RedirectStandardError = false
        };

        try
        {
            using var proc = Process.Start(psi);
            if (proc != null)
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(90000);
                await proc.WaitForExitAsync(cts.Token);
                if (File.Exists(dest) && new FileInfo(dest).Length > 0)
                    return dest;
            }
        }
        catch
        {
            // Ignore repair failure
        }

        return null;
    }

    public long GetCacheSizeBytes()
    {
        return ComputeDirBytes(ThumbsDirectory) + ComputeDirBytes(AppPaths.LogsDirectory) + ComputeDirBytes(AppPaths.SubsDirectory);
    }

    public void ClearCacheAndLogs()
    {
        _memoryCache.Clear();
        SafeCleanFiles(ThumbsDirectory, preservePrefix: "cw_");
        SafeCleanFiles(AppPaths.LogsDirectory);
        SafeCleanFiles(AppPaths.SubsDirectory);
    }

    private static long ComputeDirBytes(string dir)
    {
        try
        {
            if (!Directory.Exists(dir)) return 0;
            return new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
        }
        catch { return 0; }
    }

    private static void SafeCleanFiles(string dir, string? preservePrefix = null)
    {
        try
        {
            if (!Directory.Exists(dir)) return;
            foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*"))
            {
                if (!string.IsNullOrEmpty(preservePrefix) && f.Name.StartsWith(preservePrefix, StringComparison.OrdinalIgnoreCase))
                    continue;
                try { f.Delete(); } catch { }
            }
        }
        catch { }
    }
}
