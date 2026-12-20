using WindEngine.App.Services;
using AppKit;
using Foundation;

namespace WindEngine.Platforms.macOS.Platform;

internal static class MacOSInteraction
{
    internal static SystemInteraction Create() => new(PickAsync, SaveAsync, OpenUrlAsync, ShowExceptionAsync);

    private static Task<PickedFile?> PickAsync()
    {
        using var panel = NSOpenPanel.OpenPanel;
        panel.CanChooseFiles = true;
        panel.CanChooseDirectories = false;
        panel.AllowsMultipleSelection = false;
        string path = panel.RunModal() == (nint)NSModalResponse.OK ? panel.Url?.Path : null;
        return Task.FromResult(path == null ? null : new PickedFile(Path.GetFileName(path), File.OpenRead(path)));
    }

    private static async Task<bool> SaveAsync(string name, Stream source)
    {
        using var panel = NSSavePanel.SavePanel;
        panel.NameFieldStringValue = name;
        panel.CanCreateDirectories = true;
        string path = panel.RunModal() == (nint)NSModalResponse.OK ? panel.Url?.Path : null;
        if (path == null) return false;

        // In a sandbox the panel grants access to the exact file selected by the user.
        using var output = File.Create(path);
        await source.CopyToAsync(output).ConfigureAwait(false);
        return true;
    }

    private static Task<bool> OpenUrlAsync(Uri url)
    {
        using var target = NSUrl.FromString(url.AbsoluteUri);
        return Task.FromResult(NSWorkspace.SharedWorkspace.OpenUrl(target));
    }

    private static Task ShowExceptionAsync(string title, Exception error)
    {
        using var alert = new NSAlert { MessageText = title, InformativeText = error.ToString(), AlertStyle = NSAlertStyle.Critical };
        alert.RunModal();
        return Task.CompletedTask;
    }
}
