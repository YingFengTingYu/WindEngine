using System.Runtime.InteropServices;

namespace WindEngine.Platforms.Windows;

// Query the active output, not the adapter's preferred mode. Keep the fractional frequency.
internal static unsafe class Win32RefreshRate
{
    // wingdi.h DISPLAYCONFIG_PATH_INFO, DISPLAYCONFIG_MODE_INFO and DISPLAYCONFIG_SOURCE_DEVICE_NAME.
    [StructLayout(LayoutKind.Explicit, Size = 72)]
    private struct Path
    {
        [FieldOffset(0)] public long Adapter;
        [FieldOffset(8)] public uint Source;
        [FieldOffset(48)] public uint Numerator;
        [FieldOffset(52)] public uint Denominator;
    }
    [StructLayout(LayoutKind.Sequential, Size = 64)]
    private struct Mode { }
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct SourceName
    {
        public uint Type, Size;
        public long Adapter;
        public uint Id;
        public fixed char Name[32];
    }

    internal static double Current(nint window)
    {
        var handle = Win32Native.MonitorFromWindow(window, Win32Native.MONITOR_DEFAULTTONEAREST);
        Win32Native.MONITORINFOEX info = new() { cbSize = Marshal.SizeOf<Win32Native.MONITORINFOEX>() };
        if (handle == 0 || !Win32Native.GetMonitorInfo(handle, ref info)) return 0;
        if (OperatingSystem.IsWindowsVersionAtLeast(6, 1))
        {
            const uint active = 2;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                if (GetDisplayConfigBufferSizes(active, out uint count, out uint modes) != 0 || count == 0) break;
                var paths = new Path[count];
                fixed (Path* p = paths)
                fixed (Mode* m = new Mode[modes])
                {
                    int result = QueryDisplayConfig(active, ref count, p, ref modes, m, null);
                    if (result == 122) continue; // topology changed during query
                    if (result != 0) break;
                    for (int i = 0; i < count; ++i)
                    {
                        SourceName name = new() { Type = 1, Size = (uint)sizeof(SourceName), Adapter = p[i].Adapter, Id = p[i].Source };
                        if (p[i].Denominator > 0 && p[i].Numerator > 0 && DisplayConfigGetDeviceInfo(&name) == 0 &&
                            string.Equals(new string(name.Name), info.szDevice, StringComparison.OrdinalIgnoreCase))
                            return (double)p[i].Numerator / p[i].Denominator;
                    }
                }
            }
        }
        nint dc = Win32Native.CreateDC("DISPLAY", info.szDevice, null, 0);
        if (dc == 0) return 0;
        try { return Win32Native.GetDeviceCaps(dc, Win32Native.VREFRESH) is int hz and > 1 ? hz : 0; }
        finally { Win32Native.DeleteDC(dc); }
    }

    [DllImport("user32.dll")] private static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
    [DllImport("user32.dll")] private static extern int QueryDisplayConfig(uint flags, ref uint paths, Path* path,
        ref uint modes, Mode* mode, uint* topology);
    [DllImport("user32.dll")] private static extern int DisplayConfigGetDeviceInfo(SourceName* name);
}
