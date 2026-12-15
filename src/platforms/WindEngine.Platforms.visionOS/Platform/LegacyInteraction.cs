using WindEngine.App;
using WindEngine.App.Services;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using WindEngine.UI.Overlays;

namespace WindEngine.Platforms.iOS.Legacy.Platform;

internal sealed class LegacyInteraction(AppLoop loop, string cacheDirectory, Func<Application> app)
{
    private static readonly Dictionary<int, TaskCompletionSource<string>> requests = [];
    private static int nextRequest;

    internal unsafe SystemInteraction Create(Func<Uri, Task<bool>> openUrl, Func<string, Exception, Task> showException)
    {
        ConfigureFiles(&Complete);
        return new(PickAsync, SaveAsync, openUrl, showException);
    }

    internal SystemInteraction Create()
    {
        return Create(url => Task.FromResult(OpenUrl(url.AbsoluteUri) != 0),
            (title, error) =>
            {
                ShowException(title, error.ToString());
                return Task.CompletedTask;
            });
    }

    private async Task<PickedFile> PickAsync()
    {
        if (CanPickFiles() == 0) return await FolderFileDialogs.PickAsync(app(), Path.Combine(cacheDirectory, "imports"));
        string directory = CreateTemporaryDirectory();
        string path = null;
        try
        {
            path = await ChooseAsync(directory, false).ConfigureAwait(false);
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
        if (CanPickFiles() == 0) return await FolderFileDialogs.SaveAsync(Path.Combine(cacheDirectory, "exports"), name, source);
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

    private async Task<string> ChooseAsync(string path, bool export)
    {
        var result = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        int id;
        lock (requests)
        {
            id = ++nextRequest;
            requests.Add(id, result);
        }
        try
        {
            if (export) SaveFile(id, path);
            else PickFile(id, path);
            return await result.Task.WaitAsync(loop.Lifetime).ConfigureAwait(false);
        }
        finally
        {
            lock (requests) requests.Remove(id);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Complete(int id, nint path, nint error)
    {
        TaskCompletionSource<string> result;
        lock (requests) requests.TryGetValue(id, out result);
        if (error != 0) result?.TrySetException(new IOException(Marshal.PtrToStringUTF8(error)));
        else result?.TrySetResult(Marshal.PtrToStringUTF8(path));
    }

    [DllImport("__Internal", EntryPoint = "WindLegacy_ConfigureFiles")]
    private static extern unsafe void ConfigureFiles(delegate* unmanaged[Cdecl]<int, nint, nint, void> complete);
    [DllImport("__Internal", EntryPoint = "WindLegacy_CanPickFiles")]
    private static extern int CanPickFiles();
    [DllImport("__Internal", EntryPoint = "WindLegacy_PickFile")]
    private static extern void PickFile(int id, [MarshalAs(UnmanagedType.LPUTF8Str)] string directory);
    [DllImport("__Internal", EntryPoint = "WindLegacy_SaveFile")]
    private static extern void SaveFile(int id, [MarshalAs(UnmanagedType.LPUTF8Str)] string path);
    [DllImport("__Internal", EntryPoint = "WindLegacy_OpenUrl")]
    private static extern int OpenUrl([MarshalAs(UnmanagedType.LPUTF8Str)] string url);
    [DllImport("__Internal", EntryPoint = "WindLegacy_ShowException")]
    private static extern void ShowException([MarshalAs(UnmanagedType.LPUTF8Str)] string title, [MarshalAs(UnmanagedType.LPUTF8Str)] string message);
}
