using WindEngine.App;
using WindEngine.App.Services;
using WindEngine.Audio.Devices;
using WindEngine.Platforms.OpenHarmony.Audio;
using System.Text.Json.Nodes;

namespace WindEngine.Platforms.OpenHarmony.Interop;

internal sealed class HarmonyInteraction(AppLoop loop, string cacheRoot, Action<string, JsonObject> send)
{
    private readonly Dictionary<int, TaskCompletionSource<string>> requests = [];
    private int nextRequest;

    internal async Task<IMicrophoneCapture> OpenMicrophoneAsync()
    {
        if (await RequestAsync("microphone", "", "").ConfigureAwait(false) != "ok")
            throw new UnauthorizedAccessException("Microphone access denied.");
        return new HarmonyMicrophone();
    }

    internal SystemNotifications CreateNotifications() => new(NotificationDelivery.SystemScheduled,
        async () => await RequestAsync("notificationPermission", "", "") == "ok",
        async items =>
        {
            string json = NotificationJson.Serialize(items);
            return await (loop.CheckAccess() ? RequestAsync("notifications", json, "") :
                loop.InvokeAsync(() => RequestAsync("notifications", json, ""))) == "ok";
        });

    internal SystemInteraction Create() => new(PickAsync, SaveAsync, OpenUrlAsync, ShowExceptionAsync);

    internal void Complete(int id, string value, string error)
    {
        if (!requests.Remove(id, out var result)) return;
        if (error.Length == 0) result.TrySetResult(value);
        else result.TrySetException(new IOException(error));
    }

    internal void Close()
    {
        foreach (var pending in requests.Values) pending.TrySetCanceled();
        requests.Clear();
    }

    private async Task<PickedFile?> PickAsync()
    {
        string path = NewTemporaryPath();
        try
        {
            string name = await RequestAsync("pick", path, "").ConfigureAwait(false);
            if (name.Length == 0) return null;
            var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            try
            {
                File.Delete(path);
                return new PickedFile(name, input);
            }
            catch
            {
                input.Dispose();
                throw;
            }
        }
        finally { File.Delete(path); }
    }

    private async Task<bool> SaveAsync(string name, Stream source)
    {
        string path = NewTemporaryPath();
        try
        {
            using (var output = File.Create(path))
                await source.CopyToAsync(output).ConfigureAwait(false);
            return (await loop.InvokeAsync(() => RequestAsync("save", path, name)).ConfigureAwait(false)).Length != 0;
        }
        finally { File.Delete(path); }
    }

    private async Task<bool> OpenUrlAsync(Uri url) => (await RequestAsync("url", url.AbsoluteUri, "")).Length != 0;

    private async Task ShowExceptionAsync(string title, Exception error) =>
        await RequestAsync("error", title, error.ToString());

    private string NewTemporaryPath()
    {
        string directory = Path.Combine(cacheRoot, "file-transfer");
        Directory.CreateDirectory(directory);
        return Path.Combine(directory, Guid.NewGuid().ToString("N"));
    }

    private Task<string> RequestAsync(string kind, string value, string details)
    {
        loop.VerifyAccess();
        if (kind != "notifications") loop.Lifetime.ThrowIfCancellationRequested();
        var reply = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        int id = ++nextRequest;
        requests.Add(id, reply);
        try { send("interaction", new() { ["id"] = id, ["kind"] = kind, ["value"] = value, ["details"] = details }); }
        catch { requests.Remove(id); throw; }
        return reply.Task;
    }
}
