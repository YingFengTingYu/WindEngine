using WindEngine.Graphics.Rendering;
namespace WindEngine.Platforms.Android
{
    public sealed record AndroidHostOptions(int Width = 960, int Height = 540, GraphicsBackend Backend = GraphicsBackend.Auto, bool EnableAudio = true)
    {
        public bool EnableGravity { get; init; }
    }
}
