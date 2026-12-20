#nullable enable annotations
using WindEngine.App;
using WindEngine.Graphics.Rendering;
namespace WindEngine.Platforms.Windows
{
    public sealed record WindowOptions(string Title, string StorageDirectory)
    {
        public int Width { get; init; } = 960;
        public int Height { get; init; } = 540;
        public GraphicsBackend Backend { get; init; } = GraphicsBackend.Auto;
        public bool EnableAudio { get; init; } = true;
        public FramePacingOptions? FramePacing { get; init; }

        public WindowOptions(string Title, string StorageDirectory, int Width = 960, int Height = 540,
            GraphicsBackend Backend = GraphicsBackend.Auto, bool EnableAudio = true, FramePacingOptions? FramePacing = null)
            : this(Title, StorageDirectory)
        {
            this.Width = Width;
            this.Height = Height;
            this.Backend = Backend;
            this.EnableAudio = EnableAudio;
            this.FramePacing = FramePacing;
        }

        public IReadOnlyList<string> NotificationLaunchArguments { get; init; } = [];
        public bool EnableGravity { get; init; }
        public string? StartupDisplayName { get; init; }
        public bool StartFullScreen { get; init; }
        public WindowsWindowAppearance Appearance { get; init; } = new();
    }

    public sealed record WindowsDisplay(string DeviceName, int X, int Y, int Width, int Height, int RefreshRate, bool IsPrimary);
}
