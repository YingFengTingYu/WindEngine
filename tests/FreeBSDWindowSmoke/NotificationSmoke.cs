using System.Diagnostics;
using WindEngine.App.Services;
using WindEngine.Platforms.FreeBSD;
using WindEngine.Platforms.FreeBSD.Notifications;

internal static class NotificationSmoke
{
    internal static void Run(string variant, string fixture)
    {
        if (variant is not ("actions" or "no-actions" or "unavailable"))
            throw new ArgumentException("Expected actions, no-actions or unavailable.", nameof(variant));
        var activations = new List<string>();
        using var desktop = fixture == null || variant == "unavailable"
            ? FreeBSDNotifications.TryCreate("WindEngine test", activations.Add)
            : FreeBSDNotifications.TryConnect("WindEngine test", activations.Add,
                () => AtSpiNative.g_dbus_connection_new_for_address_sync(fixture, 9, 0, 0, 0));
        if (variant == "unavailable")
        {
            if (desktop != null) throw new InvalidOperationException("A missing or nonlocal bus must be unavailable.");
            return;
        }
        if (desktop == null || desktop.Notifications.Delivery != NotificationDelivery.WhileRunning ||
            !desktop.Notifications.RequestPermissionAsync().GetAwaiter().GetResult())
            throw new InvalidOperationException("Failed to connect to the isolated notification service.");
        var now = DateTimeOffset.UtcNow.AddMilliseconds(50);
        if (!desktop.Notifications.ReplaceAsync([
            new("first", now, "引号 ' 与 slash \\", "line\n2", "游戏:first"),
            new("second", now.AddMilliseconds(20), "Second", "Body", "second")
        ]).GetAwaiter().GetResult()) throw new InvalidOperationException("Scheduling failed.");

        var timer = Stopwatch.StartNew();
        List<string> delivered = new();
        while (timer.ElapsedMilliseconds < 1300)
        {
            desktop.Pump();
            while (desktop.Notifications.TryTakeActivation(out string payload)) delivered.Add(payload);
            Thread.Sleep(5);
        }
        if (variant == "actions" && (!delivered.SequenceEqual(["游戏:first"]) || !activations.SequenceEqual(["fixture-token"])))
            throw new InvalidOperationException("Notification activation must deliver exactly one payload and matching token.");
        if (variant == "no-actions" && (delivered.Count != 0 || activations.Count != 0))
            throw new InvalidOperationException("No-action services must not activate the game.");
        Console.WriteLine($"PASS notification smoke: {variant}");
    }
}
