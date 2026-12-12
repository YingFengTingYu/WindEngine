using WindEngine.Graphics.Rendering;
namespace WindEngine.Platforms.iOS
{
    public sealed record IOSHostOptions(int Width = 960, int Height = 540, GraphicsBackend Backend = GraphicsBackend.Auto, bool EnableAudio = true, int MaxFramesPerSecond = 0)
    {
        public UIKit.UIInterfaceOrientationMask SupportedOrientations { get; init; } = UIKit.UIInterfaceOrientationMask.Landscape;
        public bool EnableGravity { get; init; }
    }
}
