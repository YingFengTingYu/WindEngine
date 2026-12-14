using System.Runtime.InteropServices;

namespace WindEngine.Platforms.NetBSD;

internal static unsafe partial class X11
{
    private const string Lib = "/usr/X11R7/lib/libX11.so.7";
    internal const int KeyPress = 2, KeyRelease = 3, ButtonPress = 4, ButtonRelease = 5, Motion = 6,
        FocusIn = 9, FocusOut = 10, Destroy = 17, Unmap = 18, Map = 19, Configure = 22, ClientMessage = 33, Mapping = 34;
    internal static readonly nint EventMask = (1 << 0) | (1 << 1) | (1 << 2) | (1 << 3)
        | (1 << 6) | (1 << 15) | (1 << 17) | (1 << 21);
    internal static readonly nint FullscreenEventMask = (1 << 19) | (1 << 20);

    // Xlib's XEvent union contains long pad[24]. C long is pointer-sized on NetBSD.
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

    [StructLayout(LayoutKind.Sequential)]
    private struct SizeHints
    {
        internal nint Flags;
        internal int X, Y;
        private fixed int Remaining[15];
    }

    internal static void SetStartupPosition(nint display, nuint window, int x, int y)
    {
        SizeHints hints = new() { Flags = 1 << 2, X = x, Y = y };
        XSetWMNormalHints(display, window, &hints);
    }
    [DllImport(Lib)] private static extern void XSetWMNormalHints(nint display, nuint window, SizeHints* hints);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] internal static extern int XInitThreads();
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] internal static extern nint XOpenDisplay(nint name);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] internal static extern int XCloseDisplay(nint display);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] internal static extern int XDefaultScreen(nint display);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] internal static extern nuint XRootWindow(nint display, int screen);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] internal static extern nint XDefaultVisual(nint display, int screen);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] internal static extern nuint XVisualIDFromVisual(nint visual);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] internal static extern int XTranslateCoordinates(nint display, nuint source, nuint destination,
        int x, int y, out int resultX, out int resultY, out nuint child);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] internal static extern int XDisplayWidth(nint display, int screen);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] internal static extern int XDisplayHeight(nint display, int screen);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] internal static extern nuint XCreateSimpleWindow(nint display, nuint parent, int x, int y, uint width, uint height, uint borderWidth, nuint border, nuint background);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] internal static extern int XSelectInput(nint display, nuint window, nint mask);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] internal static extern int XMapWindow(nint display, nuint window);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] internal static extern int XDestroyWindow(nint display, nuint window);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] internal static extern int XResizeWindow(nint display, nuint window, uint width, uint height);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] internal static extern int XStoreName(nint display, nuint window, [MarshalAs(UnmanagedType.LPUTF8Str)] string title);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] internal static extern nuint XInternAtom(nint display, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, int onlyIfExists);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] internal static extern int XSetWMProtocols(nint display, nuint window, in nuint atom, int count);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] internal static extern int XPending(nint display);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] internal static extern int XNextEvent(nint display, void* ev);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] internal static extern int XPeekEvent(nint display, void* ev);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] internal static extern int XFlush(nint display);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] internal static extern int XSendEvent(nint display, nuint window, int propagate, nint mask, void* ev);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] internal static extern int XRefreshKeyboardMapping(void* ev);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] internal static extern nuint XLookupKeysym(PointerEvent* ev, int index);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] internal static extern nuint XkbKeycodeToKeysym(nint display, byte keycode, int group, int level);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] internal static extern int XkbLookupKeySym(nint display, byte keycode, uint modifiers, out uint consumed, out nuint symbol);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] internal static extern int XkbSetDetectableAutoRepeat(nint display, int detectable, out int supported);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] internal static extern int XChangeProperty(nint display, nuint window, nuint property,
        nuint type, int format, int mode, void* data, int count);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] internal static extern int XDeleteProperty(nint display, nuint window, nuint property);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] internal static extern int XGetWindowProperty(nint display, nuint window, nuint property,
        nint offset, nint length, int delete, nuint requestedType, out nuint actualType, out int format,
        out nuint count, out nuint after, out nint value);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] internal static extern int XFree(nint data);
}
