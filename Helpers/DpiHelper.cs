using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;

namespace SSPlayer.Helpers;

/// <summary>
/// DPI utilities for translating between logical (WinUI) and physical (Win32) pixel coordinates.
/// </summary>
public static class DpiHelper
{
    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    private const double DefaultDpi = 96.0;

    /// <summary>
    /// Returns the DPI scale factor (physical / logical) for the given WinUI Window.
    /// E.g. 1.25 on a 120 DPI display, 1.5 on 144 DPI, etc.
    /// </summary>
    public static double GetDpiScale(Window window)
    {
        try
        {
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
            return GetDpiScaleForHwnd(hwnd);
        }
        catch
        {
            return 1.0;
        }
    }

    /// <summary>
    /// Returns the DPI scale factor for a given Win32 window HWND.
    /// </summary>
    public static double GetDpiScaleForHwnd(IntPtr hwnd)
    {
        try
        {
            uint dpi = GetDpiForWindow(hwnd);
            return dpi > 0 ? dpi / DefaultDpi : 1.0;
        }
        catch
        {
            return 1.0;
        }
    }

    /// <summary>Converts a logical length to physical pixels using the given scale factor.</summary>
    public static int ToPhysical(double logical, double scale) => (int)Math.Round(logical * scale);
}
