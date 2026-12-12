using System;
using System.Threading.Tasks;
using Foundation;
using UIKit;

namespace WindEngine.Platforms.MacCatalyst.Input;

// UIKit owns the pasteboard. Use the native clipboard from UI-thread callbacks
// and read only on demand so iOS can apply its standard paste permission.
internal static class AppleClipboard
{
    public static string Read() => ReadAsync().GetAwaiter().GetResult();

    public static Task<string> ReadAsync() => RunOnMainThread(() =>
    {
        UIPasteboard pasteboard = UIPasteboard.General;
        return pasteboard.HasStrings ? pasteboard.String ?? string.Empty : string.Empty;
    }, string.Empty);

    public static Task<bool> WriteAsync(string text) => RunOnMainThread(() =>
    {
        UIPasteboard.General.String = text ?? string.Empty;
        return true;
    }, false);

    private static Task<T> RunOnMainThread<T>(Func<T> operation, T fallback)
    {
        TaskCompletionSource<T> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        void Run()
        {
            try
            {
                completion.TrySetResult(operation());
            }
            catch
            {
                completion.TrySetResult(fallback);
            }
        }

        try
        {
            if (NSThread.IsMain) Run();
            else UIApplication.SharedApplication.BeginInvokeOnMainThread(Run);
        }
        catch
        {
            completion.TrySetResult(fallback);
        }

        return completion.Task;
    }
}
