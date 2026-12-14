using System.Runtime.InteropServices;

namespace WindEngine.Platforms.FreeBSD;

internal sealed unsafe partial class WaylandWindow
{
    private nint touch;
    private static readonly nint* TouchListener = Listener(
        FreeBSDCallbacks.Root(new FreeBSDCallbacks.Callback8_1(TouchDown)),
        FreeBSDCallbacks.Root(new FreeBSDCallbacks.Callback5_2(TouchUp)),
        FreeBSDCallbacks.Root(new FreeBSDCallbacks.Callback6_1(TouchMotion)),
        FreeBSDCallbacks.Root(new FreeBSDCallbacks.Callback2_1(TouchFrame)),
        FreeBSDCallbacks.Root(new FreeBSDCallbacks.Callback2_1(TouchCancel)),
        FreeBSDCallbacks.Root(new FreeBSDCallbacks.Callback5_3(TouchShape)),
        FreeBSDCallbacks.Root(new FreeBSDCallbacks.Callback4_2(TouchOrientation)));

    private void ResetTouch() => nativeInput?.CancelTouches();

    private void DisposeTouch()
    {
        if (touch == 0) return;
        ResetTouch();
        nativeInput.TouchAvailable = false;
        ReleaseDevice(touch, 0, 3);
        touch = 0;
    }

    private static void TouchDown(nint handle, nint proxy, uint serial, uint time, nint target, int id, int x, int y)
    {
        WaylandWindow window = Owner(handle);
        if (target == window.surface && (window.seatCapabilities & SeatTouch) != 0)
            window.nativeInput.TouchDown(id, x * window.CoordinateScale, y * window.CoordinateScale);
    }

    private static void TouchUp(nint handle, nint proxy, uint serial, uint time, int id) =>
        Owner(handle).nativeInput.TouchUp(id);

    private static void TouchMotion(nint handle, nint proxy, uint time, int id, int x, int y)
    {
        var window = Owner(handle);
        window.nativeInput.TouchMove(id, x * window.CoordinateScale, y * window.CoordinateScale);
    }

    private static void TouchFrame(nint handle, nint proxy) { }
    private static void TouchCancel(nint handle, nint proxy) => Owner(handle).ResetTouch();
    private static void TouchShape(nint handle, nint proxy, int id, int major, int minor) { }
    private static void TouchOrientation(nint handle, nint proxy, int id, int angle) { }
}
