using WindEngine.Audio;
using WindEngine.Audio.Devices;
using WindEngine.Audio.Decoding;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Rendering;
using WindEngine.Fonts;
using WindEngine.Resources;
using WindEngine.Textures;
using WindEngine.UI.Core;
using WindEngine.UI.Geometry;

namespace WindEngine
{
    public abstract class App : IDisposable
    {
        private readonly DrawingContext graphics;
        private readonly Action<TimeSpan> fixedStep;
        private readonly Func<string> systemLanguageProvider;
        private UiThickness safeAreaInsets;
        private bool initialized;
        private bool disposed;
        public static App Current => (SynchronizationContext.Current as AppSynchronizationContext)?.Loop.Application;
        public AppLoop Loop { get; }
        public RenderContext Render { get; }
        public ResourceManager Resources { get; }
        public Microphone Microphone { get; } = new();
        public GameStorage Storage { get; }
        public SystemNotifications Notifications { get; } = new();
        public SystemInteraction Interaction { get; } = SystemInteraction.Unavailable;
        public Localization Localization { get; }
        public FontCatalog Fonts { get; }
        public IRegistry Registry { get; }
        public CursorService Cursor { get; }
        public UiManager UI { get; }
        /// <summary>The unobscured part of the current window in logical game coordinates.</summary>
        public UiRect SafeAreaBounds => UI.Services.SafeAreaBounds;
        public AccessibilitySession Narration { get; }
        public SpeechPlatform Speech { get; }
        private UiNode narratedFocus;
        private int narratedRevision;
        public InputDispatcher Input { get; }
        public FrameScheduler Frames => Loop.Frames;
        public AudioService Audio { get; }
        public VideoService Videos { get; }
        public bool IsActive { get; private set; } = true;
        public bool RunWhenInactive { get; set; }
        public bool ExitRequested { get; private set; }

        /// <summary>Gets the current host UI language on the application thread, or "und" if the host has no language information.</summary>
        public string GetSystemLanguage()
        {
            Loop.VerifyAccess();
            string language = systemLanguageProvider?.Invoke()?.Trim();
            return string.IsNullOrEmpty(language) ? "und" : language.Replace('_', '-');
        }

        /// <summary>Selects a project language from the host UI preference using the project's registered tables and fallback policy.</summary>
        public bool SetLocalizationFromSystem(IReadOnlyDictionary<string, ResourceId[]> tablesByCulture,
            LocalizationFallback fallback = null, System.Globalization.NumberFormatInfo numberFormat = null) =>
            Localization.SetPreferredCulture([GetSystemLanguage()], tablesByCulture, fallback, numberFormat);

        protected App(AppHostServices host, int updatesPerSecond = 60, FrameScheduleOptions frameSchedule = null) : this(host.Graphics, host.Input, host.Registry, host.SetCursor, host.TextInput, updatesPerSecond, host.Audio, host.MusicDecoders, frameSchedule, host.Loop, host.OpenResourceFile, host.Storage, host.ResourceFilesWorkerSafe, host.Speech, host.InstalledAssets, host.SupportsBackgroundTexturePreparation, host.TextureCache)
        {
            Microphone.Open = host.OpenMicrophoneAsync;
            Videos.Backend = host.VideoBackend;
            Notifications = host.Notifications ?? Notifications;
            Interaction = host.Interaction ?? SystemInteraction.Unavailable;
            systemLanguageProvider = host.SystemLanguageProvider;
        }

        protected App(IGraphicsDriver graphicsDriver, IInputSource input, IRegistry registry, Action<CursorRequest> cursor, ITextInputHandler textInput = null, int updatesPerSecond = 60, IAudioDevice audio = null, MusicDecoderRegistry musicDecoders = null, FrameScheduleOptions frameSchedule = null, AppLoop loop = null) : this(graphicsDriver, input, registry, cursor, textInput, updatesPerSecond, audio, musicDecoders, frameSchedule, loop, null, null, false, SpeechPlatform.Unavailable)
        {
        }

        private App(IGraphicsDriver graphicsDriver, IInputSource input, IRegistry registry, Action<CursorRequest> cursor, ITextInputHandler textInput, int updatesPerSecond, IAudioDevice audio, MusicDecoderRegistry musicDecoders, FrameScheduleOptions frameSchedule, AppLoop loop, Func<string, Stream> openResourceFile, GameStorage storage, bool workerSafe, SpeechPlatform speech, Assets.IAssetStorage installedAssets = null, bool supportsBackgroundTexturePreparation = true, TextureConversionCache textureCache = null)
        {
            fixedStep = UpdateStep;
            Storage = storage;
            Speech = speech ?? SpeechPlatform.Unavailable;
            Narration = new(Speech.Open);
            Resources = new ResourceManager(openResourceFile, workerSafe, installedAssets, supportsBackgroundTexturePreparation);
            Registry = registry ?? throw new ArgumentNullException(nameof(registry));
            Loop = loop ?? new AppLoop();
            Loop.VerifyAccess();
            ObjectDisposedException.ThrowIf(Loop.IsDisposed, Loop);
            if (Loop.Application != null)
            {
                throw new InvalidOperationException("An AppLoop cannot be shared by multiple applications.");
            }
            try
            {
                Render = new RenderContext(graphicsDriver);
                Videos = new VideoService(Loop, graphicsDriver, audio, null);
                Loop.Attach(this, frameSchedule ?? new FrameScheduleOptions { UpdatesPerSecond = updatesPerSecond });
                Resources.Register(new BinaryResourceLoader());
                Resources.Register(new VideoClipLoader());
                Resources.Register(new LocalizationLoader());
                Resources.Register(new FontAssetLoader());
                Resources.Register(new FontStyleLoader());
                Resources.Register(new ImageResourceLoader(Render, storage?.CacheDirectory, textureCache));
                Resources.Register(new TiledImageLoader());
                Resources.Register(new RenderEffectResourceLoader());
                Resources.MountAssetCatalog("engine", "engine.catalog");
                Localization = new Localization(Resources);
                Fonts = new FontCatalog(Render, Resources, Localization);
                Render.DictionaryBreaks = Fonts.DictionaryBreaks;
                Cursor = new CursorService(Resources, cursor);
                UI = new UiManager(new UiServices(Render, Registry, Localization, Cursor) { TextInput = textInput });
                Input = new InputDispatcher(input, UI, Loop);
                if (audio != null)
                {
                    Audio = new AudioService(audio, musicDecoders);
                    Resources.Register(new SoundResourceLoader(Audio));
                    Resources.Register(new MusicResourceLoader(Audio));
                }

                this.graphics = Render.CreateGraphics();
            }
            catch (Exception error)
            {
                throw DisposalBatch.Preserve(error, () => DisposeCore(false));
            }
        }

        public void Initialize()
        {
            using AppLoop.Scope scope = Loop.Enter();
            ObjectDisposedException.ThrowIf(this.disposed, this);
            if (this.initialized)
            {
                throw new InvalidOperationException("App already initialized.");
            }

            try
            {
                // A project can override this default with its own catalog or
                // a saved preference. Widgets never choose a host locale on their own.
                if (string.IsNullOrEmpty(Localization.Culture))
                {
                    string deviceLanguage = GetSystemLanguage();
                    if (LocalizationFallback.Normalize(deviceLanguage) is string tag && tag != "und")
                        Localization.SetCulture(deviceLanguage);
                }
                OnInitialize();
                this.initialized = true;
            }
            catch (Exception error)
            {
                throw DisposalBatch.Preserve(error, Dispose);
            }
        }

        // Hosts call this after pumping OS events; no OS loop, window or global services are created here.
        public void Tick(TimeSpan elapsed)
        {
            ObjectDisposedException.ThrowIf(this.disposed, this);
            if (!this.initialized)
            {
                throw new InvalidOperationException("Initialize the application before ticking.");
            }

            Loop.Tick(elapsed);
        }

        internal void TickCore(TimeSpan elapsed)
        {
            if (ExitRequested || (!IsActive && !RunWhenInactive))
            {
                return;
            }

            Input.Poll(elapsed);
            Frames.Advance(elapsed, fixedStep);
            Videos.Advance(elapsed);
            Audio?.Update();
            this.graphics.Reset();
            try
            {
                Render.GraphicsDriver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
                try
                {
                    Render.BeginAppFrame();
                    OnDraw(this.graphics, Frames.Interpolation);
                    UI.Draw(this.graphics);
                }
                finally { Render.GraphicsDriver.EndFrame(); }
                Render.CompositeAppFrame();
            }
            finally
            {
                Render.EndAppFrame();
                Fonts.TrimAtlasCache();
            }
        }

        private void UpdateStep(TimeSpan step)
        {
            OnUpdate(step);
            UI.Update();
            NarrateFocus();
        }

        private void NarrateFocus()
        {
            if (!Narration.Enabled)
            {
                narratedFocus = null;
                return;
            }

            var (scope, focus) = UI.GetAccessibilityFocus();
            var node = focus ?? scope;
            if (node == narratedFocus && (node == null || !node.AccessibilityLiveUpdates || node.AccessibilityRevision == narratedRevision)) return;
            narratedFocus = node;
            if (node == null)
            {
                Narration.ClearContext();
                return;
            }
            narratedRevision = node.AccessibilityRevision;
            var info = node.GetAccessibilityInfo();
            string text = info.Name;
            if (!info.Password) text = Append(text, info.Value);
            if (info.Checked is bool selected)
            {
                bool chinese = Narration.Settings.Language?.StartsWith("zh", StringComparison.OrdinalIgnoreCase) == true;
                text = Append(text, chinese ? (selected ? "已选中" : "未选中") : (selected ? "Checked" : "Unchecked"));
            }
            text = Append(text, info.Description);
            if (!string.IsNullOrWhiteSpace(text)) Narration.Speak(text, force: true);
            else Narration.ClearContext();

            static string Append(string first, string next) => string.IsNullOrWhiteSpace(next) ? first :
                string.IsNullOrWhiteSpace(first) ? next : string.Concat(first, " ", next);
        }

        public void SetActive(bool active)
        {
            using AppLoop.Scope scope = Loop.Enter();
            if (IsActive == active)
            {
                return;
            }

            IsActive = active;
            Frames.Reset();
            Input.Reset();
            Videos.SetActive(active);
            Audio?.SetActive(active);
            Microphone.SetActive(active);
            Narration.Suspend(!active);
            narratedFocus = null;
            OnActiveChanged(active);
        }

        public void Resize(int drawableWidth, int drawableHeight, int logicalWidth, int logicalHeight)
            => Resize(drawableWidth, drawableHeight, logicalWidth, logicalHeight, safeAreaInsets);

        /// <summary>Updates the drawable size and the window's edge insets, measured in drawable pixels.</summary>
        public void Resize(int drawableWidth, int drawableHeight, int logicalWidth, int logicalHeight, UiThickness insets)
        {
            using AppLoop.Scope scope = Loop.Enter();
            ScreenScales scales = Render.ScreenScales;
            bool usedExplicitMode = scales.UsesExplicitMode;
            ScreenScaleOptions options = ChooseScreenScale(Math.Max(1, drawableWidth), Math.Max(1, drawableHeight));
            if (options == null) scales.Init(drawableWidth, drawableHeight, logicalWidth, logicalHeight);
            else scales.Init(drawableWidth, drawableHeight, logicalWidth, logicalHeight, options);
            safeAreaInsets = insets;
            UI.UpdateSafeArea(UiViewport.CalculateSafeArea(scales, insets));
            if (usedExplicitMode || scales.UsesExplicitMode) UI.RefreshScreenViewports();
            OnResize();
        }

        /// <summary>Chooses the app's screen mapping on resize. A null result uses the original host-based scaling.</summary>
        protected virtual ScreenScaleOptions ChooseScreenScale(int drawableWidth, int drawableHeight) => null;

        /// <summary>Updates the window's edge insets, measured in drawable pixels.</summary>
        public void SetSafeAreaInsets(UiThickness insets)
        {
            using AppLoop.Scope scope = Loop.Enter();
            if (safeAreaInsets == insets) return;
            safeAreaInsets = insets;
            if (UI.UpdateSafeArea(UiViewport.CalculateSafeArea(Render.ScreenScales, safeAreaInsets)))
                OnSafeAreaChanged();
        }

        public void RequestExit()
        {
            Loop.VerifyAccess();
            ExitRequested = true;
        }
        protected virtual void OnInitialize()
        {
        }

        protected virtual void OnUpdate(TimeSpan elapsed)
        {
        }

        protected abstract void OnDraw(DrawingContext graphics, double interpolation);
        protected virtual void OnActiveChanged(bool active)
        {
        }

        protected virtual void OnResize()
        {
        }

        /// <summary>Called when the safe area changes without a drawable resize.</summary>
        protected virtual void OnSafeAreaChanged()
        {
        }

        protected virtual void OnDispose()
        {
        }

        public void Dispose()
        {
            DisposeCore(true);
        }

        private void DisposeCore(bool notifyApplication)
        {
            if (this.disposed)
            {
                return;
            }

            if (!Resources.IsDisposed)
            {
                Resources.CheckThread();
            }

            using AppLoop.Scope scope = Loop.Enter();
            this.disposed = true;
            DisposalBatch cleanup = new();
            cleanup.Run(Loop.Stop);
            if (notifyApplication)
            {
                cleanup.Run(OnDispose);
            }

            if (Videos != null) cleanup.Run(Videos.Shutdown);
            cleanup.Dispose(Notifications);
            cleanup.Dispose(Narration);
            cleanup.Dispose(Input);
            cleanup.Dispose(UI);
            cleanup.Dispose(Cursor);
            cleanup.Dispose(Localization);
            cleanup.Dispose(Fonts);
            cleanup.Run(Resources.Shutdown);
            cleanup.Dispose(Microphone);
            cleanup.Dispose(Audio);
            cleanup.Run(() => this.graphics?.PrepareForReuse());
            cleanup.Run(() => Registry.Flush());
            cleanup.Dispose(Render);
            cleanup.Dispose(Loop);
            cleanup.ThrowIfFailed("Application cleanup failed.");
        }
    }
}
