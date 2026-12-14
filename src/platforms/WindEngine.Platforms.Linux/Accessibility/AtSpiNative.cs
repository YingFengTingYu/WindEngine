using System.Runtime.InteropServices;

namespace WindEngine.Platforms.Linux;

internal static unsafe partial class AtSpiNative
{
    private const string GLib = "libglib-2.0.so.0";
    private const string GObject = "libgobject-2.0.so.0";
    private const string Gio = "libgio-2.0.so.0";

    [StructLayout(LayoutKind.Sequential)]
    internal struct VTable
    {
        internal nint Method;
        internal nint GetProperty;
        internal nint SetProperty;
        private nint pad0, pad1, pad2, pad3, pad4, pad5, pad6, pad7;
    }

    [DllImport(Gio, CallingConvention = CallingConvention.Cdecl)] internal static extern nint g_bus_get_sync(int type, nint cancellable, nint error);
    [DllImport(Gio, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
    internal static extern nint g_dbus_connection_new_for_address_sync(string address, int flags, nint observer, nint cancellable, nint error);
    [DllImport(Gio, CallingConvention = CallingConvention.Cdecl)] internal static extern nint g_dbus_connection_get_unique_name(nint connection);
    [DllImport(Gio, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
    internal static extern nint g_dbus_connection_call_sync(nint connection, string bus, string path, string iface,
        string method, nint parameters, nint replyType, int flags, int timeout, nint cancellable, nint error);
    [DllImport(Gio, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
    internal static extern nint g_dbus_node_info_new_for_xml(string xml, nint error);
    [DllImport(Gio, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
    internal static extern nint g_dbus_node_info_lookup_interface(nint node, string name);
    [DllImport(Gio, CallingConvention = CallingConvention.Cdecl)] internal static extern void g_dbus_node_info_unref(nint node);
    [DllImport(Gio, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
    internal static extern uint g_dbus_connection_register_object(nint connection, string path, nint info, VTable* table,
        nint data, nint destroy, nint error);
    [DllImport(Gio, CallingConvention = CallingConvention.Cdecl)] internal static extern int g_dbus_connection_unregister_object(nint connection, uint registration);
    [DllImport(Gio, CallingConvention = CallingConvention.Cdecl)] internal static extern int g_dbus_connection_close_sync(nint connection, nint cancellable, nint error);
    [DllImport(Gio, CallingConvention = CallingConvention.Cdecl)] internal static extern void g_dbus_method_invocation_return_value(nint invocation, nint value);
    [DllImport(Gio, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
    internal static extern void g_dbus_method_invocation_return_dbus_error(nint invocation, string errorName, string message);
    [DllImport(Gio, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
    internal static extern int g_dbus_connection_emit_signal(nint connection, nint destination, string path, string iface,
        string signal, nint args, nint error);

    [DllImport(GObject, CallingConvention = CallingConvention.Cdecl)] internal static extern nint g_object_ref(nint instance);
    [DllImport(GObject, CallingConvention = CallingConvention.Cdecl)] internal static extern void g_object_unref(nint instance);
    [DllImport(GLib, CallingConvention = CallingConvention.Cdecl)] internal static extern nint g_main_context_new();
    [DllImport(GLib, CallingConvention = CallingConvention.Cdecl)] internal static extern void g_main_context_unref(nint context);
    [DllImport(GLib, CallingConvention = CallingConvention.Cdecl)] internal static extern void g_main_context_push_thread_default(nint context);
    [DllImport(GLib, CallingConvention = CallingConvention.Cdecl)] internal static extern void g_main_context_pop_thread_default(nint context);
    [DllImport(GLib, CallingConvention = CallingConvention.Cdecl)] internal static extern int g_main_context_iteration(nint context, int mayBlock);
    [DllImport(GLib, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
    internal static extern nint g_variant_parse(nint type, string text, nint limit, nint end, nint error);
    [DllImport(GLib, CallingConvention = CallingConvention.Cdecl)] internal static extern void g_variant_unref(nint variant);
    [DllImport(GLib, CallingConvention = CallingConvention.Cdecl)] internal static extern nint g_variant_get_child_value(nint variant, nuint index);
    [DllImport(GLib, CallingConvention = CallingConvention.Cdecl)] internal static extern nint g_variant_get_string(nint variant, nint length);
    [DllImport(GLib, CallingConvention = CallingConvention.Cdecl)] internal static extern int g_variant_get_int32(nint variant);
    [DllImport(GLib, CallingConvention = CallingConvention.Cdecl)] internal static extern uint g_variant_get_uint32(nint variant);
    [DllImport(GLib, CallingConvention = CallingConvention.Cdecl)] internal static extern double g_variant_get_double(nint variant);
}
