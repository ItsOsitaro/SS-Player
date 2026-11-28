using System.Runtime.InteropServices;

namespace SSPlayer.Helpers;

public enum TaskbarProgressState
{
    NoProgress = 0,
    Indeterminate = 1,
    Normal = 2,
    Error = 4,
    Paused = 8
}

/// <summary>
/// Windows 11 Taskbar progress indicator and thumbnail preview toolbar buttons (Prev / Play-Pause / Next)
/// via COM ITaskbarList3.
/// </summary>
public sealed class TaskbarProgressHelper : IDisposable
{
    private const uint WM_COMMAND = 0x0111;
    private const uint THBN_CLICKED = 0x1800;

    private const uint THB_ICON = 0x00000002;
    private const uint THB_TOOLTIP = 0x00000004;
    private const uint THB_FLAGS = 0x00000008;
    private const uint THBF_ENABLED = 0x00000000;

    private const uint BTN_PREV = 5001;
    private const uint BTN_PLAYPAUSE = 5002;
    private const uint BTN_NEXT = 5003;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct THUMBBUTTON
    {
        public uint dwMask;
        public uint iId;
        public uint iBitmap;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szTip;
        public uint dwFlags;
    }

    [ComImport]
    [Guid("EA1AFB91-9E28-4B86-90E9-9E9F8A5EEFAF")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITaskbarList3
    {
        // ITaskbarList
        [PreserveSig] void HrInit();
        [PreserveSig] void AddTab(IntPtr hwnd);
        [PreserveSig] void DeleteTab(IntPtr hwnd);
        [PreserveSig] void ActivateTab(IntPtr hwnd);
        [PreserveSig] void SetActiveAlt(IntPtr hwnd);

        // ITaskbarList2
        [PreserveSig] void MarkFullscreenWindow(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool fFullscreen);

        // ITaskbarList3
        [PreserveSig] void SetProgressValue(IntPtr hwnd, ulong ullCompleted, ulong ullTotal);
        [PreserveSig] void SetProgressState(IntPtr hwnd, TaskbarProgressState tbpFlags);
        [PreserveSig] int RegisterTab(IntPtr hwndTab, IntPtr hwndMDI);
        [PreserveSig] int UnregisterTab(IntPtr hwndTab);
        [PreserveSig] int SetTabOrder(IntPtr hwndTab, IntPtr hwndInsertBefore);
        [PreserveSig] int SetTabActive(IntPtr hwndTab, IntPtr hwndMDI, uint dwReserved);
        [PreserveSig] int ThumbBarAddButtons(IntPtr hwnd, uint cButtons, [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] THUMBBUTTON[] pButtons);
        [PreserveSig] int ThumbBarUpdateButtons(IntPtr hwnd, uint cButtons, [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] THUMBBUTTON[] pButtons);
    }

    [ComImport]
    [Guid("56FDF344-FD6D-11d0-958A-006097C9A090")]
    [ClassInterface(ClassInterfaceType.None)]
    private class TaskbarListCom { }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessageW(string lpString);

    [DllImport("user32.dll")]
    private static extern IntPtr CreateIcon(IntPtr hInstance, int nWidth, int nHeight, byte cPlanes, byte cBitsPixel, byte[] lpbANDbits, byte[] lpbXORbits);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private readonly IntPtr _hwnd;
    private readonly ITaskbarList3? _taskbar;
    private readonly Win32Interop.SubclassProc _subclassProc;
    private readonly uint _taskbarButtonCreatedMsg;
    private bool _thumbButtonsAdded;
    private bool _disposed;

    public event Action? PrevClicked;
    public event Action? PlayPauseClicked;
    public event Action? NextClicked;

    public TaskbarProgressHelper(IntPtr mainHwnd)
    {
        _hwnd = mainHwnd;
        _subclassProc = TaskbarSubclassHandler;
        _taskbarButtonCreatedMsg = RegisterWindowMessageW("TaskbarButtonCreated");

        try
        {
            _taskbar = (ITaskbarList3)new TaskbarListCom();
            _taskbar.HrInit();
        }
        catch
        {
            _taskbar = null;
        }

        if (_hwnd != IntPtr.Zero && _taskbar != null)
        {
            Win32Interop.SetWindowSubclass(_hwnd, _subclassProc, (UIntPtr)201, IntPtr.Zero);
            EnsureThumbButtons();
        }
    }

    public void UpdateProgress(double position, double duration, bool isPaused)
    {
        if (_taskbar == null || _hwnd == IntPtr.Zero || _disposed) return;

        try
        {
            if (duration <= 0)
            {
                _taskbar.SetProgressState(_hwnd, TaskbarProgressState.NoProgress);
                return;
            }

            ulong total = (ulong)Math.Max(1, Math.Round(duration * 1000.0));
            ulong completed = (ulong)Math.Clamp(Math.Round(position * 1000.0), 0, total);
            _taskbar.SetProgressState(_hwnd, isPaused ? TaskbarProgressState.Paused : TaskbarProgressState.Normal);
            _taskbar.SetProgressValue(_hwnd, completed, total);
        }
        catch
        {
            // Ignore transient shell COM errors
        }
    }

    public void ClearProgress()
    {
        if (_taskbar == null || _hwnd == IntPtr.Zero || _disposed) return;
        try
        {
            _taskbar.SetProgressState(_hwnd, TaskbarProgressState.NoProgress);
        }
        catch
        {
            // Ignore shell COM errors
        }
    }

    private void EnsureThumbButtons()
    {
        if (_thumbButtonsAdded || _taskbar == null || _hwnd == IntPtr.Zero || _disposed) return;

        IntPtr hPrev = CreateSimpleGlyphIcon(0);
        IntPtr hPlay = CreateSimpleGlyphIcon(1);
        IntPtr hNext = CreateSimpleGlyphIcon(2);

        try
        {
            var buttons = new THUMBBUTTON[]
            {
                new() { dwMask = THB_ICON | THB_TOOLTIP | THB_FLAGS, iId = BTN_PREV, hIcon = hPrev, szTip = "Previous Track", dwFlags = THBF_ENABLED },
                new() { dwMask = THB_ICON | THB_TOOLTIP | THB_FLAGS, iId = BTN_PLAYPAUSE, hIcon = hPlay, szTip = "Play / Pause", dwFlags = THBF_ENABLED },
                new() { dwMask = THB_ICON | THB_TOOLTIP | THB_FLAGS, iId = BTN_NEXT, hIcon = hNext, szTip = "Next Track", dwFlags = THBF_ENABLED }
            };

            if (_taskbar.ThumbBarAddButtons(_hwnd, (uint)buttons.Length, buttons) == 0)
            {
                _thumbButtonsAdded = true;
            }
        }
        catch
        {
            // Ignore shell timing errors until TaskbarButtonCreated fires
        }
        finally
        {
            if (hPrev != IntPtr.Zero) DestroyIcon(hPrev);
            if (hPlay != IntPtr.Zero) DestroyIcon(hPlay);
            if (hNext != IntPtr.Zero) DestroyIcon(hNext);
        }
    }

    private IntPtr TaskbarSubclassHandler(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam, UIntPtr uIdSubclass, IntPtr dwRefData)
    {
        if (uMsg == _taskbarButtonCreatedMsg && _taskbarButtonCreatedMsg != 0)
        {
            _thumbButtonsAdded = false;
            EnsureThumbButtons();
        }
        else if (uMsg == WM_COMMAND)
        {
            uint hi = (uint)((wParam.ToInt64() >> 16) & 0xFFFF);
            uint lo = (uint)(wParam.ToInt64() & 0xFFFF);
            if (hi == THBN_CLICKED)
            {
                switch (lo)
                {
                    case BTN_PREV:
                        PrevClicked?.Invoke();
                        return IntPtr.Zero;
                    case BTN_PLAYPAUSE:
                        PlayPauseClicked?.Invoke();
                        return IntPtr.Zero;
                    case BTN_NEXT:
                        NextClicked?.Invoke();
                        return IntPtr.Zero;
                }
            }
        }

        return Win32Interop.DefSubclassProc(hWnd, uMsg, wParam, lParam);
    }

    private static IntPtr CreateSimpleGlyphIcon(int kind)
    {
        // 16x16 1bpp monochrome mask: AND=0xFF transparent, XOR=white pixel
        byte[] andBits = new byte[32];
        Array.Fill(andBits, (byte)0xFF);
        byte[] xorBits = new byte[32];

        void Plot(int x, int y)
        {
            if (x is < 0 or >= 16 || y is < 0 or >= 16) return;
            int idx = y * 2 + (x / 8);
            byte bit = (byte)(0x80 >> (x % 8));
            andBits[idx] &= (byte)~bit;
            xorBits[idx] |= bit;
        }

        if (kind == 1) // Play triangle
        {
            for (int y = 3; y <= 12; y++)
            {
                int span = 5 - Math.Abs(y - 7);
                for (int x = 5; x <= 5 + span * 2 / 2; x++)
                    Plot(x, y);
            }
        }
        else if (kind == 0) // Prev |<
        {
            for (int y = 4; y <= 11; y++)
            {
                Plot(3, y); Plot(4, y);
                int span = 4 - Math.Abs(y - 7);
                for (int x = 11 - span; x <= 11; x++)
                    Plot(x, y);
            }
        }
        else // Next >|
        {
            for (int y = 4; y <= 11; y++)
            {
                int span = 4 - Math.Abs(y - 7);
                for (int x = 4; x <= 4 + span; x++)
                    Plot(x, y);
                Plot(11, y); Plot(12, y);
            }
        }

        return CreateIcon(IntPtr.Zero, 16, 16, 1, 1, andBits, xorBits);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ClearProgress();
        if (_hwnd != IntPtr.Zero && _taskbar != null)
        {
            Win32Interop.RemoveWindowSubclass(_hwnd, _subclassProc, (UIntPtr)201);
        }
    }
}
