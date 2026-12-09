namespace WindEngine.Platforms.macOS
{
    public sealed record MacOSHostOptions(string Title = "WindEngine", int Width = 960, int Height = 540, GraphicsBackend Backend = GraphicsBackend.Auto, bool EnableAudio = true, int MaxFramesPerSecond = 60)
    {
        /// <summary>Start in fullscreen instead of the default windowed mode.</summary>
        public bool StartFullScreen { get; init; }

        /// <summary>Use the AppKit fullscreen Space instead of the default borderless fullscreen window.</summary>
        public bool UseNativeFullScreen { get; init; }
    }
}
