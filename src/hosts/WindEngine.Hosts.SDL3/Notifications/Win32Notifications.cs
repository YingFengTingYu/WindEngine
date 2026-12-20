#nullable enable annotations
using WindEngine.App.Services;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace WindEngine.Hosts.SDL3.Notifications
{
    internal static class Win32Notifications
    {
        private const uint BalloonMessage = 0x8000 + 0x574;
        private const uint IconId = 0x5745;
        private const int BalloonClicked = 0x405;
        private static readonly ConcurrentDictionary<nint, (SystemNotifications Service, string Payload)> balloons = new();

        [SupportedOSPlatform("windows")]
        internal static SystemNotifications Create(string title, string directory, IReadOnlyList<string> launchArguments, Func<nint> window = null)
        {
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763))
            {
                var backend = new WindowsToastNotifications(title, NotificationProfile.Scope(directory, ignoreCase: true), launchArguments ?? []);
                return new(NotificationDelivery.SystemScheduled, () => Task.FromResult(true), items => Task.FromResult(backend.Replace(items)));
            }

            var tray = new Balloon(window ?? GetMainWindow);
            return tray.Service = RunningNotifications.Create(tray.Show, tray.Close);
        }

        private static nint GetMainWindow()
        {
            using var process = Process.GetCurrentProcess();
            return process.MainWindowHandle;
        }

        internal static bool TryDecodeActivation(string directory, string uri, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? payload)
        {
            payload = null;
            string prefix = "wind-notify-" + NotificationProfile.Scope(directory, ignoreCase: true) + "://open/";
            if (uri == null || uri.Length > 8192 || !uri.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            payload = Uri.UnescapeDataString(uri[prefix.Length..]);
            return true;
        }

        internal static bool HandleBalloonClick(nint window, uint message, nint id, nint notification)
        {
            if (message != BalloonMessage || id != IconId || notification != BalloonClicked ||
                !balloons.TryRemove(window, out var balloon))
            {
                return false;
            }

            balloon.Service.ReceiveActivation(balloon.Payload);
            return true;
        }

        private sealed unsafe class Balloon(Func<nint> window)
        {
            [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
            private struct IconData
            {
                internal uint Size;
                internal nint Window;
                internal uint Id, Flags, Message;
                internal nint Icon;
                internal fixed char Tip[128];
                internal uint State, StateMask;
                internal fixed char Info[256];
                internal uint Timeout;
                internal fixed char Title[64];
                internal uint InfoFlags;
            }

            [DllImport("shell32", EntryPoint = "Shell_NotifyIconW")]
            private static extern int Notify(uint command, ref IconData data);
            [DllImport("user32", EntryPoint = "LoadIconW")]
            private static extern nint LoadIcon(nint instance, nint resource);

            internal SystemNotifications Service { get; set; }
            private IconData data;

            internal bool Show(LocalNotification item)
            {
                Close();
                var icon = new IconData
                {
                    Size = (uint)sizeof(IconData),
                    Window = window(),
                    Id = IconId,
                    Flags = 1 | 2 | 16,
                    Message = BalloonMessage,
                    Icon = LoadIcon(0, 32512),
                    Timeout = 10000,
                    InfoFlags = 1
                };
                item.Title.AsSpan(0, Math.Min(63, item.Title.Length)).CopyTo(new Span<char>(icon.Title, 64));
                item.Body.AsSpan(0, Math.Min(255, item.Body.Length)).CopyTo(new Span<char>(icon.Info, 256));
                data = icon;
                if (icon.Window == 0 || Notify(0, ref data) == 0)
                {
                    return false;
                }

                balloons[icon.Window] = (Service, item.Payload);
                return true;
            }

            internal void Close()
            {
                if (data.Window == 0)
                {
                    return;
                }

                balloons.TryRemove(data.Window, out _);
                Notify(2, ref data);
                data = default;
            }
        }
    }
}
