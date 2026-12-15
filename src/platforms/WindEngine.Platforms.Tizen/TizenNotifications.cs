using Tizen.Applications;
using Tizen.Applications.Notifications;
using WindEngine.App.Services;

namespace WindEngine.Platforms.Tizen;

/// <summary>Device notifications during this process lifetime; not an OS alarm or a background wake.</summary>
internal sealed class TizenNotifications(TizenInteraction dispatcher, string dataRoot) : IDisposable
{
    internal const string LaunchExtraKey = "org.windengine.notification.activation";
    private readonly Dictionary<string, (string Payload, string Token)> payloads = new();
    private readonly NotificationLaunchStore launch = dataRoot == null ? null : new(dataRoot);
    private readonly object activationGate = new();
    private readonly Queue<string> earlyActivations = new();
    private global::Tizen.NUI.Timer timer;
    private Queue<LocalNotification> pending = new();
    private SystemNotifications host;
    private bool listening;
    private bool disposed;
    private string prefix;
    private long serial;

    public SystemNotifications Create(CancellationToken lifetime)
    {
        var notifications = new SystemNotifications(NotificationDelivery.WhileRunning,
            () => dispatcher.OnUiAsync(IsAllowed, lifetime),
            items => dispatcher.OnUiAsync(() => Replace(items), lifetime));
        lock (activationGate)
        {
            host = notifications;
            while (earlyActivations.TryDequeue(out string payload)) host.ReceiveActivation(payload);
        }
        return notifications;
    }

    private bool IsAllowed() => !disposed && NotificationManager.GetBlockState() == NotificationBlockState.Allowed;

    private bool Replace(IReadOnlyList<LocalNotification> items)
    {
        if (disposed) return false;
        if (items.Count == 0)
        {
            pending.Clear();
            timer?.Stop();
            return true;
        }
        if (!IsAllowed()) return false;
        if (!listening)
        {
            NotificationManager.ResponseReceived += OnNotificationResponse;
            listening = true;
            prefix = "windengine." + Guid.NewGuid().ToString("N") + ".";
        }
        if (timer == null)
        {
            timer = new(500);
            timer.Tick += (_, _) => Deliver();
        }
        pending = new(items);
        timer.Stop();
        timer.Start();
        return true;
    }

    private bool Deliver()
    {
        if (disposed) return false;
        while (pending.TryPeek(out var item) && item.Due <= DateTimeOffset.UtcNow)
        {
            pending.Dequeue();
            try
            {
                if (!IsAllowed()) continue;
                Publish(item);
            }
            catch (Exception e) when (e is not OutOfMemoryException) { global::Tizen.Log.Warn("WindEngine", e.Message); }
        }
        return pending.Count != 0;
    }

    private void Publish(LocalNotification item)
    {
        using var notification = new Notification { Tag = prefix + ++serial, Title = item.Title, Content = item.Body };
        string token = null;
        if (launch != null)
        {
            try
            {
                string id = global::Tizen.Applications.Application.Current?.ApplicationInfo?.ApplicationId;
                if (!string.IsNullOrEmpty(id) && launch.TryRecord(item.Payload, out token))
                {
                    var action = new AppControl { Operation = AppControlOperations.Default, ApplicationId = id };
                    action.ExtraData.Add(LaunchExtraKey, token);
                    notification.Action = action;
                    // Keep the native AppControl alive through Post; the notification daemon owns its copy.
                    NotificationManager.Post(notification);
                    GC.KeepAlive(action);
                    Remember(notification.Tag, item.Payload, token);
                    return;
                }
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                if (token != null) launch.Forget(token);
                global::Tizen.Log.Warn("WindEngine", error.Message);
                using var fallback = new Notification { Tag = notification.Tag, Title = item.Title, Content = item.Body };
                NotificationManager.Post(fallback);
                Remember(fallback.Tag, item.Payload, null);
                return;
            }
        }
        NotificationManager.Post(notification);
        Remember(notification.Tag, item.Payload, null);
    }

    private void Remember(string tag, string payload, string token)
    {
        if (payloads.Count >= 64) payloads.Remove(payloads.Keys.First());
        payloads[tag] = (payload, token);
    }

    internal void ReceiveLaunch(string token)
    {
        if (disposed || launch == null || !launch.TryTake(token, out string payload)) return;
        ReceiveActivation(payload);
    }

    private void ReceiveActivation(string payload)
    {
        lock (activationGate)
        {
            if (disposed) return;
            if (host != null) host.ReceiveActivation(payload);
            else
            {
                if (earlyActivations.Count >= 32) earlyActivations.Dequeue();
                earlyActivations.Enqueue(payload);
            }
        }
    }

    private void OnNotificationResponse(object sender, NotificationResponseEventArgs args)
    {
        string tag = args.Notification?.Tag;
        if (tag == null) return;
        var eventType = args.EventType;
        dispatcher.Post(() =>
        {
            if (disposed) return;
            if (eventType == NotificationResponseEventType.ClickOnNotification && payloads.Remove(tag, out var item))
            {
                if (item.Token == null) ReceiveActivation(item.Payload);
                else ReceiveLaunch(item.Token);
            }
            else if (eventType == NotificationResponseEventType.DeleteNotification)
            {
                // Deletion can race the system launch event; keep its token until consumed or expired.
                payloads.Remove(tag);
            }
        });
    }

    public void Dispose()
    {
        disposed = true;
        if (listening) NotificationManager.ResponseReceived -= OnNotificationResponse;
        timer?.Stop();
        timer?.Dispose();
        payloads.Clear();
        pending.Clear();
        lock (activationGate) { earlyActivations.Clear(); host?.Dispose(); }
    }
}
