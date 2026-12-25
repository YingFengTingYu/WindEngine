using System.Runtime.InteropServices;
using WindEngine.App;
using static Libnx.Nx;

namespace WindEngine.Platforms.Switch.Homebrew;

internal static unsafe partial class SwitchNative
{
    // Mesa EGL and the engine's Deko3D renderer are separate from libnx.
    private static nint display, surface, context;
    private static bool canDisableSync;

    internal static PresentationSupport ConfigureSwapInterval(PresentMode mode)
    {
        int interval = mode == PresentMode.Immediate && canDisableSync ? 0 : 1;
        if (eglSwapInterval(display, interval) == 0)
            return new(PresentMode.PlatformDefault, PresentModes.None, PresentationControl.Rejected,
                Reason: "Switch EGL rejected the interval.");
        return new(interval == 1 ? PresentMode.Synced : PresentMode.Immediate,
            canDisableSync ? PresentModes.Synced | PresentModes.Immediate : PresentModes.Synced,
            PresentationControl.Requested, interval == 1 ? TearingPolicy.Disallowed : TearingPolicy.Unknown,
            "The window system can override the requested EGL interval.");
    }

    internal static int InitializeOpenGL(int width, int height)
    {
        var window = nwindowGetDefault();
        uint result = nwindowSetDimensions(window, (uint)width, (uint)height);
        if (result != 0)
        {
            Console.Error.WriteLine($"[WIND-NX] window.error={result}");
            return 0;
        }
        if (OpenGraphics(window))
        {
            Console.WriteLine("[WIND-NX] egl.ready=1");
            return 1;
        }
        Console.Error.WriteLine($"[WIND-NX] egl.error={eglGetError()}");
        ShutdownOpenGL();
        return 0;
    }

    private static bool OpenGraphics(Libnx.NWindow* window)
    {
        const int OpenGL = 0x30A2, None = 0x3038, SurfaceType = 0x3033, WindowBit = 4,
            RenderableType = 0x3040, OpenGLBit = 8, Red = 0x3024, Green = 0x3023, Blue = 0x3022,
            Alpha = 0x3021, Depth = 0x3025, Stencil = 0x3026, Profile = 0x30FD, Core = 1,
            Major = 0x3098, Minor = 0x30FB;
        display = eglGetDisplay(0);
        if (display == 0 || eglInitialize(display, null, null) == 0 || eglBindAPI(OpenGL) == 0) return false;
        int* attributes = stackalloc int[] { SurfaceType, WindowBit, RenderableType, OpenGLBit,
            Red, 8, Green, 8, Blue, 8, Alpha, 8, Depth, 24, Stencil, 0, None };
        nint config;
        int count;
        if (eglChooseConfig(display, attributes, &config, 1, &count) == 0 || count != 1) return false;
        int minimum;
        canDisableSync = eglGetConfigAttrib(display, config, 0x303B /* EGL_MIN_SWAP_INTERVAL */, &minimum) != 0 && minimum == 0;
        surface = eglCreateWindowSurface(display, config, window, null);
        if (surface == 0) return false;
        int* version = stackalloc int[] { Profile, Core, Major, 4, Minor, 3, None };
        context = eglCreateContext(display, config, 0, version);
        if (context == 0)
        {
            version[3] = 3;
            version[5] = 2;
            context = eglCreateContext(display, config, 0, version);
        }
        return context != 0 && eglMakeCurrent(display, surface, surface, context) != 0 && eglSwapInterval(display, 1) != 0;
    }

    internal static void ShutdownOpenGL()
    {
        if (display == 0) return;
        eglMakeCurrent(display, 0, 0, 0);
        if (context != 0) eglDestroyContext(display, context);
        if (surface != 0) eglDestroySurface(display, surface);
        eglTerminate(display);
        context = surface = display = 0;
    }

    internal static int Present() => eglSwapBuffers(display, surface);
    [DllImport("__Internal")] private static extern nint eglGetDisplay(nint id);
    [DllImport("__Internal")] private static extern int eglInitialize(nint d, int* major, int* minor);
    [DllImport("__Internal")] private static extern int eglBindAPI(int api);
    [DllImport("__Internal")] private static extern int eglChooseConfig(nint d, int* attributes, nint* config, int size, int* count);
    [DllImport("__Internal")] private static extern nint eglCreateWindowSurface(nint d, nint config, Libnx.NWindow* window, int* attributes);
    [DllImport("__Internal")] private static extern nint eglCreateContext(nint d, nint config, nint shared, int* attributes);
    [DllImport("__Internal")] private static extern int eglMakeCurrent(nint d, nint draw, nint read, nint ctx);
    [DllImport("__Internal")] private static extern int eglGetConfigAttrib(nint d, nint config, int attribute, int* value);
    [DllImport("__Internal")] private static extern int eglSwapInterval(nint d, int interval);
    [DllImport("__Internal")] private static extern int eglSwapBuffers(nint d, nint s);
    [DllImport("__Internal")] private static extern int eglDestroyContext(nint d, nint ctx);
    [DllImport("__Internal")] private static extern int eglDestroySurface(nint d, nint s);
    [DllImport("__Internal")] private static extern int eglTerminate(nint d);
    [DllImport("__Internal")] private static extern int eglGetError();
    [DllImport("__Internal", EntryPoint = "eglGetProcAddress")]
    internal static extern nint GetProcAddress([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport("__Internal", EntryPoint = "wind_dk_present")]
    internal static extern int PresentDeko3d();
}
