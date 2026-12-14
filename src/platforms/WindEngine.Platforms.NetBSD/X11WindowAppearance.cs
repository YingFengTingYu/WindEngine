using WindEngine.Input;
using System.Runtime.InteropServices;
using System.Text;
using StbImageSharp;

namespace WindEngine.Platforms.NetBSD;

internal sealed unsafe class X11WindowAppearance(nint display, nuint window) : IDisposable
{
    private readonly Dictionary<MouseCursorType, nuint> defaults = new();
    private CursorRequest current;
    private nuint custom;
    private bool? hasXcursor;
    private bool disposed;

    internal void SetTitle(string title)
    {
        title ??= "WindEngine";
        // Retain WM_NAME for legacy readers; EWMH consumers use the UTF-8 property.
        X11.XStoreName(display, window, title);
        nuint name = X11.XInternAtom(display, "_NET_WM_NAME", 0);
        nuint utf8 = X11.XInternAtom(display, "UTF8_STRING", 0);
        byte[] bytes = Encoding.UTF8.GetBytes(title);
        fixed (byte* data = bytes)
            Native.XChangeProperty(display, window, name, utf8, 8, 0, data, bytes.Length);
    }

    internal void SetIcon(ReadOnlyMemory<byte> encoded, int width, int height)
    {
        if (!TryDecode(encoded, width, height, 2048, out byte[] rgba)) return;
        int w = width, h = height;
        nint maximum = Native.XExtendedMaxRequestSize(display);
        if (maximum == 0) maximum = Native.XMaxRequestSize(display);
        // A window manager needs display-size icons, not full-sized game textures.
        while (w > 256 || h > 256 || (long)w * h + 10 > (long)maximum)
        {
            if (w == 1 && h == 1) return;
            (w, h) = (Math.Max(1, w / 2), Math.Max(1, h / 2));
        }
        var property = new nuint[2 + w * h];
        property[0] = (nuint)w;
        property[1] = (nuint)h;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                property[2 + y * w + x] = Pixel(rgba, ((y * height / h) * width + x * width / w) * 4, false);
        nuint atom = X11.XInternAtom(display, "_NET_WM_ICON", 0);
        fixed (nuint* data = property)
            Native.XChangeProperty(display, window, atom, 6, 32, 0, data, property.Length); // CARDINAL
    }

    internal void SetCursor(CursorRequest request)
    {
        if (disposed || request == null || current == request) return;
        nuint nextCustom = 0;
        if (!request.Png.IsEmpty && request.HotSpotX >= 0 && request.HotSpotX < request.Width &&
            request.HotSpotY >= 0 && request.HotSpotY < request.Height &&
            hasXcursor != false && TryDecode(request.Png, request.Width, request.Height, 256, out byte[] rgba))
        {
            try
            {
                CursorImage* image = Native.XcursorImageCreate(request.Width, request.Height);
                if (image != null)
                {
                    try
                    {
                        image->HotX = (uint)request.HotSpotX;
                        image->HotY = (uint)request.HotSpotY;
                        for (int i = 0; i < request.Width * request.Height; i++)
                            image->Pixels[i] = Pixel(rgba, i * 4, true);
                        nextCustom = Native.XcursorImageLoadCursor(display, image);
                    }
                    finally { Native.XcursorImageDestroy(image); }
                }
                hasXcursor = true;
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
            { hasXcursor = false; }
        }

        nuint next = nextCustom != 0 ? nextCustom : GetSystem(request.Type);
        if (next != 0) Native.XDefineCursor(display, window, next);
        else Native.XUndefineCursor(display, window);
        if (custom != 0) Native.XFreeCursor(display, custom);
        custom = nextCustom;
        current = request;
        X11.XFlush(display);
    }

    private nuint GetSystem(MouseCursorType type)
    {
        if (defaults.TryGetValue(type, out nuint cursor)) return cursor;
        uint shape = type switch { MouseCursorType.Link => 60, MouseCursorType.Text => 152, _ => 68 };
        cursor = Native.XCreateFontCursor(display, shape);
        defaults[type] = cursor;
        return cursor;
    }

    private static uint Pixel(ReadOnlySpan<byte> rgba, int i, bool premultiply)
    {
        int r = BclCompat.ReadAt(rgba, i), g = BclCompat.ReadAt(rgba, i + 1), b = BclCompat.ReadAt(rgba, i + 2), a = BclCompat.ReadAt(rgba, i + 3);
        if (premultiply) (r, g, b) = ((r * a + 127) / 255, (g * a + 127) / 255, (b * a + 127) / 255);
        return ((uint)a << 24) | ((uint)r << 16) | ((uint)g << 8) | (uint)b;
    }

    private static bool TryDecode(ReadOnlyMemory<byte> encoded, int width, int height, int max, out byte[] rgba)
    {
        rgba = null;
        if (width < 1 || height < 1 || width > max || height > max || encoded.IsEmpty) return false;
        try
        {
            byte[] bytes = encoded.ToArray();
            using var stream = new MemoryStream(bytes, writable: false);
            if (ImageInfo.FromStream(stream) is not { } info || info.Width != width || info.Height != height) return false;
            stream.Position = 0;
            ImageResult image = ImageResult.FromStream(stream, ColorComponents.RedGreenBlueAlpha);
            if (image.Width != width || image.Height != height || image.Data.Length != width * height * 4) return false;
            rgba = image.Data;
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return false; }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (custom != 0) Native.XFreeCursor(display, custom);
        foreach (nuint cursor in defaults.Values)
            if (cursor != 0) Native.XFreeCursor(display, cursor);
        defaults.Clear();
        current = null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CursorImage { public uint Version, Size, Width, Height, HotX, HotY, Delay; public uint* Pixels; }

    private static class Native
    {
        private const string Xlib = "/usr/X11R7/lib/libX11.so.7";
        internal const string Xcursor = "/usr/X11R7/lib/libXcursor.so.2";
        [DllImport(Xlib)] internal static extern nuint XCreateFontCursor(nint display, uint shape);
        [DllImport(Xlib)] internal static extern int XDefineCursor(nint display, nuint window, nuint cursor);
        [DllImport(Xlib)] internal static extern int XUndefineCursor(nint display, nuint window);
        [DllImport(Xlib)] internal static extern int XFreeCursor(nint display, nuint cursor);
        [DllImport(Xlib)] internal static extern nint XExtendedMaxRequestSize(nint display);
        [DllImport(Xlib)] internal static extern nint XMaxRequestSize(nint display);
        [DllImport(Xlib)] internal static extern int XChangeProperty(nint display, nuint window, nuint atom, nuint type,
            int format, int mode, void* bytes, int count);
        [DllImport(Xcursor)] internal static extern CursorImage* XcursorImageCreate(int width, int height);
        [DllImport(Xcursor)] internal static extern void XcursorImageDestroy(CursorImage* image);
        [DllImport(Xcursor)] internal static extern nuint XcursorImageLoadCursor(nint display, CursorImage* image);
    }
}
