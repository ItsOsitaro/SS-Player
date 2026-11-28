using System.Runtime.InteropServices;
using System.Text;

namespace SSPlayer.Helpers;

/// <summary>
/// Lightweight Win32 monitor for audio output endpoint disconnects/changes and Windows session lock.
/// Polls every 1200 ms using <c>winmm.dll</c> and <c>user32.dll</c> without heavy COM allocations.
/// </summary>
public sealed class AudioEndpointMonitor : IDisposable
{
    private const int PollIntervalMs = 1200;
    private const uint DesktopReadObjects = 0x0001;
    private const int UoiName = 2;
    private const int ErrorAccessDenied = 5;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WAVEOUTCAPSW
    {
        public ushort wMid;
        public ushort wPid;
        public uint vDriverVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szPname;
        public uint dwFormats;
        public ushort wChannels;
        public ushort wReserved1;
        public uint dwSupport;
    }

    [DllImport("winmm.dll")]
    private static extern uint waveOutGetNumDevs();

    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    private static extern uint waveOutGetDevCapsW(UIntPtr uDeviceID, out WAVEOUTCAPSW pwoc, uint cbwoc);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr OpenInputDesktop(
        uint dwFlags,
        [MarshalAs(UnmanagedType.Bool)] bool fInherit,
        uint dwDesiredAccess);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseDesktop(IntPtr hDesktop);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetUserObjectInformationW(
        IntPtr hObj,
        int nIndex,
        [Out] byte[] pvInfo,
        uint nLength,
        out uint lpnLengthNeeded);

    private readonly object _lock = new();
    private readonly byte[] _desktopNameBuffer = new byte[128];
    private System.Threading.Timer? _pollTimer;
    private int _prevCount;
    private string? _prevDefault;
    private bool _wasLocked;
    private bool _isMonitoring;
    private bool _disposed;
    private int _polling;

    /// <summary>
    /// Raised when playback should pause due to an audio output disconnect or Windows session lock.
    /// Payload is <c>"Audio device disconnected"</c> or <c>"Windows session locked"</c>.
    /// </summary>
    public event Action<string>? ShouldPausePlayback;

    public AudioEndpointMonitor(bool startImmediately = true)
    {
        if (startImmediately)
        {
            Start();
        }
    }

    public bool IsMonitoring
    {
        get
        {
            lock (_lock)
            {
                return _isMonitoring;
            }
        }
    }

    /// <summary>
    /// Starts periodic audio endpoint and session lock monitoring if not already running.
    /// </summary>
    public void Start()
    {
        QueryAudioEndpoints(out int initialCount, out string? initialDefault);
        bool initialLocked = IsWorkstationLocked();

        lock (_lock)
        {
            if (_disposed || _isMonitoring)
            {
                return;
            }

            _prevCount = initialCount;
            _prevDefault = initialDefault;
            _wasLocked = initialLocked;
            _isMonitoring = true;
            _pollTimer = new System.Threading.Timer(
                PollCallback,
                null,
                PollIntervalMs,
                PollIntervalMs);
        }
    }

    /// <summary>
    /// Stops periodic monitoring.
    /// </summary>
    public void Stop()
    {
        lock (_lock)
        {
            if (!_isMonitoring)
            {
                return;
            }

            _isMonitoring = false;
            _pollTimer?.Dispose();
            _pollTimer = null;
        }
    }

    /// <summary>
    /// Determines whether an audio output endpoint disconnected based on previous and current
    /// device counts and default device names.
    /// </summary>
    public static bool DidDeviceDisconnect(
        int prevCount,
        int newCount,
        string? prevDefault,
        string? newDefault)
    {
        if (prevCount > 0 && newCount < prevCount)
        {
            return true;
        }

        if (!string.IsNullOrEmpty(prevDefault) && string.IsNullOrEmpty(newDefault))
        {
            return true;
        }

        if (!string.IsNullOrEmpty(prevDefault) &&
            !string.IsNullOrEmpty(newDefault) &&
            !string.Equals(prevDefault, newDefault, StringComparison.Ordinal) &&
            newCount <= prevCount)
        {
            return true;
        }

        return false;
    }

    private void PollCallback(object? _)
    {
        if (Interlocked.CompareExchange(ref _polling, 1, 0) != 0)
        {
            return;
        }

        try
        {
            if (!IsMonitoring)
            {
                return;
            }

            QueryAudioEndpoints(out int newCount, out string? newDefault);
            bool isLocked = IsWorkstationLocked();

            bool deviceDisconnected = false;
            bool sessionLocked = false;

            lock (_lock)
            {
                if (_disposed || !_isMonitoring)
                {
                    return;
                }

                deviceDisconnected = DidDeviceDisconnect(_prevCount, newCount, _prevDefault, newDefault);
                _prevCount = newCount;
                _prevDefault = newDefault;

                sessionLocked = !_wasLocked && isLocked;
                _wasLocked = isLocked;
            }

            Action<string>? handler = ShouldPausePlayback;
            if (handler is not null)
            {
                if (deviceDisconnected)
                {
                    handler("Audio device disconnected");
                }

                if (sessionLocked)
                {
                    handler("Windows session locked");
                }
            }
        }
        finally
        {
            Interlocked.Exchange(ref _polling, 0);
        }
    }

    private static void QueryAudioEndpoints(out int count, out string? defaultDevice)
    {
        count = 0;
        defaultDevice = null;

        try
        {
            uint numDevs = waveOutGetNumDevs();
            count = numDevs > int.MaxValue ? int.MaxValue : (int)numDevs;
            if (count > 0)
            {
                uint result = waveOutGetDevCapsW(
                    UIntPtr.Zero,
                    out WAVEOUTCAPSW caps,
                    (uint)Marshal.SizeOf<WAVEOUTCAPSW>());
                if (result == 0 && !string.IsNullOrWhiteSpace(caps.szPname))
                {
                    defaultDevice = caps.szPname;
                }
            }
        }
        catch (DllNotFoundException)
        {
            count = 0;
            defaultDevice = null;
        }
        catch (EntryPointNotFoundException)
        {
            count = 0;
            defaultDevice = null;
        }
    }

    private bool IsWorkstationLocked()
    {
        IntPtr hDesktop = OpenInputDesktop(0, false, DesktopReadObjects);
        if (hDesktop == IntPtr.Zero)
        {
            return Marshal.GetLastWin32Error() == ErrorAccessDenied;
        }

        try
        {
            if (GetUserObjectInformationW(
                    hDesktop,
                    UoiName,
                    _desktopNameBuffer,
                    (uint)_desktopNameBuffer.Length,
                    out uint bytesNeeded) &&
                bytesNeeded >= 2)
            {
                int byteCount = (int)Math.Min(bytesNeeded, (uint)_desktopNameBuffer.Length);
                string desktopName = Encoding.Unicode
                    .GetString(_desktopNameBuffer, 0, byteCount)
                    .TrimEnd('\0');
                return string.Equals(desktopName, "Winlogon", StringComparison.OrdinalIgnoreCase);
            }

            return false;
        }
        finally
        {
            CloseDesktop(hDesktop);
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _isMonitoring = false;
            _pollTimer?.Dispose();
            _pollTimer = null;
        }
    }
}
