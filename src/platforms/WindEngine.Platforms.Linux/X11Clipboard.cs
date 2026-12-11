using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace WindEngine.Platforms.Linux;

/// <summary>Text-only CLIPBOARD selection. All Xlib calls run on the window's owner thread.</summary>
internal sealed unsafe class X11Clipboard : IDisposable
{
    private const int PropertyNotify = 28, SelectionClear = 29, SelectionRequest = 30, SelectionNotify = 31;
    private const nint PropertyChangeMask = 1 << 22;
    private const nuint Atom = 4, String = 31;
    private const int MaximumBytes = 1024 * 1024;
    private readonly nint display;
    private readonly nuint window, root, clipboard, utf8, targets, incr, property;
    private readonly int maxDirectBytes;
    private string owned;
    private ReadRequest read;
    private bool disposed;

    internal X11Clipboard(nint display, nuint window, nuint root)
    {
        this.display = display;
        this.window = window;
        this.root = root;
        clipboard = X11.XInternAtom(display, "CLIPBOARD", 0);
        utf8 = X11.XInternAtom(display, "UTF8_STRING", 0);
        targets = X11.XInternAtom(display, "TARGETS", 0);
        incr = X11.XInternAtom(display, "INCR", 0);
        property = X11.XInternAtom(display, "_WINDENGINE_CLIPBOARD", 0);
        nint units = Native.XExtendedMaxRequestSize(display);
        if (units == 0) units = Native.XMaxRequestSize(display);
        // Compute the safe size for a single XChangeProperty request including its headers.
        maxDirectBytes = (int)Math.Clamp(((long)units - 8) * 4, 0, MaximumBytes);
    }

    internal string LocalText => !disposed && owned != null && Native.XGetSelectionOwner(display, clipboard) == window ? owned : null;

    internal bool Write(string text)
    {
        if (disposed) return false;
        text ??= string.Empty;
        if (Encoding.UTF8.GetByteCount(text) > maxDirectBytes) return false;
        Native.XSetSelectionOwner(display, clipboard, window, 0);
        if (Native.XGetSelectionOwner(display, clipboard) != window) return false;
        Complete(null);
        owned = text;
        return true;
    }

    internal Task<string> Read()
    {
        if (disposed) return Task.FromResult<string>(null);
        nuint owner = Native.XGetSelectionOwner(display, clipboard);
        if (owner == 0 || owner == window) return Task.FromResult(owner == window ? owned : null);
        if (read is { } pending)
        {
            if (pending.Owner == owner) return pending.Result.Task;
            Complete(null);
        }
        // Unique requestor ID for each read: late replies from a timed-out owner cannot
        // complete the next paste (a refused conversion has no property to disambiguate it).
        nuint requestor = X11.XCreateSimpleWindow(display, root, 0, 0, 1, 1, 0, 0, 0);
        if (requestor == 0) return Task.FromResult<string>(null);
        X11.XSelectInput(display, requestor, PropertyChangeMask);
        read = new(requestor, owner, utf8);
        Request(read);
        return read.Result.Task;
    }

    private void Request(ReadRequest request)
    {
        Native.XConvertSelection(display, clipboard, request.Target, property, request.Window, 0);
        X11.XFlush(display);
    }

    internal void Update()
    {
        if (read is { } request &&
            (Stopwatch.GetElapsedTime(request.LastProgress) >= TimeSpan.FromSeconds(1) ||
             Stopwatch.GetElapsedTime(request.Started) >= TimeSpan.FromSeconds(5)))
            Complete(null);
    }

    internal bool Handle(void* ev)
    {
        switch (*(int*)ev)
        {
            case SelectionClear:
                var clear = (ClearEvent*)ev;
                if (clear->Window != window || clear->Selection != clipboard) return false;
                // Ignore an old SelectionClear after the engine already copied new text.
                if (Native.XGetSelectionOwner(display, clipboard) != window) owned = null;
                return true;
            case SelectionRequest:
                var request = (RequestEvent*)ev;
                if (request->Owner != window || request->Selection != clipboard) return false;
                Serve(in *request);
                return true;
            case SelectionNotify:
                var response = (NotifyEvent*)ev;
                if (response->Selection != clipboard) return false;
                if (read is not { } pending || response->Requestor != pending.Window ||
                    response->Target != pending.Target || pending.Stream != null) return true;
                if (response->Property == property) Load(pending);
                else if (response->Property == 0 && pending.Target == utf8)
                {
                    pending.Target = String;
                    Request(pending);
                }
                else Complete(null);
                return true;
            case PropertyNotify:
                var change = (PropertyEvent*)ev;
                if (read is not { } transfer || change->Window != transfer.Window || change->Atom != property) return false;
                if (change->State == 0 && transfer.Stream != null) Load(transfer); // PropertyNewValue
                return true;
            default:
                return false;
        }
    }

    private void Load(ReadRequest request)
    {
        int error = X11.XGetWindowProperty(display, request.Window, property, 0, MaximumBytes / 4, 1, 0,
            out nuint type, out int format, out nuint count, out nuint remaining, out nint data);
        try
        {
            if (error != 0 || remaining != 0) { Complete(null); return; }
            if (type == incr && format == 32 && count == 1 && data != 0 && request.Stream == null)
            {
                if (*(nuint*)data > MaximumBytes) { Complete(null); return; }
                request.Stream = new MemoryStream();
                request.LastProgress = Stopwatch.GetTimestamp();
                X11.XFlush(display); // Property deletion acknowledges INCR.
                return;
            }

            if (type != request.Target || format != 8 || count > MaximumBytes ||
                (count > 0 && data == 0)) { Complete(null); return; }
            var bytes = new ReadOnlySpan<byte>((void*)data, (int)count);
            Encoding encoding = type == utf8 ? Encoding.UTF8 : Encoding.Latin1;
            if (request.Stream is not { } stream)
                Complete(encoding.GetString(bytes));
            else if (bytes.Length == 0)
                Complete(encoding.GetString(stream.GetBuffer().AsSpan(0, (int)stream.Length)));
            else if (stream.Length + bytes.Length > MaximumBytes) Complete(null);
            else
            {
                stream.Write(bytes);
                request.LastProgress = Stopwatch.GetTimestamp();
                X11.XFlush(display);
            }
        }
        finally { if (data != 0) X11.XFree(data); }
    }

    private void Complete(string value)
    {
        var request = read;
        read = null;
        if (request == null) return;
        X11.XDestroyWindow(display, request.Window);
        X11.XFlush(display);
        request.Stream?.Dispose();
        request.Result.TrySetResult(value);
    }

    private void Serve(in RequestEvent request)
    {
        nuint destination = request.Property == 0 ? request.Target : request.Property;
        var reply = new NotifyEvent
        {
            Header = new() { Type = SelectionNotify, Display = display },
            Requestor = request.Requestor, Selection = clipboard, Target = request.Target, Time = request.Time
        };
        // A peer may destroy its requestor window between requesting and receiving.
        // Contain only errors from these requests on our X connection.
        using var errors = new PeerErrors(display);
        if (owned != null && Native.XGetSelectionOwner(display, clipboard) == window)
        {
            bool written = false;
            if (request.Target == targets)
            {
                nuint* supported = stackalloc nuint[] { targets, utf8, String };
                Native.XChangeProperty(display, request.Requestor, destination, Atom, 32, 0, supported, 3);
                written = true;
            }
            else if (request.Target == utf8 || request.Target == String)
            {
                byte[] bytes = (request.Target == utf8 ? Encoding.UTF8 : Encoding.Latin1).GetBytes(owned);
                if (bytes.Length <= maxDirectBytes)
                {
                    fixed (byte* payload = bytes)
                        Native.XChangeProperty(display, request.Requestor, destination, request.Target, 8, 0, payload, bytes.Length);
                    written = true;
                }
            }
            if (written && errors.Sync()) reply.Property = destination;
        }
        nint* message = stackalloc nint[24];
        new Span<nint>(message, 24).Clear();
        *(NotifyEvent*)message = reply;
        X11.XSendEvent(display, request.Requestor, 0, 0, message);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Complete(null);
        owned = null;
        // X11 releases the selection when the owner window closes.
    }

    private sealed class ReadRequest(nuint window, nuint owner, nuint target)
    {
        public readonly nuint Window = window;
        public readonly nuint Owner = owner;
        public readonly long Started = Stopwatch.GetTimestamp();
        public long LastProgress = Stopwatch.GetTimestamp();
        public nuint Target = target;
        public MemoryStream Stream;
        public readonly TaskCompletionSource<string> Result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ClearEvent { public X11.Header Header; public nuint Window, Selection, Time; }
    [StructLayout(LayoutKind.Sequential)]
    private struct RequestEvent { public X11.Header Header; public nuint Owner, Requestor, Selection, Target, Property, Time; }
    [StructLayout(LayoutKind.Sequential)]
    private struct NotifyEvent { public X11.Header Header; public nuint Requestor, Selection, Target, Property, Time; }
    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyEvent { public X11.Header Header; public nuint Window, Atom, Time; public int State; }

    // Xlib's error handler is process-global. Chain unrelated errors to the previous handler.
    private readonly ref struct PeerErrors
    {
        private static readonly object Gate = new();
        [ThreadStatic] private static nint watched;
        [ThreadStatic] private static bool failed;
        private static nint previous;
        private readonly nint display;

        public PeerErrors(nint display)
        {
            this.display = display;
            Monitor.Enter(Gate);
            Native.XSync(display, 0);
            watched = display;
            failed = false;
            previous = Native.XSetErrorHandler((nint)(delegate* unmanaged[Cdecl]<nint, nint, int>)&OnError);
        }

        internal bool Sync()
        {
            Native.XSync(display, 0);
            return !failed;
        }

        public void Dispose()
        {
            Native.XSync(display, 0);
            Native.XSetErrorHandler(previous);
            watched = 0;
            Monitor.Exit(Gate);
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static int OnError(nint source, nint error)
        {
            if (source == watched) { failed = true; return 0; }
            return previous == 0 ? 0 : ((delegate* unmanaged[Cdecl]<nint, nint, int>)previous)(source, error);
        }
    }

    private static class Native
    {
        private const string Lib = "libX11.so.6";
        [DllImport(Lib)] internal static extern nint XMaxRequestSize(nint display);
        [DllImport(Lib)] internal static extern nint XExtendedMaxRequestSize(nint display);
        [DllImport(Lib)] internal static extern nuint XGetSelectionOwner(nint display, nuint selection);
        [DllImport(Lib)] internal static extern int XSetSelectionOwner(nint display, nuint selection, nuint owner, nuint time);
        [DllImport(Lib)] internal static extern int XConvertSelection(nint display, nuint selection, nuint target, nuint property, nuint requestor, nuint time);
        [DllImport(Lib)] internal static extern int XChangeProperty(nint display, nuint window, nuint property, nuint type,
            int format, int mode, void* data, int count);
        [DllImport(Lib)] internal static extern int XSync(nint display, int discard);
        [DllImport(Lib)] internal static extern nint XSetErrorHandler(nint callback);
    }
}
