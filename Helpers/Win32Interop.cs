using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Windowing;

namespace SSPlayer.Helpers;

/// <summary>
/// Win32 interop helpers for creating/positioning the native child HWND
/// that hosts libmpv video output — keeping it out of the XAML airspace,
/// and subclassing it for native mouse and context menu events.
/// </summary>
public static class Win32Interop
{
    // ── Window class & creation ────────────────────────────────────────

    private const string ChildClassName = "SSPlayerVideoHost";
    private static bool _classRegistered = false;
    private static readonly object _classLock = new();

    // Window styles
    private const uint WS_CHILD    = 0x40000000;
    private const uint WS_VISIBLE  = 0x10000000;
    private const uint WS_CLIPSIBLINGS = 0x04000000;
    private const uint WS_CLIPCHILDREN = 0x02000000;

    // ShowWindow flags
    public const int SW_HIDE = 0;
    public const int SW_MAXIMIZE = 3;
    public const int SW_SHOW = 5;
    public const int SW_RESTORE = 9;

    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern int ShowCursor(bool bShow);

    public const int IDC_ARROW = 32512;
    public const int IDC_SIZEWE = 32644;

    [DllImport("user32.dll")]
    public static extern IntPtr LoadCursor(IntPtr hInstance, int lpCursorName);

    [DllImport("user32.dll")]
    public static extern IntPtr SetCursor(IntPtr hCursor);

    public const uint MONITOR_DEFAULTTONEAREST = 2;

    [StructLayout(LayoutKind.Sequential)]
    public struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")]
    public static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    // SetWindowPos flags
    public const uint SWP_NOSIZE       = 0x0001;
    public const uint SWP_NOMOVE       = 0x0002;
    public const uint SWP_NOZORDER     = 0x0004;
    public const uint SWP_NOACTIVATE   = 0x0010;
    public const uint SWP_SHOWWINDOW   = 0x0040;

    // Window Long offsets
    public const int GWLP_HWNDPARENT   = -8;
    public const int GWL_STYLE         = -16;
    public const int GWL_EXSTYLE       = -20;
    public const uint WS_POPUP         = 0x80000000;
    public const uint WS_EX_TOPMOST    = 0x00000008;
    public const uint WS_EX_TOOLWINDOW = 0x00000080;

    // Mouse & Drop Messages
    public const uint WM_MOUSEMOVE     = 0x0200;
    public const uint WM_LBUTTONDOWN   = 0x0201;
    public const uint WM_LBUTTONUP     = 0x0202;
    public const uint WM_LBUTTONDBLCLK = 0x0203;
    public const uint WM_RBUTTONUP     = 0x0205;
    public const uint WM_MOUSEWHEEL    = 0x020A;
    public const uint WM_MOUSEHWHEEL   = 0x020E;
    public const uint WM_DROPFILES     = 0x0233;

    public delegate void VideoMouseCallback(uint msg, int x, int y, int wheelDelta);
    public delegate void VideoDropCallback(string[] filePaths);

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr CreateWindowEx(
        uint dwExStyle,
        string lpClassName,
        string? lpWindowName,
        uint dwStyle,
        int x, int y, int nWidth, int nHeight,
        IntPtr hWndParent,
        IntPtr hMenu,
        IntPtr hInstance,
        IntPtr lpParam);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool SetWindowPos(
        IntPtr hWnd,
        IntPtr hWndInsertAfter,
        int x, int y, int cx, int cy,
        uint uFlags);

    [DllImport("user32.dll")]
    public static extern bool BringWindowToTop(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern ushort RegisterClassEx(ref WNDCLASSEX lpwcx);

    [DllImport("user32.dll")]
    public static extern bool ClientToScreen(IntPtr hWnd, ref POINT lpPoint);

    [DllImport("user32.dll")]
    public static extern bool ScreenToClient(IntPtr hWnd, ref POINT lpPoint);

    [DllImport("powrprof.dll", SetLastError = true)]
    public static extern bool SetSuspendState(bool hibernate, bool forceCritical, bool disableWakeEvent);

    [DllImport("shell32.dll")]
    public static extern void DragAcceptFiles(IntPtr hWnd, bool fAccept);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint DragQueryFile(IntPtr hDrop, uint iFile, System.Text.StringBuilder? lpszFile, int cch);

    [DllImport("shell32.dll")]
    private static extern void DragFinish(IntPtr hDrop);

    [DllImport("user32.dll")]
    public static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);
    public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    public delegate IntPtr SubclassProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam, UIntPtr uIdSubclass, IntPtr dwRefData);

    [DllImport("comctl32.dll", SetLastError = true)]
    public static extern bool SetWindowSubclass(IntPtr hWnd, SubclassProc pfnSubclass, UIntPtr uIdSubclass, IntPtr dwRefData);

    [DllImport("comctl32.dll", SetLastError = true)]
    public static extern bool RemoveWindowSubclass(IntPtr hWnd, SubclassProc pfnSubclass, UIntPtr uIdSubclass);

    [DllImport("comctl32.dll")]
    public static extern IntPtr DefSubclassProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr")]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLong")]
    private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

    public static IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong)
    {
        return IntPtr.Size == 8
            ? SetWindowLongPtr64(hWnd, nIndex, dwNewLong)
            : new IntPtr(SetWindowLong32(hWnd, nIndex, dwNewLong.ToInt32()));
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetWindowLong")]
    private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

    public static IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex)
    {
        return IntPtr.Size == 8
            ? GetWindowLongPtr64(hWnd, nIndex)
            : new IntPtr(GetWindowLong32(hWnd, nIndex));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WNDCLASSEX
    {
        public uint    cbSize;
        public uint    style;
        public IntPtr  lpfnWndProc;
        public int     cbClsExtra;
        public int     cbWndExtra;
        public IntPtr  hInstance;
        public IntPtr  hIcon;
        public IntPtr  hCursor;
        public IntPtr  hbrBackground;
        public string? lpszMenuName;
        public string  lpszClassName;
        public IntPtr  hIconSm;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    private delegate IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    // Keep delegates alive to avoid GC collection
    private static readonly WndProc _wndProcDelegate = DefWindowProc;
    private static VideoMouseCallback? _mouseCallback;
    private static VideoDropCallback? _dropCallback;
    private static readonly SubclassProc _videoSubclassProc = VideoSubclassHandler;

    // ── Public API ─────────────────────────────────────────────────────

    /// <summary>
    /// Create a black Win32 child window inside <paramref name="parentHwnd"/>.
    /// </summary>
    public static IntPtr CreateChildWindow(IntPtr parentHwnd)
    {
        return CreateChildWindow(parentHwnd, 0, 0, 1, 1);
    }

    /// <summary>
    /// Create a black Win32 child window inside <paramref name="parentHwnd"/> with initial position and size.
    /// </summary>
    public static IntPtr CreateChildWindow(IntPtr parentHwnd, int x, int y, int w, int h)
    {
        EnsureClassRegistered();

        uint style = WS_CHILD | WS_VISIBLE | WS_CLIPSIBLINGS | WS_CLIPCHILDREN;

        IntPtr hwnd = CreateWindowEx(
            dwExStyle:   0,
            lpClassName: ChildClassName,
            lpWindowName: null,
            dwStyle:     style,
            x: x, y: y, nWidth: w, nHeight: h,
            hWndParent:  parentHwnd,
            hMenu:       IntPtr.Zero,
            hInstance:   GetModuleHandle(null),
            lpParam:     IntPtr.Zero);

        return hwnd;
    }

    public static readonly IntPtr HWND_TOP = IntPtr.Zero;

    [DllImport("user32.dll")]
    public static extern bool UpdateWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern bool IsWindowVisible(IntPtr hWnd);

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    /// <summary>
    /// Move and resize the child HWND to match the XAML VideoViewport area,
    /// explicitly bringing it to HWND_TOP above DesktopWindowXamlSource.
    /// </summary>
    public static void SetChildWindowPos(IntPtr childHwnd, int x, int y, int w, int h)
    {
        if (childHwnd == IntPtr.Zero || w <= 0 || h <= 0) return;
        SetWindowPos(childHwnd, HWND_TOP, x, y, w, h,
                     SWP_NOACTIVATE | SWP_SHOWWINDOW);
        BringWindowToTop(childHwnd);
        UpdateWindow(childHwnd);
    }

    /// <summary>
    /// Move and resize the child HWND (legacy overload).
    /// </summary>
    public static void SetChildWindowPos(IntPtr childHwnd, IntPtr parentHwnd, int x, int y, int w, int h)
    {
        SetChildWindowPos(childHwnd, x, y, w, h);
    }

    /// <summary>
    /// Show or hide the native child window.
    /// </summary>
    public static void ShowChildWindow(IntPtr childHwnd, bool show)
    {
        if (childHwnd != IntPtr.Zero)
        {
            ShowWindow(childHwnd, show ? SW_SHOW : SW_HIDE);
        }
    }

    private const uint IMAGE_ICON = 1;
    private const uint LR_LOADFROMFILE = 0x0010;
    private const uint WM_SETICON = 0x0080;
    private static readonly IntPtr ICON_SMALL = IntPtr.Zero;
    private static readonly IntPtr ICON_BIG = new IntPtr(1);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadImageW(IntPtr hInst, string name, uint type, int cx, int cy, uint fuLoad);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr SendMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

    /// <summary>
    /// Explicitly assigns crisp 256×256 (ICON_BIG) and 32×32 (ICON_SMALL) icons
    /// via WM_SETICON so the Windows taskbar, hover preview, and Alt+Tab never
    /// upscale a low-res 16×16 fallback icon.
    /// </summary>
    public static void ApplyWindowIcons(IntPtr hwnd, string icoPath)
    {
        if (hwnd == IntPtr.Zero || string.IsNullOrWhiteSpace(icoPath) || !System.IO.File.Exists(icoPath))
            return;

        IntPtr bigIcon = LoadImageW(IntPtr.Zero, icoPath, IMAGE_ICON, 256, 256, LR_LOADFROMFILE);
        if (bigIcon != IntPtr.Zero)
            SendMessage(hwnd, WM_SETICON, ICON_BIG, bigIcon);

        IntPtr smallIcon = LoadImageW(IntPtr.Zero, icoPath, IMAGE_ICON, 32, 32, LR_LOADFROMFILE);
        if (smallIcon != IntPtr.Zero)
            SendMessage(hwnd, WM_SETICON, ICON_SMALL, smallIcon);
    }

    /// <summary>Convert a raw HWND to a WinUI WindowId for AppWindow API access.</summary>
    public static WindowId GetWindowIdFromWindow(IntPtr hwnd)
    {
        return Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hwnd);
    }

    /// <summary>
    /// Subclasses the video host HWND and any child renderer windows to forward mouse and drag-drop events.
    /// </summary>
    public static void AttachVideoMouseHook(IntPtr videoHwnd, VideoMouseCallback callback, VideoDropCallback? dropCallback = null)
    {
        if (videoHwnd == IntPtr.Zero) return;
        _mouseCallback = callback;
        if (dropCallback != null)
            _dropCallback = dropCallback;

        // Subclass video host HWND and enable file drops
        SetWindowSubclass(videoHwnd, _videoSubclassProc, (UIntPtr)101, IntPtr.Zero);
        DragAcceptFiles(videoHwnd, true);

        // Also subclass any child windows libmpv creates
        EnumChildWindows(videoHwnd, (childHwnd, lParam) =>
        {
            SetWindowSubclass(childHwnd, _videoSubclassProc, (UIntPtr)102, IntPtr.Zero);
            DragAcceptFiles(childHwnd, true);
            return true;
        }, IntPtr.Zero);
    }

    /// <summary>
    /// Removes mouse/drop subclasses from the video host HWND and clears callbacks.
    /// </summary>
    public static void DetachVideoMouseHook(IntPtr videoHwnd)
    {
        if (videoHwnd != IntPtr.Zero)
        {
            EnumChildWindows(videoHwnd, (childHwnd, lParam) =>
            {
                RemoveWindowSubclass(childHwnd, _videoSubclassProc, (UIntPtr)102);
                DragAcceptFiles(childHwnd, false);
                return true;
            }, IntPtr.Zero);

            RemoveWindowSubclass(videoHwnd, _videoSubclassProc, (UIntPtr)101);
            DragAcceptFiles(videoHwnd, false);
        }

        _mouseCallback = null;
        _dropCallback = null;
    }

    private static IntPtr VideoSubclassHandler(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam, UIntPtr uIdSubclass, IntPtr dwRefData)
    {
        if (uMsg == WM_DROPFILES && _dropCallback != null)
        {
            IntPtr hDrop = wParam;
            uint count = DragQueryFile(hDrop, 0xFFFFFFFF, null, 0);
            var files = new List<string>((int)count);
            for (uint i = 0; i < count; i++)
            {
                int len = (int)DragQueryFile(hDrop, i, null, 0);
                if (len > 0)
                {
                    var sb = new System.Text.StringBuilder(len + 1);
                    DragQueryFile(hDrop, i, sb, sb.Capacity);
                    files.Add(sb.ToString());
                }
            }
            DragFinish(hDrop);
            if (files.Count > 0)
            {
                _dropCallback(files.ToArray());
            }
            return IntPtr.Zero;
        }

        if (_mouseCallback != null)
        {
            if (uMsg == WM_MOUSEMOVE || uMsg == WM_LBUTTONDOWN || uMsg == WM_LBUTTONUP ||
                uMsg == WM_LBUTTONDBLCLK || uMsg == WM_RBUTTONUP || uMsg == WM_MOUSEWHEEL || uMsg == WM_MOUSEHWHEEL)
            {
                int x = (short)(lParam.ToInt64() & 0xffff);
                int y = (short)((lParam.ToInt64() >> 16) & 0xffff);

                int wheelDelta = 0;
                if (uMsg == WM_MOUSEWHEEL || uMsg == WM_MOUSEHWHEEL)
                {
                    wheelDelta = (short)((wParam.ToInt64() >> 16) & 0xffff);
                }

                if (uMsg == WM_RBUTTONUP)
                {
                    var pt = new POINT { X = x, Y = y };
                    ClientToScreen(hWnd, ref pt);
                    x = pt.X;
                    y = pt.Y;
                }

                _mouseCallback(uMsg, x, y, wheelDelta);
            }
        }

        return DefSubclassProc(hWnd, uMsg, wParam, lParam);
    }

    // ── Private helpers ────────────────────────────────────────────────

    private static void EnsureClassRegistered()
    {
        lock (_classLock)
        {
            if (_classRegistered) return;

            var wc = new WNDCLASSEX
            {
                cbSize        = (uint)Marshal.SizeOf<WNDCLASSEX>(),
                style         = 0x0008, // CS_DBLCLKS (enable native double-click messages)
                lpfnWndProc   = Marshal.GetFunctionPointerForDelegate(_wndProcDelegate),
                cbClsExtra    = 0,
                cbWndExtra    = 0,
                hInstance     = GetModuleHandle(null),
                hIcon         = IntPtr.Zero,
                hCursor       = LoadCursor(IntPtr.Zero, IDC_ARROW),
                hbrBackground = IntPtr.Zero,
                lpszMenuName  = null,
                lpszClassName = ChildClassName,
                hIconSm       = IntPtr.Zero
            };

            ushort atom = RegisterClassEx(ref wc);
            if (atom == 0)
            {
                int err = Marshal.GetLastWin32Error();
                // ERROR_CLASS_ALREADY_EXISTS (1410) is harmless
                if (err != 1410)
                    throw new InvalidOperationException(
                        $"RegisterClassEx failed with error {err}");
            }

            _classRegistered = true;
        }
    }
}
