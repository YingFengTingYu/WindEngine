using System.Runtime.InteropServices;

namespace WindEngine.Platforms.NetBSD;

internal static unsafe partial class AtSpiNative
{
    private const string GLib = "/usr/pkg/lib/libglib-2.0.so.0";
    private const string GObject = "/usr/pkg/lib/libgobject-2.0.so.0";
    private const string Gio = "/usr/pkg/lib/libgio-2.0.so.0";

    // Do not autolaunch a D-Bus daemon from a bare X11/Wayland session or
    // connect to a network address. Desktop feature availability is optional.
    internal static bool IsLocalBusAddress(string address) =>
        !string.IsNullOrWhiteSpace(address) &&
        address.Split(';').All(static candidate => candidate.StartsWith("unix:", StringComparison.Ordinal));

    internal static bool HasLocalSessionBus =>
        IsLocalBusAddress(Environment.GetEnvironmentVariable("DBUS_SESSION_BUS_ADDRESS"));

    [StructLayout(LayoutKind.Sequential)]
    internal struct VTable
    {
        internal nint Method;
        internal nint GetProperty;
        internal nint SetProperty;
        private nint pad0, pad1, pad2, pad3, pad4, pad5, pad6, pad7;
    }

    [DllImport(Gio, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] internal static extern nint g_bus_get_sync(int type, nint cancellable, nint error);
    [DllImport(Gio, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern nint g_dbus_connection_new_for_address_sync([MarshalAs(UnmanagedType.LPUTF8Str)] string address, int flags, nint observer, nint cancellable, nint error);
    [DllImport(Gio, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] internal static extern nint g_dbus_connection_get_unique_name(nint connection);
    [DllImport(Gio, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern nint g_dbus_connection_call_sync(nint connection, [MarshalAs(UnmanagedType.LPUTF8Str)] string bus, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, [MarshalAs(UnmanagedType.LPUTF8Str)] string iface,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string method, nint parameters, nint replyType, int flags, int timeout, nint cancellable, nint error);
    [DllImport(Gio, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern nint g_dbus_node_info_new_for_xml([MarshalAs(UnmanagedType.LPUTF8Str)] string xml, nint error);
    [DllImport(Gio, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern nint g_dbus_node_info_lookup_interface(nint node, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(Gio, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] internal static extern void g_dbus_node_info_unref(nint node);
    [DllImport(Gio, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern uint g_dbus_connection_register_object(nint connection, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, nint info, VTable* table,
        nint data, nint destroy, nint error);
    [DllImport(Gio, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] internal static extern int g_dbus_connection_unregister_object(nint connection, uint registration);
    [DllImport(Gio, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] internal static extern int g_dbus_connection_close_sync(nint connection, nint cancellable, nint error);
    [DllImport(Gio, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] internal static extern void g_dbus_method_invocation_return_value(nint invocation, nint value);
    [DllImport(Gio, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern void g_dbus_method_invocation_return_dbus_error(nint invocation, [MarshalAs(UnmanagedType.LPUTF8Str)] string errorName, [MarshalAs(UnmanagedType.LPUTF8Str)] string message);
    [DllImport(Gio, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern int g_dbus_connection_emit_signal(nint connection, nint destination, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, [MarshalAs(UnmanagedType.LPUTF8Str)] string iface,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string signal, nint args, nint error);

    [DllImport(GObject, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] internal static extern nint g_object_ref(nint instance);
    [DllImport(GObject, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] internal static extern void g_object_unref(nint instance);
    [DllImport(GLib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] internal static extern nint g_main_context_new();
    [DllImport(GLib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] internal static extern void g_main_context_unref(nint context);
    [DllImport(GLib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] internal static extern void g_main_context_push_thread_default(nint context);
    [DllImport(GLib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] internal static extern void g_main_context_pop_thread_default(nint context);
    [DllImport(GLib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] internal static extern int g_main_context_iteration(nint context, int mayBlock);
    [DllImport(GLib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern nint g_variant_parse(nint type, [MarshalAs(UnmanagedType.LPUTF8Str)] string text, nint limit, nint end, nint error);
    [DllImport(GLib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] internal static extern void g_variant_unref(nint variant);
    [DllImport(GLib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] internal static extern nint g_variant_get_child_value(nint variant, nuint index);
    [DllImport(GLib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] internal static extern nint g_variant_get_string(nint variant, nint length);
    [DllImport(GLib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] internal static extern int g_variant_get_int32(nint variant);
    [DllImport(GLib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] internal static extern uint g_variant_get_uint32(nint variant);
    [DllImport(GLib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] internal static extern double g_variant_get_double(nint variant);
}
