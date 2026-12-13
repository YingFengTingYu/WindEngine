using System.Runtime.InteropServices;

namespace WindEngine.Platforms.FreeBSD;

internal static unsafe partial class X11
{
    private const string Lib = "libX11.so.6";
    internal const int KeyPress = 2, KeyRelease = 3, ButtonPress = 4, ButtonRelease = 5, Motion = 6,
        FocusIn = 9, FocusOut = 10, Destroy = 17, Unmap = 18, Map = 19, Configure = 22, ClientMessage = 33, Mapping = 34;
    internal static readonly nint EventMask = (1 << 0) | (1 << 1) | (1 << 2) | (1 << 3)
        | (1 << 6) | (1 << 15) | (1 << 17) | (1 << 21);
    internal static readonly nint FullscreenEventMask = (1 << 19) | (1 << 20);

    // Xlib's XEvent union contains long pad[24]. C long is pointer-sized on FreeBSD.
    [StructLayout(LayoutKind.Sequential)]
    internal struct Header { public int Type; public nuint Serial; public int Send; public nint Display; }
    [StructLayout(LayoutKind.Sequential)]
    internal struct PointerEvent
    {
        public Header Header;
        public nuint Window, Root, Child, Time;
        public int X, Y, RootX, RootY;
        public uint State, Detail;
        public int SameScreen;
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct ConfigureEvent
    {
        public Header Header;
        public nuint Event, Window;
        public int X, Y, Width, Height, Border;
        public nuint Above;
        public int OverrideRedirect;
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct ClientEvent
    {
        public Header Header;
        public nuint Window, Message;
        public int Format;
        public nint Data0, Data1, Data2, Data3, Data4;
    }

    [LibraryImport(Lib)] internal static partial int XInitThreads();
    [LibraryImport(Lib)] internal static partial nint XOpenDisplay(nint name);
    [LibraryImport(Lib)] internal static partial int XCloseDisplay(nint display);
    [LibraryImport(Lib)] internal static partial int XDefaultScreen(nint display);
    [LibraryImport(Lib)] internal static partial nuint XRootWindow(nint display, int screen);
    [LibraryImport(Lib)] internal static partial nint XDefaultVisual(nint display, int screen);
    [LibraryImport(Lib)] internal static partial nuint XVisualIDFromVisual(nint visual);
    [LibraryImport(Lib)] internal static partial int XTranslateCoordinates(nint display, nuint source, nuint destination,
        int x, int y, out int resultX, out int resultY, out nuint child);
    [LibraryImport(Lib)] internal static partial int XDisplayWidth(nint display, int screen);
    [LibraryImport(Lib)] internal static partial int XDisplayHeight(nint display, int screen);
    [LibraryImport(Lib)] internal static partial nuint XCreateSimpleWindow(nint display, nuint parent, int x, int y, uint width, uint height, uint borderWidth, nuint border, nuint background);
    [LibraryImport(Lib)] internal static partial int XSelectInput(nint display, nuint window, nint mask);
    [LibraryImport(Lib)] internal static partial int XMapWindow(nint display, nuint window);
    [LibraryImport(Lib)] internal static partial int XDestroyWindow(nint display, nuint window);
    [LibraryImport(Lib)] internal static partial int XResizeWindow(nint display, nuint window, uint width, uint height);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] internal static partial int XStoreName(nint display, nuint window, string title);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] internal static partial nuint XInternAtom(nint display, string name, int onlyIfExists);
    [LibraryImport(Lib)] internal static partial int XSetWMProtocols(nint display, nuint window, in nuint atom, int count);
    [LibraryImport(Lib)] internal static partial int XPending(nint display);
    [LibraryImport(Lib)] internal static partial int XNextEvent(nint display, void* ev);
    [LibraryImport(Lib)] internal static partial int XPeekEvent(nint display, void* ev);
    [LibraryImport(Lib)] internal static partial int XFlush(nint display);
    [LibraryImport(Lib)] internal static partial int XSendEvent(nint display, nuint window, int propagate, nint mask, void* ev);
    [LibraryImport(Lib)] internal static partial int XRefreshKeyboardMapping(void* ev);
    [LibraryImport(Lib)] internal static partial nuint XLookupKeysym(PointerEvent* ev, int index);
    [LibraryImport(Lib)] internal static partial nuint XkbKeycodeToKeysym(nint display, byte keycode, int group, int level);
    [LibraryImport(Lib)] internal static partial int XkbLookupKeySym(nint display, byte keycode, uint modifiers, out uint consumed, out nuint symbol);
    [LibraryImport(Lib)] internal static partial int XkbSetDetectableAutoRepeat(nint display, int detectable, out int supported);
    [LibraryImport(Lib)] internal static partial int XChangeProperty(nint display, nuint window, nuint property,
        nuint type, int format, int mode, void* data, int count);
    [LibraryImport(Lib)] internal static partial int XDeleteProperty(nint display, nuint window, nuint property);
    [LibraryImport(Lib)] internal static partial int XGetWindowProperty(nint display, nuint window, nuint property,
        nint offset, nint length, int delete, nuint requestedType, out nuint actualType, out int format,
        out nuint count, out nuint after, out nint value);
    [LibraryImport(Lib)] internal static partial int XFree(nint data);
}
