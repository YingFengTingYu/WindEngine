using WindEngine.App.Services;
namespace WindEngine.Platforms.iOS.Legacy.Platform;

internal static unsafe class LegacyNotifications
{
    private static TaskCompletionSource<bool> permission;

    private static Task<bool> Request()
    {
        if (permission != null) return permission.Task;
        var pending = permission = new(TaskCreationOptions.RunContinuationsAsynchronously);
        NativeMethods.WindLegacy_AllowNotifications(&PermissionCompleted);
        return pending.Task;
    }

    [System.Runtime.InteropServices.UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static void PermissionCompleted(int allowed) => Interlocked.Exchange(ref permission, null)?.TrySetResult(allowed != 0);

    internal static SystemNotifications Create() => new(NotificationDelivery.SystemScheduled,
        Request, items =>
        {
            NativeMethods.WindLegacy_ClearNotifications();
            foreach (var n in items)
                NativeMethods.WindLegacy_AddNotification(n.Due.ToUnixTimeMilliseconds()/1000.0,n.Title,n.Body,n.Payload);
            return Task.FromResult(true);
        });
}
