using WindEngine.App.Services;
using global::Android.App;
using global::Android.Content;
using Uri = global::Android.Net.Uri;

namespace WindEngine.Platforms.Android.Platform;

internal sealed class AndroidInteraction(EngineActivity activity)
{
    private const int RequestCode = 0x5A90;
    private TaskCompletionSource<Uri> document;

    public SystemInteraction Create() => new(PickAsync, SaveAsync, OpenUrlAsync,
        (title, error) => activity.ShowFatalError(title, error, exitOnDismiss: false));

    internal bool Complete(int requestCode, Result result, Intent? data)
    {
        if (requestCode != RequestCode) return false;
        document?.TrySetResult(result == Result.Ok ? data?.Data : null);
        document = null;
        return true;
    }

    internal void Close()
    {
        document?.TrySetCanceled();
        document = null;
    }

    private async Task<PickedFile?> PickAsync()
    {
        Uri uri = await ChooseAsync(null).ConfigureAwait(false);
        if (uri == null) return null;
        var resolver = activity.ContentResolver;
        string name = uri.LastPathSegment ?? "file";
        using (var cursor = resolver.Query(uri, ["_display_name"], null, null, null))
        {
            if (cursor?.MoveToFirst() == true && !cursor.IsNull(0)) name = cursor.GetString(0);
        }
        return new PickedFile(name, resolver.OpenInputStream(uri) ?? throw new IOException("Could not open the selected document."));
    }

    private async Task<bool> SaveAsync(string name, Stream source)
    {
        Uri uri = await ChooseAsync(name).ConfigureAwait(false);
        if (uri == null) return false;
        using Stream output = activity.ContentResolver.OpenOutputStream(uri, "wt")
            ?? throw new IOException("Could not open the destination document.");
        await source.CopyToAsync(output).ConfigureAwait(false);
        return true;
    }

    private Task<bool> OpenUrlAsync(System.Uri url)
    {
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        activity.RunOnUiThread(() =>
        {
            try
            {
                using var intent = new Intent(Intent.ActionView, Uri.Parse(url.AbsoluteUri));
                activity.StartActivity(intent);
                completion.TrySetResult(true);
            }
            catch (ActivityNotFoundException) { completion.TrySetResult(false); }
            catch (Exception error) { completion.TrySetException(error); }
        });
        return completion.Task;
    }

    private Task<Uri> ChooseAsync(string saveName)
    {
        var completion = new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously);
        activity.RunOnUiThread(() =>
        {
            if (activity.IsFinishing || activity.IsDestroyed)
            {
                completion.TrySetCanceled();
                return;
            }
            try
            {
                using var intent = new Intent(saveName == null ? Intent.ActionOpenDocument : Intent.ActionCreateDocument);
                intent.AddCategory(Intent.CategoryOpenable);
                intent.SetType(saveName == null ? "*/*" : "application/octet-stream");
                if (saveName != null) intent.PutExtra(Intent.ExtraTitle, saveName);
                document = completion;
#pragma warning disable CA1422
                activity.StartActivityForResult(intent, RequestCode);
#pragma warning restore CA1422
            }
            catch (Exception error)
            {
                document = null;
                completion.TrySetException(error);
            }
        });
        return completion.Task;
    }
}
