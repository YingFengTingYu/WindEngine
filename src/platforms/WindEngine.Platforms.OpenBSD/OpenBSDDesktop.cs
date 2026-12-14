using System.Runtime.InteropServices;
using WindEngine.App;
using WindEngine.App.Services;

namespace WindEngine.Platforms.OpenBSD;

/// <summary>Optional features from an already-installed GTK/GIO desktop; absent on a minimal system.</summary>
internal static class OpenBSDDesktop
{
    private const string Gtk = "libgtk-3.so", Gio = "libgio-2.0.so", GLib = "libglib-2.0.so", GObject = "libgobject-2.0.so";

    internal static SystemInteraction Create(AppLoop loop) => new(
        async () =>
        {
            string path = await loop.InvokeAsync(() => Choose(null), loop.Lifetime).ConfigureAwait(false);
            return path == null ? null : new(Path.GetFileName(path), new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, true));
        },
        async (name, source) =>
        {
            string path = await loop.InvokeAsync(() => Choose(name), loop.Lifetime).ConfigureAwait(false);
            if (path == null) return false;
            loop.Lifetime.ThrowIfCancellationRequested();
            await using var output = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 4096, true);
            await source.CopyToAsync(output, loop.Lifetime).ConfigureAwait(false);
            return true;
        },
        static url => Task.Run(() =>
        {
            try
            {
                int result = g_app_info_launch_default_for_uri(url.AbsoluteUri, 0, out nint error);
                if (error != 0) g_error_free(error);
                return result != 0;
            }
            catch (Exception error) when (Missing(error)) { return false; }
        }),
        (title, error) => loop.InvokeAsync(() =>
        {
            if (!ShowError(title, error.ToString())) Console.Error.WriteLine($"{title}: {error}");
        }, loop.Lifetime));

    private static string Choose(string name)
    {
        try
        {
            if (gtk_init_check(0, 0) == 0) throw Unavailable();
            bool saving = name != null;
            nint dialog = gtk_file_chooser_native_new(saving ? "Save file" : "Open file", 0, saving ? 1 : 0, 0, 0);
            if (dialog == 0) throw Unavailable();
            try
            {
                gtk_file_chooser_set_local_only(dialog, 1);
                if (saving)
                {
                    gtk_file_chooser_set_current_name(dialog, name);
                    gtk_file_chooser_set_do_overwrite_confirmation(dialog, 1);
                }
                if (gtk_native_dialog_run(dialog) != -3) return null; // GTK_RESPONSE_ACCEPT
                nint value = gtk_file_chooser_get_filename(dialog);
                try
                {
                    string path = Marshal.PtrToStringUTF8(value);
                    if (string.IsNullOrEmpty(path) || !Path.IsPathFullyQualified(path))
                        throw new IOException("The desktop file chooser did not return an absolute local filename.");
                    return path;
                }
                finally { if (value != 0) g_free(value); }
            }
            finally { g_object_unref(dialog); }
        }
        catch (Exception error) when (Missing(error)) { throw Unavailable(error); }
    }

    private static bool ShowError(string title, string message)
    {
        try
        {
            if (gtk_init_check(0, 0) == 0) return false;
            nint dialog = gtk_message_dialog_new(0, 1, 3, 2, "%s", message);
            if (dialog == 0) return false;
            try { gtk_window_set_title(dialog, title); gtk_dialog_run(dialog); return true; }
            finally { gtk_widget_destroy(dialog); }
        }
        catch (Exception error) when (Missing(error)) { return false; }
    }

    private static bool Missing(Exception error) => error is DllNotFoundException or EntryPointNotFoundException;
    private static PlatformNotSupportedException Unavailable(Exception error = null) => new("No GTK3 desktop file chooser is available.", error);

    [DllImport(Gtk)] private static extern int gtk_init_check(nint argc, nint argv);
    [DllImport(Gtk)] private static extern nint gtk_file_chooser_native_new([MarshalAs(UnmanagedType.LPUTF8Str)] string title,
        nint parent, int action, nint accept, nint cancel);
    [DllImport(Gtk)] private static extern void gtk_file_chooser_set_local_only(nint dialog, int local);
    [DllImport(Gtk)] private static extern void gtk_file_chooser_set_do_overwrite_confirmation(nint dialog, int confirm);
    [DllImport(Gtk)] private static extern void gtk_file_chooser_set_current_name(nint dialog, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(Gtk)] private static extern int gtk_native_dialog_run(nint dialog);
    [DllImport(Gtk)] private static extern nint gtk_file_chooser_get_filename(nint dialog);
    [DllImport(Gtk)] private static extern nint gtk_message_dialog_new(nint parent, int flags, int type, int buttons,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string format, [MarshalAs(UnmanagedType.LPUTF8Str)] string message);
    [DllImport(Gtk)] private static extern void gtk_window_set_title(nint window, [MarshalAs(UnmanagedType.LPUTF8Str)] string title);
    [DllImport(Gtk)] private static extern int gtk_dialog_run(nint window);
    [DllImport(Gtk)] private static extern void gtk_widget_destroy(nint widget);
    [DllImport(Gio)] private static extern int g_app_info_launch_default_for_uri([MarshalAs(UnmanagedType.LPUTF8Str)] string path, nint context, out nint error);
    [DllImport(GLib)] private static extern void g_error_free(nint error);
    [DllImport(GLib)] private static extern void g_free(nint pointer);
    [DllImport(GObject)] private static extern void g_object_unref(nint pointer);
}
