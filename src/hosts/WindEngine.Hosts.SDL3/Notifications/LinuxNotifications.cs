using WindEngine.App.Services;
using System.Globalization;

namespace WindEngine.Hosts.SDL3.Notifications
{
    internal static class LinuxNotifications
    {
        private const string NotifySend = "/usr/bin/notify-send";
        private const string Busctl = "/usr/bin/busctl";
        private const string SystemdRun = "/usr/bin/systemd-run";
        private const string Systemctl = "/usr/bin/systemctl";

        internal static SystemNotifications Create(string title, string directory)
        {
            string sender = File.Exists(NotifySend) ? NotifySend : File.Exists(Busctl) ? Busctl : null;
            if (sender == null)
            {
                return new();
            }

            string runtime = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR");
            if (File.Exists(SystemdRun) && File.Exists(Systemctl) &&
                File.Exists(Path.Combine(runtime ?? "/nonexistent", "systemd", "private")))
            {
                string prefix = "wind-notify-" + NotificationProfile.Scope(directory).ToLowerInvariant() + "-";
                return new(NotificationDelivery.SystemScheduled, () => Task.FromResult(true),
                    items => Task.FromResult(Replace(prefix, sender, title, items)));
            }

            return RunningNotifications.Create(item => NotificationProcess.Run(sender, Arguments(sender, title, item), out _));
        }

        private static string[] Arguments(string sender, string appName, LocalNotification item) =>
            sender == NotifySend ? ["--app-name", appName, "--", item.Title, item.Body] :
            ["--user", "--", "call", "org.freedesktop.Notifications", "/org/freedesktop/Notifications",
         "org.freedesktop.Notifications", "Notify", "susssasa{sv}i", appName, "0", "", item.Title, item.Body, "0", "0", "-1"];

        private static bool Replace(string prefix, string sender, string title, IReadOnlyList<LocalNotification> items)
        {
            if (!NotificationProcess.Run(Systemctl, ["--user", "list-units", "--all", "--type=timer", "--plain", "--no-legend", prefix + "*.timer"], out string units))
            {
                return false;
            }

            foreach (string line in units.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                string unit = line.Trim().Split(' ', 2)[0];
                if (unit.StartsWith(prefix, StringComparison.Ordinal) && unit.EndsWith(".timer", StringComparison.Ordinal) &&
                    !NotificationProcess.Run(Systemctl, ["--user", "stop", unit], out _))
                {
                    return false;
                }
            }

            var added = new List<string>();
            foreach (var item in items)
            {
                string unit = prefix + Guid.NewGuid().ToString("N");
                string time = item.Due.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss.ffffff 'UTC'", CultureInfo.InvariantCulture);
                if (!NotificationProcess.Run(SystemdRun, ["--user", "--collect", "--unit", unit, "--on-calendar", time, "--timer-property=AccuracySec=1s",
                sender, .. Arguments(sender, title, item).Select(arg => arg.Replace("$", "$$"))], out _))
                {
                    foreach (var timer in added)
                    {
                        NotificationProcess.Run(Systemctl, ["--user", "stop", timer], out _);
                    }

                    return false;
                }
                added.Add(unit + ".timer");
            }
            return true;
        }
    }
}
