namespace WindEngine.Platforms.macOS
{
    public sealed record MacOSHostOptions(string Title = "WindEngine", int Width = 960, int Height = 540, GraphicsBackend Backend = GraphicsBackend.Auto, bool EnableAudio = true, int MaxFramesPerSecond = 60);
}
