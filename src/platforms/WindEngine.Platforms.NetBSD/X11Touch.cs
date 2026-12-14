using System.Runtime.InteropServices;

namespace WindEngine.Platforms.NetBSD;

/// <summary>Tracks direct XI2 touchscreen contacts in the native X11 window.</summary>
internal sealed unsafe partial class X11Touch
{
    private const string Xi = "/usr/X11R7/lib/libXi.so.7", Xlib = "/usr/X11R7/lib/libX11.so.7";
    private const int GenericEvent = 35, AllDevices = 0, AllMasters = 1;
    internal const int Begin = 18, Update = 19, End = 20;
    private const int DeviceChanged = 1, HierarchyChanged = 11, TouchClass = 8, DirectTouch = 1;
    private readonly nint display;
    private readonly nuint window;
    private readonly int opcode;
    private readonly X11Input input;
    private readonly HashSet<int> direct = [];
    private readonly HashSet<int> candidate = [];

    private X11Touch(nint display, nuint window, int opcode, X11Input input)
        => (this.display, this.window, this.opcode, this.input) = (display, window, opcode, input);

    internal static X11Touch TryCreate(nint display, nuint root, nuint window, X11Input input)
    {
        try
        {
            if (XQueryExtension(display, "XInputExtension", out int opcode, out _, out _) == 0) return null;
            int major = 2, minor = 2;
            if (XIQueryVersion(display, ref major, ref minor) != 0 || major < 2 || (major == 2 && minor < 2)) return null;
            if (!Select(display, root, AllDevices, (1u << DeviceChanged) | (1u << HierarchyChanged)) ||
                !Select(display, window, AllMasters, (1u << Begin) | (1u << Update) | (1u << End))) return null;
            var touch = new X11Touch(display, window, opcode, input);
            touch.Refresh();
            return touch;
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException) { return null; }
    }

    private static bool Select(nint display, nuint target, int device, uint mask)
    {
        // XI event masks are numbered bits in a sequence of bytes, regardless of host endianness.
        byte* bytes = stackalloc byte[4] { (byte)mask, (byte)(mask >> 8), (byte)(mask >> 16), (byte)(mask >> 24) };
        EventMask select = new() { DeviceId = device, Length = 4, Mask = bytes };
        return XISelectEvents(display, target, &select, 1) == 0;
    }

    private void Refresh()
    {
        DeviceInfo* devices = XIQueryDevice(display, AllDevices, out int count);
        if (devices == null) return;
        candidate.Clear();
        try
        {
            for (int i = 0; i < count; i++)
            {
                var device = devices[i];
                if (device.Enabled == 0 || device.Classes == null) continue;
                for (int j = 0; j < device.ClassCount; j++)
                {
                    TouchInfo* touch = device.Classes[j];
                    if (touch != null && touch->Type == TouchClass && touch->Mode == DirectTouch)
                        candidate.Add(touch->SourceId);
                }
            }
        }
        finally { XIFreeDeviceInfo(devices); }
        if (!direct.IsSubsetOf(candidate)) input.CancelTouches();
        direct.Clear();
        direct.UnionWith(candidate);
        input.TouchAvailable = direct.Count != 0;
    }

    internal bool Handle(nint* eventBuffer, float scaleX, float scaleY)
    {
        var cookie = (GenericCookie*)eventBuffer;
        if (cookie->Header.Type != GenericEvent || cookie->Extension != opcode) return false;
        if (XGetEventData(display, cookie) == 0) return true;
        try
        {
            if (cookie->EventType is DeviceChanged or HierarchyChanged) Refresh();
            else if (cookie->Data != null && cookie->EventType is Begin or Update or End)
            {
                var touch = (TouchPrefix*)cookie->Data;
                if (touch->Window == window && direct.Contains(touch->SourceId))
                    Contact(input, touch, scaleX, scaleY);
            }
        }
        finally { XFreeEventData(display, cookie); }
        return true;
    }

    internal static void Contact(X11Input input, TouchPrefix* touch, float scaleX, float scaleY)
    {
        if (!double.IsFinite(touch->X) || !double.IsFinite(touch->Y)) return;
        input.Contact(touch->EventType, touch->SourceId, touch->Detail, (float)touch->X * scaleX, (float)touch->Y * scaleY);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EventMask { public int DeviceId, Length; public byte* Mask; }
    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceInfo
    {
        public int Id;
        public nint Name;
        public int Use, Attachment, Enabled, ClassCount;
        public TouchInfo** Classes;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct TouchInfo { public int Type, SourceId, Mode, Count; }
    [StructLayout(LayoutKind.Sequential)]
    private struct GenericCookie
    {
        public X11.Header Header;
        public int Extension, EventType;
        public uint Cookie;
        public void* Data;
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct TouchPrefix
    {
        public X11.Header Header;
        public int Extension, EventType;
        public nuint Time;
        public int DeviceId, SourceId, Detail;
        public nuint Root, Window, Child;
        public double RootX, RootY, X, Y;
        public int Flags;
    }

    [DllImport(Xlib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern int XQueryExtension(nint display, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, out int opcode, out int firstEvent, out int firstError);
    [DllImport(Xlib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] private static extern int XGetEventData(nint display, GenericCookie* cookie);
    [DllImport(Xlib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] private static extern void XFreeEventData(nint display, GenericCookie* cookie);
    [DllImport(Xi, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] private static extern int XIQueryVersion(nint display, ref int major, ref int minor);
    [DllImport(Xi, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] private static extern int XISelectEvents(nint display, nuint window, EventMask* mask, int count);
    [DllImport(Xi, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] private static extern DeviceInfo* XIQueryDevice(nint display, int device, out int count);
    [DllImport(Xi, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] private static extern void XIFreeDeviceInfo(DeviceInfo* devices);
}
