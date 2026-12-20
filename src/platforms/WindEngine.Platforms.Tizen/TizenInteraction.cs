using Tizen.Applications;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using Tizen.NUI.Components;
using WindEngine.App.Services;

namespace WindEngine.Platforms.Tizen;

internal sealed class TizenInteraction(SynchronizationContext ui, Window window) : IDisposable
{
    private bool disposed;
    private View errorView;
    private Button dismiss;
    private TextLabel errorText;
    private TaskCompletionSource dismissed;

    public SystemInteraction Create(CancellationToken lifetime) => new(
        () => PickAsync(lifetime),
        (_, _) => Task.FromException<bool>(new PlatformNotSupportedException("Tizen TV has no verified system Save As provider.")),
        url => OnUiAsync(() => TryLaunch(url), lifetime),
        (title, error) => ShowAsync(title, error, lifetime));

    public void Post(Action action) => ui.Post(_ => { if (!disposed) action(); }, null);

    public Task<T> OnUiAsync<T>(Func<T> callback, CancellationToken lifetime)
    {
        var result = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        // Only cancel the wait before starting resource creation. A running factory must
        // deliver its resource to the caller so it can dispose it after a lifecycle change.
        ui.Post(_ =>
        {
            if (disposed || lifetime.IsCancellationRequested) { result.TrySetCanceled(); return; }
            try { result.TrySetResult(callback()); }
            catch (Exception e) { result.TrySetException(e); }
        }, null);
        return result.Task;
    }

    private static bool TryLaunch(Uri url)
    {
        try
        {
            var request = new AppControl { Operation = AppControlOperations.View, Uri = url.AbsoluteUri };
            AppControl.SendLaunchRequest(request);
            return true;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        { global::Tizen.Log.Warn("WindEngine", e.Message); return false; }
    }

    private async Task<PickedFile?> PickAsync(CancellationToken lifetime)
    {
        var reply = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        await OnUiAsync(() =>
        {
            var request = new AppControl { Operation = AppControlOperations.Pick, Mime = "*/*" };
            AppControl.SendLaunchRequest(request, (_, response, outcome) =>
            {
                if (outcome == AppControlReplyResult.AppStarted) return;
                try
                {
                    if (outcome == AppControlReplyResult.Succeeded && response != null &&
                        response.ExtraData.TryGet(AppControlData.Selected, out IEnumerable<string> paths))
                        reply.TrySetResult(paths.FirstOrDefault());
                    else if (outcome == AppControlReplyResult.Failed)
                        reply.TrySetException(new PlatformNotSupportedException("No Tizen TV file picker accepted the request."));
                    else reply.TrySetResult(null);
                }
                catch (Exception e) { reply.TrySetException(e); }
            });
            return true;
        }, lifetime).ConfigureAwait(false);
        string selected = await reply.Task.WaitAsync(lifetime).ConfigureAwait(false);
        if (selected == null) return null;
        if (Uri.TryCreate(selected, UriKind.Absolute, out Uri uri) && uri.IsFile) selected = uri.LocalPath;
        if (!System.IO.Path.IsPathFullyQualified(selected))
            throw new PlatformNotSupportedException("The TV file picker did not return a readable local file.");
        return new PickedFile(System.IO.Path.GetFileName(selected), File.OpenRead(selected));
    }

    private async Task ShowAsync(string title, Exception error, CancellationToken lifetime)
    {
        Task finished = await OnUiAsync(() =>
        {
            Close();
            using Size2D size = window.WindowSize;
            int w = Math.Max(size.Width, 1), h = Math.Max(size.Height, 1);
            errorText = new TextLabel(title + "\n\n" + error.Message)
            {
                PointSize = 20, MultiLine = true, PositionX = w * .12f, PositionY = h * .13f,
                SizeWidth = w * .76f, SizeHeight = h * .55f, TextColor = global::Tizen.NUI.Color.White
            };
            dismiss = new Button { Text = "OK", Focusable = true, PositionX = w * .42f, PositionY = h * .72f,
                SizeWidth = w * .16f, SizeHeight = h * .10f };
            dismiss.Clicked += (_, _) => Close();
            errorView = new View { SizeWidth = w, SizeHeight = h, BackgroundColor = global::Tizen.NUI.Color.Black };
            errorView.Add(errorText);
            errorView.Add(dismiss);
            window.Add(errorView);
            FocusManager.Instance.SetCurrentFocusView(dismiss);
            dismissed = new(TaskCreationOptions.RunContinuationsAsynchronously);
            return dismissed.Task;
        }, lifetime).ConfigureAwait(false);
        await finished.WaitAsync(lifetime).ConfigureAwait(false);
    }

    public bool ConsumesKey(Key key)
    {
        if (errorView == null) return false;
        if (key.State == Key.StateType.Up && TizenInput.ToKey(key.KeyPressedName) is WindEngine.Input.KeyCode.Return or WindEngine.Input.KeyCode.Escape)
            Close();
        return true;
    }

    private void Close()
    {
        if (errorView == null) return;
        FocusManager.Instance.ClearFocus();
        window.Remove(errorView);
        dismiss.Dispose();
        errorText.Dispose();
        errorText = null;
        errorView.Dispose();
        errorView = null;
        dismiss = null;
        dismissed?.TrySetResult();
        dismissed = null;
    }

    public void Dispose() { disposed = true; Close(); }
}
