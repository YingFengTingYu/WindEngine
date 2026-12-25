using Foundation;
using Metal;
using MetalKit;
using UIKit;
using WindEngine.App;
using WindEngine.App.Storage;
using WindEngine.Audio.Decoding;
using WindEngine.Graphics.Metal;
using WindEngine.Graphics.Rendering;
using WindEngine.Input;
using WindEngine.Platforms.visionOS.Platform;
using WindEngine.Platforms.visionOS.Audio;
using WindEngine.Platforms.visionOS.Input;
using WindEngine.UI.Geometry;

namespace WindEngine.Platforms.visionOS
{
    public sealed record VisionOSHostOptions
    {
        public int Width { get; init; } = 960;
        public int Height { get; init; } = 540;
        public bool EnableAudio { get; init; } = true;
        public int MaxFramesPerSecond { get; init; } = 60;

        /// <summary>Log scene transitions, touches, presentation counts and audio buffer statistics for this host.</summary>
        public bool EnableDiagnostics { get; init; }
        public MetalDriverOptions Metal { get; init; }
    }

    public sealed class VisionOSHost : IMetalGraphicsHost, IGraphicsDriverHost, IDisposable
    {
        private readonly Func<AppHostServices, Application> createApp;
        private readonly VisionOSHostOptions options;
        private readonly MusicDecoderRegistry? musicDecoders;
        private readonly LegacyInputSource input = new();
        private readonly LegacyTextInput editor;
        private AppLoop? loop;
        private MetalGraphicsDriver? graphics;
        internal static VisionOSHost? Current { get; private set; }
        internal WindScene? Scene { get; private set; }
        internal int FrameRate => options.MaxFramesPerSecond;
        internal LegacyAudioDevice? Audio => audio;
        internal LegacyTextInput Editor => editor;
        internal LegacyInteraction? Interaction { get; private set; }
        internal VisionNotifications Notifications { get; } = new();
        internal readonly record struct FrameInfo(double Timestamp, int Width, int Height, UiThickness Insets);
        private LegacyAudioDevice? audio;
        private IRegistry? registry;
        private LegacyAccessibility? accessibility;
        internal bool Diagnostics => options.EnableDiagnostics;
        private int presented;
        private double lastTime;
        private bool running;
        private bool disposed;
        private Exception? failure;
        public Application? Application { get; private set; }
        public int DrawableWidth { get; private set; }
        public int DrawableHeight { get; private set; }
        public int DisplayWidth => DrawableWidth;
        public int DisplayHeight => DrawableHeight;
        public int BackBufferWidth => DrawableWidth;
        public int BackBufferHeight => DrawableHeight;
        public nint WindowHandle => Scene?.Window == null ? 0 : (nint)Scene.Window.Handle;
        public bool IsRenderThread => NSThread.IsMain;
        public bool IsFullScreen => false;

        public VisionOSHost(Func<AppHostServices, Application> createApp, VisionOSHostOptions? options = null,
            MusicDecoderRegistry? musicDecoders = null)
        {
            this.createApp = createApp ?? throw new ArgumentNullException(nameof(createApp));
            this.options = options ?? new();
            if (this.options.Width <= 0 || this.options.Height <= 0 || this.options.MaxFramesPerSecond <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(options));
            }
            this.musicDecoders = musicDecoders;
            editor = new LegacyTextInput(this);
        }

        public int Run()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (running || Current != null || !NSThread.IsMain)
            {
                throw new InvalidOperationException("Start a single visionOS host on the main thread.");
            }
            running = true;
            Current = this;
            try
            {
                int result = UIApplication.Main();
                return failure == null ? result : 1;
            }
            finally
            {
                try { Dispose(); }
                finally { Current = null; }
            }
        }

        internal void Connect(WindScene scene)
        {
            if (Scene != null) throw new InvalidOperationException("Only one game scene is supported.");
            Scene = scene;
        }

        private static string DirectoryPath(NSSearchPathDirectory kind) =>
            NSFileManager.DefaultManager.URLsForDirectoryInDomains(kind, NSSearchPathDomainMask.NSUserDomainMask)
                ?.FirstOrDefault()?.Path ?? throw new DirectoryNotFoundException(kind.ToString());

        private void Initialize(MTKView view, FrameInfo size)
        {
            var device = view.Device ?? throw new NotSupportedException("Metal device unavailable.");
            DrawableWidth = size.Width;
            DrawableHeight = size.Height;
            graphics = new MetalGraphicsDriver(this, (nint)device.Handle, MetalPlatform.VisionOS, global::VisionOS.Platform.IsSimulator, options.Metal);
            loop = new AppLoop(Wake);
            string bundle = NSBundle.MainBundle.ResourcePath ?? throw new DirectoryNotFoundException("App bundle");
            string data = DirectoryPath(NSSearchPathDirectory.NSApplicationSupportDirectory);
            GameStorage storage = GameStorage.FromRoots(data, DirectoryPath(NSSearchPathDirectory.NSCachesDirectory), data);
            Directory.CreateDirectory(storage.ContentDirectory);
            var content = NSUrl.CreateFileUrl(storage.ContentDirectory, true);
            if (!content.SetResourceValue(NSNumber.FromBoolean(true), NSUrl.IsExcludedFromBackupKey, out var error))
                throw new IOException(error?.LocalizedDescription ?? "Cannot exclude downloaded assets from backup.");

            Interaction = new LegacyInteraction(loop, storage.CacheDirectory, () => Scene?.Window?.RootViewController);
            registry = new AppleRegistry();
            audio = options.EnableAudio ? new LegacyAudioDevice(Diagnostics) : null;
            Application = AppHostServices.Create(createApp, new(graphics, input, registry, _ => { })
            {
                TextInput = editor,
                Audio = audio,
                MusicDecoders = musicDecoders,
                Loop = loop,
                Presentation = PresentationHost.System("visionOS controls compositor timing.", options.MaxFramesPerSecond,
                    // Let MTKView select a supported cadence. A lower non-divisor hint can undershoot the cap.
                    _ => view.PreferredFramesPerSecond = Math.Max(120, FrameRate),
                    beginDraw: () => graphics!.BeginDrawableFrame((nint)view.Handle)),
                Storage = storage,
                Notifications = Notifications.Create(),
                OpenMicrophoneAsync = LegacyMicrophone.OpenAsync,
                Speech = new(static () => LegacyAccessibilitySpeech.IsSupported, static _ => LegacyAccessibilitySpeech.GetVoicesAsync(), LegacyAccessibilitySpeech.CreateOutput),
                Interaction = Interaction.Create(),
                SystemLanguageProvider = () => NSLocale.PreferredLanguages.FirstOrDefault(),
                ResourceFilesWorkerSafe = true,
                OpenResourceFile = path => File.OpenRead(Path.Combine(bundle, path))
            });
            Application.Resize(size.Width, size.Height, options.Width, options.Height, size.Insets);
            Application.Initialize();
            accessibility = new LegacyAccessibility(Application, view);
        }

        private bool Draw(MTKView view, FrameInfo size)
        {
            if (Application == null)
            {
                Initialize(view, size);
            }
            else if (DrawableWidth != size.Width || DrawableHeight != size.Height)
            {
                DrawableWidth = size.Width;
                DrawableHeight = size.Height;
                graphics!.DrawableSizeWillChange();
                Application.Resize(size.Width, size.Height, options.Width, options.Height, size.Insets);
            }
            else
            {
                Application.SetSafeAreaInsets(size.Insets);
            }

            if (Application!.IsDisposed || Application.ExitRequested)
            {
                return false;
            }

            Notifications.Drain(payload => Application.Notifications.ReceiveActivation(payload));
            double delta = lastTime == 0 ? 1.0 / options.MaxFramesPerSecond : Math.Clamp(size.Timestamp - lastTime, 0, 0.25);
            lastTime = size.Timestamp;
            bool drew = Application.Tick(TimeSpan.FromSeconds(delta));
            if (drew && !Application.IsDisposed)
            {
                long start = System.Diagnostics.Stopwatch.GetTimestamp();
                graphics!.Present();
                Application.Presentation.Submitted(start);
                if (Diagnostics && (++presented == 1 || presented % 120 == 0))
                    Console.WriteLine($"[Host] present={presented} active={Application.IsActive} size={size.Width}x{size.Height} {audio?.Statistics}");
            }
            if (!Application.IsDisposed) accessibility?.Update(size.Width, size.Height, Application.IsActive);
            return !Application.IsDisposed && !Application.ExitRequested;
        }

        internal void Fail(Exception error)
        {
            if (Interlocked.CompareExchange(ref failure, error, null) == null)
            {
                Console.Error.WriteLine(error);
                Wake();
            }
        }

        internal bool Frame(MTKView view, FrameInfo size)
        {
            try { return failure == null && !disposed && Draw(view, size); }
            catch (Exception error) { Fail(error); return false; }
        }

        internal void Active(bool active)
        {
            try
            {
                lastTime = 0;
                input.CancelAll();
                Application?.SetActive(active);
                if (Diagnostics)
                    Console.WriteLine($"[Host] scene active={(active ? 1 : 0)} game={Application?.IsActive} present={presented} {audio?.Statistics}");
                if (!active) registry?.Flush();
            }
            catch (Exception error) { Fail(error); }
        }

        private void Wake() => NSOperationQueue.MainQueue.AddOperation(() =>
        {
            try { loop?.Pump(); }
            catch (Exception error) { Fail(error); }
        });

        internal void Touch(int phase, nuint id, float x, float y)
        {
            if (Diagnostics && phase != 1) Console.WriteLine($"[Host] touch={phase} x={x:F1} y={y:F1}");
            try { input.Handle(phase, id, x, y); }
            catch (Exception error) { Fail(error); }
        }

        public void InvokeOnMainThread(Action action) => loop!.Invoke(action);
        public T InvokeOnMainThread<T>(Func<T> action) => loop!.Invoke(action);
        public void InvokeOnRenderThread(Action action) => InvokeOnMainThread(action);
        public T InvokeOnRenderThread<T>(Func<T> action) => InvokeOnMainThread(action);

        // Window placement and the system pointer are controlled by visionOS.
        public void SetPreferredWindowSize(int width, int height) { }
        public void SetFullScreen(bool fullScreen) { }
        public void ToggleFullScreen() { }
        public void SetSystemCursor(MouseCursorType cursorType) { }
        public void SetCursorRgba(byte[] rgba, int width, int height, int hotSpotX, int hotSpotY) { }

        internal void CloseScene()
        {
            input.CancelAll();
            DisposalBatch cleanup = new();
            if (editor.Enabled)
            {
                cleanup.Run(editor.StopTextInput);
            }

            cleanup.Dispose(accessibility);
            accessibility = null;
            cleanup.Dispose(Application);
            cleanup.Dispose(loop);
            cleanup.Dispose(graphics);
            cleanup.Dispose(Interaction);
            cleanup.Dispose(audio);
            Application = null;
            loop = null;
            graphics = null;
            Interaction = null;
            Scene = null;
            audio = null;
            registry = null;
            lastTime = 0;
            cleanup.ThrowIfFailed("visionOS scene cleanup failed.");
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            loop?.VerifyAccess();
            disposed = true;
            if (Scene != null) Scene.Close();
            if (running) Notifications.Detach();
            Notifications.Dispose();
        }
    }
}
