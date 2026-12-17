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
        [DllImport("__Internal")]
        private static extern ulong WindLegacy_PhysicalMemory();

        GraphicsBudgetEstimate IGraphicsBudgetSource.EstimateBudget(long trackedBytes)
            => GraphicsBudgetEstimate.FromSystemMemory((long)WindLegacy_PhysicalMemory());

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
        private GCHandle callbackHandle;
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

            this.drivers = drivers ?? LegacyIOSGraphicsDrivers.CreateDefault();
            string home = Marshal.PtrToStringUTF8(NativeMethods.WindLegacy_Home()) ?? throw new IOException("Application container unavailable.");
            string data = Path.Combine(home, "Library", "Application Support");
            storage = GameStorage.FromRoots(data, Path.Combine(home, "Library", "Caches"), data);
            Directory.CreateDirectory(storage.ContentDirectory);
            if (NativeMethods.WindLegacy_ExcludeBackup(storage.ContentDirectory) == 0) throw new IOException("Unable to exclude downloaded content from backup.");
            this.registry = registry ?? new UserDataRegistry(storage.UserData, new AppleRegistry());
            this.musicDecoders = musicDecoders;
            this.textInput = new(this);
            this.loop.SetWakeCallback(NativeMethods.WindLegacy_WakeMain);
            this.contentHttpClient = LegacyIOSHttp.CreateClient();
            storage.ContentHttpClient = this.contentHttpClient;
        }

        public int Run()
        {
            ObjectDisposedException.ThrowIf(this.disposed, this);
            if (this.callbackHandle.IsAllocated)
            {
                throw new InvalidOperationException("The host is already running.");
            }

            if (!IsRenderThread || NativeMethods.WindLegacy_IsMainThread() == 0)
            {
                throw new InvalidOperationException("UIKit must start on the main thread.");
            }

            this.callbackHandle = GCHandle.Alloc(this);
            try
            {
                NativeMethods.Callbacks callbacks = new()
                {
                    UserData = GCHandle.ToIntPtr(this.callbackHandle),
                    Ready = &Ready,
                    Frame = &Frame,
                    Active = &Active,
                    Touch = &Touch,
                    Text = &Text,
                    Audio = &Audio,
                    Pump = &Pump,
                    ShouldChangeText = &ShouldChangeText
                };
                int result = NativeMethods.WindLegacy_Run(&callbacks);
                return this.failed ? 1 : result;
            }
            finally
            {
                Dispose();
            }
        }

        private static LegacyIOSHost Resolve(nint context) => (LegacyIOSHost)GCHandle.FromIntPtr(context).Target!;
        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static void Pump(nint context)
        {
            LegacyIOSHost host = Resolve(context);
            try
            {
                if (!host.disposed && !host.failed)
                {
                    host.loop.Pump();
                }
            }
            catch (Exception error)
            {
                host.Fail(error);
            }
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static void Ready(nint context, int width, int height)
        {
            LegacyIOSHost host = Resolve(context);
            try
            {
                host.Initialize(width, height);
            }
            catch (Exception error)
            {
                host.Fail(error);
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
                if (Options.EnableGravity && NativeMethods.WindLegacy_IsApplicationActive() != 0)
                    this.input.SetGravityActive(true);

                var resourceDirectory = Marshal.PtrToStringUTF8(NativeMethods.WindLegacy_Bundle())!;
                Application = AppHostServices.Create(createApp, new(backend.Driver, input, registry, _ => { },
                    textInput, audio, musicDecoders, loop)
                {
                    OpenMicrophoneAsync = LegacyMicrophone.OpenAsync,
                    SystemLanguageProvider = static () => Marshal.PtrToStringUTF8(NativeMethods.WindLegacy_Language()),
                    Speech = new(static () => LegacyAccessibilitySpeech.IsSupported, static _ => LegacyAccessibilitySpeech.GetVoicesAsync(), LegacyAccessibilitySpeech.CreateOutput),
                    Storage = storage,
                    Notifications = LegacyNotifications.Create(),
                    Interaction = new LegacyInteraction(loop, storage.CacheDirectory, () => Application).Create(),
                    ResourceFilesWorkerSafe = true,
                    OpenResourceFile = path => File.OpenRead(Path.Combine(resourceDirectory, path))
                });
                Application.Resize(width, height, Options.LogicalWidth, Options.LogicalHeight);
                Application.Initialize();
                accessibility = new(Application);
                if (this.audio != null)
                {
                    int result = NativeMethods.WindLegacy_StartAudio();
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

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static void Frame(nint context, double timestamp, int width, int height, uint framebuffer)
        {
            LegacyIOSHost host = Resolve(context);
            try
            {
                host.Draw(timestamp, width, height, framebuffer);
            }
            catch (Exception error)
            {
                host.Fail(error);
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
            if (Marshal.PtrToStringUTF8(NativeMethods.WindLegacy_TakeNotification()) is { } payload)
                Application.Notifications.ReceiveActivation(payload);
            Application.TickAfterPump(TimeSpan.FromSeconds(elapsed));
            if (Application.IsDisposed) { Dispose(); return; }
            accessibility?.Update(width, height, Application.IsActive);
            this.backend.Present();
            if (Application.ExitRequested)
            {
                Dispose();
            }
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static void Active(nint context, int active)
        {
            LegacyIOSHost host = Resolve(context);
            try
            {
                host.input.CancelAll();
                if (host.Options.EnableGravity) host.input.SetGravityActive(active != 0);
                host.previousTime = 0;
                host.Application?.SetActive(active != 0);
                NativeMethods.WindLegacy_SetAudioActive(active);
                if (active == 0)
                {
                    host.registry.Flush();
                }
            }
            catch (Exception error)
            {
                host.Fail(error);
            }
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static void Touch(nint context, int phase, nuint id, float x, float y)
        {
            LegacyIOSHost host = Resolve(context);
            try
            {
                host.input.Handle(phase, id, x, y);
            }
            catch (Exception error)
            {
                host.Fail(error);
            }
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static void Text(nint context, nint text, int start, int length, int markedStart, int markedLength)
        {
            LegacyIOSHost host = Resolve(context);
            try
            {
                host.textInput.Changed(Marshal.PtrToStringUTF8(text) ?? "", start, length, markedStart, markedLength);
            }
            catch (Exception error)
            {
                host.Fail(error);
            }
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static int ShouldChangeText(nint context, nint text, int start, int length, nint replacement, int marked)
        {
            LegacyIOSHost host = Resolve(context);
            try
            {
                return host.textInput.ShouldChange(Marshal.PtrToStringUTF8(text) ?? "", start, length,
                    Marshal.PtrToStringUTF8(replacement) ?? "", marked != 0);
            }
            catch (Exception error)
            {
                host.Fail(error);
                return 0;
            }
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static void Audio(nint context, float* destination, int frames)
        {
            LegacyIOSHost host = Resolve(context);
            try
            {
                if (host.failed || host.audio == null)
                {
                    new Span<float>(destination, frames * 2).Clear();
                }
                else
                {
                    host.audio.Render(destination, frames);
                }
            }
            catch (Exception error)
            {
                new Span<float>(destination, frames * 2).Clear();
                host.PostToRenderThread(() => host.Fail(error));
            }
        }

        private void Fail(Exception error)
        {
            this.failed = true;
            Failure = error;
            Console.Error.WriteLine(error);
            NativeMethods.WindLegacy_ShowError(error.Message);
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
            cleanup.Run(() => NativeMethods.WindLegacy_Stop());
            cleanup.Run(() => Application?.Dispose());
            cleanup.Dispose(this.contentHttpClient);
            cleanup.Dispose(this.loop);
            cleanup.Run(() => this.audio?.Dispose());
            cleanup.Run(() => this.backend?.Dispose());
            if (this.callbackHandle.IsAllocated)
            {
                cleanup.Run(() => this.callbackHandle.Free());
            }

            cleanup.ThrowIfFailed("Platform host cleanup failed.");
        }
    }
}
