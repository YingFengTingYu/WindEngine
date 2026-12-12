using WindEngine.Graphics.Rendering;
namespace WindEngine.Platforms.iOS.Legacy
{
    public sealed record LegacyIOSHostOptions
    {
        public int LogicalWidth { get; init; } = 1280;
        public int LogicalHeight { get; init; } = 720;
        public GraphicsBackend GraphicsBackend { get; init; } = GraphicsBackend.Auto;
        public bool EnableAudio { get; init; } = true;
        public bool EnableGravity { get; init; }
    }
}
