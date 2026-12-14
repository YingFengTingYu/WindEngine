using WindEngine.Input;
using System.Runtime.InteropServices;

namespace WindEngine.Platforms.Linux;

internal sealed unsafe partial class WaylandWindow
{
    private const uint SeatPointer = 1, SeatKeyboard = 2, SeatTouch = 4;
    private readonly WaylandInput nativeInput;
    private readonly Dictionary<uint, uint> seatGlobals = new();
    private nint seat, pointer;
    private uint seatName, seatCapabilities;
    private bool pointerFocused;
    private int pointerX, pointerY;
    private Axis vertical, horizontal;

    private struct Axis
    {
        private double pixels;
        private int steps, value120;
        private bool haveValue120, haveSteps;
        private double remainder;

        public void Pixels(int fixedValue) => pixels += fixedValue / 256.0;
        public void Discrete(int value) { steps = unchecked(steps + value); haveSteps = true; }
        public void Value120(int value) { value120 = unchecked(value120 + value); haveValue120 = true; }

        public int Take()
        {
            // Wayland pixel distances increase down/right; vertical WindEngine wheel increases upward.
            // When both representations arrive in a frame, count the higher-resolution wheel only once.
            double value = haveValue120 ? value120 :
                haveSteps ? (double)steps * InputMouseState.WheelDeltaPerStep :
                pixels * (InputMouseState.WheelDeltaPerStep / 10.0) + remainder;
            int units = (int)Math.Clamp(value, int.MinValue, int.MaxValue);
            remainder = haveSteps || haveValue120 ? 0 : value - units;
            pixels = 0;
            steps = value120 = 0;
            haveSteps = haveValue120 = false;
            return units;
        }
    }

    private static readonly nint* SeatListener = Listener(
        SeatCapabilitiesAddress,
        SeatLabelAddress);

    private static readonly nint* PointerListener = Listener(
        PointerEnterAddress,
        PointerLeaveAddress,
        PointerMotionAddress,
        PointerButtonAddress,
        PointerAxisAddress,
        PointerFrameAddress,
        PointerAxisSourceAddress,
        PointerAxisStopAddress,
        PointerAxisDiscreteAddress,
        PointerAxisValue120Address);

    private void RefreshSeat()
    {
        if (nativeInput == null) return;
        if (seat != 0 && !seatGlobals.ContainsKey(seatName)) DisposeSeat();
        if (seat == 0 && seatGlobals.Count > 0)
        {
            foreach (var global in seatGlobals)
            {
                seatName = global.Key;
                seat = Bind(seatName, Protocol.Seat, Math.Min(global.Value, 8));
                Listen(seat, SeatListener);
                break;
            }
        }
        if ((seatCapabilities & SeatPointer) == 0)
        {
            DisposePointer();
        }
        else if (pointer == 0)
        {
            pointer = New(seat, 0, Protocol.Pointer, wl_proxy_get_version(seat));
            Listen(pointer, PointerListener);
        }
        if ((seatCapabilities & SeatKeyboard) == 0)
            DisposeKeyboard();
        else if (keyboard == 0)
        {
            keyboard = New(seat, 1, Protocol.Keyboard, wl_proxy_get_version(seat));
            Listen(keyboard, KeyboardListener);
        }
        if ((seatCapabilities & SeatTouch) == 0)
            DisposeTouch();
        else if (touch == 0)
        {
            touch = New(seat, 2, Protocol.Touch, wl_proxy_get_version(seat));
            Listen(touch, TouchListener);
            nativeInput.TouchAvailable = true;
        }
    }

    private void DisposeSeat()
    {
        DisposeDataDevice();
        DisposeIme();
        DisposePointer();
        DisposeKeyboard();
        DisposeTouch();
        if (seat != 0)
        {
            ReleaseDevice(seat, 3, 5);
            seat = 0;
        }
        seatName = seatCapabilities = 0;
    }

    private void DisposePointer()
    {
        if (pointer == 0) return;
        ResetPointer();
        ReleaseDevice(pointer, 1, 3);
        pointer = 0;
    }

    private static void ReleaseDevice(nint proxy, uint operation, uint sinceVersion)
    {
        if (wl_proxy_get_version(proxy) >= sinceVersion) _ = MarshalRequest(proxy, operation, flags: DestroyFlag);
        else wl_proxy_destroy(proxy);
    }

    private void ResetPointer()
    {
        if (pointerFocused)
        {
            nativeInput.CancelPointer();
            if (!keyboardFocused)
            {
                clipboardSerial = null;
                ForgetSelection();
            }
        }
        pointerFocused = false;
        vertical = horizontal = default;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void SeatCapabilitiesCallback(nint handle, nint proxy, uint capabilities);
    private static nint SeatCapabilitiesAddress => SeatCapabilitiesThunk.Address;
    private static class SeatCapabilitiesThunk
    {
        private static readonly SeatCapabilitiesCallback Handler = SeatCapabilities;
        internal static readonly nint Address = Marshal.GetFunctionPointerForDelegate(Handler);
    }
    private static void SeatCapabilities(nint handle, nint proxy, uint capabilities)
    {
        WaylandWindow window = Owner(handle);
        window.seatCapabilities = capabilities;
        if ((capabilities & SeatPointer) == 0) window.ResetPointer();
        if ((capabilities & SeatKeyboard) == 0) window.ResetKeyboard();
        if ((capabilities & SeatTouch) == 0) window.ResetTouch();
    }
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void SeatLabelCallback(nint handle, nint proxy, nint name);
    private static nint SeatLabelAddress => SeatLabelThunk.Address;
    private static class SeatLabelThunk
    {
        private static readonly SeatLabelCallback Handler = SeatLabel;
        internal static readonly nint Address = Marshal.GetFunctionPointerForDelegate(Handler);
    }
    private static void SeatLabel(nint handle, nint proxy, nint name) { }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void PointerEnterCallback(nint handle, nint proxy, uint serial, nint target, int x, int y);
    private static nint PointerEnterAddress => PointerEnterThunk.Address;
    private static class PointerEnterThunk
    {
        private static readonly PointerEnterCallback Handler = PointerEnter;
        internal static readonly nint Address = Marshal.GetFunctionPointerForDelegate(Handler);
    }
    private static void PointerEnter(nint handle, nint proxy, uint serial, nint target, int x, int y)
    {
        WaylandWindow window = Owner(handle);
        window.ResetPointer();
        window.pointerFocused = target == window.surface && (window.seatCapabilities & SeatPointer) != 0;
        if (window.pointerFocused)
        {
            window.cursorSerial = serial;
            window.cursorDirty = true;
            window.UpdatePointerCoordinates(x, y);
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void PointerLeaveCallback(nint handle, nint proxy, uint serial, nint target);
    private static nint PointerLeaveAddress => PointerLeaveThunk.Address;
    private static class PointerLeaveThunk
    {
        private static readonly PointerLeaveCallback Handler = PointerLeave;
        internal static readonly nint Address = Marshal.GetFunctionPointerForDelegate(Handler);
    }
    private static void PointerLeave(nint handle, nint proxy, uint serial, nint target)
    {
        WaylandWindow window = Owner(handle);
        if (target == window.surface) window.ResetPointer();
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void PointerMotionCallback(nint handle, nint proxy, uint time, int x, int y);
    private static nint PointerMotionAddress => PointerMotionThunk.Address;
    private static class PointerMotionThunk
    {
        private static readonly PointerMotionCallback Handler = PointerMotion;
        internal static readonly nint Address = Marshal.GetFunctionPointerForDelegate(Handler);
    }
    private static void PointerMotion(nint handle, nint proxy, uint time, int x, int y)
    {
        WaylandWindow window = Owner(handle);
        if (window.pointerFocused) window.UpdatePointerCoordinates(x, y);
    }

    private void UpdatePointerCoordinates(int x, int y)
    {
        (pointerX, pointerY) = (x, y);
        nativeInput.PointerPosition(x * CoordinateScale, y * CoordinateScale);
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void PointerButtonCallback(nint handle, nint proxy, uint serial, uint time, uint code, uint state);
    private static nint PointerButtonAddress => PointerButtonThunk.Address;
    private static class PointerButtonThunk
    {
        private static readonly PointerButtonCallback Handler = PointerButton;
        internal static readonly nint Address = Marshal.GetFunctionPointerForDelegate(Handler);
    }
    private static void PointerButton(nint handle, nint proxy, uint serial, uint time, uint code, uint state)
    {
        WaylandWindow window = Owner(handle);
        if (window.pointerFocused && state <= 1)
        {
            window.clipboardSerial = serial;
            window.nativeInput.PointerButton(code, state != 0);
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void PointerAxisCallback(nint handle, nint proxy, uint time, uint axis, int value);
    private static nint PointerAxisAddress => PointerAxisThunk.Address;
    private static class PointerAxisThunk
    {
        private static readonly PointerAxisCallback Handler = PointerAxis;
        internal static readonly nint Address = Marshal.GetFunctionPointerForDelegate(Handler);
    }
    private static void PointerAxis(nint handle, nint proxy, uint time, uint axis, int value)
    {
        WaylandWindow window = Owner(handle);
        if (!window.pointerFocused || axis > 1) return;
        if (axis == 0) window.vertical.Pixels(value);
        else window.horizontal.Pixels(value);
        if (wl_proxy_get_version(proxy) < 5) window.FlushPointerWheel();
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void PointerFrameCallback(nint handle, nint proxy);
    private static nint PointerFrameAddress => PointerFrameThunk.Address;
    private static class PointerFrameThunk
    {
        private static readonly PointerFrameCallback Handler = PointerFrame;
        internal static readonly nint Address = Marshal.GetFunctionPointerForDelegate(Handler);
    }
    private static void PointerFrame(nint handle, nint proxy) => Owner(handle).FlushPointerWheel();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void PointerAxisSourceCallback(nint handle, nint proxy, uint source);
    private static nint PointerAxisSourceAddress => PointerAxisSourceThunk.Address;
    private static class PointerAxisSourceThunk
    {
        private static readonly PointerAxisSourceCallback Handler = PointerAxisSource;
        internal static readonly nint Address = Marshal.GetFunctionPointerForDelegate(Handler);
    }
    private static void PointerAxisSource(nint handle, nint proxy, uint source) { }
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void PointerAxisStopCallback(nint handle, nint proxy, uint time, uint axis);
    private static nint PointerAxisStopAddress => PointerAxisStopThunk.Address;
    private static class PointerAxisStopThunk
    {
        private static readonly PointerAxisStopCallback Handler = PointerAxisStop;
        internal static readonly nint Address = Marshal.GetFunctionPointerForDelegate(Handler);
    }
    private static void PointerAxisStop(nint handle, nint proxy, uint time, uint axis) { }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void PointerAxisDiscreteCallback(nint handle, nint proxy, uint axis, int steps);
    private static nint PointerAxisDiscreteAddress => PointerAxisDiscreteThunk.Address;
    private static class PointerAxisDiscreteThunk
    {
        private static readonly PointerAxisDiscreteCallback Handler = PointerAxisDiscrete;
        internal static readonly nint Address = Marshal.GetFunctionPointerForDelegate(Handler);
    }
    private static void PointerAxisDiscrete(nint handle, nint proxy, uint axis, int steps)
    {
        WaylandWindow window = Owner(handle);
        if (!window.pointerFocused) return;
        if (axis == 0) window.vertical.Discrete(steps);
        else if (axis == 1) window.horizontal.Discrete(steps);
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void PointerAxisValue120Callback(nint handle, nint proxy, uint axis, int value);
    private static nint PointerAxisValue120Address => PointerAxisValue120Thunk.Address;
    private static class PointerAxisValue120Thunk
    {
        private static readonly PointerAxisValue120Callback Handler = PointerAxisValue120;
        internal static readonly nint Address = Marshal.GetFunctionPointerForDelegate(Handler);
    }
    private static void PointerAxisValue120(nint handle, nint proxy, uint axis, int value)
    {
        WaylandWindow window = Owner(handle);
        if (!window.pointerFocused) return;
        if (axis == 0) window.vertical.Value120(value);
        else if (axis == 1) window.horizontal.Value120(value);
    }

    private void FlushPointerWheel()
    {
        if (!pointerFocused) return;
        int x = horizontal.Take(), y = vertical.Take();
        nativeInput.PointerWheel(x, y == int.MinValue ? int.MaxValue : -y);
    }
}
