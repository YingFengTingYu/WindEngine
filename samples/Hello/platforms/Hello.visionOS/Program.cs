using WindEngine.Platforms.visionOS;
using WindEngine.Samples;

using VisionOSHost host = new(services => new HelloApp(services));
return host.Run();
