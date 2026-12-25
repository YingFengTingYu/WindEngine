using System.Runtime.InteropServices;
using WindEngine.App;

namespace WindEngine.Platforms.NetBSD;

internal sealed unsafe partial class EglWindow : IDisposable
{
    private const string Lib = "/usr/X11R7/lib/libEGL.so.0";
    private const int None = 0x3038, NativeVisualId = 0x302E, Width = 0x3057, Height = 0x3056;
    private readonly nint display;
    private nint context, surface;
    private bool initialized;
    private readonly bool defaultSync;
    private int minInterval, maxInterval;
    private bool knownRange;

    internal PresentationSupport Configure(PresentMode mode)
    {
        bool sync = mode == PresentMode.PlatformDefault ? defaultSync : mode != PresentMode.Immediate;
        int interval = sync ? 1 : 0;
        if (knownRange) interval = Math.Clamp(interval, minInterval, maxInterval);
        if (eglSwapInterval(display, interval) == 0)
            return new(PresentMode.PlatformDefault, PresentModes.None, PresentationControl.Rejected,
                Reason: "eglSwapInterval failed.");
        var available = (minInterval == 0 ? PresentModes.Immediate : PresentModes.None) |
            (maxInterval >= 1 ? PresentModes.Synced : PresentModes.None);
        return PresentationSupport.Selected(interval == 0 ? PresentMode.Immediate : PresentMode.Synced,
            knownRange ? available : PresentModes.None, knownRange ? PresentationControl.Applied : PresentationControl.Requested);
    }

    public EglWindow(nint nativeDisplay, nuint window, nuint visual, bool desktop, bool allowEs2, bool vsync)
    {
        display = eglGetDisplay(nativeDisplay);
        const string target = "this X11 visual";
        try
        {
            if (display == 0 || eglInitialize(display, out _, out _) == 0) throw Error("eglInitialize");
            initialized = true;
            if (eglBindAPI(desktop ? 0x30A2u : 0x30A0u) == 0)
                throw Error(desktop ? "eglBindAPI(EGL_OPENGL_API)" : "eglBindAPI(EGL_OPENGL_ES_API)");
            if (desktop)
            {
                if (!TryCreate(window, visual, true, 4, 3) && !TryCreate(window, visual, true, 3, 3) &&
                    !TryCreate(window, visual, true, 3, 2) && !TryCreate(window, visual, true, 1, 1))
                    throw new NotSupportedException($"EGL cannot create an OpenGL context on {target}.");
            }
            else if (!TryCreate(window, visual, false, 3, 0))
            {
                if (!allowEs2) throw new NotSupportedException($"EGL cannot create a GLES 3 window on {target}.");
                if (!TryCreate(window, visual, false, 2, 0))
                {
                    if (!TryCreate(window, visual, false, 1, 0))
                        throw new NotSupportedException($"EGL cannot create a GLES window on {target}.");
                }
            }
            defaultSync = vsync;
            if (eglSwapInterval(display, vsync ? 1 : 0) == 0) throw Error("eglSwapInterval");
        }
        catch { Dispose(); throw; }
    }

    private bool TryCreate(nuint window, nuint visual, bool desktop, int major, int minor)
    {
        // Request window RGBA with depth; select the X11 window's actual visual to avoid BadMatch.
        int* attributes = stackalloc int[] { 0x3033, 4, 0x3040, desktop ? 8 : major == 3 ? 0x40 : major == 1 ? 1 : 4,
            0x3024, major == 1 ? 5 : 8, 0x3023, major == 1 ? 6 : 8, 0x3022, major == 1 ? 5 : 8, 0x3025, major == 1 ? 0 : 16, None };
        if (eglChooseConfig(display, attributes, null, 0, out int count) == 0 || count <= 0) return false;
        var configs = new nint[count];
        fixed (nint* buffer = configs)
            if (eglChooseConfig(display, attributes, buffer, count, out count) == 0) return false;
        int* rendering = stackalloc int[] { 0x3098, major, None, 0, 0, 0, None };
        if (desktop && major == 1) rendering[0] = None; // Default compatibility context.
        else if (desktop)
        {
            rendering[2] = 0x30FB; // EGL_CONTEXT_MINOR_VERSION
            rendering[3] = minor;
            rendering[4] = 0x30FD; // EGL_CONTEXT_OPENGL_PROFILE_MASK
            rendering[5] = 1;      // EGL_CONTEXT_OPENGL_CORE_PROFILE_BIT
        }
        for (int i = 0; i < count; i++)
        {
            nint config = configs[i];
            if (eglGetConfigAttrib(display, config, NativeVisualId, out int id) == 0 || (nuint)(uint)id != visual) continue;
            // Let WindEngine control MSAA through its own attachments and resolves.
            if (eglGetConfigAttrib(display, config, 0x3032, out int sampleBuffers) == 0 || sampleBuffers != 0) continue;
            surface = eglCreateWindowSurface(display, config, window, null);
            if (surface == 0) continue;
            context = eglCreateContext(display, config, 0, rendering);
            if (context != 0 && eglMakeCurrent(display, surface, surface, context) != 0)
            {
                knownRange = eglGetConfigAttrib(display, config, 0x303B, out minInterval) != 0 &&
                    eglGetConfigAttrib(display, config, 0x303C, out maxInterval) != 0 && minInterval <= maxInterval;
                return true;
            }
            if (context != 0) { eglDestroyContext(display, context); context = 0; }
            eglDestroySurface(display, surface);
            surface = 0;
        }
        return false;
    }

    public nint GetProcAddress(string name) => eglGetProcAddress(name);

    public (int Width, int Height) Size(int width, int height) =>
        eglQuerySurface(display, surface, Width, out int actualWidth) != 0 &&
        eglQuerySurface(display, surface, Height, out int actualHeight) != 0 &&
        actualWidth > 0 && actualHeight > 0 ? (actualWidth, actualHeight) : (width, height);

    public void Swap()
    {
        if (eglSwapBuffers(display, surface) == 0) throw Error("eglSwapBuffers");
    }

    public void Dispose()
    {
        if (initialized)
        {
            eglMakeCurrent(display, 0, 0, 0);
            if (context != 0) eglDestroyContext(display, context);
            if (surface != 0) eglDestroySurface(display, surface);
            eglTerminate(display);
            initialized = false;
        }
    }

    private static Exception Error(string step) => new GraphicsDeviceException($"{step} failed (EGL 0x{eglGetError():X4}).");
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] private static extern nint eglGetDisplay(nint display);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] private static extern uint eglInitialize(nint display, out int major, out int minor);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] private static extern uint eglBindAPI(uint api);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] private static extern uint eglChooseConfig(nint display, int* attrs, nint* configs, int max, out int count);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] private static extern uint eglGetConfigAttrib(nint display, nint config, int name, out int value);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] private static extern nint eglCreateWindowSurface(nint display, nint config, nuint window, int* attrs);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] private static extern nint eglCreateContext(nint display, nint config, nint share, int* attrs);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] private static extern uint eglMakeCurrent(nint display, nint draw, nint read, nint context);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] private static extern uint eglSwapInterval(nint display, int interval);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] private static extern uint eglSwapBuffers(nint display, nint surface);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] private static extern uint eglQuerySurface(nint display, nint surface, int name, out int value);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] private static extern uint eglDestroyContext(nint display, nint context);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] private static extern uint eglDestroySurface(nint display, nint surface);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] private static extern uint eglTerminate(nint display);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] private static extern int eglGetError();
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] private static extern nint eglGetProcAddress([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
}
