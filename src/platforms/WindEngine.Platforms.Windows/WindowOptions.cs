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

        /// <summary>Allow DRR hints on Windows 11. Set false on the first window to retain process-wide
        /// DXGI v-blank virtualization, e.g. when another application owns the swap chains.</summary>
        public bool AllowDynamicRefreshRate { get; init; } = true;

        /// <summary>Opt into flip discard for a dedicated D3D11 window on Windows 10 or later.
        /// Leave disabled for HWNDs shared with GDI. Falls back to discard on creation failure.</summary>
        public bool PreferDirect3D11FlipModel { get; init; }

        public IReadOnlyList<string> NotificationLaunchArguments { get; init; } = [];
        public bool EnableGravity { get; init; }
        public string? StartupDisplayName { get; init; }
        public bool StartFullScreen { get; init; }
        public WindowsWindowAppearance Appearance { get; init; } = new();
    }

    public sealed record WindowsDisplay(string DeviceName, int X, int Y, int Width, int Height, int RefreshRate, bool IsPrimary);
}
