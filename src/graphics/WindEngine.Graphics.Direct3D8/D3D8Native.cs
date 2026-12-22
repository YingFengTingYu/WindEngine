using System.Runtime.InteropServices;

namespace WindEngine.Graphics.Direct3D8;

// D3D8 COM interfaces have their own vtables and presentation structures.
// All resource handles passed here are borrowed unless returned by a Create/Get method.
internal static unsafe class D3D8Native
{
    internal const int DeviceLost = unchecked((int)0x88760868);
    internal const int DeviceNotReset = unchecked((int)0x88760869);
    internal const int Argb = 21, Rgb565 = 23, Argb1555 = 25, Argb4444 = 26;
    internal const int Dxt1 = 0x31545844, Dxt3 = 0x33545844, Dxt5 = 0x35545844;
    internal const int Ati1 = D3DLegacyTexture.Ati1, Ati2 = D3DLegacyTexture.Ati2;
    internal const int VertexFormat = 0x004 | 0x040 | 0x100; // XYZRHW, diffuse, TEX1

    [StructLayout(LayoutKind.Sequential)]
    internal struct Presentation
    {
        internal int Width, Height, Format, Count, Multisample, SwapEffect;
        internal nint Window;
        internal int Windowed, AutoDepth, DepthFormat, Flags, RefreshRate, Interval;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Caps
    {
        internal uint DeviceType, Adapter, Caps1, Caps2, Caps3, Intervals, Cursor, Device, Misc, Raster;
        internal uint ZCompare, SourceBlend, DestinationBlend, AlphaCompare, Shade, Texture, Filter;
        internal uint CubeFilter, VolumeFilter, Address, VolumeAddress, Line;
        internal int MaxWidth, MaxHeight, MaxVolume, MaxRepeat, MaxAspect;
        private fixed uint remaining[18];
        internal uint MaxPrimitives, MaxVertexIndex, MaxStreams, MaxStride;
        internal uint VertexShader, VertexConstants, PixelShader;
        internal float MaxPixelShaderValue;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct LockedRect
    {
        internal int Pitch;
        internal byte* Bits;
    }

    internal static void Check(int hr, string operation)
    {
        if (hr < 0) throw new InvalidOperationException($"Direct3D 8 {operation} failed (0x{hr:X8}).");
    }

    private static void* Slot(nint instance, int index) => (*(void***)instance)[index];

    internal static void Release(ref nint handle)
    {
        nint value = handle;
        handle = 0;
        if (value != 0) ((delegate* unmanaged[Stdcall]<nint, uint>)Slot(value, 2))(value);
    }

    internal static nint Open(out nint library, out uint version)
    {
#if WINDENGINE_WINDOWS_LEGACY
        // Desktop CLR 2 has no RuntimeInformation. Its only 32-bit process architecture is x86.
        if (IntPtr.Size != 4)
#else
        if (RuntimeInformation.ProcessArchitecture != Architecture.X86)
#endif
            throw new PlatformNotSupportedException("Direct3D 8 requires an x86 process.");
        if (!NativeLibrary.TryLoad(Path.Combine(Environment.SystemDirectory, "d3d8.dll"), out library))
            throw new PlatformNotSupportedException("Direct3D 8 requires the system d3d8.dll runtime.");
        if (!NativeLibrary.TryGetExport(library, "Direct3DCreate8", out var proc))
            throw new PlatformNotSupportedException("Direct3DCreate8 is unavailable.");
        var create = (delegate* unmanaged[Stdcall]<uint, nint>)proc;
        nint api = create(220);
        version = 810;
        if (api == 0)
        {
            api = create(120);
            version = 800;
        }
        return api != 0 ? api : throw new NotSupportedException("Direct3D 8 could not be initialized.");
    }

    internal static int DisplayFormat(nint api)
    {
        int* mode = stackalloc int[4];
        Check(((delegate* unmanaged[Stdcall]<nint, int, int*, int>)Slot(api, 8))(api, 0, mode), "GetAdapterDisplayMode");
        return mode[3];
    }

    internal static bool Supports(nint api, int display, int usage, int format)
        => ((delegate* unmanaged[Stdcall]<nint, int, int, int, int, int, int, int>)Slot(api, 10))
            (api, 0, 1, display, usage, 3, format) >= 0; // HAL, texture

    internal static nint CreateDevice(nint api, Presentation presentation)
    {
        nint device = 0;
        // Pretransformed 2D vertices do not require hardware transform and lighting.
        Check(((delegate* unmanaged[Stdcall]<nint, int, int, nint, int, Presentation*, nint*, int>)Slot(api, 15))
            (api, 0, 1, presentation.Window, 0x20, &presentation, &device), "CreateDevice");
        return device;
    }

    internal static Caps GetCaps(nint device)
    {
        Caps caps = default;
        Check(((delegate* unmanaged[Stdcall]<nint, Caps*, int>)Slot(device, 7))(device, &caps), "GetDeviceCaps");
        return caps;
    }

    internal static int CooperativeLevel(nint device) => ((delegate* unmanaged[Stdcall]<nint, int>)Slot(device, 3))(device);
    internal static uint Available(nint device) => ((delegate* unmanaged[Stdcall]<nint, uint>)Slot(device, 4))(device);
    internal static int Reset(nint device, Presentation presentation)
        => ((delegate* unmanaged[Stdcall]<nint, Presentation*, int>)Slot(device, 14))(device, &presentation);
    internal static int Present(nint device)
        => ((delegate* unmanaged[Stdcall]<nint, nint, nint, nint, nint, int>)Slot(device, 15))(device, 0, 0, 0, 0);

    internal static int CreateSwapChain(nint device, Presentation presentation, out nint chain, out nint surface)
    {
        nint result = 0, backBuffer = 0;
        int hr = ((delegate* unmanaged[Stdcall]<nint, Presentation*, nint*, int>)Slot(device, 13))
            (device, &presentation, &result);
        if (hr >= 0)
            hr = ((delegate* unmanaged[Stdcall]<nint, int, int, nint*, int>)Slot(result, 4))
                (result, 0, 0, &backBuffer);
        chain = result;
        surface = backBuffer;
        return hr;
    }

    internal static int PresentSwapChain(nint chain)
        => ((delegate* unmanaged[Stdcall]<nint, nint, nint, nint, nint, int>)Slot(chain, 3))(chain, 0, 0, 0, 0);

    internal static int CreateTexture(nint device, int width, int height, int levels, int format, bool target, out nint texture)
    {
        nint result = 0;
        int hr = ((delegate* unmanaged[Stdcall]<nint, int, int, int, int, int, int, nint*, int>)Slot(device, 20))
            (device, width, height, levels, target ? 1 : 0, format, target ? 0 : 1, &result);
        texture = result;
        return hr;
    }

    internal static nint Surface(nint texture)
    {
        nint surface = 0;
        Check(((delegate* unmanaged[Stdcall]<nint, int, nint*, int>)Slot(texture, 15))(texture, 0, &surface), "GetSurfaceLevel");
        return surface;
    }

    internal static nint CurrentTarget(nint device)
    {
        nint surface = 0;
        Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(device, 32))(device, &surface), "GetRenderTarget");
        return surface;
    }

    internal static void SetSurface(nint device, nint surface) =>
        Check(((delegate* unmanaged[Stdcall]<nint, nint, nint, int>)Slot(device, 31))(device, surface, 0), "SetRenderTarget");

    internal static void Target(nint device, nint surface, int width, int height)
    {
        SetSurface(device, surface);
        int* viewport = stackalloc int[6] { 0, 0, width, height, 0, 0x3f800000 };
        Check(((delegate* unmanaged[Stdcall]<nint, int*, int>)Slot(device, 40))(device, viewport), "SetViewport");
    }

    internal static nint Staging(nint device, int width, int height, int format)
    {
        nint surface = 0;
        Check(((delegate* unmanaged[Stdcall]<nint, int, int, int, nint*, int>)Slot(device, 27))
            (device, width, height, format, &surface), "CreateImageSurface");
        return surface;
    }

    internal static void Copy(nint device, nint source, nint destination)
        => Check(((delegate* unmanaged[Stdcall]<nint, nint, nint, int, nint, nint, int>)Slot(device, 28))
            (device, source, 0, 0, destination, 0), "CopyRects");

    internal static LockedRect Lock(nint resource, int level, bool read)
    {
        LockedRect rect = default;
        int flags = read ? 0x10 : 0;
        int hr = level < 0
            ? ((delegate* unmanaged[Stdcall]<nint, LockedRect*, nint, int, int>)Slot(resource, 9))(resource, &rect, 0, flags)
            : ((delegate* unmanaged[Stdcall]<nint, int, LockedRect*, nint, int, int>)Slot(resource, 16))(resource, level, &rect, 0, flags);
        Check(hr, "LockRect");
        return rect;
    }

    internal static void Unlock(nint resource, int level)
        => Check(level < 0 ? ((delegate* unmanaged[Stdcall]<nint, int>)Slot(resource, 10))(resource)
            : ((delegate* unmanaged[Stdcall]<nint, int, int>)Slot(resource, 17))(resource, level), "UnlockRect");

    internal static void Begin(nint device)
        => Check(((delegate* unmanaged[Stdcall]<nint, int>)Slot(device, 34))(device), "BeginScene");
    internal static void End(nint device)
        => Check(((delegate* unmanaged[Stdcall]<nint, int>)Slot(device, 35))(device), "EndScene");
    internal static void Clear(nint device, uint color)
        => Check(((delegate* unmanaged[Stdcall]<nint, int, nint, int, uint, float, int, int>)Slot(device, 36))
            (device, 0, 0, 1, color, 1, 0), "Clear");
    internal static void State(nint device, int state, int value)
        => Check(((delegate* unmanaged[Stdcall]<nint, int, int, int>)Slot(device, 50))(device, state, value), "SetRenderState");
    internal static void Texture(nint device, nint texture)
        => Check(((delegate* unmanaged[Stdcall]<nint, int, nint, int>)Slot(device, 61))(device, 0, texture), "SetTexture");
    internal static void Stage(nint device, int state, int value)
        => Check(((delegate* unmanaged[Stdcall]<nint, int, int, int, int>)Slot(device, 63))(device, 0, state, value), "SetTextureStageState");
    internal static void SetFormat(nint device)
        => Check(((delegate* unmanaged[Stdcall]<nint, int, int>)Slot(device, 76))(device, VertexFormat), "SetVertexShader");

    internal static nint TryCreateBuffer(nint device, int bytes)
    {
        nint buffer = 0;
        int hr = ((delegate* unmanaged[Stdcall]<nint, int, int, int, int, nint*, int>)Slot(device, 23))
            (device, bytes, 0x208, VertexFormat, 0, &buffer); // DYNAMIC | WRITEONLY, DEFAULT
        return hr >= 0 ? buffer : 0;
    }

    internal static int Stream(nint device, nint buffer, int stride)
        => ((delegate* unmanaged[Stdcall]<nint, int, nint, int, int>)Slot(device, 83))(device, 0, buffer, stride);

    internal static bool DrawBuffer(nint device, nint buffer, void* vertices, int count, int stride)
    {
        int bytes = count * stride;
        void* data = null;
        int hr = ((delegate* unmanaged[Stdcall]<nint, int, int, void**, int, int>)Slot(buffer, 11))(buffer, 0, bytes, &data, 0x2000);
        if (hr < 0) return false;
        new ReadOnlySpan<byte>(vertices, bytes).CopyTo(new Span<byte>(data, bytes));
        if (((delegate* unmanaged[Stdcall]<nint, int>)Slot(buffer, 12))(buffer) < 0 || Stream(device, buffer, stride) < 0) return false;
        return ((delegate* unmanaged[Stdcall]<nint, int, int, int, int>)Slot(device, 70))(device, 4, 0, count / 3) >= 0;
    }

    internal static void DrawUser(nint device, void* vertices, int count, int stride)
        => Check(((delegate* unmanaged[Stdcall]<nint, int, int, void*, int, int>)Slot(device, 72))
            (device, 4, count / 3, vertices, stride), "DrawPrimitiveUP");
}
