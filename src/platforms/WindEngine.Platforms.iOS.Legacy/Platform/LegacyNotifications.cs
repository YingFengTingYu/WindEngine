using WindEngine.App.Services;
namespace WindEngine.Platforms.iOS.Legacy.Platform;

internal static class LegacyNotifications
{
    internal static SystemNotifications Create() => new(NotificationDelivery.SystemScheduled,
        ManagedHost.AllowNotifications, items =>
        {
            ManagedHost.ClearNotifications();
            foreach (var n in items)
                ManagedHost.AddNotification(n.Due.ToUnixTimeMilliseconds() / 1000.0, n.Title, n.Body, n.Payload);
            return Task.FromResult(true);
        });
}
