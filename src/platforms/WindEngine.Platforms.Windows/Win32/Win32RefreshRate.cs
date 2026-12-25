using System.Runtime.InteropServices;

namespace WindEngine.Platforms.Windows;

// Query the active output, not the adapter's preferred mode. Keep the fractional frequency.
internal readonly unsafe record struct Win32RefreshRate(double Nominal, double DynamicCeiling = 0)
{
    private const uint Active = 0x2; // QDC_ONLY_ACTIVE_PATHS
    private const uint VirtualAware = Active | 0x10 | 0x40; // QDC_VIRTUAL_MODE_AWARE | QDC_VIRTUAL_REFRESH_RATE_AWARE
    private const uint SupportsVirtualMode = 0x8, BoostRefreshRate = 0x10; // DISPLAYCONFIG_PATH_*
    // wingdi.h DISPLAYCONFIG_PATH_INFO, DISPLAYCONFIG_MODE_INFO and DISPLAYCONFIG_SOURCE_DEVICE_NAME.
    [StructLayout(LayoutKind.Explicit, Size = 72)]
    internal struct Path
    {
        [FieldOffset(0)] public long Adapter;
        [FieldOffset(8)] public uint Source;
        [FieldOffset(20)] public long TargetAdapter;
        [FieldOffset(28)] public uint Target;
        [FieldOffset(32)] public uint ModeIndex;
        [FieldOffset(48)] public uint Numerator;
        [FieldOffset(52)] public uint Denominator;
        [FieldOffset(68)] public uint Flags;
    }
    [StructLayout(LayoutKind.Explicit, Size = 64)]
    internal struct Mode
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(4)] public uint Id;
        [FieldOffset(8)] public long Adapter;
        [FieldOffset(32)] public uint VSyncNumerator;
        [FieldOffset(36)] public uint VSyncDenominator;
    }
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct SourceName
    {
        public uint Type, Size;
        public long Adapter;
        public uint Id;
        public fixed char Name[32];
    }

    internal static Win32RefreshRate Current(nint window)
    {
        var handle = Win32Native.MonitorFromWindow(window, Win32Native.MONITOR_DEFAULTTONEAREST);
        Win32Native.MONITORINFOEX info = new() { cbSize = Marshal.SizeOf<Win32Native.MONITORINFOEX>() };
        if (handle == 0 || !Win32Native.GetMonitorInfo(handle, ref info)) return default;
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) &&
            Query(info.szDevice, VirtualAware) is { Nominal: > 0 } drr) return drr;
        if (OperatingSystem.IsWindowsVersionAtLeast(6, 1) &&
            Query(info.szDevice, Active) is { Nominal: > 0 } ordinary) return ordinary;

        nint dc = Win32Native.CreateDC("DISPLAY", info.szDevice, null, 0);
        if (dc == 0) return default;
        try { return new(Win32Native.GetDeviceCaps(dc, Win32Native.VREFRESH) is int hz and > 1 ? hz : 0); }
        finally { Win32Native.DeleteDC(dc); }
    }

    private static Win32RefreshRate Query(string device, uint flags)
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            if (GetDisplayConfigBufferSizes(flags, out uint count, out uint modes) != 0 || count == 0) break;
            var paths = new Path[count];
            var timings = new Mode[modes];
            fixed (Path* p = paths)
            fixed (Mode* m = timings)
            {
                int result = QueryDisplayConfig(flags, ref count, p, ref modes, m, null);
                if (result == 122) continue; // topology changed during query
                if (result != 0) break;
                for (int i = 0; i < count; ++i)
                {
                    SourceName name = new() { Type = 1, Size = (uint)sizeof(SourceName), Adapter = p[i].Adapter, Id = p[i].Source };
                    if (DisplayConfigGetDeviceInfo(&name) == 0 &&
                        string.Equals(new string(name.Name), device, StringComparison.OrdinalIgnoreCase))
                        return Read(paths[i], timings.AsSpan(0, (int)modes), flags == VirtualAware);
                }
            }
        }
        return default;
    }

    internal static Win32RefreshRate Read(in Path path, ReadOnlySpan<Mode> modes, bool virtualAware)
    {
        double nominal = (double)path.Numerator / path.Denominator;
        if (nominal is not (>= 1 and <= 1000)) return default;
        if (!virtualAware || (path.Flags & BoostRefreshRate) == 0) return new(nominal);

        // targetModeInfoIdx is the high word only on paths that support virtual modes.
        uint index = (path.Flags & SupportsVirtualMode) != 0 ? path.ModeIndex >> 16 : path.ModeIndex;
        if (index >= modes.Length || index == 0xffff) return new(nominal);
        ref readonly var mode = ref modes[(int)index];
        if (mode.Type != 2 || mode.Id != path.Target || mode.Adapter != path.TargetAdapter) return new(nominal);
        double signal = (double)mode.VSyncNumerator / mode.VSyncDenominator;
        return new(nominal, signal > nominal && signal <= 1000 ? signal : 0);
    }

    [DllImport("user32.dll")] private static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
    [DllImport("user32.dll")] private static extern int QueryDisplayConfig(uint flags, ref uint paths, Path* path,
        ref uint modes, Mode* mode, uint* topology);
    [DllImport("user32.dll")] private static extern int DisplayConfigGetDeviceInfo(SourceName* name);
}
