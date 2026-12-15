using WindEngine.Platforms.visionOS;
using WindEngine.Samples.UiGallery;

using VisionOSHost host = new(services => new GalleryApp(services));
return host.Run();
