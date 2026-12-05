using WindEngine;

internal static class NotificationTests
{
    internal static async Task Run()
    {
        var entered = new TaskCompletionSource();
        var resume = new TaskCompletionSource();
        var deliveries = new List<string[]>();
        using var service = new SystemNotifications(NotificationDelivery.SystemScheduled, () => Task.FromResult(false),
            async items =>
            {
                deliveries.Add(items.Select(n => n.Id).ToArray());
                if (deliveries.Count == 1) { entered.SetResult(); await resume.Task; }
                return true;
            });
        var early = new LocalNotification("early", DateTimeOffset.UtcNow.AddHours(1), "Title", "Body", "1/2");
        var late = early with { Id = "late", Due = early.Due.AddHours(1) };
        var past = early with { Id = "past", Due = DateTimeOffset.UtcNow.AddDays(-1) };
        var first = service.ReplaceAsync([late, past, early]);
        await entered.Task;
        var clear = service.ReplaceAsync([]);
        if (clear.IsCompleted || await service.RequestPermissionAsync()) throw new Exception("Unexpected service state.");
        resume.SetResult();
        if (!await first || !await clear || deliveries is not [["early","late"], []])
            throw new Exception("Pending deadlines were not replaced in order.");
        try { await service.ReplaceAsync([early,early]); throw new Exception("Duplicate ID accepted."); }
        catch (ArgumentException) { }
        service.ReceiveActivation("crop/1/2");
        service.ReceiveActivation("");
        if (!service.TryTakeActivation(out var crop) || crop != "crop/1/2" ||
            !service.TryTakeActivation(out var empty) || empty != "" || service.TryTakeActivation(out _))
            throw new Exception("Activations did not survive in order.");
        var profile = Path.Combine(Path.GetTempPath(), "wind-profile");
        string uri = "wind-notify-" + DesktopNotifications.Scope(profile) + "://open/" + Uri.EscapeDataString("菜地/1 2");
        if (!DesktopNotifications.TryDecodeActivation(profile, uri, out var value) || value != "菜地/1 2" ||
            DesktopNotifications.TryDecodeActivation(profile + "2", uri, out _)) throw new Exception("Wrong profile activation.");
        using var unavailable = new SystemNotifications();
        if (await unavailable.ReplaceAsync([early]) || await unavailable.RequestPermissionAsync())
            throw new Exception("Unavailable notifications were accepted.");
    }
}
