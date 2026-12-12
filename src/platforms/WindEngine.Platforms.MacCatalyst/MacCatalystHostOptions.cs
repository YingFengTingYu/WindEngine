using WindEngine.Graphics.Rendering;
namespace WindEngine.Platforms.MacCatalyst
{
    public sealed record MacCatalystHostOptions(int Width = 960, int Height = 540, GraphicsBackend Backend = GraphicsBackend.Auto, bool EnableAudio = true, int MaxFramesPerSecond = 0)
    {
        public bool EnableGravity { get; init; }
    }
}
