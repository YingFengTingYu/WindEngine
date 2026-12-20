using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using SDL;
using static SDL.SDL3;
using WindEngine.App;
using WindEngine.App.Services;
using WindEngine.UI.Overlays;

namespace WindEngine.Hosts.SDL3.Platform
{
    internal sealed class SdlFileDialogs(SdlHost host, Func<Application> app)
    {
        internal async Task<PickedFile?> PickAsync()
        {
            string path;
            try { path = await ShowAsync(null); }
            catch (IOException) when (OperatingSystem.IsLinux())
            {
                return await FolderFileDialogs.PickAsync(app(), Path.Combine(host.Options.StorageDirectory, "imports"));
            }
            return path == null ? null : new PickedFile(Path.GetFileName(path), File.OpenRead(path));
        }

        internal async Task<bool> SaveAsync(string name, Stream source)
        {
            string path;
            try { path = await ShowAsync(name); }
            catch (IOException) when (OperatingSystem.IsLinux())
            {
                return await FolderFileDialogs.SaveAsync(Path.Combine(host.Options.StorageDirectory, "exports"), name, source);
            }
            if (path == null)
            {
                return false;
            }

            await FileDialogStorage.SaveAsync(path, source);
            return true;
        }

        private unsafe Task<string> ShowAsync(string name)
        {
            TaskCompletionSource<string> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
            GCHandle handle = GCHandle.Alloc(completion);
            try
            {
                if (name == null)
                {
                    SDL_ShowOpenFileDialog(&Complete, GCHandle.ToIntPtr(handle), host.Window, null, 0, (byte*)null, false);
                }
                else
                {
                    SDL_ShowSaveFileDialog(&Complete, GCHandle.ToIntPtr(handle), host.Window, null, 0, name);
                }
            }
            catch
            {
                handle.Free();
                throw;
            }
            return completion.Task;
        }

        // SDL owns the string list and may invoke the callback from another thread.
        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static unsafe void Complete(nint userData, byte** files, int filter)
        {
            GCHandle handle = GCHandle.FromIntPtr(userData);
            var completion = (TaskCompletionSource<string>)handle.Target;
            try
            {
                if (files == null)
                {
                    completion.TrySetException(new IOException(SDL_GetError()));
                }
                else
                {
                    completion.TrySetResult(Marshal.PtrToStringUTF8((nint)files[0]));
                }
            }
            catch (Exception error) { completion.TrySetException(error); }
            finally { handle.Free(); }
        }
    }
}
