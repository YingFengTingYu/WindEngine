using System.Runtime.InteropServices;
using WindEngine.App.Services;
using static WindEngine.Platforms.NetBSD.AtSpiNative;

namespace WindEngine.Platforms.NetBSD.Notifications;

internal sealed class NetBSDNotifications : IDisposable
{
    private const string Service = "org.freedesktop.Notifications", Path = "/org/freedesktop/Notifications";
    private const string Dbus = "org.freedesktop.DBus", DbusPath = "/org/freedesktop/DBus";
    private const string Gio = "/usr/pkg/lib/libgio-2.0.so.0", GLib = "/usr/pkg/lib/libglib-2.0.so.0";
    private static readonly nint Signal = NetBSDCallbacks.Root(new SignalCallback(OnSignal));
    private static readonly nint DisposeUserData = NetBSDCallbacks.Root(new FreeUserData(Free));
    private readonly object gate = new();
    private readonly NotificationActivations activations = new();
    private nint context, bus;
    private uint subscription;
    private bool disposed;
    internal SystemNotifications Notifications { get; }

    private NetBSDNotifications(string title)
    {
        Notifications = RunningNotifications.Create(item => Show(title, item),
            permission: () => Task.Run(CanDeliver));
    }

    internal static NetBSDNotifications TryCreate(string title)
    {
        if (!HasLocalSessionBus) return null;
        var session = new NetBSDNotifications(title);
        GCHandle state = default;
        try
        {
            session.context = g_main_context_new();
            if (session.context == 0) return null;
            g_main_context_push_thread_default(session.context);
            try
            {
                session.bus = g_bus_get_sync(2, 0, 0);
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
        if (context == 0) return;
        for (int i = 0; i < 16 && g_main_context_iteration(context, 0) != 0; ++i) { }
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
            nint parameters = g_variant_parse(0,
                $"({Quote(app)}, uint32 0, '', {Quote(item.Title)}, {Quote(item.Body)}, ['default', 'Open'], @a{{sv}} {{}}, -1)",
                0, 0, 0);
            if (parameters == 0) return false;
            // Address a unique connection: a restarted daemon cannot reuse an old ID.
            nint reply = g_dbus_connection_call_sync(bus, owner, Path, Service, "Notify", parameters, 0, 0, 1500, 0, 0);
            if (reply == 0) return false;
            try { if (Signature(reply) == "(u)") activations.Record(owner, ChildUInt32(reply, 0), item.Payload); }
            finally { g_variant_unref(reply); }
            return true;
        }
    }

    private static void OnSignal(nint connection, nint sender, nint path, nint iface, nint signal, nint parameters, nint user)
    {
        try
        {
            if (GCHandle.FromIntPtr(user).Target is not NetBSDNotifications session) return;
            string type = Marshal.PtrToStringUTF8(signal);
            if (type is not ("ActionInvoked" or "NotificationClosed") ||
                Signature(parameters) != (type == "ActionInvoked" ? "(us)" : "(uu)")) return;
            string owner = Marshal.PtrToStringUTF8(sender);
            if (owner == null) return;
            lock (session.gate)
            {
                if (session.disposed) return;
                uint id = ChildUInt32(parameters, 0);
                if (type == "NotificationClosed") session.activations.Forget(owner, id);
                else if (ChildString(parameters, 1) == "default" && session.activations.Take(owner, id, out string payload))
                    session.Notifications.ReceiveActivation(payload);
            }
        }
        catch (Exception error)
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

internal sealed class NotificationActivations
{
    private readonly Dictionary<(string Owner, uint Id), string> pending = new();
    internal void Record(string owner, uint id, string payload)
    {
        if (id == 0) return;
        if (pending.Count >= 64) pending.Remove(pending.Keys.First());
        pending[(owner, id)] = payload;
    }
    internal bool Take(string owner, uint id, out string payload) => pending.Remove((owner, id), out payload);
    internal void Forget(string owner, uint id) => pending.Remove((owner, id));
}
