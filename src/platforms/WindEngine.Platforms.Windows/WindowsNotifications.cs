using WindEngine.Platforms.Windows.Notifications;
namespace WindEngine.Platforms.Windows;

public static class WindowsNotifications
{
    /// <summary>Decodes a toast launch URI for this application's storage directory.</summary>
    public static bool TryDecodeActivation(string directory, string uri, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? payload) =>
        Win32Notifications.TryDecodeActivation(directory, uri, out payload);
}
