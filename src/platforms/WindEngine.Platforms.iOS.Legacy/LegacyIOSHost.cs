using WindEngine.Platforms.iOS.Legacy.Input;
using WindEngine.Platforms.iOS.Legacy.Platform;
using WindEngine.App;
using WindEngine.App.Storage;
using WindEngine.Audio.Decoding;
using WindEngine.Platforms.iOS.Legacy.Audio;
using WindEngine.Graphics.Rendering;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace WindEngine.Platforms.iOS.Legacy
{
    public sealed unsafe class LegacyIOSHost : IGraphicsDriverHost, IGraphicsBudgetSource, IDisposable
    {
        GraphicsBudgetEstimate IGraphicsBudgetSource.EstimateBudget(long trackedBytes)
            => GraphicsBudgetEstimate.FromSystemMemory((long)NSProcessInfo.PhysicalMemory(NSProcessInfo.ProcessInfo()));

        private readonly Func<AppHostServices, Application> createApp;
        private readonly LegacyIOSGraphicsDrivers drivers;
        private readonly GameStorage storage;
        private readonly HttpClient contentHttpClient;
        private readonly IRegistry registry;
        private readonly MusicDecoderRegistry? musicDecoders;
        private readonly LegacyInputSource input = new();
        private readonly LegacyTextInput textInput;
        private readonly AppLoop loop = new();
        private LegacyIOSGraphicsBackend? backend;
        private LegacyAudioDevice? audio;
        private LegacyAccessibility? accessibility;
        private double previousTime;
        private bool disposed;
        private volatile bool failed;
        private bool started;
        public Application? Application { get; private set; }
        public LegacyIOSHostOptions Options { get; }
        public Exception? Failure { get; private set; }
        public nint WindowHandle => 0;
        public int BackBufferWidth { get; private set; } = 1024;
        public int BackBufferHeight { get; private set; } = 768;
        public int DisplayWidth => BackBufferWidth;
        public int DisplayHeight => BackBufferHeight;
        public bool IsFullScreen => true;
        public bool IsRenderThread => this.loop.CheckAccess();

        public LegacyIOSHost(Func<AppHostServices, Application> createApp, LegacyIOSHostOptions? options = null, LegacyIOSGraphicsDrivers? drivers = null, IRegistry? registry = null, MusicDecoderRegistry? musicDecoders = null)
        {
            this.createApp = createApp ?? throw new ArgumentNullException(nameof(createApp));
            Options = options ?? new();
            if (Options.LogicalWidth < 1 || Options.LogicalHeight < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(options));
            }

            using var pool = new AutoreleasePool();
            this.drivers = drivers ?? LegacyIOSGraphicsDrivers.CreateDefault();
            string home = ObjC.Text(ManagedHost.NSHomeDirectory()) ?? throw new IOException("Application container unavailable.");
            string data = Path.Combine(home, "Library", "Application Support");
            storage = GameStorage.FromRoots(data, Path.Combine(home, "Library", "Caches"), data);
            var content = storage.ContentDirectory ?? throw new IOException("Missing iOS content directory.");
            Directory.CreateDirectory(content);
            if (ManagedHost.ExcludeBackup(content) == 0) throw new IOException("Unable to exclude downloaded content from backup.");
            this.registry = registry ?? new AppleRegistry();
            this.musicDecoders = musicDecoders;
            this.textInput = new(this);
            this.loop.SetWakeCallback(ManagedHost.WakeMain);
            this.contentHttpClient = LegacyIOSHttp.CreateClient();
            storage.ContentHttpClient = this.contentHttpClient;
        }

        public int Run()
        {
            ObjectDisposedException.ThrowIf(this.disposed, this);
            if (started)
            {
                throw new InvalidOperationException("The host is already running.");
            }

            if (!IsRenderThread || NSThread.IsMainThread() == 0)
            {
                throw new InvalidOperationException("UIKit must start on the main thread.");
            }

            started = true;
            try
            {
                int result = ManagedHost.Run(this);
                return this.failed ? 1 : result;
            }
            finally { Dispose(); }
        }

        internal void Pump()
        {
            try
            {
                if (!this.disposed && !this.failed)
                {
                    this.loop.Pump();
                }
            }
            catch (Exception error)
            {
                this.Fail(error);
            }
        }

        internal void Ready(int width, int height)
        {
            try
            {
                this.Initialize(width, height);
            }
            catch (Exception error)
            {
                this.Fail(error);
            }
        }

        private void Initialize(int width, int height)
        {
            BackBufferWidth = width;
            BackBufferHeight = height;
            try
            {
                this.backend = this.drivers.Create(this, Options.GraphicsBackend);
                if (Options.EnableAudio)
                {
                    this.audio = new();
                }
                if (Options.EnableGravity && ManagedHost.IsApplicationActive() != 0)
                    this.input.SetGravityActive(true);

                var resourceDirectory = ManagedHost.Bundle;
                Application = AppHostServices.Create(createApp, new(backend.Driver, input, registry, _ => { })
                {
                    TextInput = textInput,
                    Audio = audio,
                    MusicDecoders = musicDecoders,
                    Loop = loop,
                    Presentation = PresentationHost.System("The legacy iOS display link controls delivery."),
                    OpenMicrophoneAsync = LegacyMicrophone.OpenAsync,
                    SystemLanguageProvider = static () => ObjC.Text(NSArray.FirstObject(NSLocale.PreferredLanguages())) ?? "en",
                    Speech = new(static () => LegacyAccessibilitySpeech.IsSupported, static _ => LegacyAccessibilitySpeech.GetVoicesAsync(), LegacyAccessibilitySpeech.CreateOutput),
                    Storage = storage,
                    Notifications = LegacyNotifications.Create(),
                    Interaction = new LegacyInteraction(loop, storage.CacheDirectory ?? throw new IOException("Missing iOS cache directory."), () => Application!).Create(),
                    ResourceFilesWorkerSafe = true,
                    OpenResourceFile = path => File.OpenRead(Path.Combine(resourceDirectory, path))
                });
                Application.Resize(width, height, Options.LogicalWidth, Options.LogicalHeight);
                Application.Initialize();
                accessibility = new(Application);
                if (this.audio != null)
                {
                    int result = ManagedHost.StartAudio();
                    if (result != 0)
                    {
                        throw new InvalidOperationException($"AudioQueue startup failed: {result}.");
                    }
                }
            }
            catch (Exception error)
            {
                throw DisposalBatch.Preserve(error, Dispose);
            }
        }

        internal void Frame(double timestamp, int width, int height, uint framebuffer)
        {
            try
            {
                this.Draw(timestamp, width, height, framebuffer);
            }
            catch (Exception error)
            {
                this.Fail(error);
            }
        }

        private void Draw(double timestamp, int width, int height, uint framebuffer)
        {
            this.loop.Pump();

            if (this.failed || this.disposed || Application == null || this.backend == null)
            {
                return;
            }

            if (width != BackBufferWidth || height != BackBufferHeight)
            {
                BackBufferWidth = width;
                BackBufferHeight = height;
                Application.Resize(width, height, Options.LogicalWidth, Options.LogicalHeight);
            }

            this.backend.PrepareFrame(width, height, framebuffer);
            double elapsed = this.previousTime > 0 ? Math.Max(0, timestamp - this.previousTime) : 1.0 / 60;
            this.previousTime = timestamp;
            if (ManagedHost.TakeNotification() is { } payload)
                Application.Notifications.ReceiveActivation(payload);
            bool drew = Application.TickAfterPump(TimeSpan.FromSeconds(elapsed));
            if (Application.IsDisposed) { Dispose(); return; }
            accessibility?.Update(width, height, Application.IsActive);
            if (drew)
            {
                long start = System.Diagnostics.Stopwatch.GetTimestamp();
                this.backend.Present();
                Application.Presentation.Submitted(start);
            }
            if (Application.ExitRequested)
            {
                Dispose();
            }
        }

        internal void Active(int active)
        {
            try
            {
                this.input.CancelAll();
                if (this.Options.EnableGravity) this.input.SetGravityActive(active != 0);
                this.previousTime = 0;
                this.Application?.SetActive(active != 0);
                ManagedHost.SetAudioActive(active);
                if (active == 0)
                {
                    this.registry.Flush();
                }
            }
            catch (Exception error)
            {
                this.Fail(error);
            }
        }

        internal void Touch(int phase, nuint id, float x, float y)
        {
            try
            {
                this.input.Handle(phase, id, x, y);
            }
            catch (Exception error)
            {
                this.Fail(error);
            }
        }

        internal void Text(nint text, int start, int length, int markedStart, int markedLength)
        {
            try
            {
                this.textInput.Changed(ObjC.Text(text) ?? "", start, length, markedStart, markedLength);
            }
            catch (Exception error)
            {
                this.Fail(error);
            }
        }

        internal int ShouldChangeText(nint text, int start, int length, nint replacement, int marked)
        {
            try
            {
                return this.textInput.ShouldChange(ObjC.Text(text) ?? "", start, length,
                    ObjC.Text(replacement) ?? "", marked != 0);
            }
            catch (Exception error)
            {
                this.Fail(error);
                return 0;
            }
        }

        internal void Audio(float* destination, int frames)
        {
            try
            {
                if (this.failed || this.audio == null)
                {
                    new Span<float>(destination, frames * 2).Clear();
                }
                else
                {
                    this.audio.Render(destination, frames);
                }
            }
            catch (Exception error)
            {
                new Span<float>(destination, frames * 2).Clear();
                this.PostToRenderThread(() => this.Fail(error));
            }
        }

        private void Fail(Exception error)
        {
            this.failed = true;
            Failure = error;
            Console.Error.WriteLine(error);
            ManagedHost.ShowError(error.Message);
        }

        public void PostToRenderThread(Action action) => this.loop.Post(action);

        public void InvokeOnRenderThread(Action action) => InvokeOnRenderThread(() =>
        {
            action();
            return true;
        });
        public T InvokeOnRenderThread<T>(Func<T> action) => this.loop.Invoke(action);

        public void SetPreferredWindowSize(int width, int height)
        {
        }

        public void SetFullScreen(bool fullScreen)
        {
        }

        public void ToggleFullScreen()
        {
        }

        public void Dispose()
        {
            if (this.disposed)
            {
                return;
            }

            if (!IsRenderThread)
            {
                InvokeOnRenderThread(Dispose);
                return;
            }

            this.disposed = true;
            DisposalBatch cleanup = new();
            cleanup.Run(this.textInput.StopTextInput);
            cleanup.Dispose(this.accessibility);
            cleanup.Run(() => ManagedHost.Stop());
            cleanup.Run(() => Application?.Dispose());
            cleanup.Dispose(this.contentHttpClient);
            cleanup.Dispose(this.loop);
            cleanup.Run(() => this.audio?.Dispose());
            cleanup.Run(() => this.backend?.Dispose());
            cleanup.ThrowIfFailed("Platform host cleanup failed.");
        }
    }
}
