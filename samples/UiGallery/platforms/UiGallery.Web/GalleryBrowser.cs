using Bootsharp;
using WindEngine;
using WindEngine.Samples.UiGallery;

public static partial class GalleryBrowser
{
    private static WeakReference<GalleryApp> activeApp;

    internal static App CreateApp(AppHostServices services)
    {
        var app = new GalleryApp(services, ReadDemoId(), WriteDemoId);
        activeApp = new(app);
        return app;
    }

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
