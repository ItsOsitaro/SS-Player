using System.Runtime.InteropServices;

namespace SSPlayer.Helpers;

/// <summary>
/// Polls XInput controllers for rising-edge button presses and maps them to player action tokens.
/// Polling runs on a 90 ms timer only while <see cref="IsEnabled"/> is <c>true</c>.
/// </summary>
public sealed class GamepadHelper : IDisposable
{
    public const ushort ButtonDPadUp = 0x0001;
    public const ushort ButtonDPadDown = 0x0002;
    public const ushort ButtonDPadLeft = 0x0004;
    public const ushort ButtonDPadRight = 0x0008;
    public const ushort ButtonLeftShoulder = 0x0100;
    public const ushort ButtonRightShoulder = 0x0200;
    public const ushort ButtonA = 0x1000;
    public const ushort ButtonB = 0x2000;
    public const ushort ButtonX = 0x4000;
    public const ushort ButtonY = 0x8000;

    private const int PollIntervalMs = 90;
    private const int MaxControllers = 4;
    private const uint ErrorSuccess = 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct XINPUT_GAMEPAD
    {
        public ushort wButtons;
        public byte bLeftTrigger;
        public byte bRightTrigger;
        public short sThumbLX;
        public short sThumbLY;
        public short sThumbRX;
        public short sThumbRY;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XINPUT_STATE
    {
        public uint dwPacketNumber;
        public XINPUT_GAMEPAD Gamepad;
    }

    [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")]
    private static extern uint XInputGetState14(uint dwUserIndex, out XINPUT_STATE pState);

    [DllImport("xinput9_1_0.dll", EntryPoint = "XInputGetState")]
    private static extern uint XInputGetState910(uint dwUserIndex, out XINPUT_STATE pState);

    private readonly object _lock = new();
    private readonly ushort[] _prevButtons = new ushort[MaxControllers];
    private System.Threading.Timer? _pollTimer;
    private bool _isEnabled;
    private bool _disposed;
    private int _polling;
    private int _xinputProviderState; // 0 = xinput1_4, 1 = xinput9_1_0, 2 = unavailable

    /// <summary>
    /// Raised on rising-edge detection of a mapped gamepad button with the corresponding action token.
    /// </summary>
    public event Action<string>? ButtonPressed;

    public GamepadHelper(bool enabled = false)
    {
        if (enabled)
        {
            IsEnabled = true;
        }
    }

    /// <summary>
    /// Gets or sets whether 90 ms XInput polling is active.
    /// </summary>
    public bool IsEnabled
    {
        get
        {
            lock (_lock)
            {
                return _isEnabled;
            }
        }
        set
        {
            lock (_lock)
            {
                if (_disposed || _isEnabled == value)
                {
                    return;
                }

                _isEnabled = value;
                if (_isEnabled)
                {
                    Array.Clear(_prevButtons, 0, _prevButtons.Length);
                    _pollTimer = new System.Threading.Timer(
                        PollCallback,
                        null,
                        PollIntervalMs,
                        PollIntervalMs);
                }
                else
                {
                    _pollTimer?.Dispose();
                    _pollTimer = null;
                    Array.Clear(_prevButtons, 0, _prevButtons.Length);
                }
            }
        }
    }

    /// <summary>
    /// Maps a newly pressed XInput button bitmask to a player action token, or <c>null</c> if unmapped.
    /// </summary>
    public static string? MapButtonMaskToAction(ushort newlyPressedButtons)
    {
        if ((newlyPressedButtons & ButtonA) != 0) return "PlayPause";
        if ((newlyPressedButtons & ButtonB) != 0) return "ExitFullscreen";
        if ((newlyPressedButtons & ButtonX) != 0) return "CycleSubtitle";
        if ((newlyPressedButtons & ButtonY) != 0) return "CycleAudio";
        if ((newlyPressedButtons & ButtonDPadUp) != 0) return "VolumeUp";
        if ((newlyPressedButtons & ButtonDPadDown) != 0) return "VolumeDown";
        if ((newlyPressedButtons & ButtonDPadLeft) != 0) return "SeekBack";
        if ((newlyPressedButtons & ButtonDPadRight) != 0) return "SeekForward";
        if ((newlyPressedButtons & ButtonLeftShoulder) != 0) return "Previous";
        if ((newlyPressedButtons & ButtonRightShoulder) != 0) return "Next";
        return null;
    }

    private void PollCallback(object? _)
    {
        if (Interlocked.CompareExchange(ref _polling, 1, 0) != 0)
        {
            return;
        }

        try
        {
            if (!IsEnabled)
            {
                return;
            }

            List<string>? pendingActions = null;

            for (uint i = 0; i < MaxControllers; i++)
            {
                bool connected = TryGetGamepadState(i, out XINPUT_STATE state);

                lock (_lock)
                {
                    if (_disposed || !_isEnabled)
                    {
                        return;
                    }

                    if (!connected)
                    {
                        _prevButtons[i] = 0;
                        continue;
                    }

                    ushort currentButtons = state.Gamepad.wButtons;
                    ushort newlyPressed = (ushort)(currentButtons & ~_prevButtons[i]);
                    _prevButtons[i] = currentButtons;

                    if (newlyPressed != 0)
                    {
                        for (int bit = 0; bit < 16; bit++)
                        {
                            ushort singleMask = (ushort)(1 << bit);
                            if ((newlyPressed & singleMask) != 0)
                            {
                                string? action = MapButtonMaskToAction(singleMask);
                                if (action is not null)
                                {
                                    pendingActions ??= new List<string>(2);
                                    pendingActions.Add(action);
                                }
                            }
                        }
                    }
                }
            }

            if (pendingActions is not null)
            {
                Action<string>? handler = ButtonPressed;
                if (handler is not null)
                {
                    foreach (string action in pendingActions)
                    {
                        handler(action);
                    }
                }
            }
        }
        finally
        {
            Interlocked.Exchange(ref _polling, 0);
        }
    }

    private bool TryGetGamepadState(uint userIndex, out XINPUT_STATE state)
    {
        state = default;
        int provider = Volatile.Read(ref _xinputProviderState);

        if (provider == 0)
        {
            try
            {
                return XInputGetState14(userIndex, out state) == ErrorSuccess;
            }
            catch (DllNotFoundException)
            {
                Interlocked.CompareExchange(ref _xinputProviderState, 1, 0);
                provider = 1;
            }
            catch (EntryPointNotFoundException)
            {
                Interlocked.CompareExchange(ref _xinputProviderState, 1, 0);
                provider = 1;
            }
        }

        if (provider == 1)
        {
            try
            {
                return XInputGetState910(userIndex, out state) == ErrorSuccess;
            }
            catch (DllNotFoundException)
            {
                Interlocked.CompareExchange(ref _xinputProviderState, 2, 1);
            }
            catch (EntryPointNotFoundException)
            {
                Interlocked.CompareExchange(ref _xinputProviderState, 2, 1);
            }
        }

        return false;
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
            _isEnabled = false;
            _pollTimer?.Dispose();
            _pollTimer = null;
            Array.Clear(_prevButtons, 0, _prevButtons.Length);
        }
    }
}
