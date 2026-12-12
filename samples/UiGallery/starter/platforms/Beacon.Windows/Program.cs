using WindEngine.Graphics.Rendering;
using Beacon.Client;
using WindEngine;
using WindEngine.Platforms.Windows;

var options = new WindowOptions("Beacon", WindowsHost.GetGameDataRoot("Beacon"), 960, 540,
    Backend: GraphicsBackend.Direct3D11);
using var host = new WindowsHost(options);
bool show3D = args.Contains("--3d", StringComparer.Ordinal);
host.Run(services => show3D ? new FirstScene(services) : new FirstGame(services));
