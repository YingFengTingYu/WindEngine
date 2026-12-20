#nullable enable annotations
using WindEngine.Video;
using WindEngine.Assets.Storage;
using WindEngine.Input;
using WindEngine.App.Storage;
using WindEngine.App.Services;
using WindEngine.Audio.Devices;
using WindEngine.Audio.Decoding;
using WindEngine.Graphics.Rendering;
using WindEngine.Textures;
using WindEngine.Textures.Cache;

namespace WindEngine.App
{
    /// <summary>The application takes ownership of the loop, notifications and render context.
    /// The host retains its native backend, audio device, input, registry and installed assets.</summary>
    public sealed record AppHostServices(
        IGraphicsDriver Graphics,
        IInputSource Input,
        IRegistry Registry,
        Action<CursorRequest> SetCursor)
    {
        /// <summary>Optional services can also be supplied through the initializer.</summary>
        public AppHostServices(IGraphicsDriver Graphics, IInputSource Input, IRegistry Registry, Action<CursorRequest> SetCursor,
            ITextInputHandler? TextInput = null, IAudioDevice? Audio = null, MusicDecoderRegistry? MusicDecoders = null,
            AppLoop? Loop = null) : this(Graphics, Input, Registry, SetCursor)
        {
            this.TextInput = TextInput;
            this.Audio = Audio;
            this.MusicDecoders = MusicDecoders;
            this.Loop = Loop;
        }

        public ITextInputHandler? TextInput { get; init; }
        public IAudioDevice? Audio { get; init; }
        public MusicDecoderRegistry? MusicDecoders { get; init; }
        public AppLoop? Loop { get; init; }

        /// <summary>Runs a game factory on a fresh loop. Reclaims services even when the derived constructor throws.</summary>
        public static Application Create(Func<AppHostServices, Application> factory, AppHostServices host)
        {
            BclCompat.ThrowIfNull(host);
            var loop = host.Loop ?? new AppLoop();
            loop.VerifyAvailable();
            try
            {
                BclCompat.ThrowIfNull(factory);
                var application = factory(host.Loop == null ? host with { Loop = loop } : host);
                if (application == null || application != loop.Application)
                    throw new InvalidOperationException("The factory must construct an application using the supplied loop.");
                return application;
            }
            catch (Exception error)
            {
                // A failed constructor cannot safely receive virtual lifecycle callbacks.
                throw DisposalBatch.Preserve(error, () =>
                {
                    DisposalBatch cleanup = new();
                    if (loop.Application != null) cleanup.Run(loop.Application.AbortConstruction);
                    cleanup.Dispose(host.Notifications);
                    cleanup.Dispose(loop);
                    cleanup.ThrowIfFailed();
                });
            }
        }

        public SpeechPlatform Speech { get; init; } = SpeechPlatform.Unavailable;
        public Func<Task<IMicrophoneCapture>>? OpenMicrophoneAsync { get; init; }
        public GameStorage? Storage { get; init; }
        /// <summary>Optional installation selected by the host. The host keeps it alive until the app is disposed.</summary>
        public IAssetStorage? InstalledAssets { get; init; }
        public SystemInteraction? Interaction { get; init; }
        public SystemNotifications? Notifications { get; init; }
        public IVideoBackend? VideoBackend { get; init; }
        /// <summary>Reads the host's current preferred UI language tag on the application thread.</summary>
        public Func<string>? SystemLanguageProvider { get; init; }

        // Receives a path relative to the application's packaged assets (using '/' separators).
        public Func<string, Stream>? OpenResourceFile { get; init; }

        /// <summary>Each call may run concurrently and returns an independently positioned read-only stream.</summary>
        public bool ResourceFilesWorkerSafe { get; init; }

        /// <summary>Whether the host can run resource preparation on worker threads.</summary>
        public bool SupportsBackgroundPreparation { get; init; } = true;

        internal TextureConversionCache TextureCache { get; init; }
    }
}
