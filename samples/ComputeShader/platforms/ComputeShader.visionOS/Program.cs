using WindEngine.Platforms.visionOS;
using WindEngine.Samples.ComputeShader;

using VisionOSHost host = new(services => new ComputeApp(services));
return host.Run();
