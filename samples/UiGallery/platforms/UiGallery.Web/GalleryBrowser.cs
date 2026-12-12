using WindEngine.App;
using Bootsharp;
using WindEngine;
using WindEngine.Samples.UiGallery;

public static partial class GalleryBrowser
{
    private static WeakReference<GalleryApp> activeApp;
    private static int nextVideoRequest;

    internal static Application CreateApp(AppHostServices services)
    {
        var app = new GalleryApp(services, ReadDemoId(), WriteDemoId, prepareVideoBundle: AcquireVideoBundleAsync);
        activeApp = new(app);
        return app;
    }

    private static async Task<IDisposable> AcquireVideoBundleAsync(CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        var lease = new VideoBundleLease(++nextVideoRequest);
        try
        {
            string error = await PrepareVideoBundle(lease.Id).WaitAsync(cancellation);
            if (!string.IsNullOrEmpty(error))
                throw new IOException(error);
            return lease;
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    private sealed class VideoBundleLease(int id) : IDisposable
    {
        private bool disposed;
        internal int Id { get; } = id;

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            ReleaseVideoBundle(Id);
        }
    }

    [Import]
    public static partial Task<string> PrepareVideoBundle(int id);

    [Import]
    public static partial void ReleaseVideoBundle(int id);

    [Export]
    public static void AddressChanged(string id)
    {
        if (activeApp != null && activeApp.TryGetTarget(out GalleryApp app))
            app.RequestDemo(id);
    }

    [Import]
    public static partial string ReadDemoId();

    [Import]
    public static partial void WriteDemoId(string id);
}
