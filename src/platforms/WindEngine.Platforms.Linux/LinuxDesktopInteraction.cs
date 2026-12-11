using System.Runtime.InteropServices;

namespace WindEngine.Platforms.Linux;

internal static partial class LinuxDesktopInteraction
{
    internal static SystemInteraction Create() => new(
        static () => Task.FromException<PickedFile>(new PlatformNotSupportedException("Native Linux file selection is unavailable.")),
        static (_, _) => Task.FromException<bool>(new PlatformNotSupportedException("Native Linux file saving is unavailable.")),
        static url => Task.Run(() => LaunchUrl(url.AbsoluteUri)),
        static (title, error) =>
        {
            Console.Error.WriteLine($"{title}: {error}");
            return Task.CompletedTask;
        });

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
            // A minimal Linux install may not have a desktop application launcher.
            return false;
        }
    }

    [LibraryImport("libgio-2.0.so.0", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int g_app_info_launch_default_for_uri(string uri, nint context, out nint error);
    [LibraryImport("libglib-2.0.so.0")]
    private static partial void g_error_free(nint error);
}
