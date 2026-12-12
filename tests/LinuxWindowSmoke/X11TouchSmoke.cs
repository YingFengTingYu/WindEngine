using WindEngine.Input;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using WindEngine;
using WindEngine.Platforms.Linux;

internal static unsafe class X11TouchSmoke
{
    private static X11Input current;

    internal static void Run(string fixture)
    {
        nint native = NativeLibrary.Load(Path.GetFullPath(fixture));
        nint display = X11.XOpenDisplay(0);
        if (display == 0) throw new InvalidOperationException("Use an isolated X11 display.");
        using var input = new X11Input();
        current = input;
        try
        {
            nuint root = X11.XRootWindow(display, X11.XDefaultScreen(display));
            nuint window = X11.XCreateSimpleWindow(display, root, 0, 0, 320, 200, 0, 0, 0);
            var touch = X11Touch.TryCreate(display, root, window, input);
            var selection = (delegate* unmanaged[Cdecl]<nint,nuint,int>)NativeLibrary.GetExport(native, "check_xi_selection");
            if (touch == null || selection(display, window) != 1)
                throw new InvalidOperationException("XI2 window did not subscribe to the contact events.");
            var replay = (delegate* unmanaged[Cdecl]<delegate* unmanaged[Cdecl]<X11Touch.TouchPrefix*,void>,void>)
                NativeLibrary.GetExport(native, "play_xi_contacts");
            replay(&Receive);
            var events = new List<InputTouch>();
            while (input.TryDequeueInputEvent(out var entry)) events.Add(entry.TouchState);
            if (events.Count != 4 || events[0].Id == events[1].Id || events[2].Id != events[0].Id
                || events[0].Position is not { X: 24.5f, Y: 49 }
                || events[2].Position.X != 602 || events[3].State != InputTouchState.Released
                || input.GetTouchState().Count != 1)
                throw new InvalidOperationException("Native contact coordinates, identity or release was lost.");
            input.CancelTouches();
            if (!input.TryDequeueInputEvent(out var cancelled) || cancelled.TouchState.State != InputTouchState.CanceledAll ||
                input.GetTouchState().Count != 0)
                throw new InvalidOperationException("Hot-removal did not cancel contacts.");
            Console.WriteLine("PASS: native X11 XI2 event mask, C contact layout, device identity, motion, release and cancellation.");
        }
        finally { current = null; X11.XCloseDisplay(display); NativeLibrary.Free(native); }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Receive(X11Touch.TouchPrefix* touch) => X11Touch.Contact(current, touch, 2, 2);
}
