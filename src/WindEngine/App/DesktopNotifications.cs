using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace WindEngine;

public static class DesktopNotifications
{
    private const uint BalloonMessage = 0x8000 + 0x574;
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<nint, (SystemNotifications Service, string Payload)> balloons = new();

    internal static bool HandleBalloonClick(nint window, uint message, nint id, nint notification)
    {
        if (message != BalloonMessage || id != 0x5745 || notification != 0x405 ||
            !balloons.TryRemove(window, out var balloon)) return false;
        balloon.Service.ReceiveActivation(balloon.Payload);
        return true;
    }

    internal static string Scope(string directory)
    {
        string path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        if (OperatingSystem.IsWindows()) path = path.ToUpperInvariant();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path)).AsSpan(0,16));
    }

    public static bool TryDecodeActivation(string directory, string uri, out string payload)
    {
        payload = null;
        string prefix = "wind-notify-" + Scope(directory) + "://open/";
        if (uri == null || uri.Length > 8192 || !uri.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)) return false;
        payload = Uri.UnescapeDataString(uri[prefix.Length..]);
        return true;
    }

    public static SystemNotifications Create(string title, string directory, IReadOnlyList<string> launchArguments = null, Func<nint> window = null)
    {
        if (OperatingSystem.IsWindowsVersionAtLeast(10,0,17763))
        {
            var backend = new WindowsToastNotifications(title,directory,launchArguments ?? []);
            return new(NotificationDelivery.SystemScheduled, () => Task.FromResult(true), items => Task.FromResult(backend.Replace(items)));
        }
        if (OperatingSystem.IsWindows())
        {
            var tray = new Balloon(window ?? (() => Process.GetCurrentProcess().MainWindowHandle));
            return tray.Service = SystemNotifications.WhileRunning(tray.Show, tray.Close);
        }
        if (OperatingSystem.IsLinux() && (File.Exists("/usr/bin/notify-send") || File.Exists("/usr/bin/busctl")))
        {
            var sender = File.Exists("/usr/bin/notify-send") ? "/usr/bin/notify-send" : "/usr/bin/busctl";
            if (File.Exists("/usr/bin/systemd-run") && File.Exists("/usr/bin/systemctl") &&
                File.Exists(Path.Combine(Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR") ?? "/nonexistent","systemd","private")))
            {
                string prefix = "wind-notify-" + Scope(directory).ToLowerInvariant() + "-";
                return new(NotificationDelivery.SystemScheduled, () => Task.FromResult(true),
                    items => Task.FromResult(ReplaceLinux(prefix, sender, title, items)));
            }
            return SystemNotifications.WhileRunning(n => Run(sender, LinuxArguments(sender, title, n), out _));
        }
        if (OperatingSystem.IsMacOS() && File.Exists("/usr/bin/osascript"))
            return SystemNotifications.WhileRunning(n => Run("/usr/bin/osascript",
                ["-e","on run argv","-e","display notification (item 2 of argv) with title (item 1 of argv)","-e","end run","--",n.Title,n.Body],out _));
        return new();
    }

    private static string[] LinuxArguments(string sender, string appName, LocalNotification item) =>
        sender == "/usr/bin/notify-send" ? ["--app-name", appName, "--", item.Title, item.Body] :
        ["--user", "--", "call", "org.freedesktop.Notifications", "/org/freedesktop/Notifications",
         "org.freedesktop.Notifications", "Notify", "susssasa{sv}i", appName, "0", "", item.Title, item.Body, "0", "0", "-1"];

    private static bool ReplaceLinux(string prefix, string sender, string title, IReadOnlyList<LocalNotification> items)
    {
        if (!Run("/usr/bin/systemctl",["--user","list-units","--all","--type=timer","--plain","--no-legend",prefix+"*.timer"],out string units)) return false;
        foreach (string line in units.Split('\n',StringSplitOptions.RemoveEmptyEntries))
        {
            string unit = line.Trim().Split(' ',2)[0];
            if (unit.StartsWith(prefix,StringComparison.Ordinal) && unit.EndsWith(".timer",StringComparison.Ordinal) &&
                !Run("/usr/bin/systemctl",["--user","stop",unit],out _)) return false;
        }
        var added = new List<string>();
        foreach (var n in items)
        {
            string unit = prefix + Guid.NewGuid().ToString("N");
            string time = n.Due.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss.ffffff 'UTC'",CultureInfo.InvariantCulture);
            if (!Run("/usr/bin/systemd-run",["--user","--collect","--unit",unit,"--on-calendar",time,"--timer-property=AccuracySec=1s",
                sender, .. LinuxArguments(sender, title, n).Select(arg => arg.Replace("$", "$$"))], out _))
            {
                foreach (var timer in added) Run("/usr/bin/systemctl", ["--user", "stop", timer], out _);
                return false;
            }
            added.Add(unit + ".timer");
        }
        return true;
    }

    private static bool Run(string file,string[] args,out string output)
    {
        var start = new ProcessStartInfo(file) { UseShellExecute=false, RedirectStandardOutput=true, CreateNoWindow=true };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start);
        var read = process.StandardOutput.ReadToEndAsync();
        if (!process.WaitForExit(5000)) { process.Kill(); output = ""; return false; }
        output = read.GetAwaiter().GetResult();
        return process.ExitCode == 0;
    }

    private sealed unsafe class Balloon(Func<nint> window)
    {
        [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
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
        [DllImport("shell32",EntryPoint="Shell_NotifyIconW")]
        private static extern int Notify(uint command,ref IconData data);
        [DllImport("user32",EntryPoint="LoadIconW")]
        private static extern nint LoadIcon(nint instance,nint resource);
        internal SystemNotifications Service { get; set; }
        private IconData data;
        internal bool Show(LocalNotification item)
        {
            Close();
            var icon = new IconData { Size=(uint)sizeof(IconData),Window=window(),Id=0x5745,Flags=1|2|16,Message=BalloonMessage,
                Icon=LoadIcon(0,32512),Timeout=10000,InfoFlags=1 };
            item.Title.AsSpan(0,Math.Min(63,item.Title.Length)).CopyTo(new Span<char>(icon.Title,64));
            item.Body.AsSpan(0,Math.Min(255,item.Body.Length)).CopyTo(new Span<char>(icon.Info,256));
            data=icon;
            if (icon.Window == 0 || Notify(0, ref data) == 0) return false;
            balloons[icon.Window] = (Service, item.Payload);
            return true;
        }
        internal void Close()
        {
            if (data.Window == 0) return;
            balloons.TryRemove(data.Window, out _);
            Notify(2, ref data);
            data = default;
        }
    }
}
