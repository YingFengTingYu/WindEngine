using WindEngine.App.Services;
namespace WindEngine.Hosts.SDL3.Notifications
{
    internal static class MacOSScriptNotifications
    {
        private const string Script = "/usr/bin/osascript";

        internal static SystemNotifications Create()
        {
            if (!File.Exists(Script))
            {
                return new();
            }

            return RunningNotifications.Create(item => NotificationProcess.Run(Script,
                        ["-e", "on run argv",
             "-e", "display notification (item 2 of argv) with title (item 1 of argv)",
             "-e", "end run", "--", item.Title, item.Body], out _));
        }
    }
}
