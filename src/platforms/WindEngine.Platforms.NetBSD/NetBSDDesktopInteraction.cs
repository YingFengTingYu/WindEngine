using WindEngine.App;
using WindEngine.App.Services;
using System.Runtime.InteropServices;

namespace WindEngine.Platforms.NetBSD;

internal static partial class NetBSDDesktopInteraction
{
    internal static SystemInteraction Create(AppLoop loop = null, string parent = "", Func<string> parentProvider = null) => new(
        () => NetBSDPortalFiles.PickAsync(parentProvider?.Invoke() ?? parent, loop?.Lifetime ?? default),
        (name, source) => NetBSDPortalFiles.SaveAsync(parentProvider?.Invoke() ?? parent, name, source, loop?.Lifetime ?? default),
        static url => Task.Run(() => LaunchUrl(url.AbsoluteUri)),
        (title, error) =>
        {
            void Show()
            {
                if (!TryShowGtkError(title, error.ToString())) Console.Error.WriteLine($"{title}: {error}");
            }
            if (loop != null && !loop.CheckAccess()) return loop.InvokeAsync(Show);
            Show();
            return Task.CompletedTask;
        });

    private static bool TryShowGtkError(string title, string text)
    {
        const int Modal = 1, Error = 3, Close = 2;
        try
        {
            if (gtk_init_check(0, 0) == 0) return false;
            nint dialog = gtk_message_dialog_new(0, Modal, Error, Close, "%s", text);
            if (dialog == 0) return false;
            try
            {
                gtk_window_set_title(dialog, title);
                gtk_dialog_run(dialog);
                return true;
            }
            finally { gtk_widget_destroy(dialog); }
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException) { return false; }
    }

    private const string Gtk = "/usr/pkg/lib/libgtk-3.so.0";
    [DllImport(Gtk, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] private static extern int gtk_init_check(nint argc, nint argv);
    [DllImport(Gtk, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern nint gtk_message_dialog_new(nint parent, int flags, int type, int buttons, [MarshalAs(UnmanagedType.LPUTF8Str)] string format, [MarshalAs(UnmanagedType.LPUTF8Str)] string text);
    [DllImport(Gtk, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern void gtk_window_set_title(nint window, [MarshalAs(UnmanagedType.LPUTF8Str)] string title);
    [DllImport(Gtk, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] private static extern int gtk_dialog_run(nint dialog);
    [DllImport(Gtk, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)] private static extern void gtk_widget_destroy(nint widget);

    private static bool LaunchUrl(string url)
    {
        // GIO chooses the existing desktop's HTTP(S) handler; no shell or bundled helper.
        try
        {
            int accepted = g_app_info_launch_default_for_uri(url, 0, out nint error);
            if (error != 0) g_error_free(error);
            return accepted != 0;
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException)
        {
            // A minimal NetBSD install may not have a desktop application launcher.
            return false;
        }
    }

    [DllImport("/usr/pkg/lib/libgio-2.0.so.0", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern int g_app_info_launch_default_for_uri([MarshalAs(UnmanagedType.LPUTF8Str)] string uri, nint context, out nint error);
    [DllImport("/usr/pkg/lib/libglib-2.0.so.0", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern void g_error_free(nint error);
}
