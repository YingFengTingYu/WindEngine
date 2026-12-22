using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Controls.Notifications;
using Avalonia.Platform.Storage;
using WindEngine.App.Services;

namespace WindEngine.Hosts.Avalonia;

// Only Avalonia touches the desktop. Always leave the engine loop before opening a picker,
// so its continuation can run on the dispatcher even while the game is paused.
internal sealed class AvaloniaServices
{
    private static readonly ConditionalWeakTable<TopLevel, WindowNotificationManager> Managers = new();
    private readonly WindEngineView view;
    private int generation;
    public SystemInteraction Interaction { get; }
    public SystemNotifications Notifications { get; }

    public AvaloniaServices(WindEngineView view)
    {
        this.view = view;
        Interaction = new(
            () => view.Dispatcher.InvokeAsync(PickAsync),
            (name, source) => view.Dispatcher.InvokeAsync(() => SaveAsync(name, source)),
            uri => view.Dispatcher.InvokeAsync(() => Top.Launcher.LaunchUriAsync(uri)),
            (title, error) => view.Dispatcher.InvokeAsync(() =>
            {
                Show(new Notification(title, error.Message, NotificationType.Error, TimeSpan.Zero));
                return Task.CompletedTask;
            }));
        Notifications = RunningNotifications.Create(QueueReminder, () => Interlocked.Increment(ref generation));
    }

    private TopLevel Top => TopLevel.GetTopLevel(view) ?? throw new InvalidOperationException("The view is detached.");

    private async Task<PickedFile?> PickAsync()
    {
        var storage = Top.StorageProvider;
        if (!storage.CanOpen) throw new PlatformNotSupportedException("File selection is unavailable.");
        var items = await storage.OpenFilePickerAsync(new() { AllowMultiple = false });
        if (items.Count == 0) return null;
        using var file = items[0];
        return new PickedFile(file.Name, await file.OpenReadAsync());
    }

    private async Task<bool> SaveAsync(string name, Stream source)
    {
        var storage = Top.StorageProvider;
        if (!storage.CanSave) throw new PlatformNotSupportedException("File saving is unavailable.");
        using var file = await storage.SaveFilePickerAsync(new() { SuggestedFileName = name });
        if (file == null) return false;
        await using var output = await file.OpenWriteAsync();
        if (output.CanSeek) output.SetLength(0);
        await source.CopyToAsync(output);
        return true;
    }

    private bool QueueReminder(LocalNotification reminder)
    {
        int revision = Volatile.Read(ref generation);
        view.Dispatcher.Post(() =>
        {
            if (revision != Volatile.Read(ref generation) || TopLevel.GetTopLevel(view) == null) return;
            Show(new Notification(reminder.Title, reminder.Body,
                onClick: () => Notifications.ReceiveActivation(reminder.Payload)));
        });
        return true;
    }

    private void Show(Notification notification)
    {
        var manager = Managers.GetValue(Top, static top => new WindowNotificationManager(top));
        // Applying the template replaces the manager's initial items list. Initialize it
        // before the very first message, even when the manager was just added to the window.
        manager.ApplyStyling();
        manager.ApplyTemplate();
        manager.Show(notification);
    }
}
