namespace WindEngine.Platforms.Windows
{
    public sealed record WindowOptions(string Title, string StorageDirectory, int Width = 960, int Height = 540, GraphicsBackend Backend = GraphicsBackend.Auto, bool EnableAudio = true, FramePacingOptions FramePacing = null)
    {
        public bool EnableGravity { get; init; }
    }
}
