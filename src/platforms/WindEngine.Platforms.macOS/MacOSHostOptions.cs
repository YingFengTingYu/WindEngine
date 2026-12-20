using WindEngine.Graphics.Rendering;
namespace WindEngine.Platforms.macOS
{
    public sealed record MacOSHostOptions
    {
        public string Title { get; init; } = "WindEngine";
        public int Width { get; init; } = 960;
        public int Height { get; init; } = 540;
        public GraphicsBackend Backend { get; init; } = GraphicsBackend.Auto;
        public bool EnableAudio { get; init; } = true;
        public int MaxFramesPerSecond { get; init; } = 60;

        /// <summary>Start in fullscreen instead of the default windowed mode.</summary>
        public bool StartFullScreen { get; init; }

        /// <summary>Use an AppKit fullscreen Space instead of the default borderless mode.</summary>
        public bool UseNativeFullScreen { get; init; }
    }
}
