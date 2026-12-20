using System.Text;
using WindEngine.App.Services;

using WindEngine.Compatibility;

namespace WindEngine.Platforms.Haiku;

internal sealed class HaikuDesktop : IDisposable
{
    private readonly HaikuNative native;
    private readonly CancellationToken lifetime;
    private readonly string applicationId;
    private readonly object notificationsLock = new();
    private CancellationTokenSource pending;
    private bool disposed;

    internal unsafe HaikuDesktop(HaikuNative native, CancellationToken lifetime, string applicationId)
    {
        this.native = native;
        this.lifetime = lifetime;
        this.applicationId = applicationId;
        if (native.BeginFilePanel != null && native.ReadFilePanel != null && native.DesktopAction != null)
            Interaction = new SystemInteraction(PickAsync, SaveAsync,
                uri => Task.FromResult(CallAction(0, uri.AbsoluteUri, null)),
                (title, exception) =>
                {
                    if (!CallAction(1, title, exception.ToString())) Console.Error.WriteLine(exception);
                    return Task.CompletedTask;
                });
        if (native.Notify != null)
            Notifications = new SystemNotifications(NotificationDelivery.WhileRunning,
                () => Task.FromResult(CheckNotificationService()), ReplaceNotifications, CancelNotifications);
    }

    internal SystemInteraction Interaction { get; }
    internal SystemNotifications Notifications { get; }

    private async Task<PickedFile?> PickAsync()
    {
        string path = await ChooseAsync(null).ConfigureAwait(false);
        return path == null ? null : new PickedFile(Path.GetFileName(path), File.OpenRead(path));
    }

    private async Task<bool> SaveAsync(string suggestedName, Stream source)
    {
        string path = await ChooseAsync(suggestedName).ConfigureAwait(false);
        if (path == null) return false;
        // A canceled or failed stream copy must not replace the user's existing file.
        string temporary = Path.Combine(Path.GetDirectoryName(path), $".wind-{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                await source.CopyToAsync(output, lifetime).ConfigureAwait(false);
            lifetime.ThrowIfCancellationRequested();
            BclCompat.MoveFile(temporary, path, overwrite: true);
            return true;
        }
        finally { File.Delete(temporary); }
    }

    private async Task<string> ChooseAsync(string suggestedName)
    {
        if (lifetime.IsCancellationRequested) return null;
        int id = Begin(suggestedName);
        if (id <= 0) throw new IOException("Haiku could not open a file panel.");
        try
        {
            while (true)
            {
                string path = Read(id, out int status);
                if (status > 0) return path;
                if (status == -1) return null;
                if (status != 0) throw new IOException("Haiku could not resolve the selected file.");
                await Task.Delay(25, lifetime).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { return null; }
    }

    private unsafe int Begin(string suggestedName)
    {
        fixed (byte* name = Utf8(suggestedName)) return native.BeginFilePanel(suggestedName == null ? 0 : 1, name);
    }

    private unsafe string Read(int id, out int status)
    {
        status = native.ReadFilePanel(id, null, 0);
        if (status <= 0) return null;
        if (status > 1024 * 1024) throw new IOException("The selected file path is too long.");
        byte[] bytes = new byte[status];
        fixed (byte* target = bytes)
            if (native.ReadFilePanel(id, target, bytes.Length) != bytes.Length)
                throw new IOException("The selected file path changed unexpectedly.");
        return Encoding.UTF8.GetString(bytes);
    }

    private unsafe bool CallAction(int action, string first, string second)
    {
        fixed (byte* a = Utf8(first), b = Utf8(second))
            return !lifetime.IsCancellationRequested && native.DesktopAction(action, a, b) != 0;
    }

    private unsafe bool CheckNotificationService() => native.Notify(null, null, null, null) != 0;

    private Task<bool> ReplaceNotifications(IReadOnlyList<LocalNotification> items)
    {
        if (items.Count != 0 && !CheckNotificationService()) return Task.FromResult(false);
        lock (notificationsLock)
        {
            if (disposed || lifetime.IsCancellationRequested) return Task.FromResult(false);
            CancelPending();
            if (items.Count != 0)
            {
                pending = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
                CancellationToken token = pending.Token;
                _ = Task.Run(() => DeliverAsync(items, token));
            }
        }
        return Task.FromResult(true);
    }

    private async Task DeliverAsync(IReadOnlyList<LocalNotification> items, CancellationToken token)
    {
        try
        {
            foreach (var item in items)
            {
                while (item.Due - DateTimeOffset.UtcNow is var wait && wait > TimeSpan.Zero)
                    await Task.Delay(wait < TimeSpan.FromDays(1) ? wait : TimeSpan.FromDays(1), token).ConfigureAwait(false);
                lock (notificationsLock)
                {
                    if (disposed || token.IsCancellationRequested) return;
                    Send(item);
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    private unsafe void Send(LocalNotification item)
    {
        fixed (byte* group = Utf8(applicationId), id = Utf8(item.Id), title = Utf8(item.Title), body = Utf8(item.Body))
            native.Notify(group, id, title, body);
    }

    private void CancelNotifications()
    {
        lock (notificationsLock) CancelPending();
    }

    private void CancelPending()
    {
        pending?.Cancel();
        pending?.Dispose();
        pending = null;
    }

    private static byte[] Utf8(string value) => value == null ? null : Encoding.UTF8.GetBytes(value + '\0');

    public void Dispose()
    {
        lock (notificationsLock)
        {
            disposed = true;
            CancelPending();
        }
    }
}
