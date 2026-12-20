using WindEngine.Hosts.SDL3.Notifications;
using WindEngine.App.Services;
namespace WindEngine.Hosts.SDL3
{
    public static class SdlNotifications
    {
        /// <summary>Decodes a Windows toast launch URI for this application's storage directory.</summary>
        public static bool TryDecodeActivation(string directory, string uri, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? payload)
        {
            payload = null;
            return OperatingSystem.IsWindows() && Win32Notifications.TryDecodeActivation(directory, uri, out payload);
        }

        internal static SystemNotifications Create(SdlWindowOptions options)
        {
            if (OperatingSystem.IsWindows())
            {
                return Win32Notifications.Create(options.Title, options.StorageDirectory, options.NotificationLaunchArguments);
            }

            if (OperatingSystem.IsLinux())
            {
                return LinuxNotifications.Create(options.Title, options.StorageDirectory);
            }

            if (OperatingSystem.IsMacOS())
            {
                return MacOSScriptNotifications.Create();
            }

            return new();
        }
    }
}
