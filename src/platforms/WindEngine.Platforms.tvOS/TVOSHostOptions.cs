using WindEngine.Graphics.Rendering;
namespace WindEngine.Platforms.tvOS
{
    public sealed record TVOSHostOptions
    {
        public int Width { get; init; } = 960;
        public int Height { get; init; } = 540;
        public GraphicsBackend Backend { get; init; } = GraphicsBackend.Auto;
        public bool EnableAudio { get; init; } = true;
        public int MaxFramesPerSecond { get; init; }
    }
}
