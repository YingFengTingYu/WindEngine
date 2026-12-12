using WindEngine.Platforms.Linux.Notifications;
using WindEngine.App.Services;
using WindEngine;
using WindEngine.Platforms.Linux;

internal static class LinuxDesktopSmoke
{
    internal static async Task Notifications()
    {
        string path = Directory.CreateTempSubdirectory("wind-linux-notify-").FullName;
        try
        {
            using var service = LinuxNotifications.Create("WindEngine desktop smoke", path);
            if (service.Delivery != NotificationDelivery.WhileRunning || !await service.RequestPermissionAsync())
                throw new InvalidOperationException("Private notification service unavailable.");
            var now = DateTimeOffset.UtcNow;
            if (!await service.ReplaceAsync([new("cancel", now.AddMilliseconds(450), "never send", "replace")]))
                throw new InvalidOperationException("Could not schedule.");
            if (!await service.ReplaceAsync([new("live", now.AddMilliseconds(200), "中文 'title'", "first\nsecond"),
                    new("dispose", now.AddSeconds(3), "never send", "dispose")]))
                throw new InvalidOperationException("Could not replace.");
            await Task.Delay(1000);
            Console.WriteLine("PASS: scheduled, replaced, and disposed Linux reminders.");
        }
        finally { Directory.Delete(path, recursive: true); }
    }

    internal static async Task PortalFiles()
    {
        var ui = LinuxDesktopInteraction.Create(parent: "x11:abc");
        var selected = await ui.PickFileAsync() ?? throw new Exception("Expected chosen file.");
        using (selected.Content)
        using (var reader = new StreamReader(selected.Content))
            if (selected.Name != "读.txt" || await reader.ReadToEndAsync() != "portal-open") throw new Exception("Wrong open file.");
        using var data = new MemoryStream("portal-save"u8.ToArray());
        if (!await ui.SaveFileAsync("建议.txt", data)) throw new Exception("Expected save.");
        if (await ui.PickFileAsync() != null) throw new Exception("Cancel did not produce null.");
        try
        {
            await ui.PickFileAsync();
            throw new InvalidOperationException("Accepted non-local URI.");
        }
        catch (IOException) { }
        using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(450));
        try
        {
            await LinuxPortalFiles.PickAsync("", timeout.Token);
            throw new InvalidOperationException("Accepted a cancelled file dialog.");
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested) { }
        Console.WriteLine("PASS: native portal open/save/cancellation and non-local URI rejection.");
    }

    internal static async Task ErrorDialog()
    {
        await LinuxDesktopInteraction.Create().ShowExceptionAsync("WindEngine 错误测试", new InvalidOperationException("示例 20%"));
        Console.WriteLine("dismissed");
    }
}
