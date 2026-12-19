using System;
using System.Collections.Generic;
using OpenOrbis;
using static OpenOrbis.Pad;
using static OpenOrbis.UserService;
using WindEngine.Input;
using Buttons = WindEngine.Input.InputGamePadButtons;

namespace WindEngine.Platforms.PS4;

/// <summary>Polls each signed-in user's standard controller on the application thread.</summary>
internal sealed unsafe class PS4InputSource : IInputSource, IDisposable
{
    private const int UserNotLoggedIn = unchecked((int)0x809b0081);

    private readonly record struct Port(int User, int Handle, bool Owned);
    private readonly Port?[] ports = new Port?[InputGamePadFrame.Capacity];
    private readonly bool ownsUserService;
    private bool disposed;

    internal PS4InputSource()
    {
        int status = sceUserServiceInitialize(null);
        if (status != ORBIS_USER_SERVICE_ERROR_ALREADY_INITIALIZED)
        {
            Check(status, nameof(sceUserServiceInitialize));
            ownsUserService = true;
        }
        status = scePadInit();
        if (status < 0 && ownsUserService) sceUserServiceTerminate();
        Check(status, nameof(scePadInit));
    }

    public int? MaximumTouchCount => 0;
    public InputKeyboardState GetKeyboardState() => InputKeyboardState.Empty;
    public InputMouseState GetMouseState() => new(new(-1, -1), default, default, 0);
    public IReadOnlyList<InputTouch> GetTouchState() => Array.Empty<InputTouch>();
    public GamepadCapabilities GetGamepadCapabilities(InputGamePadState state) =>
        state.IsConnected && !state.IsKeyboard
            ? new(true, "PS4 controller", GamepadRumble.None, DecodeButtons(uint.MaxValue), GamepadAxes.All)
            : default;

    public InputGamePadFrame GetGamePads()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        OrbisUserServiceLoginUserIdList users = default;
        Check(sceUserServiceGetLoginUserIdList(&users), nameof(sceUserServiceGetLoginUserIdList));
        // Retire old slots first. A user may move to a different index on logout.
        for (int i = 0; i < ports.Length; ++i)
            if (ports[i] is Port previous && previous.User != users.userId[i])
                Check(Close(i), nameof(scePadClose));

        InputGamePadFrame frame = default;
        for (int i = 0; i < ports.Length; ++i)
        {
            int user = users.userId[i];
            if (user < 0) continue;
            if (ports[i] is not Port port)
            {
                int handle = scePadOpen(user, ORBIS_PAD_PORT_TYPE_STANDARD, 0, null);
                bool owned = handle != ORBIS_PAD_ERROR_ALREADY_OPENED;
                if (!owned) handle = scePadGetHandle(user, ORBIS_PAD_PORT_TYPE_STANDARD, 0);
                if (handle is ORBIS_PAD_ERROR_DEVICE_NOT_CONNECTED or ORBIS_PAD_ERROR_DEVICE_NO_HANDLE or UserNotLoggedIn) continue;
                Check(handle, owned ? nameof(scePadOpen) : nameof(scePadGetHandle));
                port = new Port(user, handle, owned);
                ports[i] = port;
            }

            OrbisPadData sample = default;
            int result = scePadReadState(port.Handle, &sample);
            if (result == ORBIS_PAD_ERROR_DEVICE_NOT_CONNECTED) continue;
            if (result is ORBIS_PAD_ERROR_INVALID_HANDLE or ORBIS_PAD_ERROR_DEVICE_NO_HANDLE)
            {
                ports[i] = null;
                continue;
            }
            if (result == UserNotLoggedIn)
            {
                Check(Close(i), nameof(scePadClose));
                continue;
            }
            Check(result, nameof(scePadReadState));
            frame[i] = Decode(user, sample);
        }
        return frame;
    }

    internal static InputGamePadState Decode(int user, in OrbisPadData sample)
    {
        if (sample.connected == 0) return default;
        const uint intercepted = 0x80000000;
        if ((sample.buttons & intercepted) != 0)
            return new InputGamePadState(user, Buttons.None, default) { Type = InputGamePadType.PlayStation };
        return new InputGamePadState(user, DecodeButtons(sample.buttons),
            new(Axis(sample.leftStick.x), -Axis(sample.leftStick.y)), sample.analogButtons.l2 / 255f, sample.analogButtons.r2 / 255f,
            new(Axis(sample.rightStick.x), -Axis(sample.rightStick.y))) { Type = InputGamePadType.PlayStation };
    }

    // Map both center values to zero and preserve both end stops.
    private static float Axis(byte value) => (value < 128 ? value - 127 : value - 128) / 127f;

    private static Buttons DecodeButtons(uint mask)
    {
        Buttons buttons = Buttons.None;
        if ((mask & (uint)OrbisPadButton.ORBIS_PAD_BUTTON_L3) != 0) buttons |= Buttons.LeftStick;
        if ((mask & (uint)OrbisPadButton.ORBIS_PAD_BUTTON_R3) != 0) buttons |= Buttons.RightStick;
        if ((mask & (uint)OrbisPadButton.ORBIS_PAD_BUTTON_OPTIONS) != 0) buttons |= Buttons.Start; // OPTIONS
        if ((mask & (uint)OrbisPadButton.ORBIS_PAD_BUTTON_UP) != 0) buttons |= Buttons.DPadUp;
        if ((mask & (uint)OrbisPadButton.ORBIS_PAD_BUTTON_RIGHT) != 0) buttons |= Buttons.DPadRight;
        if ((mask & (uint)OrbisPadButton.ORBIS_PAD_BUTTON_DOWN) != 0) buttons |= Buttons.DPadDown;
        if ((mask & (uint)OrbisPadButton.ORBIS_PAD_BUTTON_LEFT) != 0) buttons |= Buttons.DPadLeft;
        if ((mask & (uint)OrbisPadButton.ORBIS_PAD_BUTTON_L1) != 0) buttons |= Buttons.LeftShoulder;
        if ((mask & (uint)OrbisPadButton.ORBIS_PAD_BUTTON_R1) != 0) buttons |= Buttons.RightShoulder;
        if ((mask & (uint)OrbisPadButton.ORBIS_PAD_BUTTON_TRIANGLE) != 0) buttons |= Buttons.Y; // triangle
        if ((mask & (uint)OrbisPadButton.ORBIS_PAD_BUTTON_CIRCLE) != 0) buttons |= Buttons.B; // circle
        if ((mask & (uint)OrbisPadButton.ORBIS_PAD_BUTTON_CROSS) != 0) buttons |= Buttons.A; // cross
        if ((mask & (uint)OrbisPadButton.ORBIS_PAD_BUTTON_SQUARE) != 0) buttons |= Buttons.X; // square
        if ((mask & (uint)OrbisPadButton.ORBIS_PAD_BUTTON_TOUCH_PAD) != 0) buttons |= Buttons.Back; // touchpad click
        return buttons;
    }

    private int Close(int index)
    {
        if (ports[index] is not Port port) return 0;
        ports[index] = null;
        if (!port.Owned) return 0;
        int status = scePadClose(port.Handle);
        return status == ORBIS_PAD_ERROR_INVALID_HANDLE ? 0 : status;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        int error = 0;
        for (int i = 0; i < ports.Length; ++i) error = Math.Min(error, Close(i));
        int status = ownsUserService ? sceUserServiceTerminate() : 0;
        Check(error, nameof(scePadClose));
        Check(status, nameof(sceUserServiceTerminate));
    }

    private static void Check(int status, string operation)
    {
        if (status < 0)
            throw new InvalidOperationException($"{operation} failed (0x{status:X8}).");
    }
}
