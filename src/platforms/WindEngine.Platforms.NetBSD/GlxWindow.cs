using System.Runtime.InteropServices;

namespace WindEngine.Platforms.NetBSD;

internal sealed unsafe class GlxWindow : IDisposable
{
    private const string Gl = "/usr/X11R7/lib/libGL.so.3";
    private readonly nint display;
    private readonly nuint window;
    private nint context;

    internal GlxWindow(nint display, nuint window, nuint visual, bool vsync)
    {
        this.display = display;
        this.window = window;
        if (glXQueryVersion(display, out int major, out int minor) == 0 ||
            major < 1 || (major == 1 && minor < 3))
            throw new PlatformNotSupportedException("GLX 1.3 is required.");
        int screen = X11.XDefaultScreen(display);
        int* attributes = stackalloc int[] { 0x8010, 1, 0x8011, 1, 5, 1, 8, 8, 9, 8, 10, 8, 0 };
        nint* configs = glXChooseFBConfig(display, screen, attributes, out int count);
        if (configs == null) throw new PlatformNotSupportedException("No GLX framebuffer configurations.");
        try
        {
            for (int i = 0; i < count; ++i)
            {
                if (glXGetFBConfigAttrib(display, configs[i], 0x800b, out int id) != 0 ||
                    (nuint)(uint)id != visual) continue;
                context = glXCreateNewContext(display, configs[i], 0x8014, 0, 1);
                if (context != 0) break;
            }
        }
        finally { X11.XFree((nint)configs); }
        try
        {
            if (context == 0 || glXMakeCurrent(display, window, context) == 0)
                throw new PlatformNotSupportedException("GLX could not initialize an OpenGL window.");
            nint str = GetProcAddress("glGetString");
            string version = str == 0 ? null : Marshal.PtrToStringAnsi(Marshal.GetDelegateForFunctionPointer<GetString>(str)(0x1f02));
            if (!Version.TryParse(version?.Split(' ')[0], out var actual) || actual < new Version(3, 3))
                throw new PlatformNotSupportedException($"GLX needs OpenGL 3.3 or higher (found {version}).");
            string extensions = Marshal.PtrToStringAnsi(glXQueryExtensionsString(display, screen));
            if (extensions?.Split(' ').Contains("GLX_EXT_swap_control") == true && GetProcAddress("glXSwapIntervalEXT") is nint swap && swap != 0)
                Marshal.GetDelegateForFunctionPointer<SwapInterval>(swap)(display, window, vsync ? 1 : 0);
        }
        catch { Dispose(); throw; }
    }

    internal nint GetProcAddress(string name) => glXGetProcAddressARB(name);
    internal void Swap() => glXSwapBuffers(display, window);
    public void Dispose()
    {
        if (context == 0) return;
        glXMakeCurrent(display, 0, 0);
        glXDestroyContext(display, context);
        context = 0;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate nint GetString(uint name);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void SwapInterval(nint display, nuint window, int interval);
    [DllImport(Gl)] private static extern int glXQueryVersion(nint display, out int major, out int minor);
    [DllImport(Gl)] private static extern nint* glXChooseFBConfig(nint display, int screen, int* attributes, out int count);
    [DllImport(Gl)] private static extern int glXGetFBConfigAttrib(nint display, nint config, int attribute, out int value);
    [DllImport(Gl)] private static extern nint glXCreateNewContext(nint display, nint config, int type, nint share, int direct);
    [DllImport(Gl)] private static extern int glXMakeCurrent(nint display, nuint window, nint context);
    [DllImport(Gl)] private static extern void glXDestroyContext(nint display, nint context);
    [DllImport(Gl)] private static extern void glXSwapBuffers(nint display, nuint window);
    [DllImport(Gl)] private static extern nint glXQueryExtensionsString(nint display, int screen);
    [DllImport(Gl)] private static extern nint glXGetProcAddressARB([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
}
