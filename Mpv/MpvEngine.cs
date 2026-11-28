using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using SSPlayer.Models;

namespace SSPlayer.Mpv;

/// <summary>
/// Event-driven P/Invoke wrapper around libmpv-2.dll.
/// Runs a dedicated background thread on mpv_wait_event(-1) with zero polling overhead.
/// Handles property observation, rotating logs, hardware fallback, HDR, and clean shutdown.
/// </summary>
public sealed class MpvEngine : IDisposable
{
    // ── Native constants ───────────────────────────────────────────────
    private const string DllName = "libmpv-2.dll";

    // mpv_format
    public const int MPV_FORMAT_NONE        = 0;
    public const int MPV_FORMAT_STRING      = 1;
    public const int MPV_FORMAT_OSD_STRING  = 2;
    public const int MPV_FORMAT_FLAG        = 3;
    public const int MPV_FORMAT_INT64       = 4;
    public const int MPV_FORMAT_DOUBLE      = 5;
    public const int MPV_FORMAT_NODE        = 6;

    // mpv_event_id
    public const int MPV_EVENT_NONE             = 0;
    public const int MPV_EVENT_SHUTDOWN         = 1;
    public const int MPV_EVENT_LOG_MESSAGE      = 2;
    public const int MPV_EVENT_GET_PROPERTY_REPLY = 3;
    public const int MPV_EVENT_SET_PROPERTY_REPLY = 4;
    public const int MPV_EVENT_COMMAND_REPLY    = 5;
    public const int MPV_EVENT_START_FILE       = 6;
    public const int MPV_EVENT_END_FILE         = 7;
    public const int MPV_EVENT_FILE_LOADED      = 8;
    public const int MPV_EVENT_IDLE             = 11;
    public const int MPV_EVENT_PAUSE            = 12;
    public const int MPV_EVENT_UNPAUSE          = 13;
    public const int MPV_EVENT_TICK             = 14;
    public const int MPV_EVENT_VIDEO_RECONFIG   = 17;
    public const int MPV_EVENT_AUDIO_RECONFIG   = 18;
    public const int MPV_EVENT_SEEK             = 20;
    public const int MPV_EVENT_PLAYBACK_RESTART = 21;
    public const int MPV_EVENT_PROPERTY_CHANGE  = 22;

    [StructLayout(LayoutKind.Sequential)]
    public struct MpvEvent
    {
        public int EventId;
        public int Error;
        public ulong ReplyUserData;
        public IntPtr Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MpvEventProperty
    {
        public IntPtr Name;
        public int Format;
        public IntPtr Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MpvEventLogMessage
    {
        public IntPtr Prefix;
        public IntPtr Level;
        public IntPtr Text;
        public int LogLevel;
    }

    // ── P/Invoke declarations ──────────────────────────────────────────

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr mpv_create();

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int mpv_initialize(IntPtr ctx);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern void mpv_terminate_destroy(IntPtr ctx);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int mpv_set_option_string(
        IntPtr ctx,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string name,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string data);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int mpv_set_property_string(
        IntPtr ctx,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string name,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string data);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr mpv_get_property_string(
        IntPtr ctx,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string name);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern void mpv_free(IntPtr data);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr mpv_wait_event(IntPtr ctx, double timeout);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern void mpv_wakeup(IntPtr ctx);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int mpv_request_log_messages(
        IntPtr ctx,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string minLevel);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int mpv_observe_property(
        IntPtr ctx,
        ulong reply_userdata,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string name,
        int format);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int mpv_command(IntPtr ctx, IntPtr[] args);

    // ── State ──────────────────────────────────────────────────────────

    private IntPtr _handle = IntPtr.Zero;
    private bool _disposed = false;
    private Thread? _eventThread;
    private readonly CancellationTokenSource _cts = new();
    private static readonly object _logLock = new();
    private static StreamWriter? _logWriter;
    private static string _logWriterDate = string.Empty;

    public bool IsReady => _handle != IntPtr.Zero;

    // ── Events ─────────────────────────────────────────────────────────

    public event Action<double>? PositionChanged;
    public event Action<double>? DurationChanged;
    public event Action<bool>? PauseChanged;
    public event Action? EofReached;
    public event Action? FileLoaded;
    public event Action? EndFile;
    public event Action? VideoReconfig;
    public event Action? TrackListChanged;
    public event Action? ChapterListChanged;
    public event Action<double>? CacheDurationChanged;
    public event Action<string, string, string>? LogMessageReceived;
    public event Action<string>? PropertyChanged;

    // ── Initialization ─────────────────────────────────────────────────

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetDllDirectory(string lpPathName);

    public bool TryInitialize(out string errorMessage)
    {
        errorMessage = string.Empty;

        string dllPath = Path.Combine(AppContext.BaseDirectory, DllName);
        if (!File.Exists(dllPath))
        {
            errorMessage =
                $"libmpv-2.dll not found at \"{dllPath}\". " +
                "Place libmpv-2.dll next to SS Player.exe to enable video playback.";
            return false;
        }

        try
        {
            // Ensure Windows resolves libmpv-2.dll and bundled side-by-side native deps (e.g. vulkan-1.dll)
            // from AppContext.BaseDirectory regardless of caller working directory (e.g. "Open With").
            SetDllDirectory(AppContext.BaseDirectory);
            NativeLibrary.TryLoad(dllPath, typeof(MpvEngine).Assembly,
                DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.System32, out _);

            CleanOldLogs();

            _handle = mpv_create();
            if (_handle == IntPtr.Zero)
            {
                errorMessage = "mpv_create() returned null — libmpv failed to initialise.";
                return false;
            }

            // Load optional user mpv.conf if present
            LoadMpvConfig();

            // Set mandatory & optimized defaults
            SetOptionString("hwdec",                  "auto-safe");
            SetOptionString("keep-open",              "yes");
            SetOptionString("ytdl",                   "yes");
            SetOptionString("sub-auto",               "fuzzy");
            SetOptionString("sub-codepage",           "auto");
            SetOptionString("sub-font",               "Tahoma"); // Persian / RTL friendly
            SetOptionString("volume-max",             "200");
            SetOptionString("target-colorspace-hint",  "yes"); // Windows 11 HDR passthrough

            // Request log messages (warn level)
            mpv_request_log_messages(_handle, "warn");

            int rc = mpv_initialize(_handle);
            if (rc < 0)
            {
                errorMessage = $"mpv_initialize() failed with code {rc}.";
                mpv_terminate_destroy(_handle);
                _handle = IntPtr.Zero;
                return false;
            }

            // Observe properties for event-driven UI updates
            ObserveProperties();

            // Start dedicated background event thread
            _eventThread = new Thread(EventLoop)
            {
                IsBackground = true,
                Name = "MpvEventLoop",
                Priority = ThreadPriority.AboveNormal
            };
            _eventThread.Start();

            return true;
        }
        catch (DllNotFoundException ex)
        {
            errorMessage = $"Could not load libmpv-2.dll: {ex.Message}";
            return false;
        }
        catch (Exception ex)
        {
            errorMessage = $"mpv init error: {ex.Message}";
            return false;
        }
    }

    private void LoadMpvConfig()
    {
        string appDataConfDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "SS Player");
        string appDataConf = Path.Combine(appDataConfDir, "mpv.conf");
        string exeConf = Path.Combine(AppContext.BaseDirectory, "mpv.conf");

        if (File.Exists(appDataConf))
        {
            SetOptionString("config", "yes");
            SetOptionString("config-dir", appDataConfDir);
        }
        else if (File.Exists(exeConf))
        {
            SetOptionString("config", "yes");
            SetOptionString("config-dir", AppContext.BaseDirectory);
        }
    }

    private void ObserveProperties()
    {
        if (_handle == IntPtr.Zero) return;

        mpv_observe_property(_handle, 1, "time-pos", MPV_FORMAT_DOUBLE);
        mpv_observe_property(_handle, 2, "duration", MPV_FORMAT_DOUBLE);
        mpv_observe_property(_handle, 3, "pause", MPV_FORMAT_FLAG);
        mpv_observe_property(_handle, 4, "eof-reached", MPV_FORMAT_FLAG);
        mpv_observe_property(_handle, 5, "track-list/count", MPV_FORMAT_INT64);
        mpv_observe_property(_handle, 6, "chapter-list/count", MPV_FORMAT_INT64);
        mpv_observe_property(_handle, 7, "demuxer-cache-duration", MPV_FORMAT_DOUBLE);
    }

    // ── Background Event Loop ──────────────────────────────────────────

    private void EventLoop()
    {
        while (!_cts.IsCancellationRequested && _handle != IntPtr.Zero)
        {
            // Wait up to 1 second for events; wakes immediately on mpv_wakeup
            IntPtr eventPtr = mpv_wait_event(_handle, 1.0);
            if (eventPtr == IntPtr.Zero) continue;

            var ev = Marshal.PtrToStructure<MpvEvent>(eventPtr);
            if (ev.EventId == MPV_EVENT_NONE) continue;
            if (ev.EventId == MPV_EVENT_SHUTDOWN) break;

            try
            {
                DispatchEvent(ev);
            }
            catch
            {
                // Never let a callback exception terminate the event loop
            }
        }
    }

    private void DispatchEvent(MpvEvent ev)
    {
        switch (ev.EventId)
        {
            case MPV_EVENT_FILE_LOADED:
                FileLoaded?.Invoke();
                break;

            case MPV_EVENT_END_FILE:
                EndFile?.Invoke();
                break;

            case MPV_EVENT_VIDEO_RECONFIG:
                VideoReconfig?.Invoke();
                break;

            case MPV_EVENT_PROPERTY_CHANGE:
                if (ev.Data != IntPtr.Zero)
                {
                    HandlePropertyChange(ev.Data);
                }
                break;

            case MPV_EVENT_LOG_MESSAGE:
                if (ev.Data != IntPtr.Zero)
                {
                    HandleLogMessage(ev.Data);
                }
                break;
        }
    }

    private void HandlePropertyChange(IntPtr propPtr)
    {
        var prop = Marshal.PtrToStructure<MpvEventProperty>(propPtr);
        string? name = prop.Name != IntPtr.Zero ? Marshal.PtrToStringUTF8(prop.Name) : null;
        if (string.IsNullOrEmpty(name)) return;

        PropertyChanged?.Invoke(name);

        switch (name)
        {
            case "time-pos":
                if (prop.Format == MPV_FORMAT_DOUBLE && prop.Data != IntPtr.Zero)
                {
                    double pos = Marshal.PtrToStructure<double>(prop.Data);
                    PositionChanged?.Invoke(pos);
                }
                break;

            case "duration":
                if (prop.Format == MPV_FORMAT_DOUBLE && prop.Data != IntPtr.Zero)
                {
                    double dur = Marshal.PtrToStructure<double>(prop.Data);
                    DurationChanged?.Invoke(dur);
                }
                break;

            case "pause":
                if (prop.Format == MPV_FORMAT_FLAG && prop.Data != IntPtr.Zero)
                {
                    bool isPaused = Marshal.ReadInt32(prop.Data) != 0;
                    PauseChanged?.Invoke(isPaused);
                }
                break;

            case "eof-reached":
                if (prop.Format == MPV_FORMAT_FLAG && prop.Data != IntPtr.Zero)
                {
                    bool eof = Marshal.ReadInt32(prop.Data) != 0;
                    if (eof) EofReached?.Invoke();
                }
                break;

            case "track-list/count":
                TrackListChanged?.Invoke();
                break;

            case "chapter-list/count":
                ChapterListChanged?.Invoke();
                break;

            case "demuxer-cache-duration":
                if (prop.Format == MPV_FORMAT_DOUBLE && prop.Data != IntPtr.Zero)
                {
                    double cacheDur = Marshal.PtrToStructure<double>(prop.Data);
                    CacheDurationChanged?.Invoke(cacheDur);
                }
                break;
        }
    }

    private void HandleLogMessage(IntPtr logPtr)
    {
        var msg = Marshal.PtrToStructure<MpvEventLogMessage>(logPtr);
        string prefix = msg.Prefix != IntPtr.Zero ? Marshal.PtrToStringUTF8(msg.Prefix) ?? string.Empty : string.Empty;
        string level = msg.Level != IntPtr.Zero ? Marshal.PtrToStringUTF8(msg.Level) ?? string.Empty : string.Empty;
        string text = msg.Text != IntPtr.Zero ? Marshal.PtrToStringUTF8(msg.Text) ?? string.Empty : string.Empty;

        // Auto fallback if hardware decoding fails
        if (prefix.Contains("hwdec", StringComparison.OrdinalIgnoreCase) &&
            (level == "error" || level == "fatal" || text.Contains("failed", StringComparison.OrdinalIgnoreCase)))
        {
            FallbackHardwareDecoding();
        }

        WriteLogFile(prefix, level, text);
        LogMessageReceived?.Invoke(prefix, level, text);
    }

    public void FallbackHardwareDecoding()
    {
        if (!IsReady) return;
        string? current = GetProperty("hwdec");
        if (current == "auto-safe")
        {
            SetProperty("hwdec", "auto-copy");
        }
        else if (current == "auto-copy")
        {
            SetProperty("hwdec", "no");
        }
    }

    private static void WriteLogFile(string prefix, string level, string text)
    {
        try
        {
            string today = DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            string line = $"[{DateTime.UtcNow:yyyy-MM-dd HH:mm:ss.fff}] [{level}] [{prefix}] {text.TrimEnd()}";

            lock (_logLock)
            {
                if (_logWriter == null || _logWriterDate != today)
                {
                    _logWriter?.Dispose();
                    string logDir = Services.AppPaths.LogsDirectory;

                    if (!Directory.Exists(logDir))
                    {
                        Directory.CreateDirectory(logDir);
                    }

                    string logFile = Path.Combine(logDir, $"mpv_{today}.log");
                    _logWriter = new StreamWriter(logFile, append: true, Encoding.UTF8) { AutoFlush = true };
                    _logWriterDate = today;
                }

                _logWriter.WriteLine(line);
            }
        }
        catch
        {
            // Silently ignore logging write errors
        }
    }

    private static void CleanOldLogs()
    {
        try
        {
            string logDir = Services.AppPaths.LogsDirectory;

            if (!Directory.Exists(logDir)) return;

            var cutoff = DateTime.UtcNow.AddDays(-7);
            foreach (var file in Directory.EnumerateFiles(logDir, "mpv_*.log"))
            {
                var info = new FileInfo(file);
                if (info.LastWriteTimeUtc < cutoff)
                {
                    try { info.Delete(); } catch { }
                }
            }
        }
        catch
        {
            // Ignore cleanup failure
        }
    }

    // ── Core API ───────────────────────────────────────────────────────

    public void SetWid(IntPtr hwnd)
    {
        if (!IsReady) return;
        SetOptionString("wid", hwnd.ToInt64().ToString());
    }

    public void LoadFile(string path)
    {
        if (!IsReady) return;
        Command("loadfile", path);
    }

    public void Seek(double seconds)
    {
        if (!IsReady) return;
        Command("seek", seconds.ToString("F3", CultureInfo.InvariantCulture), "absolute");
    }

    public void SeekRelative(double seconds)
    {
        if (!IsReady) return;
        Command("seek", seconds.ToString("F3", CultureInfo.InvariantCulture), "relative");
    }

    public void CyclePause()
    {
        if (!IsReady) return;
        Command("cycle", "pause");
    }

    public void Play()
    {
        if (!IsReady) return;
        SetProperty("pause", "no");
    }

    public void Pause()
    {
        if (!IsReady) return;
        SetProperty("pause", "yes");
    }

    public void Stop()
    {
        if (!IsReady) return;
        Command("stop");
    }

    public void CycleSubtitles()
    {
        if (!IsReady) return;
        Command("cycle", "sub");
    }

    public void CycleAudio()
    {
        if (!IsReady) return;
        Command("cycle", "audio");
    }

    public void CycleMute()
    {
        if (!IsReady) return;
        Command("cycle", "mute");
    }

    public void FrameStep()
    {
        if (!IsReady) return;
        Command("frame-step");
    }

    public void FrameBackStep()
    {
        if (!IsReady) return;
        Command("frame-back-step");
    }

    public int TakeScreenshot(string filePath, string flag = "video")
    {
        if (!IsReady) return -1;
        return Command("screenshot-to-file", filePath, flag);
    }

    public void ShowOsd(string text, int durationMs = 1500)
    {
        if (!IsReady || string.IsNullOrWhiteSpace(text)) return;
        Command("show-text", text, durationMs.ToString());
    }

    public List<MpvChapter> GetChapters()
    {
        var list = new List<MpvChapter>();
        if (!IsReady) return list;

        string? countStr = GetProperty("chapter-list/count");
        if (!int.TryParse(countStr, out int count) || count <= 0)
            return list;

        for (int i = 0; i < count; i++)
        {
            string? title = GetProperty($"chapter-list/{i}/title");
            string? timeStr = GetProperty($"chapter-list/{i}/time");
            double.TryParse(timeStr, NumberStyles.Float, CultureInfo.InvariantCulture, out double timeSec);

            list.Add(new MpvChapter
            {
                Index = i,
                Title = string.IsNullOrWhiteSpace(title) ? $"Chapter {i + 1}" : title,
                TimeSeconds = timeSec
            });
        }
        return list;
    }

    public void NextChapter()
    {
        if (!IsReady) return;
        Command("add", "chapter", "1");
    }

    public void PreviousChapter()
    {
        if (!IsReady) return;
        Command("add", "chapter", "-1");
    }

    public int Command(params string[] args)
    {
        if (!IsReady) return -1;
        return ExecuteCommand(_handle, args);
    }

    private static int ExecuteCommand(IntPtr handle, params string[] args)
    {
        if (handle == IntPtr.Zero) return -1;
        var ptrs = new IntPtr[args.Length + 1];
        for (int i = 0; i < args.Length; i++)
            ptrs[i] = Marshal.StringToCoTaskMemUTF8(args[i]);
        ptrs[args.Length] = IntPtr.Zero;

        try
        {
            return mpv_command(handle, ptrs);
        }
        finally
        {
            foreach (var p in ptrs)
                if (p != IntPtr.Zero) Marshal.FreeCoTaskMem(p);
        }
    }

    /// <summary>
    /// Extracts a single JPEG frame using an isolated headless libmpv instance (--vo=image).
    /// Used as a zero-dependency fallback when ffmpeg.exe is not available.
    /// </summary>
    public static bool TryExtractThumbnailFrame(string filePath, double timeSeconds, string destJpegPath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath) || ct.IsCancellationRequested)
            return false;

        string dllPath = Path.Combine(AppContext.BaseDirectory, DllName);
        if (!File.Exists(dllPath)) return false;

        string tempDir = Path.Combine(Path.GetTempPath(), "SSPlayer_Frame_" + Guid.NewGuid().ToString("N"));
        IntPtr ctx = IntPtr.Zero;

        try
        {
            Directory.CreateDirectory(tempDir);
            ctx = mpv_create();
            if (ctx == IntPtr.Zero) return false;

            mpv_set_option_string(ctx, "vo", "image");
            mpv_set_option_string(ctx, "vo-image-format", "jpg");
            mpv_set_option_string(ctx, "vo-image-jpeg-quality", "75");
            mpv_set_option_string(ctx, "vo-image-outdir", tempDir);
            mpv_set_option_string(ctx, "ao", "null");
            mpv_set_option_string(ctx, "vid", "1");
            mpv_set_option_string(ctx, "aid", "no");
            mpv_set_option_string(ctx, "sid", "no");
            mpv_set_option_string(ctx, "hwdec", "no");
            mpv_set_option_string(ctx, "ytdl", "no");
            mpv_set_option_string(ctx, "frames", "1");
            mpv_set_option_string(ctx, "hr-seek", "no");
            mpv_set_option_string(ctx, "start", Math.Max(0, timeSeconds).ToString("0.00", CultureInfo.InvariantCulture));
            mpv_set_option_string(ctx, "vf", "scale=240:-1");

            if (mpv_initialize(ctx) < 0) return false;
            if (ExecuteCommand(ctx, "loadfile", filePath, "replace") < 0) return false;

            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 2500 && !ct.IsCancellationRequested)
            {
                IntPtr evPtr = mpv_wait_event(ctx, 0.25);
                if (evPtr == IntPtr.Zero) continue;
                var ev = Marshal.PtrToStructure<MpvEvent>(evPtr);
                if (ev.EventId == MPV_EVENT_END_FILE || ev.EventId == MPV_EVENT_SHUTDOWN)
                    break;

                if (Directory.EnumerateFiles(tempDir, "*.jpg").Any())
                    break;
            }

            string? generated = Directory.EnumerateFiles(tempDir, "*.jpg").FirstOrDefault();
            if (!string.IsNullOrEmpty(generated) && File.Exists(generated) && new FileInfo(generated).Length > 0)
            {
                string? destDir = Path.GetDirectoryName(destJpegPath);
                if (!string.IsNullOrEmpty(destDir) && !Directory.Exists(destDir))
                    Directory.CreateDirectory(destDir);
                File.Move(generated, destJpegPath, overwrite: true);
                return true;
            }
        }
        catch
        {
            return false;
        }
        finally
        {
            if (ctx != IntPtr.Zero)
            {
                try { mpv_terminate_destroy(ctx); } catch { }
            }
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); } catch { }
        }

        return false;
    }

    public int SetProperty(string name, string value)
    {
        if (!IsReady) return -1;
        return mpv_set_property_string(_handle, name, value);
    }

    public string? GetProperty(string name)
    {
        if (!IsReady) return null;
        IntPtr ptr = mpv_get_property_string(_handle, name);
        if (ptr == IntPtr.Zero) return null;
        try
        {
            return Marshal.PtrToStringUTF8(ptr);
        }
        finally
        {
            mpv_free(ptr);
        }
    }

    public double GetCacheSpeed()
    {
        string? prop = GetProperty("demuxer-cache-state/raw-input-rate") ?? GetProperty("cache-speed");
        return double.TryParse(prop, NumberStyles.Float, CultureInfo.InvariantCulture, out double val) ? val : 0;
    }

    public double GetVideoBitrateKbps()
    {
        string? prop = GetProperty("video-bitrate");
        return double.TryParse(prop, NumberStyles.Float, CultureInfo.InvariantCulture, out double val) ? val / 1000.0 : 0;
    }

    public double GetAudioBitrateKbps()
    {
        string? prop = GetProperty("audio-bitrate");
        return double.TryParse(prop, NumberStyles.Float, CultureInfo.InvariantCulture, out double val) ? val / 1000.0 : 0;
    }

    public double GetEstimatedFps()
    {
        string? prop = GetProperty("estimated-vf-fps") ?? GetProperty("container-fps");
        return double.TryParse(prop, NumberStyles.Float, CultureInfo.InvariantCulture, out double val) ? val : 24.0;
    }

    public string? GetActiveSubtitleText()
    {
        return GetProperty("sub-text");
    }

    public void SetStreamRecord(string? destFilePath)
    {
        if (!IsReady) return;
        SetProperty("cache-on-disk", string.IsNullOrWhiteSpace(destFilePath) ? "no" : "yes");
        SetProperty("stream-record", destFilePath ?? string.Empty);
    }

    public void LoadLuaScript(string scriptPath)
    {
        if (!IsReady || string.IsNullOrWhiteSpace(scriptPath) || !File.Exists(scriptPath)) return;
        Command("load-script", scriptPath);
    }

    public void SetLogLevel(string minLevel)
    {
        if (!IsReady) return;
        mpv_request_log_messages(_handle, string.IsNullOrWhiteSpace(minLevel) ? "warn" : minLevel);
    }

    private int SetOptionString(string name, string value)
    {
        if (_handle == IntPtr.Zero) return -1;
        return mpv_set_option_string(_handle, name, value);
    }

    // ── Clean Shutdown ─────────────────────────────────────────────────

    private static void KillOrphanYtdlpProcesses()
    {
        try
        {
            foreach (var proc in Process.GetProcessesByName("yt-dlp"))
            {
                try
                {
                    string? mainModule = proc.MainModule?.FileName;
                    if (!string.IsNullOrEmpty(mainModule) &&
                        (mainModule.StartsWith(AppContext.BaseDirectory, StringComparison.OrdinalIgnoreCase) ||
                         mainModule.Contains("SS Player", StringComparison.OrdinalIgnoreCase)))
                    {
                        proc.Kill();
                    }
                }
                catch
                {
                    // Ignore access errors
                }
            }
        }
        catch
        {
            // Ignore enumeration errors
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _cts.Cancel();

        if (_handle != IntPtr.Zero)
        {
            mpv_wakeup(_handle);
        }

        if (_eventThread != null && _eventThread.IsAlive)
        {
            _eventThread.Join(600);
        }

        if (_handle != IntPtr.Zero)
        {
            mpv_terminate_destroy(_handle);
            _handle = IntPtr.Zero;
        }

        KillOrphanYtdlpProcesses();
        lock (_logLock)
        {
            _logWriter?.Dispose();
            _logWriter = null;
            _logWriterDate = string.Empty;
        }
        _cts.Dispose();
    }
}
