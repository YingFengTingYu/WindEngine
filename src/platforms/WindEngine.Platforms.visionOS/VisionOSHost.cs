using System.Runtime.InteropServices;
using WindEngine.App;
using WindEngine.App.Storage;
using WindEngine.Audio.Decoding;
using WindEngine.Graphics.Metal;
using WindEngine.Graphics.Rendering;
using WindEngine.Input;
using WindEngine.Platforms.iOS.Legacy;
using WindEngine.Platforms.iOS.Legacy.Platform;
using WindEngine.Platforms.iOS.Legacy.Audio;
using WindEngine.Platforms.iOS.Legacy.Input;
using WindEngine.UI.Geometry;

namespace WindEngine.Platforms.visionOS
{
    public sealed record VisionOSHostOptions(int Width = 960, int Height = 540, bool EnableAudio = true, int MaxFramesPerSecond = 60);

    public sealed unsafe class VisionOSHost : IMetalGraphicsHost, IGraphicsDriverHost, IDisposable
    {
        private readonly Func<AppHostServices, Application> createApp;
        private readonly VisionOSHostOptions options;
        private readonly MusicDecoderRegistry? musicDecoders;
        private readonly LegacyInputSource input = new();
        private readonly LegacyTextInput editor;
        private AppLoop? loop;
        private MetalGraphicsDriver? graphics;
        private IMTLDevice? device;
        private MTKView? view;
        private LegacyAudioDevice? audio;
        private IRegistry? registry;
        private LegacyAccessibility? accessibility;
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
        public nint WindowHandle => Native.WindVisionWindow();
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
            if (running || !NSThread.IsMain)
            {
                throw new InvalidOperationException("Start a single visionOS host on the main thread.");
            }
            running = true;
            GCHandle handle = GCHandle.Alloc(this);
            try
            {
                Native.Callbacks callbacks = new()
                {
                    Context = GCHandle.ToIntPtr(handle),
                    Frame = &Frame,
                    Active = &Active,
                    Disconnect = &Disconnect,
                    Pump = &Pump,
                    Touch = &Touch,
                    Text = &Text,
                    ShouldChangeText = &ShouldChangeText,
                    Audio = options.EnableAudio ? &Audio : null
                };
#if WIND_VISION_SDK
                Native.WindVisionConfigure(&callbacks, options.MaxFramesPerSecond);
                int result = UIKit.UIApplication.Main();
#else
                int result = Native.WindVisionRun(&callbacks, options.MaxFramesPerSecond);
#endif
                return failure == null ? result : 1;
            }
            finally
            {
                try { Dispose(); }
                finally { handle.Free(); }
            }
        }

        private void Initialize(nint retainedView, Native.FrameInfo size)
        {
            view = new MTKView(retainedView);
            device = view.Device ?? throw new NotSupportedException("Metal device unavailable.");
            DrawableWidth = size.Width;
            DrawableHeight = size.Height;
            graphics = new MetalGraphicsDriver(this, device);
            loop = new AppLoop(Native.WindVisionWake);
            string home = Marshal.PtrToStringUTF8(Native.WindVisionHome())!;
#if WIND_VISION_SDK
            string bundle = Foundation.NSBundle.MainBundle.ResourcePath ?? throw new IOException("Missing application resources.");
#else
            string bundle = Marshal.PtrToStringUTF8(Native.WindVisionBundle())!;
#endif
            string data = Path.Combine(home, "Library", "Application Support");
            GameStorage storage = GameStorage.FromRoots(data, Path.Combine(home, "Library", "Caches"), data);
            Directory.CreateDirectory(storage.ContentDirectory);
            if (Native.WindVisionExcludeBackup(storage.ContentDirectory) == 0)
            {
                throw new IOException("Cannot exclude downloaded assets from backup.");
            }
            registry = new UserDataRegistry(storage.UserData);
            audio = options.EnableAudio ? new LegacyAudioDevice() : null;
            Application = AppHostServices.Create(createApp, new(graphics, input, registry, _ => { }, editor,
                audio, musicDecoders, loop)
            {
                Storage = storage,
                Notifications = Native.Notifications(),
                OpenMicrophoneAsync = LegacyMicrophone.OpenAsync,
                Speech = new(static () => LegacyAccessibilitySpeech.IsSupported, static _ => LegacyAccessibilitySpeech.GetVoicesAsync(), LegacyAccessibilitySpeech.CreateOutput),
                Interaction = new LegacyInteraction(loop, storage.CacheDirectory, () => Application!).Create(Native.OpenUrl, Native.ShowException),
#if WIND_VISION_SDK
                SystemLanguageProvider = () => Foundation.NSLocale.PreferredLanguages.FirstOrDefault(),
#else
                SystemLanguageProvider = () => Marshal.PtrToStringUTF8(Native.WindVisionLanguage()),
#endif
                ResourceFilesWorkerSafe = true,
                OpenResourceFile = path => File.OpenRead(Path.Combine(bundle, path))
            });
            Application.Resize(size.Width, size.Height, options.Width, options.Height, size.Insets);
            Application.Initialize();
            accessibility = new LegacyAccessibility(Application);
        }

        private int Draw(nint context, nint retainedView, Native.FrameInfo size)
        {
            if (Application == null)
            {
                Initialize(retainedView, size);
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
                return 0;
            }

            Native.WindVisionDrainNotifications(context, &ReceiveNotification);
            double delta = lastTime == 0 ? 1.0 / options.MaxFramesPerSecond : Math.Clamp(size.Timestamp - lastTime, 0, 0.25);
            lastTime = size.Timestamp;
            graphics!.BeginDrawableFrame(view!);
            Application!.Tick(TimeSpan.FromSeconds(delta));
            if (!Application.IsDisposed)
            {
                graphics.Present();
                accessibility?.Update(size.Width, size.Height, Application.IsActive);
            }
            return Application.IsDisposed || Application.ExitRequested ? 0 : 1;
        }

        private static VisionOSHost Get(nint context) => (VisionOSHost)GCHandle.FromIntPtr(context).Target!;

        private void Fail(Exception error)
        {
            if (Interlocked.CompareExchange(ref failure, error, null) == null)
            {
                Console.Error.WriteLine(error);
                Native.WindVisionWake();
            }
        }

        [UnmanagedCallersOnly]
        private static int Frame(nint context, nint view, Native.FrameInfo* size)
        {
            VisionOSHost host = Get(context);
            try { return host.failure == null && !host.disposed ? host.Draw(context, view, *size) : 0; }
            catch (Exception error) { host.Fail(error); return 0; }
        }

        [UnmanagedCallersOnly]
        private static void ReceiveNotification(nint context, nint payload)
        {
            VisionOSHost host = Get(context);
            try { host.Application?.Notifications.ReceiveActivation(Marshal.PtrToStringUTF8(payload)); }
            catch (Exception error) { host.Fail(error); }
        }

        [UnmanagedCallersOnly]
        private static void Active(nint context, int active)
        {
            VisionOSHost host = Get(context);
            try
            {
                host.lastTime = 0;
                host.input.CancelAll();
                host.Application?.SetActive(active != 0);
                if (active == 0)
                {
                    host.registry?.Flush();
                }
            }
            catch (Exception error) { host.Fail(error); }
        }

        [UnmanagedCallersOnly]
        private static void Pump(nint context)
        {
            VisionOSHost host = Get(context);
            try { host.loop?.Pump(); }
            catch (Exception error) { host.Fail(error); }
        }

        [UnmanagedCallersOnly]
        private static void Disconnect(nint context)
        {
            VisionOSHost host = Get(context);
            try { host.CloseScene(); }
            catch (Exception error) { host.Fail(error); }
        }

        [UnmanagedCallersOnly]
        private static void Touch(nint context, int phase, nuint id, float x, float y)
        {
            VisionOSHost host = Get(context);
            try { host.input.Handle(phase, id, x, y); }
            catch (Exception error) { host.Fail(error); }
        }

        [UnmanagedCallersOnly]
        private static void Audio(nint context, float* samples, int frames)
        {
            VisionOSHost host = Get(context);
            try { host.audio!.Render(samples, frames); }
            catch (Exception error)
            {
                new Span<float>(samples, frames * 2).Clear();
                host.Fail(error);
            }
        }

        [UnmanagedCallersOnly]
        private static void Text(nint context, nint text, int start, int length, int marked, int count)
        {
            VisionOSHost host = Get(context);
            try { host.editor.Changed(Marshal.PtrToStringUTF8(text)!, start, length, marked, count); }
            catch (Exception error) { host.Fail(error); }
        }

        [UnmanagedCallersOnly]
        private static int ShouldChangeText(nint context, nint text, int start, int length, nint replacement, int marked)
        {
            VisionOSHost host = Get(context);
            try
            {
                return host.editor.ShouldChange(Marshal.PtrToStringUTF8(text)!, start, length,
                    Marshal.PtrToStringUTF8(replacement)!, marked != 0);
            }
            catch (Exception error) { host.Fail(error); return 0; }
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

        private void CloseScene()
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
            cleanup.Dispose(view);
            cleanup.Dispose(device);
            cleanup.Dispose(audio);
            Application = null;
            loop = null;
            graphics = null;
            view = null;
            device = null;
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
            if (running)
            {
                Native.WindVisionStop();
            }

            CloseScene();
        }
    }
}
