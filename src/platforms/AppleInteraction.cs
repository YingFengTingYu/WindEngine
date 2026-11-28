using Foundation;
using UIKit;
#if !TVOS
using UniformTypeIdentifiers;
#endif
#if TVOS
using WindEngine.UI;
#endif

namespace WindEngine;

internal sealed class AppleInteraction(UIViewController controller, AppLoop loop)
{
#if TVOS
    internal SystemInteraction Create(string cacheDirectory, Func<App> app) => new(
        () => FolderFileDialogs.PickAsync(app(), Path.Combine(cacheDirectory, "imports")),
        (name, source) => FolderFileDialogs.SaveAsync(Path.Combine(cacheDirectory, "exports"), name, source),
        OpenUrlAsync, ShowExceptionAsync);
#else
    internal SystemInteraction Create() => new(PickAsync, SaveAsync, OpenUrlAsync, ShowExceptionAsync);

    private Task<PickedFile> PickAsync()
    {
        var picker = new UIDocumentPickerViewController([UTTypes.Data], true) { AllowsMultipleSelection = false };
        return ShowPickerAsync(picker, url =>
        {
            if (url == null) return null;
            string path = url.Path ?? throw new IOException("The provider did not return a file.");
            bool scoped = url.StartAccessingSecurityScopedResource();
            try { return new PickedFile(Path.GetFileName(path), File.OpenRead(path)); }
            finally { if (scoped) url.StopAccessingSecurityScopedResource(); }
        });
    }

    private async Task<bool> SaveAsync(string name, Stream source)
    {
        string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, name);
        try
        {
            using (var output = File.Create(path))
                await source.CopyToAsync(output);
            using var url = NSUrl.FromFilename(path);
            return await ShowPickerAsync(new UIDocumentPickerViewController([url], true), target => target != null);
        }
        finally
        {
            File.Delete(path);
            Directory.Delete(directory);
        }
    }
#endif

    private Task<bool> OpenUrlAsync(Uri url)
    {
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var target = NSUrl.FromString(url.AbsoluteUri);
        var options = new UIApplicationOpenUrlOptions();
        UIApplication.SharedApplication.OpenUrl(target, options, success => completion.TrySetResult(success));
        return completion.Task.WaitAsync(loop.Lifetime);
    }

    private async Task ShowExceptionAsync(string title, Exception error)
    {
        using var alert = UIAlertController.Create(title, error.ToString(), UIAlertControllerStyle.Alert);
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        alert.AddAction(UIAlertAction.Create("OK", UIAlertActionStyle.Default, _ => done.TrySetResult()));
#if TVOS
        var gameController = (GameController.GCEventViewController)controller;
        bool restoreControllerInput = gameController.ControllerUserInteractionEnabled;
        gameController.ControllerUserInteractionEnabled = true;
        try
        {
#endif
            Presenter.PresentViewController(alert, true, null);
            await done.Task.WaitAsync(loop.Lifetime);
#if TVOS
        }
        finally
        {
            gameController.ControllerUserInteractionEnabled = restoreControllerInput;
        }
#endif
    }

    private UIViewController Presenter
    {
        get
        {
            UIViewController presenter = controller;
            while (presenter.PresentedViewController is { } presented && !presented.IsBeingDismissed)
                presenter = presented;
            if (presenter.View?.Window == null)
                throw new InvalidOperationException("The game window must be visible to present a system dialog.");
            return presenter;
        }
    }

#if !TVOS
    private async Task<T> ShowPickerAsync<T>(UIDocumentPickerViewController picker, Func<NSUrl, T> onResult)
    {
        using (picker)
        {
            var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var handler = new PickerDelegate(url =>
            {
                try { done.TrySetResult(onResult(url)); }
                catch (Exception error) { done.TrySetException(error); }
            });
            picker.Delegate = handler;
            try
            {
                Presenter.PresentViewController(picker, true, null);
                return await done.Task.WaitAsync(loop.Lifetime);
            }
            finally { picker.Delegate = null; }
        }
    }

    private sealed class PickerDelegate(Action<NSUrl> complete) : UIDocumentPickerDelegate
    {
        public override void DidPickDocument(UIDocumentPickerViewController controller, NSUrl[] urls) =>
            complete(urls.Length == 0 ? null : urls[0]);

        public override void WasCancelled(UIDocumentPickerViewController controller) => complete(null);
    }
#endif
}
