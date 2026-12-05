namespace WindEngine;

/// <summary>One local reminder. Payload is opaque application data returned on activation.</summary>
public sealed record LocalNotification(string Id, DateTimeOffset Due, string Title, string Body, string Payload = "");
public enum NotificationDelivery { Unavailable, WhileRunning, SystemScheduled, ScheduledBadge }

public sealed class SystemNotifications : IDisposable
{
    private readonly Func<Task<bool>> permission;
    private readonly Func<IReadOnlyList<LocalNotification>, Task<bool>> replace;
    private readonly Action close;
    private readonly SemaphoreSlim updates = new(1);
    private readonly Queue<string> activations = new();
    private volatile bool disposed;
    public NotificationDelivery Delivery { get; }

    public SystemNotifications() { }
    public SystemNotifications(NotificationDelivery delivery, Func<Task<bool>> requestPermission,
        Func<IReadOnlyList<LocalNotification>, Task<bool>> replacePending, Action close = null)
    {
        Delivery = delivery;
        permission = requestPermission ?? throw new ArgumentNullException(nameof(requestPermission));
        replace = replacePending ?? throw new ArgumentNullException(nameof(replacePending));
        this.close = close;
    }

    /// <summary>Call from a foreground user action. Scheduling never prompts for permission.</summary>
    public async Task<bool> RequestPermissionAsync()
    {
        if (permission == null || disposed) return false;
        try { return await permission(); }
        catch (Exception e) when (e is not OutOfMemoryException) { System.Diagnostics.Debug.WriteLine(e); return false; }
    }

    /// <summary>Replace this app's WindEngine reminders. An empty list cancels pending delivery.</summary>
    public async Task<bool> ReplaceAsync(IEnumerable<LocalNotification> reminders)
    {
        ArgumentNullException.ThrowIfNull(reminders);
        if (replace == null || disposed) return false;
        var items = reminders.ToArray();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            if (item == null || string.IsNullOrWhiteSpace(item.Id) || !ids.Add(item.Id) ||
                string.IsNullOrWhiteSpace(item.Title) || string.IsNullOrWhiteSpace(item.Body) || item.Payload == null)
                throw new ArgumentException("Reminders need unique IDs, a title, body and non-null payload.", nameof(reminders));
        }
        await updates.WaitAsync();
        try
        {
            var now = DateTimeOffset.UtcNow;
            return await replace(items.Where(n => n.Due > now).OrderBy(n => n.Due).ToArray()).ConfigureAwait(false);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { System.Diagnostics.Debug.WriteLine(e); return false; }
        finally { updates.Release(); }
    }

    /// <summary>Host entry point for both cold and warm activation. The app drains these on its own thread.</summary>
    public void ReceiveActivation(string payload)
    {
        if (payload == null) return;
        lock (activations)
        {
            if (disposed) return;
            if (activations.Count == 32) activations.Dequeue();
            activations.Enqueue(payload);
        }
    }

    public bool TryTakeActivation(out string payload)
    {
        lock (activations) return activations.TryDequeue(out payload);
    }

    internal static string Serialize(IReadOnlyList<LocalNotification> items)
    {
        var array = new System.Text.Json.Nodes.JsonArray();
        foreach (var item in items)
            array.Add((System.Text.Json.Nodes.JsonNode)new System.Text.Json.Nodes.JsonObject
            {
                ["id"] = item.Id, ["due"] = item.Due.ToUnixTimeMilliseconds(),
                ["title"] = item.Title, ["body"] = item.Body, ["payload"] = item.Payload
            });
        return array.ToJsonString();
    }

    internal static SystemNotifications WhileRunning(Func<LocalNotification, bool> show, Action close = null)
    {
        var gate = new object();
        Timer timer = null;
        Queue<LocalNotification> pending = new();
        void Arm()
        {
            if (!pending.TryPeek(out var next)) return;
            timer.Change((long)Math.Clamp((next.Due - DateTimeOffset.UtcNow).TotalMilliseconds, 1, int.MaxValue), Timeout.Infinite);
        }
        timer = new Timer(_ =>
        {
            lock (gate)
            {
                while (pending.TryPeek(out var next) && next.Due <= DateTimeOffset.UtcNow)
                {
                    pending.Dequeue();
                    try { show(next); } catch (Exception e) when (e is not OutOfMemoryException) { System.Diagnostics.Debug.WriteLine(e); }
                }
                Arm();
            }
        });
        return new(NotificationDelivery.WhileRunning, () => Task.FromResult(true), items =>
        {
            lock (gate)
            {
                timer.Change(Timeout.Infinite, Timeout.Infinite);
                close?.Invoke();
                pending = new(items);
                Arm();
            }
            return Task.FromResult(true);
        }, () => { lock (gate) { pending.Clear(); timer.Dispose(); close?.Invoke(); } });
    }

    public void Dispose()
    {
        lock (activations)
        {
            if (disposed) return;
            disposed = true;
            activations.Clear();
        }
        close?.Invoke();
    }
}
