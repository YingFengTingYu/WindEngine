using WindEngine.Graphics.Rendering;
namespace WindEngine.Platforms.iOS
{
    public sealed record IOSHostOptions
    {
        public int Width { get; init; } = 960;
        public int Height { get; init; } = 540;
        public GraphicsBackend Backend { get; init; } = GraphicsBackend.Auto;
        public bool EnableAudio { get; init; } = true;
        public int MaxFramesPerSecond { get; init; }

        public UIKit.UIInterfaceOrientationMask SupportedOrientations { get; init; } = UIKit.UIInterfaceOrientationMask.Landscape;
        public bool EnableGravity { get; init; }
    }
}
