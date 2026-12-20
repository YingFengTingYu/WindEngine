using WindEngine.App.Services;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using static WindEngine.Platforms.Linux.AtSpiNative;

namespace WindEngine.Platforms.Linux;

internal static partial class LinuxPortalFiles
{
    private const string Service = "org.freedesktop.portal.Desktop";
    private const string Desktop = "/org/freedesktop/portal/desktop";
    private const string FileChooser = "org.freedesktop.portal.FileChooser";
    private const string RequestInterface = "org.freedesktop.portal.Request";
    private const string Gio = "libgio-2.0.so.0", GLib = "libglib-2.0.so.0";

    internal static async Task<PickedFile?> PickAsync(string parent, CancellationToken cancellation)
    {
        string path = await Task.Run(() => Choose(parent, null, cancellation)).ConfigureAwait(false);
        return path == null ? null : new(Path.GetFileName(path),
            new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, useAsync: true));
    }

    internal static async Task<bool> SaveAsync(string parent, string name, Stream source, CancellationToken cancellation)
    {
        string path = await Task.Run(() => Choose(parent, name, cancellation)).ConfigureAwait(false);
        if (path == null) return false;
        await using var output = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 4096, useAsync: true);
        await source.CopyToAsync(output, cancellation).ConfigureAwait(false);
        return true;
    }

    private sealed class ResponseState
    {
        // The portal normally uses our predicted path. Remember early signals even when it
        // assigns a different path, but cap unrelated requests from another window.
        internal readonly Dictionary<string, (uint Code, string Uri)> Replies = new(StringComparer.Ordinal);
    }

    private static unsafe string Choose(string parent, string saveName, CancellationToken cancellation)
    {
        nint bus = 0, context = 0;
        uint subscription = 0;
        string pendingRequest = null;
        try
        {
            cancellation.ThrowIfCancellationRequested();
            bus = g_bus_get_sync(2, 0, 0);
            if (bus == 0) throw Unavailable();
            string token = "wind" + Guid.NewGuid().ToString("N");
            string sender = StringAt(g_dbus_connection_get_unique_name(bus));
            string senderPart = sender.TrimStart(':').Replace('.', '_');
            pendingRequest = "/org/freedesktop/portal/desktop/request/" + senderPart + "/" + token;
            var state = new ResponseState();
            context = g_main_context_new();
            g_main_context_push_thread_default(context);
            try
            {
                var handle = GCHandle.Alloc(state);
                subscription = g_dbus_connection_signal_subscribe(bus, Service, RequestInterface, "Response",
                    0, 0, 0, OnResponseAddress, GCHandle.ToIntPtr(handle), FreeStateAddress);
                if (subscription == 0) { handle.Free(); throw Unavailable(); }
            }
            finally { g_main_context_pop_thread_default(context); }

            string method = saveName == null ? "OpenFile" : "SaveFile";
            string title = saveName == null ? "Open file" : "Save file";
            string extra = saveName == null ? "" : $", 'current_name': <{Quote(saveName)}>";
            nint args = g_variant_parse(0, $"({Quote(parent)}, {Quote(title)}, @a{{sv}} {{'handle_token': <'{token}'>{extra}}})", 0, 0, 0);
            if (args == 0) throw Unavailable();
            nint request = g_dbus_connection_call_sync(bus, Service, Desktop, FileChooser, method, args,
                0, 0, 3000, 0, 0);
            if (request == 0) throw Unavailable();
            try
            {
                string returned = ChildText(request, 0);
                if (!returned.StartsWith("/org/freedesktop/portal/desktop/request/", StringComparison.Ordinal))
                    throw new IOException("The desktop portal returned an invalid file request.");
                pendingRequest = returned;
            }
            finally { g_variant_unref(request); }

            long started = Stopwatch.GetTimestamp();
            while (BclCompat.GetElapsedTime(started) < TimeSpan.FromMinutes(5))
            {
                cancellation.ThrowIfCancellationRequested();
                for (int i = 0; i < 32 && g_main_context_iteration(context, 0) != 0; i++) { }
                if (state.Replies.TryGetValue(pendingRequest, out var response))
                {
                    pendingRequest = null;
                    if (response.Code == 1) return null; // user closed/cancelled
                    if (response.Code != 0) throw new IOException("The desktop portal could not complete the file dialog.");
                    if (!Uri.TryCreate(response.Uri, UriKind.Absolute, out var uri) || !uri.IsFile ||
                        (!string.IsNullOrEmpty(uri.Host) && !uri.IsLoopback) || !Path.IsPathFullyQualified(uri.LocalPath))
                        throw new IOException("The desktop portal did not return a local file.");
                    return uri.LocalPath;
                }
                Thread.Sleep(16);
            }
            throw new TimeoutException("The desktop file dialog did not respond.");
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException)
        { throw new PlatformNotSupportedException("The system desktop file chooser is unavailable.", error); }
        finally
        {
            if (bus != 0 && pendingRequest != null)
            {
                nint closed = g_dbus_connection_call_sync(bus, Service, pendingRequest, RequestInterface, "Close", 0, 0, 1, 400, 0, 0);
                if (closed != 0) g_variant_unref(closed);
            }
            if (subscription != 0)
            {
                g_dbus_connection_signal_unsubscribe(bus, subscription);
                for (int i = 0; i < 32 && g_main_context_iteration(context, 0) != 0; i++) { }
            }
            if (context != 0) g_main_context_unref(context);
            if (bus != 0) g_object_unref(bus);
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void FreeStateCallback(nint value);
    private static readonly FreeStateCallback FreeStateHandler = FreeState;
    private static readonly nint FreeStateAddress = Marshal.GetFunctionPointerForDelegate(FreeStateHandler);
    private static void FreeState(nint value) => GCHandle.FromIntPtr(value).Free();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void OnResponseCallback(nint bus, nint sender, nint path, nint iface, nint name, nint args, nint user);
    private static readonly OnResponseCallback OnResponseHandler = OnResponse;
    private static readonly nint OnResponseAddress = Marshal.GetFunctionPointerForDelegate(OnResponseHandler);
    private static void OnResponse(nint bus, nint sender, nint path, nint iface, nint name, nint args, nint user)
    {
        try
        {
            var state = (ResponseState)GCHandle.FromIntPtr(user).Target;
            if (state.Replies.Count >= 32) return;
            nint code = g_variant_get_child_value(args, 0);
            nint dict = g_variant_get_child_value(args, 1);
            try
            {
                uint result = g_variant_get_uint32(code);
                string uri = null;
                if (result == 0)
                {
                    nint uris = g_variant_lookup_value(dict, "uris", 0);
                    if (uris != 0)
                    {
                        try { if (g_variant_n_children(uris) > 0) uri = ChildText(uris, 0); }
                        finally { g_variant_unref(uris); }
                    }
                }
                state.Replies[StringAt(path)] = (result, uri);
            }
            finally { g_variant_unref(code); g_variant_unref(dict); }
        }
        catch (Exception error) { System.Diagnostics.Debug.WriteLine(error); }
    }

    private static string ChildText(nint value, nuint index)
    {
        nint child = g_variant_get_child_value(value, index);
        try { return StringAt(g_variant_get_string(child, 0)); }
        finally { g_variant_unref(child); }
    }

    private static string StringAt(nint ptr) => Marshal.PtrToStringUTF8(ptr) ?? "";
    private static string Quote(string value) => "'" + value.Replace("\0", "").Replace("\\", "\\\\")
        .Replace("'", "\\'").Replace("\r", "\\r").Replace("\n", "\\n") + "'";
    private static PlatformNotSupportedException Unavailable() => new("The system desktop file chooser is unavailable.");

    [DllImport(Gio, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
    private static unsafe extern uint g_dbus_connection_signal_subscribe(nint bus, string sender, string iface, string member,
        nint path, nint arg0, uint flags, nint callback,
        nint data, nint destroy);
    [DllImport(Gio, CallingConvention = CallingConvention.Cdecl)] private static extern void g_dbus_connection_signal_unsubscribe(nint bus, uint subscription);
    [DllImport(GLib, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
    private static extern nint g_variant_lookup_value(nint dictionary, string key, nint type);
    [DllImport(GLib, CallingConvention = CallingConvention.Cdecl)] private static extern nuint g_variant_n_children(nint value);
}
