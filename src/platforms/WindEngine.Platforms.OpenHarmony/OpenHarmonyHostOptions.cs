using WindEngine.App.Services;
using WindEngine.Audio.Devices;
using WindEngine.Graphics.Rendering;
namespace WindEngine.Platforms.OpenHarmony
{
    public sealed record OpenHarmonyHostOptions(string StorageDirectory)
    {
        public SpeechPlatform Speech { get; init; } = SpeechPlatform.Unavailable;
        public Func<Task<IMicrophoneCapture>>? OpenMicrophoneAsync { get; init; }
        public SystemNotifications? Notifications { get; init; }
        public SystemInteraction? Interaction { get; init; }
        public Func<string>? SystemLanguageProvider { get; init; }
        public string? CacheRoot { get; init; }
        public string ResourceDirectory { get; init; } = AppContext.BaseDirectory;
        public int LogicalWidth { get; init; } = 1280;
        public int LogicalHeight { get; init; } = 720;
        public int WindowId { get; init; }
        public bool EnableAudio { get; init; } = true;
        internal Func<bool> ReadLayoutFullScreen { get; init; }
        /// <summary>Requests layout into the system bar areas at startup.</summary>
        public bool FullScreen { get; init; } = true;
        public GraphicsBackend GraphicsBackend { get; init; } = GraphicsBackend.Auto;
    }
}
