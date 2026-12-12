using WindEngine.Audio.Devices;
using WindEngine.Audio.Decoding;
using WindEngine.Graphics.Rendering;
using WindEngine.Textures;

namespace WindEngine
{
    public sealed record AppHostServices(IGraphicsDriver Graphics, IInputSource Input, IRegistry Registry, Action<CursorRequest> SetCursor, ITextInputHandler TextInput, IAudioDevice Audio = null, MusicDecoderRegistry MusicDecoders = null, AppLoop Loop = null)
    {
        public SpeechPlatform Speech { get; init; } = SpeechPlatform.Unavailable;
        public Func<Task<IMicrophoneCapture>> OpenMicrophoneAsync { get; init; }
        public GameStorage Storage { get; init; }
        /// <summary>Optional installation selected by the host. The host keeps it alive until the app is disposed.</summary>
        public Assets.IAssetStorage InstalledAssets { get; init; }
        public SystemInteraction Interaction { get; init; }
        public SystemNotifications Notifications { get; init; }
        public IVideoBackend VideoBackend { get; init; }
        /// <summary>Reads the host's current preferred UI language tag on the application thread.</summary>
        public Func<string> SystemLanguageProvider { get; init; }

        // Receives a path relative to the application's packaged assets (using '/' separators).
        public Func<string, Stream> OpenResourceFile { get; init; }

        /// <summary>Each call may run concurrently and returns an independently positioned read-only stream.</summary>
        public bool ResourceFilesWorkerSafe { get; init; }

        /// <summary>Whether the host can run texture preparation on worker threads.</summary>
        public bool SupportsBackgroundTexturePreparation { get; init; } = true;

        internal TextureConversionCache TextureCache { get; init; }
    }
}
