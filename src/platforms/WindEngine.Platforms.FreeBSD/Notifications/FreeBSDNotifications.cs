using System.Runtime.InteropServices;
using WindEngine.App.Services;
using static WindEngine.Platforms.FreeBSD.AtSpiNative;

namespace WindEngine.Platforms.FreeBSD.Notifications;

internal sealed class FreeBSDNotifications : IDisposable
{
    private const string Service = "org.freedesktop.Notifications", Path = "/org/freedesktop/Notifications";
    private const string Dbus = "org.freedesktop.DBus", DbusPath = "/org/freedesktop/DBus";
    private const string Gio = "libgio-2.0.so.0", GLib = "libglib-2.0.so.0";
    private static readonly nint Signal = FreeBSDCallbacks.Root(new SignalCallback(OnSignal));
    private static readonly nint DisposeUserData = FreeBSDCallbacks.Root(new FreeUserData(Free));
    private readonly object gate = new();
    private readonly Dictionary<(string Owner, uint Id), Pending> activations = new();
    private readonly Action<string> activateWindow;
    private sealed record Pending(string Payload, string Token = null);
    private nint context, bus;
    private uint subscription;
    private bool disposed;
    internal SystemNotifications Notifications { get; }

    private FreeBSDNotifications(string title, Action<string> activateWindow)
    {
        this.activateWindow = activateWindow;
        Notifications = RunningNotifications.Create(item => Show(title, item),
            permission: () => Task.Run(CanDeliver));
    }

    internal static FreeBSDNotifications TryCreate(string title, Action<string> activateWindow) =>
        HasLocalSessionBus ? TryConnect(title, activateWindow, static () => g_bus_get_sync(2, 0, 0)) : null;

    // The factory supplies an owned reference. The normal host always uses its local session bus.
    internal static FreeBSDNotifications TryConnect(string title, Action<string> activateWindow, Func<nint> openBus)
    {
        var session = new FreeBSDNotifications(title, activateWindow);
        GCHandle state = default;
        try
        {
            session.context = g_main_context_new();
            if (session.context == 0) return null;
            g_main_context_push_thread_default(session.context);
            try
            {
                session.bus = openBus();
                if (session.bus == 0) return null;
                state = GCHandle.Alloc(session);
                session.subscription = g_dbus_connection_signal_subscribe(session.bus, Service, Service,
                    null, Path, null, 0, Signal, GCHandle.ToIntPtr(state), DisposeUserData);
                return session.subscription != 0 ? session : null;
            }
            finally { g_main_context_pop_thread_default(session.context); }
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException) { return null; }
        finally
        {
            if (session.subscription == 0)
            {
                if (state.IsAllocated) state.Free();
                session.Dispose();
            }
        }
    }

    internal void Pump()
    {
        if (!Monitor.TryEnter(gate)) return;
        try { for (int i = 0; context != 0 && i < 16 && g_main_context_iteration(context, 0) != 0; ++i) { } }
        finally { Monitor.Exit(gate); }
    }

    private bool CanDeliver()
    {
        lock (gate)
        {
            if (disposed) return false;
            nint reply = g_dbus_connection_call_sync(bus, Service, Path, Service, "GetServerInformation",
                0, 0, 0, 1500, 0, 0);
            if (reply == 0) return false;
            g_variant_unref(reply);
            return true;
        }
    }

    private string ResolveOwner()
    {
        nint parameters = g_variant_parse(0, $"({Quote(Service)},)", 0, 0, 0);
        nint reply = g_dbus_connection_call_sync(bus, Dbus, DbusPath, Dbus, "GetNameOwner", parameters, 0, 0, 1500, 0, 0);
        if (reply == 0) return null;
        try { return ChildString(reply, 0); }
        finally { g_variant_unref(reply); }
    }

    private bool Show(string app, LocalNotification item)
    {
        lock (gate)
        {
            if (disposed) return false;
            string owner = ResolveOwner();
            if (owner == null && CanDeliver()) owner = ResolveOwner();
            if (owner == null) return false;
            bool actionable = SupportsActions(owner);
            string actions = actionable ? "['default', 'Open']" : "@as []";
            nint parameters = g_variant_parse(0,
                $"({Quote(app)}, uint32 0, '', {Quote(item.Title)}, {Quote(item.Body)}, {actions}, @a{{sv}} {{}}, -1)",
                0, 0, 0);
            if (parameters == 0) return false;
            // Address a unique connection: a restarted daemon cannot reuse an old ID.
            nint reply = g_dbus_connection_call_sync(bus, owner, Path, Service, "Notify", parameters, 0, 0, 1500, 0, 0);
            if (reply == 0) return false;
            try
            {
                if (Signature(reply) != "(u)") return false;
                uint id = ChildUInt32(reply, 0);
                if (id == 0) return false;
                if (actionable)
                {
                    if (activations.Count >= 64) activations.Remove(activations.Keys.First());
                    activations[(owner, id)] = new(item.Payload);
                }
                return true;
            }
            finally { g_variant_unref(reply); }
        }
    }

    private bool SupportsActions(string owner)
    {
        nint result = g_dbus_connection_call_sync(bus, owner, Path, Service, "GetCapabilities", 0, 0, 0, 1500, 0, 0);
        if (result == 0) return false;
        try
        {
            if (Signature(result) != "(as)") return false;
            nint names = g_variant_get_child_value(result, 0);
            try
            {
                for (nuint i = 0, count = g_variant_n_children(names); i < count; i++)
                    if (ChildString(names, i) == "actions") return true;
            }
            finally { g_variant_unref(names); }
            return false;
        }
        finally { g_variant_unref(result); }
    }

    private static void OnSignal(nint connection, nint sender, nint path, nint iface, nint signal, nint parameters, nint user)
    {
        try
        {
            if (GCHandle.FromIntPtr(user).Target is not FreeBSDNotifications session) return;
            string type = Marshal.PtrToStringUTF8(signal);
            string signature = type switch
            {
                "ActionInvoked" or "ActivationToken" => "(us)",
                "NotificationClosed" => "(uu)",
                _ => null
            };
            if (signature == null || Signature(parameters) != signature) return;
            string owner = Marshal.PtrToStringUTF8(sender);
            if (owner == null) return;
            lock (session.gate)
            {
                if (session.disposed) return;
                var key = (owner, ChildUInt32(parameters, 0));
                if (!session.activations.TryGetValue(key, out var pending)) return;
                if (type == "NotificationClosed") session.activations.Remove(key);
                else if (type == "ActivationToken")
                {
                    string token = ChildString(parameters, 1);
                    if (token is { Length: > 0 and <= 4096 })
                        session.activations[key] = pending with { Token = token };
                }
                else if (ChildString(parameters, 1) == "default")
                {
                    session.activations.Remove(key);
                    session.Notifications.ReceiveActivation(pending.Payload);
                    session.activateWindow(pending.Token);
                }
            }
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            System.Diagnostics.Debug.WriteLine(error);
        }
    }

    private static void Free(nint user) => GCHandle.FromIntPtr(user).Free();

    private static string Signature(nint variant) =>
        variant == 0 ? null : Marshal.PtrToStringUTF8(g_variant_get_type_string(variant));

    private static uint ChildUInt32(nint tuple, nuint index)
    {
        nint child = g_variant_get_child_value(tuple, index);
        if (child == 0) return 0;
        try { return g_variant_get_uint32(child); }
        finally { g_variant_unref(child); }
    }

    private static string ChildString(nint tuple, nuint index)
    {
        nint child = g_variant_get_child_value(tuple, index);
        if (child == 0) return null;
        try { return Marshal.PtrToStringUTF8(g_variant_get_string(child, 0)); }
        finally { g_variant_unref(child); }
    }

    private static string Quote(string value) => "'" + (value ?? "").Replace("\0", "").Replace("\\", "\\\\")
        .Replace("'", "\\'").Replace("\r", "\\r").Replace("\n", "\\n") + "'";

    public void Dispose()
    {
        Notifications.Dispose();
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            activations.Clear();
            if (subscription != 0) g_dbus_connection_signal_unsubscribe(bus, subscription);
            if (bus != 0) g_object_unref(bus);
            if (context != 0)
            {
                // The GDBus destroy callback owns releasing the managed handle, including queued signals.
                for (int i = 0; i < 16 && g_main_context_iteration(context, 0) != 0; ++i) { }
                g_main_context_unref(context);
                context = 0;
            }
        }
    }

    [DllImport(GLib, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint g_variant_get_type_string(nint value);
    [DllImport(GLib, CallingConvention = CallingConvention.Cdecl)]
    private static extern nuint g_variant_n_children(nint value);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void SignalCallback(nint connection, nint sender, nint path, nint iface, nint signal, nint parameters, nint user);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void FreeUserData(nint user);
    [DllImport(Gio, CallingConvention = CallingConvention.Cdecl)]
    private static extern uint g_dbus_connection_signal_subscribe(nint connection,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string sender, [MarshalAs(UnmanagedType.LPUTF8Str)] string iface,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string member, [MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string arg0, int flags, nint callback, nint state, nint destroy);
    [DllImport(Gio, CallingConvention = CallingConvention.Cdecl)]
    private static extern void g_dbus_connection_signal_unsubscribe(nint connection, uint id);
}
