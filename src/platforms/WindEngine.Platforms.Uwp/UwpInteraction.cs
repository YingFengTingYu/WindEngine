using WindEngine.App.Services;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.System;
using Windows.UI.Popups;

namespace WindEngine.Platforms.Uwp;

internal static class UwpInteraction
{
    internal static SystemInteraction Create() => new(PickAsync, SaveAsync, OpenUrlAsync, ShowExceptionAsync);

    private static async Task<PickedFile?> PickAsync()
    {
        var picker = new FileOpenPicker();
        picker.FileTypeFilter.Add("*");
        StorageFile file = await picker.PickSingleFileAsync();
        return file == null ? null : new PickedFile(file.Name, await file.OpenStreamForReadAsync());
    }

    private static async Task<bool> SaveAsync(string name, Stream source)
    {
        string extension = Path.GetExtension(name);
        var picker = new FileSavePicker { SuggestedFileName = Path.GetFileNameWithoutExtension(name) };
        picker.FileTypeChoices.Add("File", [extension.Length > 1 ? extension : ".bin"]);
        StorageFile file = await picker.PickSaveFileAsync();
        if (file == null) return false;
        using Stream output = await file.OpenStreamForWriteAsync();
        output.SetLength(0);
        await source.CopyToAsync(output);
        return true;
    }

    private static async Task<bool> OpenUrlAsync(Uri url) => await Launcher.LaunchUriAsync(url);

    private static async Task ShowExceptionAsync(string title, Exception error) =>
        await new MessageDialog(error.ToString(), title).ShowAsync();
}
