using System.Runtime.InteropServices;

namespace WindEngine.Platforms.FreeBSD;

internal static unsafe partial class AtSpiNative
{
    private const string GLib = "libglib-2.0.so.0";
    private const string GObject = "libgobject-2.0.so.0";
    private const string Gio = "libgio-2.0.so.0";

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
        internal delegate* unmanaged[Cdecl]<nint, nint, nint, nint, nint, nint, nint, nint, void> Method;
        internal delegate* unmanaged[Cdecl]<nint, nint, nint, nint, nint, nint, nint, nint> GetProperty;
        internal delegate* unmanaged[Cdecl]<nint, nint, nint, nint, nint, nint, nint, nint, int> SetProperty;
        private nint pad0, pad1, pad2, pad3, pad4, pad5, pad6, pad7;
    }

    [LibraryImport(Gio)] internal static partial nint g_bus_get_sync(int type, nint cancellable, nint error);
    [LibraryImport(Gio, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint g_dbus_connection_new_for_address_sync(string address, int flags, nint observer, nint cancellable, nint error);
    [LibraryImport(Gio)] internal static partial nint g_dbus_connection_get_unique_name(nint connection);
    [LibraryImport(Gio, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint g_dbus_connection_call_sync(nint connection, string bus, string path, string iface,
        string method, nint parameters, nint replyType, int flags, int timeout, nint cancellable, nint error);
    [LibraryImport(Gio, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint g_dbus_node_info_new_for_xml(string xml, nint error);
    [LibraryImport(Gio, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint g_dbus_node_info_lookup_interface(nint node, string name);
    [LibraryImport(Gio)] internal static partial void g_dbus_node_info_unref(nint node);
    [LibraryImport(Gio, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial uint g_dbus_connection_register_object(nint connection, string path, nint info, VTable* table,
        nint data, nint destroy, nint error);
    [LibraryImport(Gio)] internal static partial int g_dbus_connection_unregister_object(nint connection, uint registration);
    [LibraryImport(Gio)] internal static partial int g_dbus_connection_close_sync(nint connection, nint cancellable, nint error);
    [LibraryImport(Gio)] internal static partial void g_dbus_method_invocation_return_value(nint invocation, nint value);
    [LibraryImport(Gio, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial void g_dbus_method_invocation_return_dbus_error(nint invocation, string errorName, string message);
    [LibraryImport(Gio, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int g_dbus_connection_emit_signal(nint connection, nint destination, string path, string iface,
        string signal, nint args, nint error);

    [LibraryImport(GObject)] internal static partial nint g_object_ref(nint instance);
    [LibraryImport(GObject)] internal static partial void g_object_unref(nint instance);
    [LibraryImport(GLib)] internal static partial nint g_main_context_new();
    [LibraryImport(GLib)] internal static partial void g_main_context_unref(nint context);
    [LibraryImport(GLib)] internal static partial void g_main_context_push_thread_default(nint context);
    [LibraryImport(GLib)] internal static partial void g_main_context_pop_thread_default(nint context);
    [LibraryImport(GLib)] internal static partial int g_main_context_iteration(nint context, int mayBlock);
    [LibraryImport(GLib, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint g_variant_parse(nint type, string text, nint limit, nint end, nint error);
    [LibraryImport(GLib)] internal static partial void g_variant_unref(nint variant);
    [LibraryImport(GLib)] internal static partial nint g_variant_get_child_value(nint variant, nuint index);
    [LibraryImport(GLib)] internal static partial nint g_variant_get_string(nint variant, nint length);
    [LibraryImport(GLib)] internal static partial int g_variant_get_int32(nint variant);
    [LibraryImport(GLib)] internal static partial uint g_variant_get_uint32(nint variant);
    [LibraryImport(GLib)] internal static partial double g_variant_get_double(nint variant);
}
