using WindEngine.App;
using WindEngine.App.Services;
namespace WindEngine.Platforms.BilibiliToy;

internal sealed class BrowserInteraction(IBrowserBridge bridge, AppLoop loop)
{
    private readonly Dictionary<int, TaskCompletionSource<Result>> requests = [];
    private int nextRequest;

    internal SystemInteraction Create() => new(PickAsync, SaveAsync, OpenUrlAsync, ShowExceptionAsync);

    internal void Complete(int id, int status, string text, byte[] data)
    {
        if (!requests.Remove(id, out var reply)) return;
        if (status < 0) reply.TrySetException(new IOException(text));
        else reply.TrySetResult(new Result(status != 0, text, data));
    }

    internal void Close()
    {
        foreach (var pending in requests.Values) pending.TrySetCanceled();
        requests.Clear();
    }

    private async Task<PickedFile?> PickAsync()
    {
        Result result = await RequestAsync("pick", "", "", []);
        return result.Accepted ? new PickedFile(result.Text, new MemoryStream(result.Data, false)) : null;
    }

    private async Task<bool> SaveAsync(string name, Stream source)
    {
        using var buffer = new MemoryStream();
        await source.CopyToAsync(buffer);
        return (await RequestAsync("save", name, "", buffer.ToArray())).Accepted;
    }

    private async Task<bool> OpenUrlAsync(Uri url) =>
        (await RequestAsync("url", url.AbsoluteUri, "", [])).Accepted;

    internal async Task<bool> WriteClipboardAsync(string text) =>
        (await RequestAsync("clipboard", text, "", [])).Accepted;

    internal async Task<string> ReadClipboardAsync()
    {
        var result = await RequestAsync("clipboard-read", "", "", []);
        return result.Accepted ? result.Text : null;
    }

    private async Task ShowExceptionAsync(string title, Exception error) =>
        await RequestAsync("error", title, error.ToString(), []);

    private Task<Result> RequestAsync(string kind, string text, string details, byte[] data)
    {
        loop.VerifyAccess();
        loop.Lifetime.ThrowIfCancellationRequested();
        var reply = new TaskCompletionSource<Result>(TaskCreationOptions.RunContinuationsAsynchronously);
        int id = ++nextRequest;
        requests.Add(id, reply);
        try { bridge.BeginInteraction(id, kind, text, details, data); }
        catch { requests.Remove(id); throw; }
        return reply.Task;
    }

    private sealed record Result(bool Accepted, string Text, byte[] Data);
}
