using WindEngine.Platforms.OpenHarmony.Input;
using WindEngine.Input;
using WindEngine.App;
using WindEngine.App.Storage;
using WindEngine.Audio.Devices;
using WindEngine.Audio.Decoding;
using WindEngine.Platforms.OpenHarmony.Audio;
using WindEngine.Graphics.Rendering;

namespace WindEngine.Platforms.OpenHarmony
{
    public sealed unsafe class OpenHarmonyHost : IGraphicsDriverHost, IGraphicsBudgetSource, IDisposable
    {
        GraphicsBudgetEstimate IGraphicsBudgetSource.EstimateBudget(long trackedBytes)
            => GraphicsBudgetEstimate.FromSystemMemory(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes);

        private readonly OpenHarmonyInputSource input = new();
        private readonly IOpenHarmonyGraphicsBackend backend;
        private readonly OpenHarmonyAudioEngine audio;
        private readonly Action<CursorRequest> setCursor;
        private readonly Action<bool> setFullScreen;
        private readonly Action<bool> setTextInput;
        private readonly AppLoop loop;
        private double previousTime;
        private bool disposed;
        public Application Application { get; private set; }
        public OpenHarmonyHostOptions Options { get; }
        internal OpenHarmonyTextInputHandler TextInputHandler { get; }
        public int NativeWindowId => Options.WindowId;
        public nint WindowHandle { get; private set; }
        public int BackBufferWidth { get; private set; }
        public int BackBufferHeight { get; private set; }
        public int DisplayWidth => BackBufferWidth;
        public int DisplayHeight => BackBufferHeight;
        public bool CanToggleFullScreen => true;
        private bool synchronousFullScreen;
        public bool IsFullScreen => Options.ReadLayoutFullScreen?.Invoke() ?? synchronousFullScreen;
        public bool IsRenderThread => this.loop.CheckAccess();

        public OpenHarmonyHost(nint window, int width, int height, Func<AppHostServices, Application> createApp, OpenHarmonyHostOptions options, Action<CursorRequest> setCursor, Action<bool> setFullScreen, Action<bool> setTextInput, OpenHarmonyGraphicsDrivers? drivers = null, IRegistry? registry = null, MusicDecoderRegistry? musicDecoders = null, AppLoop? loop = null)
        {
            ArgumentNullException.ThrowIfNull(createApp);
            Options = options ?? throw new ArgumentNullException(nameof(options));
            if (window == 0 || width < 1 || height < 1 || options.LogicalWidth < 1 || options.LogicalHeight < 1 || string.IsNullOrWhiteSpace(options.StorageDirectory))
            {
                throw new ArgumentException("A native window, valid dimensions and a game-specific storage directory are required.");
            }

            this.setCursor = setCursor ?? throw new ArgumentNullException(nameof(setCursor));
            this.setFullScreen = setFullScreen ?? throw new ArgumentNullException(nameof(setFullScreen));
            this.setTextInput = setTextInput ?? throw new ArgumentNullException(nameof(setTextInput));
            this.loop = loop ?? new AppLoop();
            this.loop.VerifyAccess();
            WindowHandle = window;
            BackBufferWidth = width;
            BackBufferHeight = height;
            synchronousFullScreen = options.FullScreen;
            var storage = GameStorage.FromRoots(options.StorageDirectory, options.CacheRoot ?? options.StorageDirectory, options.StorageDirectory);
            var user = (DirectoryUserData)storage.UserData;
            user.ImportLegacySettings(options.StorageDirectory);
            registry ??= new UserDataRegistry(user);
            GraphicsBackend requested = options.GraphicsBackend;
            if (requested == GraphicsBackend.Auto && Enum.TryParse(registry.GetString("graphics.backend"), true, out GraphicsBackend saved))
            {
                requested = saved;
            }

            try
            {
                this.backend = (drivers ?? OpenHarmonyGraphicsDrivers.CreateDefault()).Create(this, window, requested);
                if (options.EnableAudio)
                {
                    this.audio = new();
                }

                TextInputHandler = new(this);
                var resourceDirectory = options.ResourceDirectory;
                Application = AppHostServices.Create(createApp, new(this.backend.GraphicsDriver, this.input, registry, this.setCursor)
                {
                    TextInput = TextInputHandler,
                    Audio = this.audio,
                    MusicDecoders = musicDecoders,
                    Loop = this.loop,
                    OpenMicrophoneAsync = options.OpenMicrophoneAsync ?? (static () => Task.FromResult<IMicrophoneCapture>(new HarmonyMicrophone())),
                    SystemLanguageProvider = options.SystemLanguageProvider,
                    Speech = options.Speech,
                    Storage = storage,
                    Interaction = options.Interaction,
                    Notifications = options.Notifications ?? new(),
                    ResourceFilesWorkerSafe = true,
                    OpenResourceFile = path => File.OpenRead(Path.Combine(resourceDirectory, path))
                });
                Resize(width, height);
                Application.Initialize();
            }
            catch (Exception error)
            {
                throw DisposalBatch.Preserve(error, Dispose);
            }
        }

        public void Frame(double seconds)
        {
            if (this.disposed)
            {
                return;
            }

            AssertRenderThread();
            PumpLoop();

            if (!this.backend.HasSurface || Application.ExitRequested || (!Application.IsActive && !Application.RunWhenInactive))
            {
                return;
            }

            this.backend.MakeCurrent();
            double elapsed = this.previousTime > 0 ? Math.Max(0, seconds - this.previousTime) : 1.0 / 60;
            this.previousTime = seconds;
            if (!Application.Tick(TimeSpan.FromSeconds(elapsed))) return;
            this.backend.Flush();
            this.backend.SwapBuffers();
        }

        private (int Width, int Height, UI.Geometry.UiThickness Insets) windowSafeArea;

        internal void SetSafeAreaInsets(int width, int height, UI.Geometry.UiThickness insets)
        {
            AssertRenderThread();
            windowSafeArea = (width, height, insets);
            Application.SetSafeAreaInsets(GetSurfaceSafeArea(BackBufferWidth, BackBufferHeight));
        }

        private UI.Geometry.UiThickness GetSurfaceSafeArea(int width, int height)
        {
            // ArkUI may already inset the surface when it doesn't span the window.
            bool spansWidth = width == windowSafeArea.Width;
            bool spansHeight = height == windowSafeArea.Height;
            var insets = windowSafeArea.Insets;
            return new(spansWidth ? insets.Left : 0, spansHeight ? insets.Top : 0,
                spansWidth ? insets.Right : 0, spansHeight ? insets.Bottom : 0);
        }

        public void Resize(int width, int height)
        {
            if (width < 1 || height < 1)
            {
                return;
            }

            AssertRenderThread();
            BackBufferWidth = width;
            BackBufferHeight = height;
            this.input.SetTouchDisplaySize(width, height);
            this.backend.OnDrawableSizeChanged();
            Application.Resize(width, height, Options.LogicalWidth, Options.LogicalHeight, GetSurfaceSafeArea(width, height));
            Application.Cursor.Refresh();
        }

        public void AttachWindow(nint window, int width, int height)
        {
            AssertRenderThread();
            WindowHandle = window;
            this.backend.AttachWindowSurface(window);
            Resize(width, height);
            SetActive(true);
        }

        public void DetachWindow()
        {
            AssertRenderThread();
            SetActive(false);
            this.backend.DestroySurface();
            WindowHandle = 0;
        }

        public void SetActive(bool active)
        {
            if (this.disposed)
            {
                return;
            }

            AssertRenderThread();
            this.previousTime = 0;
            this.input.CancelInput();
            Application.SetActive(active);
            if (active)
            {
                this.audio?.ResumeRenderer();
            }
            else
            {
                TextInputHandler.StopTextInput();
                this.audio?.SuspendRenderer();
                Application.Registry.Flush();
            }
        }

        internal void DispatchTouch(OH_NativeXComponent_TouchEvent value, ReadOnlySpan<OH_NativeXComponent_TouchPointToolType> tools) => this.input.OnTouchEvent(value, tools);
        internal void DispatchMouse(OH_NativeXComponent_MouseEvent value) => this.input.OnMouseEvent(value);
        internal void DispatchHover(bool hover) => this.input.OnHoverEvent(hover);
        public void DispatchKeyboardInput(int key, bool pressed)
        {
            if (!this.disposed && (!pressed || !TextInputHandler.IsComposing))
            {
                this.input.OnKeyEvent(key, pressed);
            }
        }

        public void DispatchMouseWheel(double delta, double horizontal = 0) => this.input.OnMouseWheel(delta, horizontal);
        internal void UpdateGravity(System.Numerics.Vector3 sample, double seconds, int turns, bool fused) =>
            input.UpdateGravity(sample, seconds, turns, fused);
        public void ClearInput() => this.input.CancelInput();
        internal bool SetTextInputEnabled(bool enabled)
        {
            this.setTextInput(enabled);
            return true;
        }

        public void SetFullScreen(bool fullScreen)
        {
            this.setFullScreen(fullScreen);
            synchronousFullScreen = fullScreen;
        }

        public void ToggleFullScreen() => SetFullScreen(!IsFullScreen);
        public void SetPreferredWindowSize(int width, int height)
        {
        }

        public void PostToRenderThread(Action action) => this.loop.Post(action);

        internal void PumpLoop()
        {
            if (this.disposed)
            {
                return;
            }

            AssertRenderThread();
            if (this.backend.HasSurface)
            {
                this.backend.MakeCurrent();
            }
            this.loop.Pump();
        }

        private void AssertRenderThread()
        {
            if (!IsRenderThread)
            {
                throw new InvalidOperationException("OpenHarmony graphics must run on the surface thread.");
            }
        }

        public void InvokeOnRenderThread(Action action) => InvokeOnRenderThread(() =>
        {
            action();
            return true;
        });
        public T InvokeOnRenderThread<T>(Func<T> action) => this.loop.Invoke(action);

        public void Dispose()
        {
            if (this.disposed)
            {
                return;
            }

            AssertRenderThread();
            this.disposed = true;
            DisposalBatch cleanup = new();

            cleanup.Run(() => TextInputHandler?.Dispose());
            cleanup.Run(() => Application?.Dispose());
            cleanup.Dispose(this.loop);
            cleanup.Run(() => this.input.DisposeGamepad());
            cleanup.Run(() => this.audio?.Dispose());
            cleanup.Run(() => this.backend?.Dispose());
            cleanup.ThrowIfFailed("Platform host cleanup failed.");
        }
    }
}
