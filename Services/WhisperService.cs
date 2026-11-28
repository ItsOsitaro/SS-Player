using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SSPlayer.Services;

/// <summary>
/// Offline speech-to-subtitle generator backed by whisper.cpp (whisper-cli.exe / main.exe)
/// and optional FFmpeg 16kHz mono WAV extraction.
/// </summary>
public sealed class WhisperService
{
    private static readonly string[] WhisperExeCandidates = { "whisper-cli.exe", "main.exe" };
    private static readonly string[] DefaultModelCandidates = { "ggml-base.bin", "ggml-tiny.bin", "ggml-small.bin" };

    public string? CustomModelsDirectory { get; set; }
    public string? CustomWhisperExePath { get; set; }

    public WhisperService(string? customModelsDirectory = null, string? customWhisperExePath = null)
    {
        CustomModelsDirectory = customModelsDirectory;
        CustomWhisperExePath = customWhisperExePath;
    }

    /// <summary>
    /// Locates whisper-cli.exe or main.exe next to the application executable or on PATH.
    /// </summary>
    public string? ResolveWhisperExePath()
    {
        if (!string.IsNullOrWhiteSpace(CustomWhisperExePath) && File.Exists(CustomWhisperExePath))
            return CustomWhisperExePath;

        return ResolveExecutableFromAppOrPath(WhisperExeCandidates);
    }

    /// <summary>
    /// Locates a GGML Whisper model (ggml-base.bin, ggml-tiny.bin, or ggml-small.bin)
    /// inside a custom folder, %AppData%/SS Player/models, or AppPaths.BaseDirectory.
    /// </summary>
    public string? ResolveDefaultModelPath(string? customFolder = null)
    {
        var searchDirs = new List<string>();
        AddCandidateDirectory(searchDirs, customFolder);
        AddCandidateDirectory(searchDirs, CustomModelsDirectory);
        AddCandidateDirectory(searchDirs, Path.Combine(AppPaths.DataDirectory, "models"));
        AddCandidateDirectory(searchDirs, AppPaths.BaseDirectory);
        AddCandidateDirectory(searchDirs, Path.Combine(AppPaths.BaseDirectory, "models"));

        foreach (string dir in searchDirs)
        {
            if (!Directory.Exists(dir))
                continue;

            foreach (string modelFile in DefaultModelCandidates)
            {
                string candidate = Path.Combine(dir, modelFile);
                if (File.Exists(candidate))
                    return candidate;
            }
        }

        return null;
    }

    /// <summary>
    /// Extracts 16kHz mono PCM WAV via ffmpeg.exe when available (or uses media directly),
    /// executes whisper-cli.exe to generate an .srt file, and cleans up temporary audio files.
    /// </summary>
    public Task<(string? SrtPath, string? ErrorMessage)> GenerateSubtitlesAsync(
        string mediaPath,
        string? ffmpegPath,
        string language = "auto",
        CancellationToken ct = default)
    {
        return GenerateSubtitlesAsync(mediaPath, ffmpegPath, language, modelPath: null, progress: null, ct);
    }

    /// <summary>
    /// Overload allowing an explicit Whisper model path and optional status progress reporter.
    /// </summary>
    public async Task<(string? SrtPath, string? ErrorMessage)> GenerateSubtitlesAsync(
        string mediaPath,
        string? ffmpegPath,
        string language,
        string? modelPath,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(mediaPath))
            return (null, "Media path cannot be empty.");

        bool isRemote = IsRemoteUri(mediaPath);
        if (!isRemote && !File.Exists(mediaPath))
            return (null, $"Media file not found: {mediaPath}");

        string? whisperExe = ResolveWhisperExePath();
        if (whisperExe is null)
            return (null, "Whisper executable (whisper-cli.exe or main.exe) was not found next to the app or in PATH.");

        string? resolvedModel = !string.IsNullOrWhiteSpace(modelPath) && File.Exists(modelPath)
            ? modelPath
            : ResolveDefaultModelPath();

        if (resolvedModel is null)
        {
            return (null,
                $"No Whisper GGML model found (checked ggml-base.bin, ggml-tiny.bin, ggml-small.bin in {Path.Combine(AppPaths.DataDirectory, "models")} and {AppPaths.BaseDirectory}).");
        }

        string effectiveLanguage = string.IsNullOrWhiteSpace(language) ? "auto" : language.Trim();
        string? resolvedFfmpeg = ResolveFfmpegPath(ffmpegPath);
        string? tempWavPath = null;

        try
        {
            ct.ThrowIfCancellationRequested();

            string whisperInputPath = mediaPath;
            if (resolvedFfmpeg is not null)
            {
                progress?.Report("Extracting 16kHz mono audio via FFmpeg...");
                tempWavPath = Path.Combine(Path.GetTempPath(), $"ssplayer_whisper_{Guid.NewGuid():N}.wav");

                var ffmpegArgs = new[]
                {
                    "-y",
                    "-i", mediaPath,
                    "-vn",
                    "-acodec", "pcm_s16le",
                    "-ar", "16000",
                    "-ac", "1",
                    tempWavPath
                };

                (int ffExit, _, string ffErr) = await RunProcessAsync(resolvedFfmpeg, ffmpegArgs, ct).ConfigureAwait(false);
                if (ffExit != 0 || !File.Exists(tempWavPath) || new FileInfo(tempWavPath).Length == 0)
                {
                    string detail = SummarizeOutput(ffErr);
                    return (null, string.IsNullOrEmpty(detail)
                        ? $"FFmpeg audio extraction failed with exit code {ffExit}."
                        : $"FFmpeg audio extraction failed (exit code {ffExit}): {detail}");
                }

                whisperInputPath = tempWavPath;
            }

            string outNoExt = BuildOutputBasePath(mediaPath, isRemote);
            string expectedSrtPath = outNoExt + ".srt";

            progress?.Report("Transcribing audio with Whisper...");

            var whisperArgs = new[]
            {
                "-m", resolvedModel,
                "-l", effectiveLanguage,
                "-osrt",
                "-of", outNoExt,
                whisperInputPath
            };

            (int wExit, string wOut, string wErr) = await RunProcessAsync(whisperExe, whisperArgs, ct).ConfigureAwait(false);
            if (wExit != 0)
            {
                string detail = SummarizeOutput(string.IsNullOrWhiteSpace(wErr) ? wOut : wErr);
                string ffmpegHint = resolvedFfmpeg is null
                    ? " (ffmpeg.exe was not found to convert input to 16kHz mono WAV.)"
                    : string.Empty;

                return (null, string.IsNullOrEmpty(detail)
                    ? $"Whisper failed with exit code {wExit}.{ffmpegHint}"
                    : $"Whisper failed (exit code {wExit}): {detail}{ffmpegHint}");
            }

            if (!File.Exists(expectedSrtPath))
                return (null, "Whisper completed without error, but the expected .srt output file was not created.");

            return (expectedSrtPath, null);
        }
        catch (OperationCanceledException)
        {
            return (null, "Subtitle generation was cancelled.");
        }
        catch (Exception ex)
        {
            return (null, $"Whisper subtitle generation error: {ex.Message}");
        }
        finally
        {
            if (!string.IsNullOrEmpty(tempWavPath))
            {
                try
                {
                    if (File.Exists(tempWavPath))
                        File.Delete(tempWavPath);
                }
                catch
                {
                    // Ignore temporary WAV cleanup failures
                }
            }
        }
    }

    private static string? ResolveFfmpegPath(string? ffmpegPath)
    {
        if (!string.IsNullOrWhiteSpace(ffmpegPath) && File.Exists(ffmpegPath))
            return ffmpegPath;

        return ResolveExecutableFromAppOrPath(new[] { "ffmpeg.exe" });
    }

    private static string? ResolveExecutableFromAppOrPath(IReadOnlyList<string> fileNames)
    {
        foreach (string fileName in fileNames)
        {
            string localCandidate = Path.Combine(AppPaths.BaseDirectory, fileName);
            if (File.Exists(localCandidate))
                return localCandidate;

            string subCandidate = Path.Combine(AppPaths.BaseDirectory, "whisper", fileName);
            if (File.Exists(subCandidate))
                return subCandidate;
        }

        string? pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathEnv))
            return null;

        foreach (string rawDir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            string dir = rawDir.Trim('"', ' ');
            if (string.IsNullOrWhiteSpace(dir))
                continue;

            foreach (string fileName in fileNames)
            {
                try
                {
                    string candidate = Path.Combine(dir, fileName);
                    if (File.Exists(candidate))
                        return candidate;
                }
                catch
                {
                    // Ignore malformed PATH entries
                }
            }
        }

        return null;
    }

    private static async Task<(int ExitCode, string StdOut, string StdErr)> RunProcessAsync(
        string executablePath,
        IEnumerable<string> arguments,
        CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = executablePath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        foreach (string arg in arguments)
        {
            psi.ArgumentList.Add(arg);
        }

        using var process = new Process { StartInfo = psi };
        if (!process.Start())
            throw new InvalidOperationException($"Failed to start process: {executablePath}");

        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        Task<string> stderrTask = process.StandardError.ReadToEndAsync(CancellationToken.None);

        using CancellationTokenRegistration reg = ct.Register(() =>
        {
            try
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
            }
            catch
            {
                // Ignore race if process already exited
            }
        });

        await process.WaitForExitAsync(ct).ConfigureAwait(false);
        string[] outputs = await Task.WhenAll(stdoutTask, stderrTask).ConfigureAwait(false);

        return (process.ExitCode, outputs[0], outputs[1]);
    }

    private static string BuildOutputBasePath(string mediaPath, bool isRemote)
    {
        string rawName = isRemote
            ? GetSafeRemoteBaseName(mediaPath)
            : Path.GetFileNameWithoutExtension(mediaPath);

        string safeName = SanitizeFileName(string.IsNullOrWhiteSpace(rawName) ? "whisper_subtitles" : rawName);

        if (!isRemote)
        {
            string? mediaDir = Path.GetDirectoryName(mediaPath);
            if (!string.IsNullOrWhiteSpace(mediaDir) && CanWriteToDirectory(mediaDir))
            {
                return Path.Combine(mediaDir, $"{safeName}.whisper");
            }
        }

        AppPaths.EnsureDirectory(AppPaths.SubsDirectory);
        return Path.Combine(AppPaths.SubsDirectory, $"{safeName}.whisper");
    }

    private static string GetSafeRemoteBaseName(string mediaPath)
    {
        if (Uri.TryCreate(mediaPath, UriKind.Absolute, out Uri? uri))
        {
            string segment = Path.GetFileNameWithoutExtension(uri.AbsolutePath);
            if (!string.IsNullOrWhiteSpace(segment))
                return segment;
        }

        return $"stream_{DateTime.UtcNow:yyyyMMdd_HHmmss}";
    }

    private static string SanitizeFileName(string name)
    {
        char[] invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(name.Length);
        foreach (char ch in name)
        {
            sb.Append(Array.IndexOf(invalid, ch) >= 0 ? '_' : ch);
        }
        return sb.ToString().Trim();
    }

    private static bool CanWriteToDirectory(string directory)
    {
        try
        {
            if (!Directory.Exists(directory))
                return false;

            string probe = Path.Combine(directory, $".ssplayer_write_test_{Guid.NewGuid():N}.tmp");
            using (File.Create(probe)) { }
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool IsRemoteUri(string path)
    {
        return Uri.TryCreate(path, UriKind.Absolute, out Uri? uri)
            && !uri.IsFile
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps || uri.Scheme.Contains("rtsp", StringComparison.OrdinalIgnoreCase));
    }

    private static void AddCandidateDirectory(List<string> list, string? directory)
    {
        if (string.IsNullOrWhiteSpace(directory))
            return;

        string normalized = directory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        foreach (string existing in list)
        {
            if (string.Equals(existing, normalized, StringComparison.OrdinalIgnoreCase))
                return;
        }

        list.Add(normalized);
    }

    private static string SummarizeOutput(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;

        string[] lines = text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length == 0)
            return string.Empty;

        return lines[^1].Length > 240 ? lines[^1][..240] : lines[^1];
    }
}
