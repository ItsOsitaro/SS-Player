namespace SSPlayer.Services;

public enum WindowViewMode
{
    Normal = 0,
    Fullscreen = 1,
    MiniPlayer = 2
}

public readonly record struct WindowBounds(int X, int Y, int Width, int Height);

/// <summary>
/// Pure, HWND-independent state machine coordinating Normal / Fullscreen / Mini-Player transitions,
/// drawer restore state, and monitor work-area window bounds clamping & centering.
/// </summary>
public sealed class WindowLayoutController
{
    public WindowViewMode Mode { get; private set; } = WindowViewMode.Normal;
    public bool IsFullscreen => Mode == WindowViewMode.Fullscreen;
    public bool IsMiniPlayer => Mode == WindowViewMode.MiniPlayer;
    public bool IsAlwaysOnTop { get; set; }

    public int RestoreWidth { get; private set; } = 1200;
    public int RestoreHeight { get; private set; } = 680;

    private bool _restoreDrawerOnExitNormal;

    public void InitializeSize(int width, int height)
    {
        if (width > 0 && height > 0)
        {
            RestoreWidth = width;
            RestoreHeight = height;
        }
    }

    /// <summary>
    /// Computes safe window coordinates and size strictly contained inside the monitor's work area (excluding Taskbar).
    /// Centers the window if saved position is missing or out of bounds.
    /// </summary>
    public static WindowBounds CalculateWindowPlacement(
        int? savedX,
        int? savedY,
        int savedW,
        int savedH,
        int workLeft,
        int workTop,
        int workW,
        int workH,
        int minW = 640,
        int minH = 420)
    {
        if (workW <= 0 || workH <= 0)
        {
            return new WindowBounds(100, 100, 1120, 640);
        }

        int safeMinW = Math.Min(minW, workW);
        int safeMinH = Math.Min(minH, workH);

        int reqW = savedW > 0 ? savedW : Math.Min(1200, (int)(workW * 0.85));
        int reqH = savedH > 0 ? savedH : Math.Min(680, (int)(workH * 0.85));

        // On first launch (no saved X/Y) keep generous breathing room so window never crowds screen edges or taskbar
        if (!savedX.HasValue || !savedY.HasValue)
        {
            reqW = Math.Min(reqW, (int)(workW * 0.85));
            reqH = Math.Min(reqH, (int)(workH * 0.85));
        }

        int finalW = Math.Clamp(reqW, safeMinW, workW);
        int finalH = Math.Clamp(reqH, safeMinH, workH);

        int workRight = workLeft + workW;
        int workBottom = workTop + workH;

        bool hasSavedPos = savedX.HasValue && savedY.HasValue;
        bool overlapsWorkArea = hasSavedPos &&
            savedX!.Value + 120 > workLeft &&
            savedX.Value < workRight - 120 &&
            savedY!.Value + 60 > workTop &&
            savedY.Value < workBottom - 60;

        int finalX;
        int finalY;
        if (overlapsWorkArea)
        {
            finalX = Math.Clamp(savedX!.Value, workLeft, Math.Max(workLeft, workRight - finalW));
            finalY = Math.Clamp(savedY!.Value, workTop, Math.Max(workTop, workBottom - finalH));
        }
        else
        {
            finalX = workLeft + Math.Max(0, (workW - finalW) / 2);
            finalY = workTop + Math.Max(0, (workH - finalH) / 2);
        }

        return new WindowBounds(finalX, finalY, finalW, finalH);
    }

    /// <summary>
    /// Transitions between Normal (or Mini-Player) and Fullscreen.
    /// Returns true if drawer should be restored after exiting to Normal.
    /// </summary>
    public bool ToggleFullscreen(bool isDrawerCurrentlyOpen, int currentWidth, int currentHeight, out bool shouldRestoreDrawer)
    {
        shouldRestoreDrawer = false;

        if (Mode == WindowViewMode.Fullscreen)
        {
            Mode = WindowViewMode.Normal;
            shouldRestoreDrawer = _restoreDrawerOnExitNormal;
            _restoreDrawerOnExitNormal = false;
            return false;
        }

        if (Mode == WindowViewMode.Normal)
        {
            InitializeSize(currentWidth, currentHeight);
            _restoreDrawerOnExitNormal = isDrawerCurrentlyOpen;
        }

        Mode = WindowViewMode.Fullscreen;
        return true;
    }

    /// <summary>
    /// Transitions between Normal (or Fullscreen) and CompactOverlay Mini-Player.
    /// Returns true when entering Mini-Player, false when exiting back to Normal.
    /// </summary>
    public bool ToggleMiniPlayer(bool isDrawerCurrentlyOpen, int currentWidth, int currentHeight, out bool shouldRestoreDrawer)
    {
        shouldRestoreDrawer = false;

        if (Mode == WindowViewMode.MiniPlayer)
        {
            Mode = WindowViewMode.Normal;
            shouldRestoreDrawer = _restoreDrawerOnExitNormal;
            _restoreDrawerOnExitNormal = false;
            return false;
        }

        if (Mode == WindowViewMode.Normal)
        {
            InitializeSize(currentWidth, currentHeight);
            _restoreDrawerOnExitNormal = isDrawerCurrentlyOpen;
        }

        Mode = WindowViewMode.MiniPlayer;
        return true;
    }
}
