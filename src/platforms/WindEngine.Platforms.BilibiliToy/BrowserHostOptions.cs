using WindEngine.Graphics.Rendering;
namespace WindEngine.Platforms.BilibiliToy
{
    public sealed record BrowserHostOptions
    {
        public int Width { get; init; } = 800;
        public int Height { get; init; } = 600;
        public int LogicalWidth { get; init; } = 800;
        public int LogicalHeight { get; init; } = 600;
        public GraphicsBackend GraphicsBackend { get; init; } = GraphicsBackend.Auto;
        public bool EnableAudio { get; init; } = true;
        public bool EnableGravity { get; init; }
        public Func<string>? SystemLanguageProvider { get; init; }
    }
}
