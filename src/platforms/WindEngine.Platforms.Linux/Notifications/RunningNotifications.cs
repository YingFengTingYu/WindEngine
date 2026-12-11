namespace WindEngine.Platforms.Linux;

internal static class RunningNotifications
{
    internal static SystemNotifications Create(Func<LocalNotification, bool> show, Action close = null, Func<Task<bool>> permission = null)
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
                    try { show(next); }
                    catch (Exception e) when (e is not OutOfMemoryException) { System.Diagnostics.Debug.WriteLine(e); }
                }
                Arm();
            }
        });
        return new(NotificationDelivery.WhileRunning, permission ?? (() => Task.FromResult(true)), items =>
        {
            lock (gate)
            {
                timer.Change(Timeout.Infinite, Timeout.Infinite);
                close?.Invoke();
                pending = new(items);
                Arm();
            }
            return Task.FromResult(true);
        }, () =>
        {
            lock (gate)
            {
                pending.Clear();
                timer.Dispose();
                close?.Invoke();
            }
        });
    }
}
