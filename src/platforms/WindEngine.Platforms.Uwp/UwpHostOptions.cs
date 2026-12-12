using WindEngine.Graphics.Rendering;
namespace WindEngine.Platforms.Uwp
{
    public sealed record UwpHostOptions(string Title = "WindEngine", int Width = 960, int Height = 540, GraphicsBackend Backend = GraphicsBackend.Auto, bool EnableAudio = true)
    {
        public bool EnableGravity { get; init; }
    }
}
