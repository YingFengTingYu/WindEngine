#nullable enable annotations
using WindEngine.App;
using WindEngine.Graphics.Rendering;
namespace WindEngine.Hosts.SDL3
{
    public sealed record SdlWindowOptions(string Title, string StorageDirectory)
    {
        public int Width { get; init; } = 960;
        public int Height { get; init; } = 540;
        public GraphicsBackend Backend { get; init; } = GraphicsBackend.Auto;
        public bool EnableAudio { get; init; } = true;
        public FramePacingOptions? FramePacing { get; init; }

        public SdlWindowOptions(string Title, string StorageDirectory, int Width = 960, int Height = 540,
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
        public string? CacheRoot { get; init; }
        public bool DebugGpu { get; init; }
        public bool EnableGravity { get; init; }
        public static SdlWindowOptions ForGame(string title, string gameId)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(gameId);
            if (gameId is "." or ".." || gameId.IndexOfAny(['/', '\\', ':']) >= 0)
            {
                throw new ArgumentException("Invalid game ID.");
            }

            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (OperatingSystem.IsWindows())
            {
                return new(title, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), gameId));
            }
            if (OperatingSystem.IsMacOS())
            {
                return new(title, Path.Combine(home, "Library", "Application Support", gameId))
                { CacheRoot = Path.Combine(home, "Library", "Caches", gameId) };
            }
            string Root(string variable, string fallback) => Environment.GetEnvironmentVariable(variable) is { } path && Path.IsPathFullyQualified(path)
                ? path : Path.Combine(home, fallback);
            return new(title, Path.Combine(Root("XDG_DATA_HOME", ".local/share"), gameId))
            { CacheRoot = Path.Combine(Root("XDG_CACHE_HOME", ".cache"), gameId) };
        }
    }
}
