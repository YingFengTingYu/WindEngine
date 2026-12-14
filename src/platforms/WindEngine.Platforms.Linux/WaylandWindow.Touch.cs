using System.Runtime.InteropServices;

namespace WindEngine.Platforms.Linux;

internal sealed unsafe partial class WaylandWindow
{
    private nint touch;
    private static readonly nint* TouchListener = Listener(
        TouchDownAddress,
        TouchUpAddress,
        TouchMotionAddress,
        TouchFrameAddress,
        TouchCancelAddress,
        TouchShapeAddress,
        TouchOrientationAddress);

    private void ResetTouch() => nativeInput?.CancelTouches();

    private void DisposeTouch()
    {
        if (touch == 0) return;
        ResetTouch();
        nativeInput.TouchAvailable = false;
        ReleaseDevice(touch, 0, 3);
        touch = 0;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void TouchDownCallback(nint handle, nint proxy, uint serial, uint time, nint target, int id, int x, int y);
    private static nint TouchDownAddress => TouchDownThunk.Address;
    private static class TouchDownThunk
    {
        private static readonly TouchDownCallback Handler = TouchDown;
        internal static readonly nint Address = Marshal.GetFunctionPointerForDelegate(Handler);
    }
    private static void TouchDown(nint handle, nint proxy, uint serial, uint time, nint target, int id, int x, int y)
    {
        WaylandWindow window = Owner(handle);
        if (target == window.surface && (window.seatCapabilities & SeatTouch) != 0)
            window.nativeInput.TouchDown(id, x * window.CoordinateScale, y * window.CoordinateScale);
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void TouchUpCallback(nint handle, nint proxy, uint serial, uint time, int id);
    private static nint TouchUpAddress => TouchUpThunk.Address;
    private static class TouchUpThunk
    {
        private static readonly TouchUpCallback Handler = TouchUp;
        internal static readonly nint Address = Marshal.GetFunctionPointerForDelegate(Handler);
    }
    private static void TouchUp(nint handle, nint proxy, uint serial, uint time, int id) =>
        Owner(handle).nativeInput.TouchUp(id);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void TouchMotionCallback(nint handle, nint proxy, uint time, int id, int x, int y);
    private static nint TouchMotionAddress => TouchMotionThunk.Address;
    private static class TouchMotionThunk
    {
        private static readonly TouchMotionCallback Handler = TouchMotion;
        internal static readonly nint Address = Marshal.GetFunctionPointerForDelegate(Handler);
    }
    private static void TouchMotion(nint handle, nint proxy, uint time, int id, int x, int y)
    {
        var window = Owner(handle);
        window.nativeInput.TouchMove(id, x * window.CoordinateScale, y * window.CoordinateScale);
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void TouchFrameCallback(nint handle, nint proxy);
    private static nint TouchFrameAddress => TouchFrameThunk.Address;
    private static class TouchFrameThunk
    {
        private static readonly TouchFrameCallback Handler = TouchFrame;
        internal static readonly nint Address = Marshal.GetFunctionPointerForDelegate(Handler);
    }
    private static void TouchFrame(nint handle, nint proxy) { }
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void TouchCancelCallback(nint handle, nint proxy);
    private static nint TouchCancelAddress => TouchCancelThunk.Address;
    private static class TouchCancelThunk
    {
        private static readonly TouchCancelCallback Handler = TouchCancel;
        internal static readonly nint Address = Marshal.GetFunctionPointerForDelegate(Handler);
    }
    private static void TouchCancel(nint handle, nint proxy) => Owner(handle).ResetTouch();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void TouchShapeCallback(nint handle, nint proxy, int id, int major, int minor);
    private static nint TouchShapeAddress => TouchShapeThunk.Address;
    private static class TouchShapeThunk
    {
        private static readonly TouchShapeCallback Handler = TouchShape;
        internal static readonly nint Address = Marshal.GetFunctionPointerForDelegate(Handler);
    }
    private static void TouchShape(nint handle, nint proxy, int id, int major, int minor) { }
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void TouchOrientationCallback(nint handle, nint proxy, int id, int angle);
    private static nint TouchOrientationAddress => TouchOrientationThunk.Address;
    private static class TouchOrientationThunk
    {
        private static readonly TouchOrientationCallback Handler = TouchOrientation;
        internal static readonly nint Address = Marshal.GetFunctionPointerForDelegate(Handler);
    }
    private static void TouchOrientation(nint handle, nint proxy, int id, int angle) { }
}
