using System;
using System.Collections.Generic;
using OpenOrbis;
using static OpenOrbis.Pad;
using static OpenOrbis.UserService;
using WindEngine.Input;
using Buttons = WindEngine.Input.InputGamePadButtons;

namespace WindEngine.Platforms.PS4.Homebrew;

/// <summary>Polls each signed-in user's standard controller on the application thread.</summary>
internal sealed unsafe class PS4InputSource : IInputSource, IDisposable
{
    private const int UserNotLoggedIn = unchecked((int)0x809b0081);

    private const uint Intercepted = 0x80000000;
    private sealed class Port
    {
        internal readonly int User, Handle;
        internal readonly bool Owned;
        internal readonly GamepadVibrationTimer Vibration;
        internal bool Suppress, Active;
        internal volatile bool Vibrating;
        internal ushort TouchWidth, TouchHeight;

        internal Port(int user, int handle, bool owned)
        {
            User = user;
            Handle = handle;
            Owned = owned;
            Vibration = new(SetMotors);
        }

        private bool SetMotors(int user, float low, float high)
        {
            OrbisPadVibeParam motors = new() { lgMotor = Level(low), smMotor = Level(high) };
            if (user != User || scePadSetVibration(Handle, &motors) < 0) return false;
            Vibrating = motors.lgMotor != 0 || motors.smMotor != 0;
            return true;
        }

        internal void Suspend()
        {
            Active = false;
            Suppress = true;
            Vibration.SetVibration(User, 0, 0, TimeSpan.Zero);
        }
    }

    private readonly Port[] ports = new Port[InputGamePadFrame.Capacity];
    private readonly bool ownsUserService;
    private readonly PS4Touchpad touchpad;
    private readonly PS4Hid hid;
    private InputGamePadFrame frame;
    private bool disposed;

    internal PS4InputSource(PS4HostOptions options = null)
    {
        int status = sceUserServiceInitialize(null);
        if (status != ORBIS_USER_SERVICE_ERROR_ALREADY_INITIALIZED)
        {
            Check(status, nameof(sceUserServiceInitialize));
            ownsUserService = true;
        }
        try
        {
            Check(scePadInit(), nameof(scePadInit));
            if (options?.MapTouchpadToScreen == true) touchpad = new(options.OutputWidth, options.OutputHeight);
            if (options is { EnableKeyboard: true } or { EnableMouse: true } or { EnableSoftwareKeyboard: true })
                hid = new(options);
        }
        catch (Exception failure)
        {
            throw DisposalBatch.Preserve(failure, Dispose);
        }
    }

    internal PS4Keyboard TextInput => hid?.Keyboard;
    public int? MaximumTouchCount => touchpad == null ? 0 : ports.Length * ORBIS_PAD_MAX_TOUCH_NUM;
    public InputKeyboardState GetKeyboardState() => TextInput?.State ?? InputKeyboardState.Empty;
    public InputMouseState GetMouseState() => hid?.Mouse ?? new(new(-1, -1), default, default, 0);
    public bool TryDequeueMouseState(out InputMouseState state)
    {
        state = default;
        return hid != null && hid.TryDequeue(out state);
    }
    public IReadOnlyList<InputTouch> GetTouchState() => touchpad != null ? touchpad.Events : Array.Empty<InputTouch>();
    public InputGamePadFrame GetGamePads() => frame;
    public bool SupportsGamepadVibration => Array.Exists(ports, static port => port is { Active: true });
    public GamepadCapabilities GetGamepadCapabilities(InputGamePadState state) =>
        state.IsConnected && !state.IsKeyboard
            ? new(true, "PS4 controller", Find(state.DeviceId) is { Active: true } ? GamepadRumble.DualMotor : GamepadRumble.None,
                DecodeButtons(uint.MaxValue), GamepadAxes.All)
            : default;

    internal static byte Level(float strength) => (byte)MathF.Round(Math.Clamp(strength, 0, 1) * 255);

    private Port Find(int user)
    {
        foreach (var port in ports)
            if (port != null && port.User == user) return port;
        return null;
    }

    internal bool IsVibrating(int deviceId) => Find(deviceId)?.Vibrating == true;

    public bool SetGamepadVibration(int deviceId, float leftMotor, float rightMotor, TimeSpan duration)
    {
        if (!float.IsFinite(leftMotor) || !float.IsFinite(rightMotor)) return false;
        return Find(deviceId) is { Active: true } port &&
            port.Vibration.SetVibration(deviceId, leftMotor, rightMotor, duration);
    }

    public void DiscardPendingInput()
    {
        touchpad?.Reset();
        hid?.Discard();
    }

    internal void SuppressUntilReleased()
    {
        frame = default;
        foreach (var port in ports) port?.Suspend();
        hid?.Suspend();
        touchpad?.Reset();
    }

    internal void Update()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        OrbisUserServiceLoginUserIdList users = default;
        Check(sceUserServiceGetLoginUserIdList(&users), nameof(sceUserServiceGetLoginUserIdList));
        touchpad?.BeginFrame();
        int firstUser = -1;
        // Retire old slots first. A user may move to a different index on logout.
        for (int i = 0; i < ports.Length; ++i)
            if (ports[i] is Port previous && previous.User != users.userId[i])
                Check(Close(i), nameof(scePadClose));

        frame = default;
        for (int i = 0; i < ports.Length; ++i)
        {
            int user = users.userId[i];
            if (user < 0) continue;
            if (firstUser < 0) firstUser = user;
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
            if (result == ORBIS_PAD_ERROR_DEVICE_NOT_CONNECTED)
            {
                port.Suspend();
                touchpad?.Cancel(i);
                continue;
            }
            if (result is ORBIS_PAD_ERROR_INVALID_HANDLE or ORBIS_PAD_ERROR_DEVICE_NO_HANDLE)
            {
                Close(i, invalid: true);
                continue;
            }
            if (result == UserNotLoggedIn)
            {
                Check(Close(i), nameof(scePadClose));
                continue;
            }
            Check(result, nameof(scePadReadState));
            if (TextInput?.Editing == true)
            {
                sample.buttons = Intercepted;
                if (port.Active) port.Suspend();
                port.Suppress = true;
                frame[i] = Decode(user, sample);
                touchpad?.Cancel(i);
                continue;
            }
            frame[i] = Decode(user, sample);
            if (sample.connected == 0 || (sample.buttons & Intercepted) != 0)
            {
                port.Suspend();
                touchpad?.Cancel(i);
                continue;
            }
            if (port.Suppress)
            {
                var input = frame[i];
                if (input.Buttons != Buttons.None || sample.touch.fingers != 0 || input.LeftTrigger > .05f ||
                    input.RightTrigger > .05f || !Centered(input.LeftStick) || !Centered(input.RightStick))
                {
                    frame[i] = new InputGamePadState(user, Buttons.None, default) { Type = InputGamePadType.PlayStation };
                    continue;
                }
                port.Suppress = false;
            }
            // OPTIONS reopens a dismissed editor without sending the same press to the game.
            if (user == firstUser && TextInput is { CanRequest: true } keys && (frame[i].Buttons & Buttons.Start) != 0)
            {
                ((ISoftwareKeyboardHandler)keys).RequestSoftwareKeyboard(false);
                frame[i] = frame[i] with { Buttons = frame[i].Buttons & ~Buttons.Start };
            }
            if (!port.Active && touchpad != null)
            {
                OrbisPadInformation info = default;
                int query = scePadGetControllerInformation(port.Handle, &info);
                if (query == ORBIS_PAD_ERROR_DEVICE_NOT_CONNECTED) continue;
                Check(query, nameof(scePadGetControllerInformation));
                port.TouchWidth = info.touchResolutionX;
                port.TouchHeight = info.touchResolutionY;
            }
            port.Active = true;
            touchpad?.Update(i, sample.touch, port.TouchWidth, port.TouchHeight);
        }
        hid?.Update(firstUser);

        static bool Centered(InputPoint value) => Math.Abs(value.X) <= .2f && Math.Abs(value.Y) <= .2f;
    }

    internal static InputGamePadState Decode(int user, in OrbisPadData sample)
    {
        if (sample.connected == 0) return default;
        if ((sample.buttons & Intercepted) != 0)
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

    private int Close(int index, bool invalid = false)
    {
        if (ports[index] is not Port port) return 0;
        ports[index] = null;
        touchpad?.Cancel(index);
        // Synchronize with any delayed stop before releasing the native handle.
        port.Vibration.Dispose();
        if (invalid || !port.Owned) return 0;
        int status = scePadClose(port.Handle);
        return status == ORBIS_PAD_ERROR_INVALID_HANDLE ? 0 : status;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        frame = default;
        DisposalBatch cleanup = new();
        cleanup.Dispose(hid);
        for (int i = 0; i < ports.Length; ++i)
        {
            int slot = i;
            cleanup.Run(() => Check(Close(slot), nameof(scePadClose)));
        }
        if (ownsUserService) cleanup.Run(() => Check(sceUserServiceTerminate(), nameof(sceUserServiceTerminate)));
        cleanup.ThrowIfFailed("PS4 input cleanup failed.");
    }

    private static void Check(int status, string operation)
    {
        if (status < 0)
            throw new InvalidOperationException($"{operation} failed (0x{status:X8}).");
    }
}
