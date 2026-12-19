using Foundation;
using UserNotifications;
using WindEngine.App.Services;

namespace WindEngine.Platforms.visionOS.Platform;

[Register("WindNotifications")]
public sealed class VisionNotifications : UNUserNotificationCenterDelegate
{
    private const string Prefix = "wind.local.";
    private const string PayloadKey = "WindEngine.NotificationPayload";
    private readonly Queue<string> pending = new();
    private readonly Queue<string> received = new();
    private readonly Lock gate = new();

    internal void Attach() => UNUserNotificationCenter.Current.Delegate = this;
    internal void Detach() => UNUserNotificationCenter.Current.Delegate = null;

    internal void Activate(UNNotificationResponse? response)
    {
        var request = response?.Notification.Request;
        if (request == null || !request.Identifier.StartsWith(Prefix, StringComparison.Ordinal)) return;
        using var key = new NSString(PayloadKey);
        if (request.Content.UserInfo.ObjectForKey(key) is not NSString value) return;
        lock (gate)
        {
            if (received.Contains(request.Identifier)) return;
            if (received.Count == 32) received.Dequeue();
            if (pending.Count == 32) pending.Dequeue();
            received.Enqueue(request.Identifier);
            pending.Enqueue(value.ToString());
        }
    }

    internal void Drain(Action<string> receive)
    {
        while (true)
        {
            string payload;
            lock (gate)
                if (!pending.TryDequeue(out payload)) return;
            receive(payload);
        }
    }

    public override void DidReceiveNotificationResponse(UNUserNotificationCenter center, UNNotificationResponse response, Action completion)
    {
        try { Activate(response); }
        finally { completion(); }
    }

    public override void WillPresentNotification(UNUserNotificationCenter center, UNNotification notification,
        Action<UNNotificationPresentationOptions> completion) => completion(UNNotificationPresentationOptions.Banner |
            UNNotificationPresentationOptions.List | UNNotificationPresentationOptions.Sound);

    internal SystemNotifications Create() => new(NotificationDelivery.SystemScheduled, Request, Replace);

    private static Task<bool> Request()
    {
        var result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        UNUserNotificationCenter.Current.RequestAuthorization(UNAuthorizationOptions.Alert | UNAuthorizationOptions.Sound,
            (granted, error) => result.TrySetResult(granted && error == null));
        return result.Task;
    }

    private static void ReplaceIdentifiers(string[] ids)
    {
        var defaults = NSUserDefaults.StandardUserDefaults;
        const string key = Prefix + "ids";
        if (defaults.StringArrayForKey(key) is { Length: > 0 } old)
        {
            UNUserNotificationCenter.Current.RemovePendingNotificationRequests(old);
            UNUserNotificationCenter.Current.RemoveDeliveredNotifications(old);
        }
        defaults.SetObjectForKey(NSArray.FromStrings(ids), key);
    }

    private static async Task<bool> Replace(IReadOnlyList<LocalNotification> items)
    {
        string[] ids = items.Select(_ => Prefix + Guid.NewGuid().ToString("N")).ToArray();
        ReplaceIdentifiers(ids);
        var results = await Task.WhenAll(items.Select((item, index) => Schedule(item, ids[index]))).ConfigureAwait(false);
        if (results.All(success => success)) return true;
        ReplaceIdentifiers([]);
        return false;
    }

    private static Task<bool> Schedule(LocalNotification item, string id)
    {
        using var payload = new NSString(item.Payload ?? "");
        using var key = new NSString(PayloadKey);
        using var content = new UNMutableNotificationContent
        {
            Title = item.Title,
            Body = item.Body,
            Sound = UNNotificationSound.Default,
            UserInfo = NSDictionary.FromObjectAndKey(payload, key)
        };
        var trigger = UNTimeIntervalNotificationTrigger.CreateTrigger(Math.Max(1, (item.Due - DateTimeOffset.UtcNow).TotalSeconds), false);
        var request = UNNotificationRequest.FromIdentifier(id, content, trigger);
        var result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        UNUserNotificationCenter.Current.AddNotificationRequest(request, error => result.TrySetResult(error == null));
        return result.Task;
    }
}
