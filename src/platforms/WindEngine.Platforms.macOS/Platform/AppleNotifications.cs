using WindEngine.Platforms.macOS.Notifications;
using WindEngine.App.Services;
using Foundation;
using UserNotifications;

namespace WindEngine.Platforms.macOS.Platform;

internal sealed class AppleNotifications : UNUserNotificationCenterDelegate
{
    private const string Prefix = "wind.local.", Key = "WindEngine.NotificationPayload";
    private static AppleNotifications owner;
    private readonly SystemNotifications service;
    private readonly Queue<string> received = new();

    private AppleNotifications()
    {
        service = new(NotificationDelivery.SystemScheduled, Request, Replace, () =>
        {
            if (ReferenceEquals(owner,this)) owner = null;
        });
    }

    internal static SystemNotifications GetService()
    {
        // Command-line macOS executables do not have an application bundle for UserNotifications.
        if (string.IsNullOrEmpty(NSBundle.MainBundle.BundleIdentifier))
            return MacOSScriptNotifications.Create();
        if (owner == null)
        {
            owner = new AppleNotifications();
            UNUserNotificationCenter.Current.Delegate = owner;
        }
        return owner.service;
    }

    private static Task<bool> Request()
    {
        var result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        UNUserNotificationCenter.Current.RequestAuthorization(UNAuthorizationOptions.Alert | UNAuthorizationOptions.Sound,
            (granted,error) => result.TrySetResult(error == null && granted));
        return result.Task;
    }

    private static async Task<bool> Replace(IReadOnlyList<LocalNotification> items)
    {
        var center = UNUserNotificationCenter.Current;
        var prefs = NSUserDefaults.StandardUserDefaults;
        // Keep our identifiers so that cancelling or scheduling on app suspension starts synchronously.
        var old = (prefs.StringForKey(Prefix+"ids") ?? "").Split(',',StringSplitOptions.RemoveEmptyEntries);
        if (old.Length != 0)
        {
            center.RemovePendingNotificationRequests(old);
            center.RemoveDeliveredNotifications(old);
        }
        string[] ids = items.Select(_ => Prefix+Guid.NewGuid().ToString("N")).ToArray();
        prefs.SetString(string.Join(',',ids),Prefix+"ids");
        var submissions = new List<Task>();
        for (int i=0; i<items.Count; i++)
        {
            var n = items[i];
            using var content = new UNMutableNotificationContent { Title=n.Title, Body=n.Body, Sound=UNNotificationSound.Default,
                UserInfo=NSDictionary.FromObjectAndKey(new NSString(n.Payload),new NSString(Key)) };
            using var trigger = UNTimeIntervalNotificationTrigger.CreateTrigger(Math.Max(1,(n.Due-DateTimeOffset.UtcNow).TotalSeconds),false);
            using var request = UNNotificationRequest.FromIdentifier(ids[i],content,trigger);
            submissions.Add(center.AddNotificationRequestAsync(request));
        }
        try { await Task.WhenAll(submissions); return true; }
        catch { if (ids.Length!=0) center.RemovePendingNotificationRequests(ids); throw; }
    }

    internal static void Activate(UNNotificationResponse response)
    {
        var current = owner;
        if (response == null || current == null) return;
        var request = response.Notification.Request;
        if (!request.Identifier.StartsWith(Prefix,StringComparison.Ordinal) || request.Content.UserInfo[Key] is not NSString payload) return;
        lock (current.received)
        {
            if (current.received.Contains(request.Identifier)) return;
            if (current.received.Count == 32) current.received.Dequeue();
            current.received.Enqueue(request.Identifier);
            current.service.ReceiveActivation(payload.ToString());
        }
    }

    public override void DidReceiveNotificationResponse(UNUserNotificationCenter center,UNNotificationResponse response,Action completionHandler)
    {
        try { Activate(response); } finally { completionHandler(); }
    }

    public override void WillPresentNotification(UNUserNotificationCenter center, UNNotification notification, Action<UNNotificationPresentationOptions> completionHandler) =>
        completionHandler(UNNotificationPresentationOptions.Banner | UNNotificationPresentationOptions.List | UNNotificationPresentationOptions.Sound);
}
