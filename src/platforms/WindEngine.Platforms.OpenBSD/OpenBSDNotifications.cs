using System.Runtime.InteropServices;
using WindEngine.App.Services;

namespace WindEngine.Platforms.OpenBSD;

internal sealed class OpenBSDNotifications : IDisposable
{
    private const string Service = "org.freedesktop.Notifications", Path = "/org/freedesktop/Notifications";
    private const string Gio = "libgio-2.0.so", GLib = "libglib-2.0.so", GObject = "libgobject-2.0.so";
    private readonly object gate = new();
    private readonly string title;
    private static readonly nint Callback = OpenBSDCallbacks.Root(new Signal(Dispatch));
    private static readonly nint FreeCallback = OpenBSDCallbacks.Root(new Destroy(FreeHandle));
    private readonly Dictionary<(string Owner, uint Id), string> payloads = new();
    private nint bus, context;
    private uint subscription;
    private bool disposed;
    internal SystemNotifications Api { get; }

    internal OpenBSDNotifications(string title)
    {
        this.title = title ?? "WindEngine";
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DBUS_SESSION_BUS_ADDRESS")) &&
            OpenBSDInterop.TryLoad(Gio, out nint library))
        {
            OpenBSDInterop.Free(library);
            Api = RunningNotifications.Create(Show, () => { lock (gate) payloads.Clear(); }, () => Task.Run(() => Show(null)));
        }
        else Api = new();
    }

    private bool Connect()
    {
        if (bus != 0) return true;
        bus = g_bus_get_sync(2, 0, 0);
        if (bus == 0) return false;
        context = g_main_context_new();
        if (context == 0) return true;
        g_main_context_push_thread_default(context);
        try
        {
            var state = GCHandle.Alloc(this);
            try
            {
                subscription = g_dbus_connection_signal_subscribe(bus, Service, Service, "ActionInvoked", Path, 0, 0,
                    Callback, GCHandle.ToIntPtr(state), FreeCallback);
            }
            finally { if (subscription == 0) state.Free(); }
        }
        finally { g_main_context_pop_thread_default(context); }
        return true;
    }

    private string ResolveServer()
    {
        const string dbus = "org.freedesktop.DBus";
        nint args = g_variant_parse(0, "('org.freedesktop.Notifications',)", 0, 0, 0);
        nint reply = g_dbus_connection_call_sync(bus, dbus, "/org/freedesktop/DBus", dbus, "GetNameOwner",
            args, 0, 1, 1500, 0, 0);
        if (reply == 0) return null;
        try
        {
            if (!TypeIs(reply, "(s)")) return null;
            nint name = g_variant_get_child_value(reply, 0);
            try { return Marshal.PtrToStringUTF8(g_variant_get_string(name, 0)); }
            finally { g_variant_unref(name); }
        }
        finally { g_variant_unref(reply); }
    }

    private bool Show(LocalNotification item)
    {
        lock (gate)
        {
            try
            {
                if (disposed || !Connect()) return false;
                bool requestAction = item != null && subscription != 0 && item.Payload.Length > 0;
                string owner = item == null ? Service : ResolveServer();
                if (owner == null) return false;
                string actions = requestAction ? "['default', 'Open']" : "@as []";
                nint args = item == null ? 0 : g_variant_parse(0,
                    $"({Quote(title)}, uint32 0, '', {Quote(item.Title)}, {Quote(item.Body)}, {actions}, @a{{sv}} {{}}, int32 -1)",
                    0, 0, 0);
                if (item != null && args == 0) return false;
                nint reply = g_dbus_connection_call_sync(bus, owner, Path, Service, item == null ? "GetServerInformation" : "Notify",
                    args, 0, 1, 1500, 0, 0);
                if (reply == 0) return false;
                try
                {
                    uint id = requestAction && TypeIs(reply, "(u)") ? Id(reply) : 0;
                    if (id != 0)
                    {
                        if (payloads.Count >= 32) payloads.Remove(payloads.Keys.First());
                        payloads[(owner, id)] = item.Payload;
                    }
                    return true;
                }
                finally { g_variant_unref(reply); }
            }
            catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException) { return false; }
        }
    }

    internal void Pump()
    {
        // A session bus call on the timer thread must not hold up rendering.
        if (!Monitor.TryEnter(gate)) return;
        try { for (int i = 0; context != 0 && i < 16 && g_main_context_iteration(context, 0) != 0; i++) { } }
        finally { Monitor.Exit(gate); }
    }

    private static void FreeHandle(nint state) => GCHandle.FromIntPtr(state).Free();

    private static void Dispatch(nint bus, nint sender, nint path, nint iface, nint signal, nint args, nint user)
    {
        try
        {
            if (GCHandle.FromIntPtr(user).Target is not OpenBSDNotifications target || target.disposed || !TypeIs(args, "(us)")) return;
            string owner = Marshal.PtrToStringUTF8(sender);
            if (owner == null) return;
            uint id = Id(args);
            nint action = g_variant_get_child_value(args, 1);
            try
            {
                if (Marshal.PtrToStringUTF8(g_variant_get_string(action, 0)) != "default") return;
                if (target.payloads.Remove((owner, id), out var payload)) target.Api.ReceiveActivation(payload);
            }
            finally { g_variant_unref(action); }
        }
        catch (Exception error) when (error is not OutOfMemoryException) { System.Diagnostics.Debug.WriteLine(error); }
    }

    private static bool TypeIs(nint value, string type) => Marshal.PtrToStringUTF8(g_variant_get_type_string(value)) == type;
    private static uint Id(nint value)
    {
        nint child = g_variant_get_child_value(value, 0);
        try { return g_variant_get_uint32(child); }
        finally { g_variant_unref(child); }
    }

    private static string Quote(string value) => "'" + value.Replace("\0", "").Replace("\\", "\\\\")
        .Replace("'", "\\'").Replace("\r", "\\r").Replace("\n", "\\n") + "'";

    public void Dispose()
    {
        Api.Dispose();
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            if (subscription != 0) g_dbus_connection_signal_unsubscribe(bus, subscription);
            if (context != 0) { g_main_context_unref(context); context = 0; }
            if (bus != 0) { g_object_unref(bus); bus = 0; }
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void Signal(nint bus, nint sender, nint path, nint iface, nint name, nint args, nint user);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void Destroy(nint user);
    [DllImport(Gio)] private static extern nint g_bus_get_sync(int kind, nint cancellation, nint error);
    [DllImport(Gio)] private static extern uint g_dbus_connection_signal_subscribe(nint bus, string sender, string iface, string signal,
        string path, nint arg0, uint flags, nint callback, nint user, nint destroy);
    [DllImport(Gio)] private static extern void g_dbus_connection_signal_unsubscribe(nint bus, uint token);
    [DllImport(Gio)] private static extern nint g_dbus_connection_call_sync(nint bus, string service, string path, string iface, string method,
        nint args, nint result, uint flags, int timeout, nint cancellation, nint error);
    [DllImport(GLib)] private static extern nint g_variant_parse(nint type, [MarshalAs(UnmanagedType.LPUTF8Str)] string input, nint limit, nint end, nint error);
    [DllImport(GLib)] private static extern nint g_variant_get_child_value(nint value, nuint index);
    [DllImport(GLib)] private static extern uint g_variant_get_uint32(nint value);
    [DllImport(GLib)] private static extern nint g_variant_get_string(nint value, nint length);
    [DllImport(GLib)] private static extern nint g_variant_get_type_string(nint value);
    [DllImport(GLib)] private static extern void g_variant_unref(nint value);
    [DllImport(GLib)] private static extern nint g_main_context_new();
    [DllImport(GLib)] private static extern void g_main_context_unref(nint context);
    [DllImport(GLib)] private static extern void g_main_context_push_thread_default(nint context);
    [DllImport(GLib)] private static extern void g_main_context_pop_thread_default(nint context);
    [DllImport(GLib)] private static extern int g_main_context_iteration(nint context, int mayBlock);
    [DllImport(GObject)] private static extern void g_object_unref(nint value);
}
