#nullable enable
using System.Runtime.InteropServices;
using Vec3 = System.Numerics.Vector3;

namespace WindEngine.Platforms.Windows;

internal sealed unsafe class Win32GravityInput(nint window)
{
    // Windows.Devices.Sensors.IAccelerometerStatics, from windows.devices.sensors.h.
    private static readonly Guid AccelerometerStatics = new("a5e28b74-5a87-4a2d-becc-0f906ea061dd");
    private const int ChangedApartment = unchecked((int)0x80010106);
    private const int FirstInspectableMethod = 6;
    private nint accelerometer;
    private bool attempted;
    private bool initialized;
    private long nextOrientationCheck;
    private int rotation;
    private GravityFilter filter;

    internal Vec3? Read()
    {
        // Keep the WinRT activation code unreachable on XP and other unsupported versions.
        if (!OperatingSystem.IsWindowsVersionAtLeast(10)) return null;
        if (!attempted)
        {
            attempted = true;
            accelerometer = Open();
        }
        if (accelerometer == 0) return null;

        nint reading = 0;
        if (ReadObject(accelerometer, &reading) < 0 || reading == 0)
        {
            Release(reading);
            filter = default;
            return null;
        }
        try
        {
            var vtable = *(nint**)reading;
            // IAccelerometerReading has Timestamp followed by AccelerationX/Y/Z.
            long timestamp;
            double x, y, z;
            if (((delegate* unmanaged[Stdcall]<nint, long*, int>)vtable[6])(reading, &timestamp) < 0 ||
                ((delegate* unmanaged[Stdcall]<nint, double*, int>)vtable[7])(reading, &x) < 0 ||
                ((delegate* unmanaged[Stdcall]<nint, double*, int>)vtable[8])(reading, &y) < 0 ||
                ((delegate* unmanaged[Stdcall]<nint, double*, int>)vtable[9])(reading, &z) < 0)
            {
                return null;
            }
            filter.Update(new Vec3((float)x, (float)y, (float)z) * InputDispatcher.StandardGravity, timestamp * 1e-7, fused: false);
        }
        finally { Release(reading); }

        long now = Environment.TickCount64;
        if (now >= nextOrientationCheck)
        {
            rotation = GetDisplayRotation(window);
            nextOrientationCheck = now + 250;
        }
        return filter.Value is Vec3 value ? GravityFilter.Rotate(value, rotation) : null;
    }

    private nint Open()
    {
        if (Api.Instance is not { } api) return 0;
        int result = api.Initialize(0);
        if (result == ChangedApartment) result = api.Initialize(1);
        if (result < 0) return 0;
        initialized = true;
        nint name = 0, factory = 0, sensor = 0;
        try
        {
            const string className = "Windows.Devices.Sensors.Accelerometer";
            fixed (char* text = className)
            {
                if (api.CreateString(text, className.Length, &name) < 0) return 0;
            }
            Guid iid = AccelerometerStatics;
            if (api.GetFactory(name, &iid, &factory) < 0 || factory == 0 || ReadObject(factory, &sensor) < 0)
            {
                Release(sensor);
                sensor = 0;
            }
            return sensor;
        }
        finally
        {
            Release(factory);
            if (name != 0) api.DeleteString(name);
            if (sensor == 0)
            {
                api.Uninitialize();
                initialized = false;
            }
        }
    }

    internal void Stop()
    {
        Release(accelerometer);
        accelerometer = 0;
        if (initialized) Api.Instance!.Uninitialize();
        initialized = attempted = false;
        nextOrientationCheck = 0;
        filter = default;
    }

    private static int ReadObject(nint instance, nint* output) =>
        ((delegate* unmanaged[Stdcall]<nint, nint*, int>)(*(nint**)instance)[FirstInspectableMethod])(instance, output);

    private static void Release(nint instance)
    {
        if (instance != 0) ((delegate* unmanaged[Stdcall]<nint, uint>)(*(nint**)instance)[2])(instance);
    }

    private static int GetDisplayRotation(nint window)
    {
        var monitor = Win32Native.MonitorFromWindow(window, Win32Native.MONITOR_DEFAULTTONEAREST);
        var info = new Win32Native.MONITORINFOEX { cbSize = Marshal.SizeOf<Win32Native.MONITORINFOEX>() };
        var mode = new DisplayMode { Size = (ushort)sizeof(DisplayMode) };
        return monitor != 0 && Win32Native.GetMonitorInfo(monitor, ref info) && EnumDisplaySettings(info.szDevice, -1, ref mode)
            ? (int)mode.Orientation : 0;
    }

    // DEVMODEW through dmDisplayOrientation. Reserve the complete public SDK structure.
    [StructLayout(LayoutKind.Explicit, Size = 220)]
    private struct DisplayMode
    {
        [FieldOffset(68)] public ushort Size;
        [FieldOffset(84)] public uint Orientation;
    }

    [DllImport("user32.dll", EntryPoint = "EnumDisplaySettingsW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplaySettings(string device, int mode, ref DisplayMode value);

    // Keep combase out of the executable's import table, as with OneCore speech.
    private sealed class Api(nint initialize, nint uninitialize, nint create, nint delete, nint factory)
    {
        internal static Api? Instance { get; } = Load();
        static Api() { }
        internal readonly delegate* unmanaged[Stdcall]<uint, int> Initialize = (delegate* unmanaged[Stdcall]<uint, int>)initialize;
        internal readonly delegate* unmanaged[Stdcall]<void> Uninitialize = (delegate* unmanaged[Stdcall]<void>)uninitialize;
        internal readonly delegate* unmanaged[Stdcall]<char*, int, nint*, int> CreateString = (delegate* unmanaged[Stdcall]<char*, int, nint*, int>)create;
        internal readonly delegate* unmanaged[Stdcall]<nint, int> DeleteString = (delegate* unmanaged[Stdcall]<nint, int>)delete;
        internal readonly delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int> GetFactory = (delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)factory;

        private static Api? Load()
        {
            if (!NativeLibrary.TryLoad("combase.dll", typeof(Api).Assembly, DllImportSearchPath.System32, out nint module))
                return null;
            if (NativeLibrary.TryGetExport(module, "RoInitialize", out nint initialize) &&
                NativeLibrary.TryGetExport(module, "RoUninitialize", out nint uninitialize) &&
                NativeLibrary.TryGetExport(module, "WindowsCreateString", out nint create) &&
                NativeLibrary.TryGetExport(module, "WindowsDeleteString", out nint delete) &&
                NativeLibrary.TryGetExport(module, "RoGetActivationFactory", out nint factory))
                return new(initialize, uninitialize, create, delete, factory);
            NativeLibrary.Free(module);
            return null;
        }
    }
}
