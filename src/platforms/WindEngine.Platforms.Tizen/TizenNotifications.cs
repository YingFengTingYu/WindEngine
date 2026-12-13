using Tizen.Applications.Notifications;
using WindEngine.App.Services;

namespace WindEngine.Platforms.Tizen;

/// <summary>Device notifications during this process lifetime; not an OS alarm or a background wake.</summary>
internal sealed class TizenNotifications(TizenInteraction dispatcher) : IDisposable
{
    private readonly Dictionary<string, string> payloads = new();
    private global::Tizen.NUI.Timer timer;
    private Queue<LocalNotification> pending = new();
    private SystemNotifications host;
    private bool listening;
    private bool disposed;
    private string prefix;
    private long serial;

    public SystemNotifications Create(CancellationToken lifetime)
    {
        host = new(NotificationDelivery.WhileRunning,
            () => dispatcher.OnUiAsync(IsAllowed, lifetime),
            items => dispatcher.OnUiAsync(() => Replace(items), lifetime));
        return host;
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
                using var notification = new Notification { Tag = prefix + ++serial, Title = item.Title, Content = item.Body };
                NotificationManager.Post(notification);
                if (payloads.Count >= 64) payloads.Remove(payloads.Keys.First());
                payloads[notification.Tag] = item.Payload;
            }
            catch (Exception e) when (e is not OutOfMemoryException) { global::Tizen.Log.Warn("WindEngine", e.Message); }
        }
        return pending.Count != 0;
    }

    private void OnNotificationResponse(object sender, NotificationResponseEventArgs args)
    {
        string tag = args.Notification?.Tag;
        if (tag == null) return;
        var eventType = args.EventType;
        dispatcher.Post(() =>
        {
            if (disposed) return;
            if (eventType == NotificationResponseEventType.ClickOnNotification && payloads.Remove(tag, out string payload))
                host?.ReceiveActivation(payload);
            else if (eventType == NotificationResponseEventType.DeleteNotification)
                payloads.Remove(tag);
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
        host?.Dispose();
    }
}
