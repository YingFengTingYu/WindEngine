using System.Diagnostics;
using System.Globalization;
using System.Text;
using WindEngine.App;
using WindEngine.App.Storage;
using WindEngine.Audio.Decoding;
using WindEngine.Graphics.OpenGL;
using WindEngine.Graphics.OpenGL.Bindings;
using WindEngine.Graphics.Rendering;
using WindEngine.Input;

using WindEngine.Compatibility;

namespace WindEngine.Platforms.Haiku;

public sealed record HaikuHostOptions
{
    public string Title { get; init; } = "WindEngine";
    public string ApplicationId { get; init; } = "windengine";
    public string? StorageDirectory { get; init; }
    public string? CacheRoot { get; init; }
    public int Width { get; init; } = 1280;
    public int Height { get; init; } = 720;
    public bool StartFullScreen { get; init; }
    public bool EnableAudio { get; init; } = true;
    public FramePacingOptions FramePacing { get; init; } = new(VerticalSync: false);
    public Func<HaikuGamepadDevice, HaikuGamepadMapping>? MapGamepad { get; init; }
    public MusicDecoderRegistry? MusicDecoders { get; init; }
}

/// <summary>Haiku Application Kit host. Call from the native launcher's managed entrypoint, not from dotnet directly.</summary>
public sealed unsafe class HaikuHost : IGraphicsDriverHost
{
    private readonly HaikuNative native;
    private readonly HaikuHostOptions options;
    private AppLoop loop;
    private bool started;
    private int displayWidth, displayHeight;
    private const int Close = 1, Active = 2, FullScreen = 4, Hidden = 8;

    public HaikuHost(nint nativeServices, HaikuHostOptions? options = null)
    {
        native = HaikuNative.FromPointer(nativeServices);
        this.options = options ?? new();
    }

    public nint WindowHandle => loop == null ? 0 : native.Window();
    public int BackBufferWidth { get; private set; }
    public int BackBufferHeight { get; private set; }
    public int DisplayWidth => displayWidth;
    public int DisplayHeight => displayHeight;
    public bool IsRenderThread => loop?.CheckAccess() == true;
    public bool VerticalSync { get; private set; }
    public bool CanToggleFullScreen => loop != null;
    public bool IsFullScreen { get; private set; }

    public void Run(Func<AppHostServices, Application> createApp)
    {
        BclCompat.ThrowIfNull(createApp);
        BclCompat.ThrowIfNegativeOrZero(options.Width);
        BclCompat.ThrowIfNegativeOrZero(options.Height);
        if (options.ApplicationId is null or "" or "." or ".." ||
            options.ApplicationId.Any(c => !BclCompat.IsAsciiLetterOrDigit(c) && c is not ('-' or '_' or '.')))
            throw new ArgumentException("ApplicationId must be a simple name.", nameof(options));
        var pacing = options.FramePacing ?? new(VerticalSync: false);
        pacing.Validate();
        if (started) throw new InvalidOperationException("Use one Run per HaikuHost.");
        started = true;
        fixed (byte* title = Encoding.UTF8.GetBytes((options.Title ?? "WindEngine") + "\0"))
            if (native.Open(title, options.Width, options.Height) != 0)
                throw new InvalidOperationException("Haiku could not create a BWindow/BGLView.");
        if (options.StartFullScreen) native.FullScreen(1);

        using var wake = new AutoResetEvent(false);
        using var ownerLoop = new AppLoop(() => wake.Set());
        loop = ownerLoop;
        try { RunCore(createApp, pacing, wake); }
        finally { loop = null; }
    }

    private void RunCore(Func<AppHostServices, Application> createApp, FramePacingOptions pacing, AutoResetEvent wake)
    {
        using var context = new WindowContext(native);
        int status = ReadStatus(out int width, out int height);
        if ((status & Close) != 0) return;
        // The GL driver's initial screen viewport reads these dimensions in its constructor.
        (BackBufferWidth, BackBufferHeight) = (width, height);
        VerticalSync = pacing.VerticalSync && native.HasRetrace != null && native.SwapSynced != null && native.HasRetrace() != 0;
        using var gl = OpenGLApi.GetApi(native.GetProcAddress);
        using var driver = new OpenGLGraphicsDriver(this, gl);
        using var audio = options.EnableAudio ? HaikuAudio.TryOpen(native) : null;
        var input = new HaikuInput(native, options.MapGamepad);
        using var desktop = new HaikuDesktop(native, loop.Lifetime, options.ApplicationId);
        string data = options.StorageDirectory ?? Path.Combine(native.GetDirectory(0), options.ApplicationId);
        string cache = options.CacheRoot ?? Path.Combine(native.GetDirectory(1), options.ApplicationId);
        var storage = GameStorage.FromRoots(data, cache, data);
        using var app = AppHostServices.Create(createApp, new AppHostServices(driver, input,
            new UserDataRegistry(new DirectoryUserData(data)), ApplyCursor)
        {
            TextInput = input,
            Audio = audio,
            MusicDecoders = options.MusicDecoders,
            Loop = loop,
            Presentation = PresentationHost.Desktop(pacing, mode =>
            {
                bool available = native.HasRetrace != null && native.SwapSynced != null && native.HasRetrace() != 0;
                VerticalSync = available && (mode == PresentMode.PlatformDefault ? pacing.VerticalSync : mode != PresentMode.Immediate);
                return new(VerticalSync ? PresentMode.Synced : PresentMode.PlatformDefault,
                    available ? PresentModes.Synced : PresentModes.None, PresentationControl.Requested,
                    Reason: VerticalSync ? "Bounded BScreen retrace wait, swap synchronization unverified." : "BGLView swap.");
            }),
            Storage = storage,
            OpenMicrophoneAsync = HaikuMicrophone.IsAvailable(native) ? () => HaikuMicrophone.OpenAsync(native) : null,
            Interaction = desktop.Interaction,
            Notifications = desktop.Notifications,
            ResourceFilesWorkerSafe = true,
            SystemLanguageProvider = static () => CultureInfo.CurrentUICulture.Name
        });

        app.Resize(width, height, options.Width, options.Height);
        app.Initialize();
        context.Release();
        try { RunLoop(app, driver, input, context, pacing, wake); }
        finally { context.Acquire(); } // Dispose the managed app and GL resources with a current context.
    }

    private void ApplyCursor(CursorRequest cursor)
    {
        if (native.SetCustomCursor != null && !cursor.Png.IsEmpty
            && cursor.Width is > 0 and <= 256 && cursor.Height is > 0 and <= 256)
        {
            try
            {
                var image = StbImageSharp.ImageResult.FromMemory(cursor.Png.ToArray(),
                    StbImageSharp.ColorComponents.RedGreenBlueAlpha);
                if (image.Width == cursor.Width && image.Height == cursor.Height)
                    fixed (byte* pixels = image.Data)
                        if (native.SetCustomCursor(pixels, image.Width, image.Height, cursor.HotSpotX, cursor.HotSpotY) != 0)
                            return;
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                System.Diagnostics.Debug.WriteLine(error);
            }
        }
        native.SetCursor((int)cursor.Type);
    }

    private void RunLoop(Application app, OpenGLGraphicsDriver driver, HaikuInput input, WindowContext context,
        FramePacingOptions pacing, AutoResetEvent wake)
    {
        long lastFrame = Stopwatch.GetTimestamp(), nextFrame = lastFrame;
        bool wasActive = false, wasPresenting = false;
        Action flushPending = app.Input.FlushPendingEvents;
        while (!app.ExitRequested && !app.IsDisposed)
        {
            bool presenting;
            long interval;
            context.Acquire();
            try
            {
                int status = ReadStatus(out int width, out int height);
                if ((status & Close) != 0) break;
                bool active = (status & Active) != 0 && (status & Hidden) == 0;
                presenting = (status & Hidden) == 0 && (active || app.RunWhenInactive);
                app.SetActive(active);
                HaikuEvent next = default;
                for (int i = 0; i < 1024 && native.Poll(&next) != 0; i++) input.Receive(next, flushPending);

                loop.Pump();
                if (app.ExitRequested || app.IsDisposed) break;
                long now = Stopwatch.GetTimestamp();
                if (active != wasActive || presenting != wasPresenting) nextFrame = lastFrame = now;
                wasActive = active;
                wasPresenting = presenting;
                // Frame limits remain independent of the requested vertical-retrace wait.
                interval = (long)(pacing.GetInterval(active).TotalSeconds * Stopwatch.Frequency);
                if (presenting && (now >= nextFrame || app.Presentation.Pending))
                {
                    if (width != BackBufferWidth || height != BackBufferHeight)
                    {
                        (BackBufferWidth, BackBufferHeight) = (width, height);
                        driver.OnDrawableSizeChanged();
                        app.Resize(width, height, options.Width, options.Height);
                    }
                    if (app.TickAfterPump(BclCompat.GetElapsedTime(lastFrame, now)) && !app.IsDisposed)
                    {
                        long start = Stopwatch.GetTimestamp();
                        driver.Present();
                        if (VerticalSync) native.SwapSynced();
                        else native.Swap();
                        app.Presentation.Submitted(start);
                    }
                    lastFrame = now;
                    if (app.Presentation.Enabled)
                    {
                        interval = (long)(app.Presentation.NextInterval(TimeSpan.Zero).TotalSeconds * Stopwatch.Frequency);
                        nextFrame = now + interval;
                    }
                    else nextFrame = Math.Max(now, nextFrame) + interval;
                }
            }
            finally { context.Release(); }

            // The native window looper handles expose, resize and input while we wait.
            if (!presenting || interval > 0)
            {
                long remaining = presenting ? nextFrame - Stopwatch.GetTimestamp() : Stopwatch.Frequency;
                long wait = Math.Min(remaining, Stopwatch.Frequency / 200);
                if (wait > 0) wake.WaitOne(BclCompat.GetElapsedTime(0, wait));
            }
        }
    }

    private sealed class WindowContext : IDisposable
    {
        private readonly HaikuNative native;
        private bool held;

        internal WindowContext(HaikuNative native)
        {
            this.native = native;
            Acquire();
        }

        internal void Acquire()
        {
            if (held) return;
            if (native.LockGL() != 0)
                throw new PlatformNotSupportedException("Haiku must expose a live desktop OpenGL 1.1+ window.");
            held = true;
        }

        internal void Release()
        {
            if (!held) return;
            held = false;
            native.UnlockGL();
        }

        public void Dispose() => Release();
    }

    private int ReadStatus(out int width, out int height)
    {
        int w, h, dw, dh;
        int result = native.Status(&w, &h, &dw, &dh);
        (width, height) = (Math.Max(1, w), Math.Max(1, h));
        (displayWidth, displayHeight) = (Math.Max(1, dw), Math.Max(1, dh));
        IsFullScreen = (result & FullScreen) != 0;
        return result;
    }

    public void InvokeOnRenderThread(Action action) => OwnerLoop.Invoke(action);
    public T InvokeOnRenderThread<T>(Func<T> action) => OwnerLoop.Invoke(action);
    private AppLoop OwnerLoop => loop ?? throw new InvalidOperationException("HaikuHost is not running.");
    public void SetPreferredWindowSize(int width, int height)
    {
        BclCompat.ThrowIfNegativeOrZero(width);
        BclCompat.ThrowIfNegativeOrZero(height);
        if (CanToggleFullScreen) native.Resize(width, height);
    }
    public void SetFullScreen(bool fullScreen) { if (CanToggleFullScreen) native.FullScreen(fullScreen ? 1 : 0); }
    public void ToggleFullScreen() => SetFullScreen(!IsFullScreen);
}
