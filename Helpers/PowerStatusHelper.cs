using System.Runtime.InteropServices;

namespace SSPlayer.Helpers;

/// <summary>
/// Queries Windows AC/battery power status via Win32 <c>GetSystemPowerStatus</c>.
/// </summary>
public sealed class PowerStatusHelper
{
    private const byte AcLineOffline = 0;
    private const byte BatteryPercentUnknown = 255;

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public uint BatteryLifeTime;
        public uint BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS lpSystemPowerStatus);

    /// <summary>
    /// Returns <c>true</c> when the system is currently running on battery power (AC line offline).
    /// Returns <c>false</c> when plugged in or if power status cannot be determined.
    /// </summary>
    public static bool IsOnBattery()
    {
        if (!GetSystemPowerStatus(out SYSTEM_POWER_STATUS status))
        {
            return false;
        }

        return status.ACLineStatus == AcLineOffline;
    }

    /// <summary>
    /// Returns the remaining battery charge percentage (0–100), or <c>-1</c> if unknown or unavailable.
    /// </summary>
    public static int GetBatteryPercent()
    {
        if (!GetSystemPowerStatus(out SYSTEM_POWER_STATUS status))
        {
            return -1;
        }

        if (status.BatteryLifePercent == BatteryPercentUnknown || status.BatteryLifePercent > 100)
        {
            return -1;
        }

        return status.BatteryLifePercent;
    }
}
