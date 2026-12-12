using WindEngine.App.Services;
using Foundation;
using UIKit;
using UserNotifications;

namespace WindEngine.Platforms.tvOS;

internal static class TVOSNotifications
{
    private const string Prefix = "wind.badge.";
    internal static SystemNotifications Create() => new(NotificationDelivery.ScheduledBadge, Request, Replace);

    private static Task<bool> Request()
    {
        var result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        UNUserNotificationCenter.Current.RequestAuthorization(UNAuthorizationOptions.Badge,
            (granted, error) => result.TrySetResult(error == null && granted));
        return result.Task;
    }

    private static async Task<bool> Replace(IReadOnlyList<LocalNotification> items)
    {
        var center = UNUserNotificationCenter.Current;
        var old = await center.GetPendingNotificationRequestsAsync();
        string[] owned = old.Select(n => n.Identifier).Where(id => id.StartsWith(Prefix, StringComparison.Ordinal)).ToArray();
        if (owned.Length > 0) center.RemovePendingNotificationRequests(owned);
        if (OperatingSystem.IsTvOSVersionAtLeast(16)) await center.SetBadgeCountAsync(0);
        else UIApplication.SharedApplication.ApplicationIconBadgeNumber = 0;
        var submitted = new List<string>();
        try
        {
            foreach (var item in items)
            {
                string id = Prefix + Guid.NewGuid().ToString("N");
                using var content = new UNMutableNotificationContent { Badge = NSNumber.FromInt32(submitted.Count + 1) };
                using var trigger = UNTimeIntervalNotificationTrigger.CreateTrigger(Math.Max(1, (item.Due - DateTimeOffset.UtcNow).TotalSeconds), false);
                using var request = UNNotificationRequest.FromIdentifier(id, content, trigger);
                await center.AddNotificationRequestAsync(request);
                submitted.Add(id);
            }
        }
        catch
        {
            if (submitted.Count > 0) center.RemovePendingNotificationRequests(submitted.ToArray());
            throw;
        }
        return true;
    }
}
