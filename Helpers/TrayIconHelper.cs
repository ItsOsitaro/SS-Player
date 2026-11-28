using System.IO;
using System.Runtime.InteropServices;

namespace SSPlayer.Helpers;

/// <summary>
/// Native Win32 System Tray (notification area) icon with right-click context menu.
/// </summary>
public sealed class TrayIconHelper : IDisposable
{
    private const uint WM_USER = 0x0400;
    private const uint WM_TRAYICON = WM_USER + 42;
    private const uint WM_LBUTTONDBLCLK = 0x0203;
    private const uint WM_RBUTTONUP = 0x0205;

    private const uint NIM_ADD = 0x00000000;
    private const uint NIM_MODIFY = 0x00000001;
    private const uint NIM_DELETE = 0x00000002;
    private const uint NIF_MESSAGE = 0x00000001;
    private const uint NIF_ICON = 0x00000002;
    private const uint NIF_TIP = 0x00000004;

    private const uint IMAGE_ICON = 1;
    private const uint LR_LOADFROMFILE = 0x00000010;
    private const uint MF_STRING = 0x00000000;
    private const uint MF_SEPARATOR = 0x00000800;
    private const uint TPM_RETURNCMD = 0x0100;
    private const uint TPM_RIGHTBUTTON = 0x0002;

    private const uint ID_SHOW = 1001;
    private const uint ID_PLAYPAUSE = 1002;
    private const uint ID_NEXT = 1003;
    private const uint ID_QUIT = 1004;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATA
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIconW(uint dwMessage, ref NOTIFYICONDATA lpData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadImageW(IntPtr hInst, string lpszName, uint uType, int cxDesired, int cyDesired, uint fuLoad);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll")]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool AppendMenuW(IntPtr hMenu, uint uFlags, UIntPtr uIDNewItem, string? lpNewItem);

    [DllImport("user32.dll")]
    private static extern uint TrackPopupMenuEx(IntPtr hMenu, uint fuFlags, int x, int y, IntPtr hwnd, IntPtr lptpm);

    [DllImport("user32.dll")]
    private static extern bool DestroyMenu(IntPtr hMenu);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out Win32Interop.POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    private readonly IntPtr _hwnd;
    private readonly Win32Interop.SubclassProc _subclassProc;
    private IntPtr _iconHandle = IntPtr.Zero;
    private bool _isAdded;
    private bool _disposed;

    public bool IsShown => _isAdded;

    public event Action? ShowRequested;
    public event Action? PlayPauseRequested;
    public event Action? NextRequested;
    public event Action? QuitRequested;

    public TrayIconHelper(IntPtr mainHwnd)
    {
        _hwnd = mainHwnd;
        _subclassProc = TraySubclassHandler;
        if (_hwnd != IntPtr.Zero)
        {
            Win32Interop.SetWindowSubclass(_hwnd, _subclassProc, (UIntPtr)202, IntPtr.Zero);
        }
    }

    public void SetVisible(bool visible, string tooltip = "SS Player")
    {
        if (_disposed || _hwnd == IntPtr.Zero) return;

        if (visible)
        {
            if (_iconHandle == IntPtr.Zero)
            {
                string icoPath = Path.Combine(AppContext.BaseDirectory, "assets", "icon.ico");
                if (File.Exists(icoPath))
                {
                    _iconHandle = LoadImageW(IntPtr.Zero, icoPath, IMAGE_ICON, 16, 16, LR_LOADFROMFILE);
                }
            }

            var nid = new NOTIFYICONDATA
            {
                cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATA>(),
                hWnd = _hwnd,
                uID = 1,
                uFlags = NIF_MESSAGE | NIF_TIP | (_iconHandle != IntPtr.Zero ? NIF_ICON : 0),
                uCallbackMessage = WM_TRAYICON,
                hIcon = _iconHandle,
                szTip = tooltip.Length > 127 ? tooltip[..127] : tooltip
            };

            if (!_isAdded)
            {
                _isAdded = Shell_NotifyIconW(NIM_ADD, ref nid);
            }
            else
            {
                Shell_NotifyIconW(NIM_MODIFY, ref nid);
            }
        }
        else if (_isAdded)
        {
            var nid = new NOTIFYICONDATA
            {
                cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATA>(),
                hWnd = _hwnd,
                uID = 1
            };
            Shell_NotifyIconW(NIM_DELETE, ref nid);
            _isAdded = false;
        }
    }

    private IntPtr TraySubclassHandler(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam, UIntPtr uIdSubclass, IntPtr dwRefData)
    {
        if (uMsg == WM_TRAYICON)
        {
            uint mouseMsg = (uint)(lParam.ToInt64() & 0xFFFF);
            if (mouseMsg == WM_LBUTTONDBLCLK)
            {
                ShowRequested?.Invoke();
                return IntPtr.Zero;
            }
            if (mouseMsg == WM_RBUTTONUP)
            {
                ShowTrayContextMenu();
                return IntPtr.Zero;
            }
        }

        return Win32Interop.DefSubclassProc(hWnd, uMsg, wParam, lParam);
    }

    private void ShowTrayContextMenu()
    {
        IntPtr menu = CreatePopupMenu();
        if (menu == IntPtr.Zero) return;

        try
        {
            AppendMenuW(menu, MF_STRING, (UIntPtr)ID_SHOW, "Show SS Player");
            AppendMenuW(menu, MF_STRING, (UIntPtr)ID_PLAYPAUSE, "Play / Pause");
            AppendMenuW(menu, MF_STRING, (UIntPtr)ID_NEXT, "Next Track");
            AppendMenuW(menu, MF_SEPARATOR, UIntPtr.Zero, null);
            AppendMenuW(menu, MF_STRING, (UIntPtr)ID_QUIT, "Quit");

            GetCursorPos(out var pt);
            SetForegroundWindow(_hwnd);
            uint cmd = TrackPopupMenuEx(menu, TPM_RETURNCMD | TPM_RIGHTBUTTON, pt.X, pt.Y, _hwnd, IntPtr.Zero);

            switch (cmd)
            {
                case ID_SHOW:
                    ShowRequested?.Invoke();
                    break;
                case ID_PLAYPAUSE:
                    PlayPauseRequested?.Invoke();
                    break;
                case ID_NEXT:
                    NextRequested?.Invoke();
                    break;
                case ID_QUIT:
                    QuitRequested?.Invoke();
                    break;
            }
        }
        finally
        {
            DestroyMenu(menu);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        SetVisible(false);
        if (_hwnd != IntPtr.Zero)
        {
            Win32Interop.RemoveWindowSubclass(_hwnd, _subclassProc, (UIntPtr)202);
        }
        if (_iconHandle != IntPtr.Zero)
        {
            DestroyIcon(_iconHandle);
            _iconHandle = IntPtr.Zero;
        }
    }
}
