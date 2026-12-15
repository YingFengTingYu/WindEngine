using System.Diagnostics;
using System.Runtime.InteropServices;

namespace WindEngine.Platforms.Linux;

// Owns the xdg-shell role and Wayland connection on the host thread. DrawingContext must release
// its native window/buffers before this object disconnects.
internal sealed unsafe partial class WaylandWindow : IDisposable
{
    private const string Client = "libwayland-client.so.0";
    private const uint DestroyFlag = 1;
    private const int Interrupted = 4, WouldBlock = 11;
    private const short Readable = 1, Writable = 4, Broken = 8 | 16 | 32;
    private static class Protocol
    {
        // libwayland retains these descriptors for the lifetime of each proxy.
        private static readonly nint Library = NativeLibrary.Load(Client);
        internal static readonly nint Registry = Export("wl_registry");
        internal static readonly nint Compositor = Export("wl_compositor");
        internal static readonly nint Surface = Export("wl_surface");
        internal static readonly nint Callback = Export("wl_callback");
        internal static readonly nint Seat = Export("wl_seat");
        internal static readonly nint Pointer = Export("wl_pointer");
        internal static readonly nint Keyboard = Export("wl_keyboard");
        internal static readonly nint Touch = Export("wl_touch");
        internal static readonly nint Shm = Export("wl_shm");
        internal static readonly nint Output = Export("wl_output");
        internal static readonly nint DataManager = Export("wl_data_device_manager");
        internal static readonly nint DataDevice = Export("wl_data_device");
        internal static readonly nint DataSource = Export("wl_data_source");
        internal static readonly nint Toplevel = Interface("xdg_toplevel",
            [("destroy", ""), ("set_parent", "?o"), ("set_title", "s"), ("set_app_id", "s"),
             ("show_window_menu", "ouii"), ("move", "ou"), ("resize", "ouu"), ("set_max_size", "ii"),
             ("set_min_size", "ii"), ("set_maximized", ""), ("unset_maximized", ""),
             ("set_fullscreen", "?o"), ("unset_fullscreen", ""), ("set_minimized", "")],
            [("configure", "iia"), ("close", "")]);
        internal static readonly nint XdgSurface = Interface("xdg_surface",
            [("destroy", ""), ("get_toplevel", "n"), ("get_popup", "n?oo"),
             ("set_window_geometry", "iiii"), ("ack_configure", "u")],
            [("configure", "u")]);
        internal static readonly nint Shell = Interface("xdg_wm_base",
            [("destroy", ""), ("create_positioner", "n"), ("get_xdg_surface", "no"), ("pong", "u")],
            [("ping", "u")]);

        internal static readonly nint TextInput = Interface("zwp_text_input_v3",
            [("destroy", ""), ("enable", ""), ("disable", ""), ("set_surrounding_text", "sii"),
             ("set_text_change_cause", "u"), ("set_content_type", "uu"), ("set_cursor_rectangle", "iiii"),
             ("commit", "")],
            [("enter", "o"), ("leave", "o"), ("preedit_string", "?sii"), ("commit_string", "?s"),
             ("delete_surrounding_text", "uu"), ("done", "u")]);
        internal static readonly nint TextInputManager = Interface("zwp_text_input_manager_v3",
            [("destroy", ""), ("get_text_input", "no")], []);

        internal static readonly nint FractionalManager = Interface("wp_fractional_scale_manager_v1",
            [("destroy", ""), ("get_fractional_scale", "no")], []);
        internal static readonly nint FractionalScale = Interface("wp_fractional_scale_v1",
            [("destroy", "")], [("preferred_scale", "u")]);
        internal static readonly nint Viewporter = Interface("wp_viewporter",
            [("destroy", ""), ("get_viewport", "no")], []);
        internal static readonly nint Viewport = Interface("wp_viewport",
            [("destroy", ""), ("set_source", "ffff"), ("set_destination", "ii")], []);

        internal static readonly nint ShmPool = Export("wl_shm_pool");
        internal static readonly nint Buffer = Export("wl_buffer");
        internal static readonly nint IconManager = Interface("xdg_toplevel_icon_manager_v1",
            [("destroy", ""), ("create_icon", "n"), ("set_icon", "o?o")], [("icon_size", "i"), ("done", "")]);
        internal static readonly nint Icon = Interface("xdg_toplevel_icon_v1",
            [("destroy", ""), ("set_name", "s"), ("add_buffer", "oi")], []);
        internal static readonly nint Exporter = Interface("zxdg_exporter_v2",
            [("destroy", ""), ("export_toplevel", "no")], []);
        internal static readonly nint Exported = Interface("zxdg_exported_v2",
            [("destroy", "")], [("handle", "s")]);

        private static nint Export(string name) => NativeLibrary.GetExport(Library, name + "_interface");
        private static nint Interface(string name, (string, string)[] requests, (string, string)[] events)
        {
            var descriptor = (WlInterface*)LinuxRuntime.AllocZeroed((nuint)sizeof(WlInterface));
            *descriptor = new(Marshal.StringToCoTaskMemUTF8(name), 1, requests.Length, Messages(requests), events.Length, Messages(events));
            if (name == "zwp_text_input_v3")
            {
                var eventList = (WlMessage*)descriptor->Events;
                *(nint*)eventList[0].Types = Surface;
                *(nint*)eventList[1].Types = Surface;
            }
            return (nint)descriptor;
        }
        private static nint Messages((string Name, string Signature)[] messages)
        {
            var list = (WlMessage*)LinuxRuntime.AllocZeroed((nuint)messages.Length, (nuint)sizeof(WlMessage));
            for (int i = 0; i < messages.Length; i++)
            {
                var (name, signature) = messages[i];
                // Constructors pass the exact interface explicitly; incoming v1 events have only scalar/array args.
                list[i] = new(Marshal.StringToCoTaskMemUTF8(name), Marshal.StringToCoTaskMemUTF8(signature),
                    (nint)LinuxRuntime.AllocZeroed((nuint)Math.Max(1, signature.Replace("?", "").Length), (nuint)sizeof(nint)));
            }
            return (nint)list;
        }
    }

    [StructLayout(LayoutKind.Sequential)] private readonly record struct WlInterface(nint Name, int Version, int RequestCount, nint Requests, int EventCount, nint Events);
    [StructLayout(LayoutKind.Sequential)] private readonly record struct WlMessage(nint Name, nint Signature, nint Types);
    [StructLayout(LayoutKind.Sequential)] private struct WlArray { public nuint Size, Capacity; public uint* Data; }
    [StructLayout(LayoutKind.Sequential)] private struct PollFd { public int Fd; public short Events, Returned; }

    private static readonly nint* RegistryListener = Listener(GlobalAddress,
                                                            GlobalRemovedAddress);
    private static readonly nint* SyncListener = Listener(SyncedAddress);
    private static readonly nint* ShellListener = Listener(PingAddress);
    private static readonly nint* SurfaceListener = Listener(SurfaceConfigureAddress);
    private static readonly nint* ToplevelListener = Listener(ToplevelConfigureAddress,
                                                            CloseAddress);
    private nint display, registry, sync, compositor, shell, surface, xdgSurface, toplevel;
    private GCHandle self;
    private uint compositorName, shellName, compositorVersion;
    private bool synced, pendingFullScreen, pendingActivated;
    private int pendingWidth, pendingHeight;

    public nint Display => display;
    public nint Surface => surface;
    public int Width { get; private set; }
    public int Height { get; private set; }
    public bool Configured { get; private set; }
    public bool FullScreen { get; private set; }
    public bool Activated { get; private set; }
    public bool CloseRequested { get; private set; }

    public WaylandWindow(LinuxWindowOptions options, WaylandInput input = null)
    {
        BclCompat.ThrowIfNegativeOrZero(options.Width);
        BclCompat.ThrowIfNegativeOrZero(options.Height);
        nativeInput = input;
        Width = options.Width;
        Height = options.Height;
        display = wl_display_connect(0);
        if (display == 0) throw new InvalidOperationException("Cannot connect to the Wayland compositor.");
        try
        {
            self = GCHandle.Alloc(this);
            registry = New(display, 1, Protocol.Registry, 1);
            Listen(registry, RegistryListener);
            sync = New(display, 0, Protocol.Callback, 1);
            Listen(sync, SyncListener);
            WaitUntil(() => synced, "Wayland registry");
            if (compositorName == 0 || shellName == 0)
                throw new PlatformNotSupportedException("The Wayland compositor must advertise wl_compositor and xdg_wm_base.");

            // Use compositor v4 where available so damage_buffer is usable by later renderers.
            compositor = Bind(compositorName, Protocol.Compositor, Math.Min(compositorVersion, 4));
            shell = Bind(shellName, Protocol.Shell, 1);
            Listen(shell, ShellListener);
            surface = New(compositor, 0, Protocol.Surface, wl_proxy_get_version(compositor));
            Listen(surface, WlSurfaceListener);
            CreateFractionalScale();
            xdgSurface = New(shell, 2, Protocol.XdgSurface, 1, surface);
            Listen(xdgSurface, SurfaceListener);
            toplevel = New(xdgSurface, 1, Protocol.Toplevel, 1);
            Listen(toplevel, ToplevelListener);
            CreateAppearanceExtensions();
            SendString(2, options.Title);
            SendString(3, options.ApplicationId);
            if (options.StartFullScreen)
            {
                nint target = 0;
                if (!string.IsNullOrEmpty(options.StartupDisplayName))
                {
                    RefreshOutputs();
                    synced = false;
                    sync = New(display, 0, Protocol.Callback, 1);
                    Listen(sync, SyncListener);
                    var elapsed = Stopwatch.StartNew();
                    while (!synced)
                    {
                        int remaining = 250 - (int)elapsed.ElapsedMilliseconds;
                        if (remaining <= 0) break;
                        Pump(remaining);
                    }
                    if (synced) target = FindOutput(options.StartupDisplayName);
                }
                RequestFullScreen(true, target);
            }
            _ = MarshalRequest(surface, 6); // First commit has no buffer.
            WaitUntil(() => Configured || CloseRequested, "initial Wayland window configure");
            if (!Configured) throw new InvalidOperationException("The Wayland compositor closed the window before configuring it.");
            if (nativeInput != null) nativeInput.Clipboard = this;
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void SetFullScreen(bool enabled) => RequestFullScreen(enabled, 0);

    private void RequestFullScreen(bool enabled, nint output)
        => _ = MarshalRequest(toplevel, enabled ? 11u : 12u, enabled ? &output : null);

    // Prepare/read/cancel must be paired even if poll times out or fails. This also keeps
    // the main queue safe when a graphics driver has its own Wayland queues.
    public void Pump(int timeoutMs)
    {
        BclCompat.ThrowIfDisposed(display == 0, this);
        if (DispatchPending() > 0) timeoutMs = 0;
        while (wl_display_prepare_read(display) != 0)
        {
            if (DispatchPending() > 0) timeoutMs = 0;
        }
        bool prepared = true;
        try
        {
            bool needsWrite = !Flush();
            var fd = new PollFd { Fd = wl_display_get_fd(display), Events = (short)(Readable | (needsWrite ? Writable : 0)) };
            int result = poll(&fd, 1, timeoutMs);
            if (result < 0 && Marshal.GetLastWin32Error() != Interrupted) Check(result);
            if (result > 0 && (fd.Returned & (Readable | Broken)) != 0)
            {
                prepared = false;
                Check(wl_display_read_events(display));
            }
        }
        finally { if (prepared) wl_display_cancel_read(display); }
        _ = DispatchPending();
        RefreshOutputs();
        RefreshSeat();
        RefreshDataDevice();
        RefreshIme();
        PumpKeyboardRepeat();
        ApplyCursor();
        _ = Flush();
    }

    private int DispatchPending()
    {
        int dispatched = wl_display_dispatch_pending(display);
        Check(dispatched);
        return dispatched;
    }

    private bool Flush()
    {
        int flushed = wl_display_flush(display);
        if (flushed < 0 && Marshal.GetLastWin32Error() == WouldBlock) return false;
        Check(flushed);
        return true;
    }

    private void WaitUntil(Func<bool> condition, string operation)
    {
        var elapsed = Stopwatch.StartNew();
        while (!condition())
        {
            int remaining = 5000 - (int)elapsed.ElapsedMilliseconds;
            if (remaining <= 0) throw new TimeoutException($"Timed out waiting for {operation}.");
            Pump(remaining);
        }
    }

    public void Dispose()
    {
        if (display == 0) return;
        if (nativeInput?.Clipboard == this) nativeInput.Clipboard = null;
        DisposeSeat();
        DisposeClipboard();
        DisposeImeManager();
        DisposeCursor();
        DisposeAppearanceExtensions();
        if (toplevel != 0) Destroy(ref toplevel);
        if (xdgSurface != 0) Destroy(ref xdgSurface);
        DisposeFractionalScale();
        if (surface != 0) Destroy(ref surface);
        DisposeOutputs();
        if (shell != 0) Destroy(ref shell);
        if (compositor != 0) wl_proxy_destroy(compositor);
        if (sync != 0) wl_proxy_destroy(sync);
        if (registry != 0) wl_proxy_destroy(registry);
        _ = wl_display_flush(display);
        wl_display_disconnect(display);
        display = 0;
        if (self.IsAllocated) self.Free();
    }

    private nint Bind(uint name, nint descriptor, uint version)
    {
        nint* args = stackalloc nint[4] { (nint)name, ((WlInterface*)descriptor)->Name, (nint)version, 0 };
        return Required(wl_proxy_marshal_array_flags(registry, 0, descriptor, version, 0, args));
    }
    private static nint New(nint proxy, uint opcode, nint descriptor, uint version, nint parent = 0)
    {
        nint* args = stackalloc nint[2] { 0, parent };
        return Required(wl_proxy_marshal_array_flags(proxy, opcode, descriptor, version, 0, args));
    }
    private static nint Required(nint proxy) => proxy != 0 ? proxy : throw new InvalidOperationException("Could not allocate a Wayland proxy.");
    private static nint MarshalRequest(nint proxy, uint opcode, nint* args = null, uint flags = 0)
        => wl_proxy_marshal_array_flags(proxy, opcode, 0, wl_proxy_get_version(proxy), flags, args);
    private static void Destroy(ref nint proxy) { _ = MarshalRequest(proxy, 0, flags: DestroyFlag); proxy = 0; }
    private void SendString(uint opcode, string value)
    {
        nint arg = Marshal.StringToCoTaskMemUTF8(value ?? string.Empty);
        try { _ = MarshalRequest(toplevel, opcode, &arg); }
        finally { Marshal.FreeCoTaskMem(arg); }
    }
    private void Listen(nint proxy, nint* handlers)
    {
        if (wl_proxy_add_listener(proxy, handlers, GCHandle.ToIntPtr(self)) != 0)
            throw new InvalidOperationException("Could not install a Wayland listener.");
    }
    private static nint* Listener(params nint[] methods)
    {
        var table = (nint*)BclCompat.Alloc(checked((nuint)methods.Length * (nuint)sizeof(nint)));
        methods.CopyTo(new Span<nint>(table, methods.Length));
        return table;
    }
    private void Check(int result)
    {
        if (result >= 0) return;
        int errno = Marshal.GetLastWin32Error();
        throw new IOException($"Wayland connection failed (Wayland error {wl_display_get_error(display)}, errno {errno}).");
    }
    private static WaylandWindow Owner(nint handle) => (WaylandWindow)GCHandle.FromIntPtr(handle).Target;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GlobalCallback(nint handle, nint proxy, uint name, nint iface, uint version);
    private static nint GlobalAddress => GlobalThunk.Address;
    private static class GlobalThunk
    {
        private static readonly GlobalCallback Handler = Global;
        internal static readonly nint Address = Marshal.GetFunctionPointerForDelegate(Handler);
    }
    private static void Global(nint handle, nint proxy, uint name, nint iface, uint version)
    {
        var window = Owner(handle);
        var interfaceName = Marshal.PtrToStringUTF8(iface);
        if (interfaceName == "wl_compositor" && window.compositorName == 0)
        {
            window.compositorName = name;
            window.compositorVersion = version;
        }
        else if (interfaceName == "xdg_wm_base" && window.shellName == 0) window.shellName = name;
        else if (interfaceName == "zwp_text_input_manager_v3" && window.imeManagerName == 0 && version != 0)
            window.imeManagerName = name;
        else if (interfaceName == "wl_data_device_manager" && window.dataManagerName == 0 && version > 0)
        {
            window.dataManagerName = name;
            window.dataManagerVersion = version;
        }
        else if (interfaceName == "xdg_toplevel_icon_manager_v1" && version > 0 && window.iconManagerName == 0) window.iconManagerName = name;
        else if (interfaceName == "zxdg_exporter_v2" && version > 0 && window.foreignName == 0) window.foreignName = name;
        else if (interfaceName == "wp_viewporter" && version > 0 && window.viewporterName == 0) window.viewporterName = name;
        else if (interfaceName == "wp_fractional_scale_manager_v1" && version > 0 && window.fractionalName == 0) window.fractionalName = name;
        else if (interfaceName == "wl_output" && version > 0)
        {
            window.outputGlobals[name] = version;
            window.outputRegistryChanged = true;
        }
        else if (interfaceName == "wl_shm" && window.shmName == 0 && version > 0) window.shmName = name;
        else if (interfaceName == "wl_seat" && window.nativeInput != null && version != 0)
            window.seatGlobals[name] = version;
    }
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GlobalRemovedCallback(nint handle, nint proxy, uint name);
    private static nint GlobalRemovedAddress => GlobalRemovedThunk.Address;
    private static class GlobalRemovedThunk
    {
        private static readonly GlobalRemovedCallback Handler = GlobalRemoved;
        internal static readonly nint Address = Marshal.GetFunctionPointerForDelegate(Handler);
    }
    private static void GlobalRemoved(nint handle, nint proxy, uint name)
    {
        var window = Owner(handle);
        if (window.compositor == 0 && window.compositorName == name) window.compositorName = 0;
        if (window.shell == 0 && window.shellName == name) window.shellName = 0;
        if (window.imeManagerName == name) window.imeManagerName = 0;
        if (window.dataManagerName == name) window.dataManagerName = 0;
        if (window.viewporterName == name) window.viewporterName = 0;
        if (window.fractionalName == name) window.fractionalName = 0;
        if (window.outputGlobals.Remove(name)) window.outputRegistryChanged = true;
        if (window.shmName == name) window.shmName = 0;
        if (window.seatGlobals.Remove(name) && window.seatName == name)
        {
            window.ResetPointer();
            window.ResetKeyboard();
            window.ResetTouch();
        }
    }
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void SyncedCallback(nint handle, nint proxy, uint serial);
    private static nint SyncedAddress => SyncedThunk.Address;
    private static class SyncedThunk
    {
        private static readonly SyncedCallback Handler = Synced;
        internal static readonly nint Address = Marshal.GetFunctionPointerForDelegate(Handler);
    }
    private static void Synced(nint handle, nint proxy, uint serial)
    {
        var window = Owner(handle);
        wl_proxy_destroy(proxy);
        window.sync = 0;
        window.synced = true;
    }
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void PingCallback(nint handle, nint proxy, uint serial);
    private static nint PingAddress => PingThunk.Address;
    private static class PingThunk
    {
        private static readonly PingCallback Handler = Ping;
        internal static readonly nint Address = Marshal.GetFunctionPointerForDelegate(Handler);
    }
    private static void Ping(nint handle, nint proxy, uint serial)
    {
        nint arg = (nint)serial;
        _ = MarshalRequest(proxy, 3, &arg);
    }
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void ToplevelConfigureCallback(nint handle, nint proxy, int width, int height, WlArray* states);
    private static nint ToplevelConfigureAddress => ToplevelConfigureThunk.Address;
    private static class ToplevelConfigureThunk
    {
        private static readonly ToplevelConfigureCallback Handler = ToplevelConfigure;
        internal static readonly nint Address = Marshal.GetFunctionPointerForDelegate(Handler);
    }
    private static void ToplevelConfigure(nint handle, nint proxy, int width, int height, WlArray* states)
    {
        var window = Owner(handle);
        window.pendingWidth = width;
        window.pendingHeight = height;
        window.pendingFullScreen = window.pendingActivated = false;
        if (states == null) return;
        for (nuint i = 0; i < states->Size / sizeof(uint); i++)
        {
            window.pendingFullScreen |= states->Data[i] == 2;
            window.pendingActivated |= states->Data[i] == 4;
        }
    }
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void SurfaceConfigureCallback(nint handle, nint proxy, uint serial);
    private static nint SurfaceConfigureAddress => SurfaceConfigureThunk.Address;
    private static class SurfaceConfigureThunk
    {
        private static readonly SurfaceConfigureCallback Handler = SurfaceConfigure;
        internal static readonly nint Address = Marshal.GetFunctionPointerForDelegate(Handler);
    }
    private static void SurfaceConfigure(nint handle, nint proxy, uint serial)
    {
        var window = Owner(handle);
        nint arg = (nint)serial;
        _ = MarshalRequest(proxy, 4, &arg);
        if (window.pendingWidth > 0) window.Width = window.pendingWidth;
        if (window.pendingHeight > 0) window.Height = window.pendingHeight;
        window.FullScreen = window.pendingFullScreen;
        window.Activated = window.pendingActivated;
        window.Configured = true;
    }
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void CloseCallback(nint handle, nint proxy);
    private static nint CloseAddress => CloseThunk.Address;
    private static class CloseThunk
    {
        private static readonly CloseCallback Handler = Close;
        internal static readonly nint Address = Marshal.GetFunctionPointerForDelegate(Handler);
    }
    private static void Close(nint handle, nint proxy) => Owner(handle).CloseRequested = true;

    [DllImport(Client, SetLastError = true)] private static extern nint wl_display_connect(nint name);
    [DllImport(Client)] private static extern void wl_display_disconnect(nint display);
    [DllImport(Client)] private static extern int wl_display_get_fd(nint display);
    [DllImport(Client)] private static extern int wl_display_get_error(nint display);
    [DllImport(Client, SetLastError = true)] private static extern int wl_display_dispatch_pending(nint display);
    [DllImport(Client, SetLastError = true)] private static extern int wl_display_flush(nint display);
    [DllImport(Client)] private static extern int wl_display_prepare_read(nint display);
    [DllImport(Client)] private static extern void wl_display_cancel_read(nint display);
    [DllImport(Client, SetLastError = true)] private static extern int wl_display_read_events(nint display);
    [DllImport(Client)] private static extern uint wl_proxy_get_version(nint proxy);
    [DllImport(Client)] private static extern void wl_proxy_destroy(nint proxy);
    [DllImport(Client)] private static extern int wl_proxy_add_listener(nint proxy, nint* listener, nint data);
    [DllImport(Client)] private static extern nint wl_proxy_marshal_array_flags(nint proxy, uint opcode, nint iface, uint version, uint flags, nint* args);
    [DllImport("libc", SetLastError = true)] private static extern int poll(PollFd* fds, nuint count, int timeout);
}
