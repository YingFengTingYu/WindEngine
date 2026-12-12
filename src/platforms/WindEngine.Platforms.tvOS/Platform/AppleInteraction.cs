using WindEngine.App;
using WindEngine.App.Services;
using Foundation;
using UIKit;
using WindEngine.UI.Overlays;

namespace WindEngine.Platforms.tvOS.Platform;

internal sealed class AppleInteraction(UIViewController controller, AppLoop loop)
{
    internal SystemInteraction Create(string cacheDirectory, Func<Application> app) => new(
        () => FolderFileDialogs.PickAsync(app(), Path.Combine(cacheDirectory, "imports")),
        (name, source) => FolderFileDialogs.SaveAsync(Path.Combine(cacheDirectory, "exports"), name, source),
        OpenUrlAsync, ShowExceptionAsync);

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
        var gameController = (GameController.GCEventViewController)controller;
        bool restoreControllerInput = gameController.ControllerUserInteractionEnabled;
        gameController.ControllerUserInteractionEnabled = true;
        try
        {
            Presenter.PresentViewController(alert, true, null);
            await done.Task.WaitAsync(loop.Lifetime);
        }
        finally
        {
            gameController.ControllerUserInteractionEnabled = restoreControllerInput;
        }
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
}
