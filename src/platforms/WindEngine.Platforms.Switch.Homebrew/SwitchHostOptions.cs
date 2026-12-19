using WindEngine.Graphics.Rendering;
namespace WindEngine.Platforms.Switch.Homebrew
{
    public enum SwitchSaveMode { Account, DevelopmentSd }

    public sealed record SwitchHostOptions(string StorageDirectory)
    {
        public SwitchSaveMode SaveMode { get; init; } = SwitchSaveMode.Account;
        public int DevelopmentSaveBytes { get; init; } = 2 * 1024 * 1024;
        public int LogicalWidth { get; init; } = 1280;
        public int LogicalHeight { get; init; } = 720;
        /// <summary>Size of the presentation buffers at startup. Use 1280×720 or 1920×1080.</summary>
        public int OutputWidth { get; init; } = 1280;
        public int OutputHeight { get; init; } = 720;
        public GraphicsBackend GraphicsBackend { get; init; } = GraphicsBackend.Auto;
        public bool EnableAudio { get; init; } = true;
        public bool EnableGravity { get; init; }
    }
}
