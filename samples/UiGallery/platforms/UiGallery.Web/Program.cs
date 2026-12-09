using WindEngine.Platforms.Web;

BrowserApplication.Run("wind.ui-gallery", GalleryBrowser.CreateApp,
    new BrowserHostOptions { LogicalWidth = 560, LogicalHeight = 720, EnableAudio = false });
