using WindEngine.Graphics.Rendering;
namespace WindEngine.Platforms.tvOS
{
    public sealed record TVOSHostOptions(int Width = 960, int Height = 540, GraphicsBackend Backend = GraphicsBackend.Auto, bool EnableAudio = true, int MaxFramesPerSecond = 0);
}
