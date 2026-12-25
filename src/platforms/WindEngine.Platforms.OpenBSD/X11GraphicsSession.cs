using System.Runtime.InteropServices;
using WindEngine.App;
using WindEngine.Graphics.OpenGL;
using WindEngine.Graphics.OpenGL.Bindings;
using WindEngine.Graphics.Rendering;

namespace WindEngine.Platforms.OpenBSD;

internal sealed unsafe class X11GraphicsSession : IDisposable
{
    private const string GL = "libGL.so", Xlib = "libX11.so";
    private readonly nint display;
    private readonly nuint window;
    private nint context;
    private SwapInterval swapInterval;
    private bool defaultSync, adaptive;

    internal PresentationSupport Configure(PresentMode mode)
    {
        if (swapInterval == null) return new(PresentMode.PlatformDefault, PresentModes.None,
            PresentationControl.Unknown, Reason: "GLX_EXT_swap_control unavailable.");
        var modes = PresentModes.Synced | PresentModes.Immediate;
        if (adaptive) modes |= PresentModes.Adaptive;
        if (mode == PresentMode.PlatformDefault) mode = defaultSync ? PresentMode.Synced : PresentMode.Immediate;
        var selected = PresentationSupport.Choose(mode, modes);
        swapInterval(display, window, selected == PresentMode.Adaptive ? -1 : selected == PresentMode.Immediate ? 0 : 1);
        // GLX_EXT_swap_control has no success result.
        return PresentationSupport.Selected(selected, modes, PresentationControl.Requested);
    }
    private OpenGLApi api;
    private OpenGLGraphicsDriver driver;

    [StructLayout(LayoutKind.Sequential)]
    private struct VisualInfo
    {
        internal nint Visual;
        internal nuint Id;
        internal int Screen, Depth, Class;
        internal nuint RedMask, GreenMask, BlueMask;
        internal int ColormapSize, BitsPerRgb;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct WindowAttributes
    {
        internal nuint BackgroundPixmap, BackgroundPixel, BorderPixmap, BorderPixel;
        internal int BitGravity, WindowGravity, BackingStore;
        internal nuint BackingPlanes, BackingPixel;
        internal int SaveUnder;
        internal nint EventMask, DoNotPropagateMask;
        internal int OverrideRedirect;
        internal nuint Colormap, Cursor;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct WindowInfo
    {
        internal int X, Y, Width, Height, Border, Depth;
        internal nint Visual;
        internal nuint Root;
        internal int Class, BitGravity, WindowGravity, BackingStore;
        internal nuint BackingPlanes, BackingPixel;
        internal int SaveUnder;
        internal nuint Colormap;
        internal int MapInstalled, MapState;
        internal nint AllEventMasks, YourEventMask, DoNotPropagateMask;
        internal int OverrideRedirect;
        internal nint Screen;
    }

    internal static nuint CreateWindow(nint display, int screen, nuint root, int x, int y, int width, int height, out nuint colormap)
    {
        int* attributes = stackalloc int[] { 4, 5, 8, 1, 9, 1, 10, 1, 12, 16, 0 };
        VisualInfo* visual = glXChooseVisual(display, screen, attributes);
        if (visual == null) throw new PlatformNotSupportedException("Xenocara found no double-buffered GLX visual.");
        colormap = 0;
        try
        {
            colormap = XCreateColormap(display, root, visual->Visual, 0);
            if (colormap == 0) throw new InvalidOperationException("Cannot create a GLX colormap.");
            WindowAttributes desired = new() { Colormap = colormap };
            return XCreateWindow(display, root, x, y, (uint)width, (uint)height, 0,
                visual->Depth, 1, visual->Visual, (1u << 13) | (1u << 3), &desired);
        }
        finally { X11.XFree((nint)visual); }
    }

    internal X11GraphicsSession(OpenBSDHost host, nint display, int screen, nuint window)
    {
        this.display = display;
        this.window = window;
        if (XGetWindowAttributes(display, window, out var info) == 0) throw new InvalidOperationException("Cannot query X11 window visual.");
        VisualInfo template = new() { Id = X11.XVisualIDFromVisual(info.Visual), Screen = screen };
        nint visual = XGetVisualInfo(display, 3, &template, out int count);
        if (visual == 0) throw new PlatformNotSupportedException("No matching Xenocara GLX visual.");
        try
        {
            if (count == 0 || glXGetConfig(display, visual, 5, out int doubleBuffer) != 0 || doubleBuffer == 0)
                throw new PlatformNotSupportedException("Selected visual does not support double-buffered GLX.");
            context = glXCreateContext(display, visual, 0, 1);
            if (context == 0 || glXMakeCurrent(display, window, context) == 0)
                throw new PlatformNotSupportedException("Could not make a Xenocara GLX context current.");
            api = OpenGLApi.GetApi(glXGetProcAddressARB);
            driver = new OpenGLGraphicsDriver(host, api);
            defaultSync = host.VerticalSync;
            nint swap = glXGetProcAddressARB("glXSwapIntervalEXT");
            var extensions = (Marshal.PtrToStringAnsi(glXQueryExtensionsString(display, screen)) ?? "").Split(' ');
            if (swap != 0 && extensions.Contains("GLX_EXT_swap_control"))
            {
                swapInterval = Marshal.GetDelegateForFunctionPointer<SwapInterval>(swap);
                adaptive = extensions.Contains("GLX_EXT_swap_control_tear");
                Configure(PresentMode.PlatformDefault);
            }
        }
        catch (Exception error) { throw DisposalBatch.Preserve(error, Dispose); }
        finally { X11.XFree(visual); }
    }

    internal IGraphicsDriver Driver => driver;
    internal (int, int) Size(int width, int height) => (width, height);
    internal void SizeChanged() => driver.OnDrawableSizeChanged();
    internal void Present() { driver.Present(); glXSwapBuffers(display, window); }

    public void Dispose()
    {
        var batch = new DisposalBatch();
        batch.Dispose(driver);
        batch.Dispose(api);
        if (context != 0)
        {
            glXMakeCurrent(display, 0, 0);
            glXDestroyContext(display, context);
            context = 0;
        }
        driver = null;
        api = null;
        batch.ThrowIfFailed();
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void SwapInterval(nint display, nuint drawable, int interval);
    [DllImport(Xlib, EntryPoint = "XFreeColormap")] internal static extern int FreeColormap(nint display, nuint colormap);
    [DllImport(Xlib)] private static extern int XGetWindowAttributes(nint display, nuint window, out WindowInfo result);
    [DllImport(Xlib)] private static extern nuint XCreateColormap(nint display, nuint root, nint visual, int allocation);
    [DllImport(Xlib)] private static extern nuint XCreateWindow(nint display, nuint root, int x, int y, uint width, uint height,
        uint border, int depth, uint windowClass, nint visual, nuint mask, WindowAttributes* attributes);
    [DllImport(Xlib)] private static extern nint XGetVisualInfo(nint display, nint mask, VisualInfo* visual, out int count);
    [DllImport(GL)] private static extern VisualInfo* glXChooseVisual(nint display, int screen, int* attributes);
    [DllImport(GL)] private static extern int glXGetConfig(nint display, nint visual, int attribute, out int value);
    [DllImport(GL)] private static extern nint glXCreateContext(nint display, nint visual, nint share, int direct);
    [DllImport(GL)] private static extern int glXMakeCurrent(nint display, nuint drawable, nint context);
    [DllImport(GL)] private static extern void glXDestroyContext(nint display, nint context);
    [DllImport(GL)] private static extern void glXSwapBuffers(nint display, nuint drawable);
    [DllImport(GL)] private static extern nint glXGetProcAddressARB([MarshalAs(UnmanagedType.LPStr)] string name);
    [DllImport(GL)] private static extern nint glXQueryExtensionsString(nint display, int screen);
}
