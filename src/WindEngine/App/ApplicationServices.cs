using WindEngine.Video;
using WindEngine.Resources.Loaders;
using WindEngine.Input;
using WindEngine.App.Services;
using WindEngine.App.Storage;
using WindEngine.Audio;
using WindEngine.Audio.Devices;
using WindEngine.Display;
using WindEngine.Fonts;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Rendering;
using WindEngine.Resources;
using WindEngine.UI.Core;
using WindEngine.Textures;

namespace WindEngine.App;

/// <summary>Builds and retires the per-application services in dependency order.</summary>
internal sealed class ApplicationServices
{
    internal RenderContext Render { get; }
    internal ResourceManager Resources { get; }
    internal Microphone Microphone { get; }
    internal GameStorage Storage { get; }
    internal SystemNotifications Notifications { get; }
    internal SystemInteraction Interaction { get; }
    internal Localization Localization { get; }
    internal FontCatalog Fonts { get; }
    internal IRegistry Registry { get; }
    internal CursorService Cursor { get; }
    internal UiManager UI { get; }
    internal AccessibilitySession Narration { get; }
    internal SpeechPlatform Speech { get; }
    internal InputDispatcher Input { get; }
    internal AudioService Audio { get; }
    internal VideoService Videos { get; }
    internal DrawingContext Graphics { get; }

    internal ApplicationServices(AppHostServices host, AppLoop loop)
    {
        Notifications = host.Notifications ?? new();
        try
        {
            Registry = host.Registry ?? throw new ArgumentNullException(nameof(host.Registry));
            Storage = host.Storage;
            Interaction = host.Interaction ?? SystemInteraction.Unavailable;
            Speech = host.Speech ?? SpeechPlatform.Unavailable;
            Narration = new(Speech.Open);
            Microphone = new() { Open = host.OpenMicrophoneAsync };
            Resources = new ResourceManager(host.OpenResourceFile, host.ResourceFilesWorkerSafe,
                host.InstalledAssets, host.SupportsBackgroundPreparation) { OwnerLoop = loop };
            Render = new RenderContext(host.Graphics);
            Videos = new VideoService(loop, host.Graphics, host.Audio, host.VideoBackend);
            Resources.Register(new BinaryResourceLoader());
            Resources.Register(new VideoClipLoader());
            Resources.Register(new LocalizationLoader());
            Resources.Register(new FontAssetLoader());
            Resources.Register(new FontStyleLoader());
            Resources.Register(new ImageResourceLoader(Render, Storage?.CacheDirectory, host.TextureCache));
            Resources.Register(new TiledImageLoader());
            Resources.Register(new RenderEffectResourceLoader());
            Resources.MountAssetCatalog("engine", "engine.catalog");
            Localization = new Localization(Resources);
            Fonts = new FontCatalog(Render, Resources, Localization);
            Cursor = new CursorService(Resources, host.SetCursor);
            var viewport = Viewport.Create(Render.ScreenWidth, Render.ScreenHeight, Render.ScreenWidth, Render.ScreenHeight);
            UI = new UiManager(new UiServices(viewport, Registry, Localization, Cursor, Fonts) { TextInput = host.TextInput });
            Input = new InputDispatcher(host.Input, UI, loop);
            if (host.Audio != null)
            {
                Audio = new AudioService(host.Audio, host.MusicDecoders);
                Resources.Register(new SoundResourceLoader(Audio));
                Resources.Register(new MusicResourceLoader(Audio));
            }

            Graphics = Render.CreateGraphics();
        }
        catch (Exception error)
        {
            throw DisposalBatch.Preserve(error, () =>
            {
                DisposalBatch cleanup = new();
                Release(cleanup);
                cleanup.ThrowIfFailed();
            });
        }
    }

    internal void Release(DisposalBatch cleanup)
    {
        if (Videos != null) cleanup.Run(Videos.Shutdown);
        cleanup.Dispose(Notifications);
        cleanup.Dispose(Narration);
        cleanup.Dispose(Input);
        cleanup.Dispose(UI);
        cleanup.Dispose(Cursor);
        cleanup.Dispose(Localization);
        cleanup.Dispose(Fonts);
        Audio?.ReleasePlayers(cleanup);
        if (Resources != null) cleanup.Run(Resources.Shutdown);
        cleanup.Dispose(Microphone);
        cleanup.Dispose(Audio);
        cleanup.Run(() => Graphics?.PrepareForReuse());
        cleanup.Run(() => Registry?.Flush());
        cleanup.Dispose(Render);
    }
}
