using WindEngine.Platforms.Web;
using WindEngine.Samples.UiGallery;

BrowserApplication.Run("wind.ui-gallery", host => new GalleryApp(host),
    new BrowserHostOptions { LogicalWidth = 768, LogicalHeight = 440, EnableAudio = false });
