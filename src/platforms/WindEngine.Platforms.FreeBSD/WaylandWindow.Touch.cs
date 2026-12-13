using System.Runtime.InteropServices;

namespace WindEngine.Platforms.FreeBSD;

internal sealed unsafe partial class WaylandWindow
{
    private nint touch;
    private static readonly nint* TouchListener = Listener(
        (nint)(delegate* unmanaged<nint, nint, uint, uint, nint, int, int, int, void>)&TouchDown,
        (nint)(delegate* unmanaged<nint, nint, uint, uint, int, void>)&TouchUp,
        (nint)(delegate* unmanaged<nint, nint, uint, int, int, int, void>)&TouchMotion,
        (nint)(delegate* unmanaged<nint, nint, void>)&TouchFrame,
        (nint)(delegate* unmanaged<nint, nint, void>)&TouchCancel,
        (nint)(delegate* unmanaged<nint, nint, int, int, int, void>)&TouchShape,
        (nint)(delegate* unmanaged<nint, nint, int, int, void>)&TouchOrientation);

    private void ResetTouch() => nativeInput?.CancelTouches();

    private void DisposeTouch()
    {
        if (touch == 0) return;
        ResetTouch();
        nativeInput.TouchAvailable = false;
        ReleaseDevice(touch, 0, 3);
        touch = 0;
    }

    [UnmanagedCallersOnly]
    private static void TouchDown(nint handle, nint proxy, uint serial, uint time, nint target, int id, int x, int y)
    {
        WaylandWindow window = Owner(handle);
        if (target == window.surface && (window.seatCapabilities & SeatTouch) != 0)
            window.nativeInput.TouchDown(id, x * window.CoordinateScale, y * window.CoordinateScale);
    }

    [UnmanagedCallersOnly]
    private static void TouchUp(nint handle, nint proxy, uint serial, uint time, int id) =>
        Owner(handle).nativeInput.TouchUp(id);

    [UnmanagedCallersOnly]
    private static void TouchMotion(nint handle, nint proxy, uint time, int id, int x, int y)
    {
        var window = Owner(handle);
        window.nativeInput.TouchMove(id, x * window.CoordinateScale, y * window.CoordinateScale);
    }

    [UnmanagedCallersOnly] private static void TouchFrame(nint handle, nint proxy) { }
    [UnmanagedCallersOnly] private static void TouchCancel(nint handle, nint proxy) => Owner(handle).ResetTouch();
    [UnmanagedCallersOnly] private static void TouchShape(nint handle, nint proxy, int id, int major, int minor) { }
    [UnmanagedCallersOnly] private static void TouchOrientation(nint handle, nint proxy, int id, int angle) { }
}
