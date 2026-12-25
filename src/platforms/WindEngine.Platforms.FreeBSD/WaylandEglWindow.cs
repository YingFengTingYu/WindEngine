using System.Runtime.InteropServices;

namespace WindEngine.Platforms.FreeBSD;

// wl_egl_window translates the configured surface size into the EGL drawable size.
// The caller owns the WaylandWindow and must keep it alive until after disposal here.
internal sealed partial class WaylandEglWindow : IDisposable
{
    private const string Lib = "libwayland-egl.so.1";
    private readonly EglWindow egl;
    private nint nativeWindow;
    private int width, height;

    public WaylandEglWindow(WaylandWindow window, bool desktop, bool allowEs2, bool vsync)
    {
        width = window.PixelWidth;
        height = window.PixelHeight;
        nativeWindow = wl_egl_window_create(window.Surface, width, height);
        if (nativeWindow == 0) throw new GraphicsDeviceException("Could not create a Wayland EGL window.");
        try { egl = new EglWindow(window.Display, (nuint)nativeWindow, null, desktop, allowEs2, vsync); }
        catch
        {
            wl_egl_window_destroy(nativeWindow);
            nativeWindow = 0;
            throw;
        }
    }

    public nint GetProcAddress(string name) => egl.GetProcAddress(name);
    // EGL may still report the old buffer until the first swap at the new size.
    public (int Width, int Height) Size => (width, height);
    public void Swap() => egl.Swap();
    internal App.PresentationSupport Configure(App.PresentMode mode) => egl.Configure(mode);

    public bool Resize(int nextWidth, int nextHeight)
    {
        if (nextWidth == width && nextHeight == height) return false;
        width = nextWidth;
        height = nextHeight;
        wl_egl_window_resize(nativeWindow, width, height, 0, 0);
        return true;
    }

    public void Dispose()
    {
        if (nativeWindow == 0) return;
        try { egl.Dispose(); }
        finally
        {
            wl_egl_window_destroy(nativeWindow);
            nativeWindow = 0;
        }
    }

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] private static extern nint wl_egl_window_create(nint surface, int width, int height);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] private static extern void wl_egl_window_destroy(nint window);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] private static extern void wl_egl_window_resize(nint window, int width, int height, int dx, int dy);
}
