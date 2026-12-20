#nullable enable annotations
namespace WindEngine.App.Services;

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
    private readonly CancellationTokenSource shutdown = new();
    private readonly CancellationToken stopped;
    private volatile bool disposed;
    public NotificationDelivery Delivery { get; }

    public SystemNotifications() => stopped = shutdown.Token;
    public SystemNotifications(NotificationDelivery delivery, Func<Task<bool>> requestPermission,
        Func<IReadOnlyList<LocalNotification>, Task<bool>> replacePending, Action? close = null) : this()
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
        try { return await permission().WaitAsync(stopped).ConfigureAwait(false); }
        catch (Exception e) when (e is not OutOfMemoryException) { System.Diagnostics.Debug.WriteLine(e); return false; }
    }

    /// <summary>Replace this app's WindEngine reminders. An empty list cancels pending delivery.</summary>
    public async Task<bool> ReplaceAsync(IEnumerable<LocalNotification> reminders)
    {
        BclCompat.ThrowIfNull(reminders);
        if (replace == null || disposed) return false;
        var items = reminders.ToArray();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            if (item == null || string.IsNullOrWhiteSpace(item.Id) || !ids.Add(item.Id) ||
                string.IsNullOrWhiteSpace(item.Title) || string.IsNullOrWhiteSpace(item.Body) || item.Payload == null)
                throw new ArgumentException("Reminders need unique IDs, a title, body and non-null payload.", nameof(reminders));
        }
        // Keep the native call on the initiating context, but never require that context
        // to pump again for the public task to finish during shutdown.
        try { return await ReplaceCoreAsync(items).WaitAsync(stopped).ConfigureAwait(false); }
        catch (Exception e) when (e is not OutOfMemoryException) { System.Diagnostics.Debug.WriteLine(e); return false; }
    }

    private async Task<bool> ReplaceCoreAsync(LocalNotification[] items)
    {
        await updates.WaitAsync(stopped);
        try
        {
            if (disposed) return false;
            var now = DateTimeOffset.UtcNow;
            return await replace(items.Where(n => n.Due > now).OrderBy(n => n.Due).ToArray()).ConfigureAwait(false);
        }
        finally { updates.Release(); }
    }

    /// <summary>Host entry point for both cold and warm activation. The app drains these on its own thread.</summary>
    public void ReceiveActivation(string? payload)
    {
        if (payload == null) return;
        lock (activations)
        {
            if (disposed) return;
            if (activations.Count == 32) activations.Dequeue();
            activations.Enqueue(payload);
        }
    }

    public bool TryTakeActivation([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? payload)
    {
        lock (activations) return activations.TryDequeue(out payload);
    }

    public void Dispose()
    {
        lock (activations)
        {
            if (disposed) return;
            disposed = true;
            activations.Clear();
        }
        shutdown.Cancel();
        shutdown.Dispose();
        close?.Invoke();
    }
}
