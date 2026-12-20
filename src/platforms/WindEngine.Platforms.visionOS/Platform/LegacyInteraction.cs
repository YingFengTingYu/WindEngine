using Foundation;
using UIKit;
using UniformTypeIdentifiers;
using WindEngine.App;
using WindEngine.App.Services;

namespace WindEngine.Platforms.visionOS.Platform;

internal sealed class LegacyInteraction(AppLoop loop, string cacheDirectory, Func<UIViewController?> root) : IDisposable
{
    private DocumentPicker? active;

    internal SystemInteraction Create() => new(PickAsync, SaveAsync, OpenUrl, ShowException);

    private UIViewController? Presenter()
    {
        var controller = root();
        while (controller?.PresentedViewController is { } next) controller = next;
        return controller is { IsBeingDismissed: false } ? controller : null;
    }

    private static async Task<bool> OpenUrl(Uri uri)
    {
        var result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        await MainThread.InvokeAsync(() =>
        {
            var url = NSUrl.FromString(uri.AbsoluteUri);
            if (url == null) result.TrySetResult(false);
            else UIApplication.SharedApplication.OpenUrl(url, new NSDictionary(), success => result.TrySetResult(success));
        }).ConfigureAwait(false);
        return await result.Task.ConfigureAwait(false);
    }

    private Task ShowException(string title, Exception error) => MainThread.InvokeAsync(() =>
    {
        if (Presenter() is not { } presenter)
        {
            Console.Error.WriteLine($"{title} {error}");
            return;
        }
        var alert = UIAlertController.Create(title, error.ToString(), UIAlertControllerStyle.Alert);
        alert.AddAction(UIAlertAction.Create("OK", UIAlertActionStyle.Default, null));
        presenter.PresentViewController(alert, true, null);
    });

    private async Task<PickedFile?> PickAsync()
    {
        string directory = CreateTemporaryDirectory();
        string path = null;
        try
        {
            path = await loop.InvokeAsync(() => ChooseAsync(directory, false)).ConfigureAwait(false);
            if (path == null) return null;
            // The app owns the imported copy and can unlink it once the stream has opened.
            var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            try
            {
                File.Delete(path);
                return new PickedFile(Path.GetFileName(path), stream);
            }
            catch
            {
                stream.Dispose();
                throw;
            }
        }
        finally
        {
            if (path != null) File.Delete(path);
            Directory.Delete(directory);
        }
    }

    private async Task<bool> SaveAsync(string name, Stream source)
    {
        string directory = CreateTemporaryDirectory();
        string path = Path.Combine(directory, name);
        try
        {
            using (var output = File.Create(path))
                await source.CopyToAsync(output).ConfigureAwait(false);
            return await loop.InvokeAsync(() => ChooseAsync(path, true)).ConfigureAwait(false) != null;
        }
        finally
        {
            File.Delete(path);
            Directory.Delete(directory);
        }
    }

    private string CreateTemporaryDirectory()
    {
        string directory = Path.Combine(cacheDirectory, "file-transfer", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }

    private Task<string?> ChooseAsync(string path, bool export)
    {
        if (active != null || Presenter() is not { } presenter)
            throw new IOException("Cannot present a document picker.");
        var picker = export
            ? new UIDocumentPickerViewController(new[] { NSUrl.CreateFileUrl(path) }, true)
            : new UIDocumentPickerViewController(new[] { UTTypes.Data }, true);
        active = new DocumentPicker(picker, export ? null : path, () => active = null);
        var result = active.Result;
        try { presenter.PresentViewController(picker, true, null); }
        catch { active?.Cancel(); throw; }
        return result.WaitAsync(loop.Lifetime);
    }

    public void Dispose() => active?.Cancel();
}

[Register("WindPicker")]
public sealed class DocumentPicker : UIDocumentPickerDelegate
{
    private readonly TaskCompletionSource<string?> result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly UIDocumentPickerViewController picker;
    private readonly PickerDismissal dismissal;
    private readonly string? directory;
    private readonly Action release;
    internal Task<string?> Result => result.Task;

    internal DocumentPicker(UIDocumentPickerViewController picker, string? directory, Action release)
    {
        this.picker = picker;
        this.directory = directory;
        this.release = release;
        dismissal = new PickerDismissal(Cancel);
        picker.WeakDelegate = this;
        if (picker.PresentationController is { } sheet) sheet.WeakDelegate = dismissal;
    }

    private void Finish(string? path, Exception? error = null)
    {
        if (result.Task.IsCompleted) return;
        picker.WeakDelegate = null;
        if (picker.PresentationController is { } sheet) sheet.WeakDelegate = null;
        release();
        if (error != null) result.TrySetException(error);
        else result.TrySetResult(path);
    }

    internal void Cancel() => Finish(null);
    public override void WasCancelled(UIDocumentPickerViewController controller) => Cancel();

    public override void DidPickDocument(UIDocumentPickerViewController controller, NSUrl[] urls)
    {
        if (result.Task.IsCompleted) return;
        try
        {
            var url = urls.FirstOrDefault();
            if (url == null || directory == null)
            {
                Finish(url?.AbsoluteString);
                return;
            }
            string? name = url.LastPathComponent;
            if (!url.IsFileUrl || url.Path is not { } file || string.IsNullOrEmpty(name) || name is "." or ".." ||
                name != Path.GetFileName(name))
                throw new IOException("The document provider did not return a file.");
            string destination = Path.Combine(directory, name);
            // The picker imports as a copy. Open the engine's own copy once the provider returns.
            File.Copy(file, destination);
            Finish(destination);
        }
        catch (Exception error) { Finish(null, error); }
    }
}

[Register("WindPickerDismissal")]
public sealed class PickerDismissal : UIAdaptivePresentationControllerDelegate
{
    private readonly Action cancel;
    internal PickerDismissal(Action cancel) => this.cancel = cancel;
    public override void DidDismiss(UIPresentationController presentationController) => cancel();
}
