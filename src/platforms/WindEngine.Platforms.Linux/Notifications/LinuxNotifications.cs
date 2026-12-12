using WindEngine.App.Services;
using System.Globalization;
using System.Runtime.InteropServices;
using static WindEngine.Platforms.Linux.AtSpiNative;

namespace WindEngine.Platforms.Linux.Notifications;

internal static class LinuxNotifications
{
    private const string NotifySend = "/usr/bin/notify-send";
    private const string Busctl = "/usr/bin/busctl";
    private const string SystemdRun = "/usr/bin/systemd-run";
    private const string Systemctl = "/usr/bin/systemctl";

    internal static SystemNotifications Create(string title, string directory)
    {
        string sender = File.Exists(NotifySend) ? NotifySend : File.Exists(Busctl) ? Busctl : null;

        string runtime = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR");
        if (sender != null && File.Exists(SystemdRun) && File.Exists(Systemctl) &&
            File.Exists(Path.Combine(runtime ?? "/nonexistent", "systemd", "private")))
        {
            string prefix = "wind-notify-" + NotificationProfile.Scope(directory).ToLowerInvariant() + "-";
            return new(NotificationDelivery.SystemScheduled, () => Task.FromResult(true),
                items => Task.FromResult(Replace(prefix, sender, title, items)));
        }

        if (!NativeLibrary.TryLoad("libgio-2.0.so.0", out var gio)) return new();
        NativeLibrary.Free(gio);
        return RunningNotifications.Create(item => SendOverSessionBus(title, item),
            permission: () => Task.Run(() => SendOverSessionBus(title, null)));
    }

    private static bool SendOverSessionBus(string app, LocalNotification item)
    {
        nint bus = 0;
        try
        {
            bus = g_bus_get_sync(2, 0, 0);
            if (bus == 0) return false;
            string method = item == null ? "GetServerInformation" : "Notify";
            nint args = item == null ? 0 : g_variant_parse(0,
                $"({Quote(app)}, uint32 0, '', {Quote(item.Title)}, {Quote(item.Body)}, @as [], @a{{sv}} {{}}, -1)", 0, 0, 0);
            if (item != null && args == 0) return false;
            nint reply = g_dbus_connection_call_sync(bus, "org.freedesktop.Notifications", "/org/freedesktop/Notifications",
                "org.freedesktop.Notifications", method, args, 0, 0, 1500, 0, 0);
            if (reply == 0) return false;
            g_variant_unref(reply);
            return true;
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException) { return false; }
        finally { if (bus != 0) g_object_unref(bus); }
    }

    private static string Quote(string value) => "'" + value.Replace("\0", "").Replace("\\", "\\\\")
        .Replace("'", "\\'").Replace("\r", "\\r").Replace("\n", "\\n") + "'";

    private static string[] Arguments(string sender, string appName, LocalNotification item) =>
        sender == NotifySend ? ["--app-name", appName, "--", item.Title, item.Body] :
        ["--user", "--", "call", "org.freedesktop.Notifications", "/org/freedesktop/Notifications",
         "org.freedesktop.Notifications", "Notify", "susssasa{sv}i", appName, "0", "", item.Title, item.Body, "0", "0", "-1"];

    private static bool Replace(string prefix, string sender, string title, IReadOnlyList<LocalNotification> items)
    {
        if (!NotificationProcess.Run(Systemctl, ["--user", "list-units", "--all", "--type=timer", "--plain", "--no-legend", prefix + "*.timer"], out string units))
            return false;
        foreach (string line in units.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string unit = line.Trim().Split(' ', 2)[0];
            if (unit.StartsWith(prefix, StringComparison.Ordinal) && unit.EndsWith(".timer", StringComparison.Ordinal) &&
                !NotificationProcess.Run(Systemctl, ["--user", "stop", unit], out _)) return false;
        }

        var added = new List<string>();
        foreach (var item in items)
        {
            string unit = prefix + Guid.NewGuid().ToString("N");
            string time = item.Due.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss.ffffff 'UTC'", CultureInfo.InvariantCulture);
            if (!NotificationProcess.Run(SystemdRun, ["--user", "--collect", "--unit", unit, "--on-calendar", time, "--timer-property=AccuracySec=1s",
                sender, .. Arguments(sender, title, item).Select(arg => arg.Replace("$", "$$"))], out _))
            {
                foreach (var timer in added) NotificationProcess.Run(Systemctl, ["--user", "stop", timer], out _);
                return false;
            }
            added.Add(unit + ".timer");
        }
        return true;
    }
}
