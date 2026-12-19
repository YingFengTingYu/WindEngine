using WindEngine.App;
using WindEngine.App.Services;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using WindEngine.UI.Overlays;

namespace WindEngine.Platforms.iOS.Legacy.Platform;

internal sealed class LegacyInteraction(AppLoop loop, string cacheDirectory, Func<Application> app)
{
    static LegacyInteraction? active;
    static nint receiver;
    TaskCompletionSource<string?>? pending;
    string? directory;
    bool exporting, finishing;
    nint picker;

    internal SystemInteraction Create()
    {
        return new(PickAsync, SaveAsync,
            url => Task.FromResult(UIApplication.OpenURL(UIApplication.SharedApplication(), NSURL.URLWithString(ObjC.String(url.AbsoluteUri))) != 0),
            (title, error) =>
            {
                var alert = NSObject.Autorelease(New("UIAlertView"));
                UIAlertView.SetTitle(alert, ObjC.String(title));
                UIAlertView.SetMessage(alert, ObjC.String(error.ToString()));
                UIAlertView.SetCancelButtonIndex(alert, UIAlertView.AddButtonWithTitle(alert, ObjC.String("OK")));
                UIAlertView.Show(alert);
                return Task.CompletedTask;
            });
    }

    private async Task<PickedFile?> PickAsync()
    {
        if (Class("UIDocumentPickerViewController") == 0) return await FolderFileDialogs.PickAsync(app(), Path.Combine(cacheDirectory, "imports"));
        string directory = CreateTemporaryDirectory();
        string? path = null;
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
        if (Class("UIDocumentPickerViewController") == 0) return await FolderFileDialogs.SaveAsync(Path.Combine(cacheDirectory, "exports"), name, source);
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

    static unsafe void EnsureDelegate()
    {
        if (receiver != 0) return;
        Register("WindDocumentDelegate", "NSObject", ["UIDocumentPickerDelegate"],
            ("documentPicker:didPickDocumentAtURL:", (nint)(delegate* unmanaged<nint, nint, nint, nint, void>)&Picked, "v@:@@"),
            ("documentPickerWasCancelled:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&Cancelled, "v@:@"));
        receiver = New("WindDocumentDelegate");
    }

    async Task<string?> ChooseAsync(string path, bool export)
    {
        nint root = UIWindow.RootViewController(UIApplication.KeyWindow(UIApplication.SharedApplication()));
        while (UIViewController.PresentedViewController(root) is var next && next != 0) root = next;
        if (root == 0 || active != null) throw new IOException("A document operation cannot be presented right now.");
        EnsureDelegate();
        active = this; exporting = export; directory = path; finishing = false;
        pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            try
            {
                var instance = Alloc("UIDocumentPickerViewController");
                picker = export ? UIDocumentPickerViewController.InitWithURL(instance, NSURL.FileURLWithPath(ObjC.String(path)), 2) :
                    UIDocumentPickerViewController.InitWithDocumentTypes(instance, NSArray.ArrayWithObject(ObjC.String("public.data")), 0);
                if (picker == 0) throw new InvalidOperationException("UIKit returned a nil document picker.");
                UIDocumentPickerViewController.SetDelegate(picker, receiver);
                UIViewController.SetModalPresentationStyle(picker, 2);
                UIViewController.PresentViewController(root, picker, 1, 0);
            }
            catch (InvalidOperationException e)
            {
                throw new IOException("UIKit document picker failed. Check the signed app and profile for com.apple.developer.icloud-services / CloudDocuments. " + e.Message, e);
            }
            return await pending.Task.WaitAsync(loop.Lifetime).ConfigureAwait(false);
        }
        finally
        {
            var old = picker;
            void Cleanup()
            {
                if (active != this || old != picker) return;
                active = null; picker = 0; pending = null;
                try { UIDocumentPickerViewController.SetDelegate(old, 0); }
                finally { NSObject.Release(old); }
            }
            if (NSThread.IsMainThread() != 0) Cleanup(); else ManagedHost.OnMain(Cleanup);
        }
    }
    [UnmanagedCallersOnly]
    static void Picked(nint self, nint cmd, nint picker, nint url)
    {
        if (active is not { } op || op.picker != picker || op.finishing) return;
        try
        {
            if (op.exporting) { op.Finish(ObjC.Text(NSURL.AbsoluteString(url)), null); return; }
            var name = ObjC.Text(NSURL.LastPathComponent(url));
            if (NSURL.IsFileURL(url) == 0 || string.IsNullOrEmpty(name) || name is "." or ".." || Path.GetFileName(name) != name)
                throw new IOException("The document provider did not return a local file.");
            var output = Path.Combine(op.directory!, name);
            File.Copy(ObjC.Text(NSURL.Path(url))!, output);
            op.Finish(output, null);
        }
        catch (Exception error)
        {
            if (op.finishing) { op.pending?.TrySetException(error); return; }
            try { op.Finish(null, error); }
            catch (Exception dismiss) { op.pending?.TrySetException(new AggregateException(error, dismiss)); }
        }
    }
    [UnmanagedCallersOnly]
    static void Cancelled(nint self, nint cmd, nint picker)
    {
        if (active is not { } op || op.picker != picker || op.finishing) return;
        try { op.Finish(null, null); } catch (Exception error) { op.pending?.TrySetException(error); }
    }
    unsafe void Finish(string? result, Exception? failure)
    {
        finishing = true;
        var completion = pending!;
        void Done()
        {
            if (failure != null) completion.TrySetException(failure);
            else completion.TrySetResult(result);
        }
        nint presenter = UIViewController.PresentingViewController(picker);
        if (presenter == 0 || UIViewController.IsBeingDismissed(picker) != 0) { ManagedHost.OnMain(Done); return; }
        var handle = GCHandle.Alloc((Action)Done);
        try
        {
            UIViewController.DismissViewControllerAnimated(presenter, 1, LegacyCompletionBlock(GCHandle.ToIntPtr(handle), &Dismissed));
        }
        catch { handle.Free(); throw; }
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    static void Dismissed(nint context)
    {
        var handle = GCHandle.FromIntPtr(context);
        try { ((Action)handle.Target!)(); }
        catch (Exception e) { Console.Error.WriteLine(e); }
        finally { handle.Free(); }
    }
}
