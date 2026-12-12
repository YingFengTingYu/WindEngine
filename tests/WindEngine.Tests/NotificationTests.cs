using WindEngine.App;
using WindEngine.App.Services;
using WindEngine;

internal static class NotificationTests
{
    internal static void Shutdown()
    {
        using var loop = new AppLoop();
        int calls = 0, closes = 0;
        var blocked = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var service = new SystemNotifications(NotificationDelivery.SystemScheduled, () => blocked.Task,
            _ => { calls++; return blocked.Task; }, () => closes++);
        Task<bool>[] operations;
        using (loop.Enter())
            operations = [service.RequestPermissionAsync(), service.ReplaceAsync([]), service.ReplaceAsync([])];
        service.ReceiveActivation("one");
        loop.Dispose();
        service.Dispose();
        service.Dispose();
        service.ReceiveActivation("two");
        if (!Task.WaitAll(operations, 3000) || operations.Any(task => task.Result) ||
            service.TryTakeActivation(out _) || calls != 1 || closes != 1)
            throw new Exception("Retired notifications called the platform or left a wait pending.");
        blocked.SetResult(true);
    }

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
        using var unavailable = new SystemNotifications();
        if (await unavailable.ReplaceAsync([early]) || await unavailable.RequestPermissionAsync())
            throw new Exception("Unavailable notifications were accepted.");
    }
}
