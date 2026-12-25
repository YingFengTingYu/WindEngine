using System.Diagnostics;
using System.Globalization;
using LocaleChangedEventArgs = Tizen.Applications.LocaleChangedEventArgs;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using WindEngine.App;
using WindEngine.App.Storage;
using WindEngine.Input;
using WindEngine.Audio.Devices;
using WindEngine.Graphics.Rendering;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.OpenGL;
using WindEngine.Graphics.OpenGL.Bindings;
using WindEngine.UI.Geometry;

namespace WindEngine.Platforms.Tizen;

public sealed record TizenHostOptions
{
    public int Width { get; init; } = 1280;
    public int Height { get; init; } = 720;
    public int PreferredGlesVersion { get; init; } = 3;
    public bool AllowGles2Fallback { get; init; } = true;
    public bool EnableAudio { get; init; } = true;
    /// <summary>Requires recorder privilege and a device with an app-accessible microphone.</summary>
    public bool EnableMicrophone { get; init; }
    /// <summary>Requires notification privilege. Reminders are delivered only while the process runs.</summary>
    public bool EnableNotifications { get; init; }
    /// <summary>Experimental TV firmware-dependent launch action on already posted notifications.</summary>
    public bool EnableExperimentalNotificationRelaunch { get; init; }
    /// <summary>Use an engine-drawn pointer instead of the NUI system pointer.</summary>
    public bool UseSoftwareCursor { get; init; }
    /// <summary>Minimum unobscured margin on each edge in NUI window pixels (e.g. TV overscan).</summary>
    public UiThickness OverscanInsets { get; init; }
}

/// <summary>The native TV UI thread owns NUI; GLView's context thread owns App and all graphics.</summary>
public sealed class TizenHost : NUIApplication, IGraphicsDriverHost, IGraphicsBudgetSource
{
    GraphicsBudgetEstimate IGraphicsBudgetSource.EstimateBudget(long trackedBytes)
        => GraphicsBudgetEstimate.FromSystemMemory((long)new global::Tizen.System.SystemMemoryUsage().Total << 10);

    private readonly Func<AppHostServices, Application> createApp;
    private readonly TizenHostOptions options;
    private readonly TizenInput input = new();
    private SynchronizationContext ui;
    private Window window;
    private GLView view;
    private TizenTextInput text;
    private TizenAudio audio;
    private TizenGamepads gamepads;
    private TizenInteraction interaction;
    private TizenNotifications notifications;
    private string earlyNotificationToken;
    private SoftwareCursor cursor;
    private sealed record WindowMetrics(int Width, int Height, UiThickness Insets);
    private WindowMetrics metrics = new(1, 1, default);
    private AppLoop loop;
    private Application app;
    private OpenGLApi gl;
    private OpenGLESGraphicsDriver driver;
    private GameStorage storage;
    private string resourceRoot;
    private string language;
    private long lastFrame;
    private int width = 1, height = 1;
    private int renderThread;
    private volatile bool active = true;
    private volatile bool stopping;
    private int exitPosted;

    public TizenHost(Func<AppHostServices, Application> createApp, TizenHostOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(createApp);
        this.createApp = createApp;
        this.options = options ?? new();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(this.options.Width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(this.options.Height);
        ArgumentOutOfRangeException.ThrowIfLessThan(this.options.PreferredGlesVersion, 2);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(this.options.PreferredGlesVersion, 3);
        UiThickness margin = this.options.OverscanInsets;
        if (InvalidMargin(margin.Left) || InvalidMargin(margin.Top) || InvalidMargin(margin.Right) || InvalidMargin(margin.Bottom))
            throw new ArgumentOutOfRangeException(nameof(options), "Overscan insets must be finite and nonnegative.");
    }

    private static bool InvalidMargin(float value) => !float.IsFinite(value) || value < 0;

    protected override void OnCreate()
    {
        base.OnCreate();
        ui = SynchronizationContext.Current ?? throw new InvalidOperationException("Tizen did not initialize the NUI dispatcher.");
        window = GetDefaultWindow();
        window.BackgroundColor = global::Tizen.NUI.Color.Black;
        window.SetFullScreen(true);
        storage = GameStorage.FromRoots(DirectoryInfo.Data, DirectoryInfo.Cache, DirectoryInfo.Data);
        resourceRoot = DirectoryInfo.Resource;
        UpdateLanguage();
        UpdateWindowSize();
        text = new TizenTextInput(ui, window, () => Volatile.Read(ref loop));
        interaction = new TizenInteraction(ui, window);
        if (options.EnableNotifications)
        {
            notifications = new TizenNotifications(interaction,
                options.EnableExperimentalNotificationRelaunch ? DirectoryInfo.Data : null);
            if (earlyNotificationToken != null) notifications.ReceiveLaunch(earlyNotificationToken);
            earlyNotificationToken = null;
        }
        if (options.UseSoftwareCursor) window.CursorVisibleSet(false);
        gamepads = new TizenGamepads(ui);
        input.Gamepads = gamepads;
        gamepads.Start();
        window.KeyEvent += OnKey;
        window.TouchEvent += (_, e) => input.Touch(e.Touch);
        window.HoverEvent += (_, e) => input.Hover(e.Hover);
        window.WheelEvent += (_, e) => input.Wheel(e.Wheel);
        window.Resized += (_, _) => UpdateWindowSize();
        window.InsetsChanged += (_, _) => UpdateWindowSize();
        window.FocusChanged += (_, e) => { if (!e.FocusGained) input.Reset(); };

        view = new GLView(GLView.ColorFormat.RGBA8888)
        {
            WidthResizePolicy = ResizePolicyType.FillToParent,
            HeightResizePolicy = ResizePolicyType.FillToParent,
            RenderingMode = GLRenderingMode.Continuous
        };

        bool configured = options.PreferredGlesVersion == 3 &&
            view.SetGraphicsConfig(true, true, 0, GLESVersion.Version30);
        if (!configured && (options.PreferredGlesVersion == 2 || options.AllowGles2Fallback))
            configured = view.SetGraphicsConfig(true, true, 0, GLESVersion.Version20);
        if (!configured)
            throw new NotSupportedException("Tizen NUI could not configure an OpenGL ES context.");

        view.RegisterGLCallbacks(InitializeGraphics, DrawFrame, ReleaseGraphics);
        window.Add(view);
    }

    private void OnKey(object _, Window.KeyEventArgs e)
    {
        if (interaction.ConsumesKey(e.Key) || text.ConsumesNativeKey(e.Key)) return;
        input.Key(e.Key);
    }

    protected override void OnAppControlReceived(global::Tizen.Applications.AppControlReceivedEventArgs e)
    {
        base.OnAppControlReceived(e);
        if (stopping || !options.EnableNotifications || !options.EnableExperimentalNotificationRelaunch) return;
        try
        {
            var request = e?.ReceivedAppControl;
            if (request == null || request.Operation != global::Tizen.Applications.AppControlOperations.Default ||
                !request.ExtraData.TryGet(TizenNotifications.LaunchExtraKey, out string token) ||
                !NotificationLaunchStore.IsToken(token)) return;
            if (notifications == null) earlyNotificationToken = token;
            else notifications.ReceiveLaunch(token);
        }
        catch (Exception error) when (error is not OutOfMemoryException) { Report(error); }
    }

    protected override void OnPause()
    {
        active = false;
        input.Reset();
        text?.Suspend();
        gamepads?.SetActive(false);
        view?.RenderOnce();
        base.OnPause();
    }

    protected override void OnResume()
    {
        base.OnResume();
        UpdateLanguage();
        active = true;
        gamepads?.SetActive(true);
        UpdateWindowSize();
        view?.RenderOnce();
    }

    protected override void OnTerminate()
    {
        stopping = true;
        // Tear down the GLView before its dispatcher and keep registered callbacks alive
        // until DALi has joined the context-owning render thread.
        try
        {
            if (view != null)
            {
                view.Terminate();
                window.Remove(view);
                view.Dispose();
            }
        }
        finally
        {
            try { notifications?.Dispose(); }
            catch (Exception error) { Report(error); }
            try { interaction?.Dispose(); }
            finally
            {
                try { gamepads?.Dispose(); }
                finally { text?.Dispose(); base.OnTerminate(); }
            }
        }
    }

    protected override void OnLocaleChanged(LocaleChangedEventArgs e)
    {
        base.OnLocaleChanged(e);
        UpdateLanguage();
    }

    private void UpdateLanguage()
    {
        string preferred;
        try { preferred = global::Tizen.System.SystemSettings.LocaleLanguage; }
        catch (Exception error) when (error is not OutOfMemoryException) { preferred = null; }
        Volatile.Write(ref language, string.IsNullOrWhiteSpace(preferred) ? CultureInfo.CurrentUICulture.Name :
            preferred.Split('.')[0].Replace('_', '-'));
    }

    private void UpdateWindowSize()
    {
        using Size2D size = window.WindowSize;
        UiThickness margin = options.OverscanInsets;
        try
        {
            using Extents insets = window.GetInsets(Window.InsetsPartFlags.StatusBar);
            margin = new(Math.Max(insets.Start, margin.Left), Math.Max(insets.Top, margin.Top),
                Math.Max(insets.End, margin.Right), Math.Max(insets.Bottom, margin.Bottom));
        }
        catch (Exception e) when (e is NotSupportedException or EntryPointNotFoundException)
        {
            // Full-screen TV implementations can lack window-manager insets.
        }
        Volatile.Write(ref metrics, new(Math.Max(1, size.Width), Math.Max(1, size.Height), margin));
        input.SetWindowSize(size.Width, size.Height);
    }

    private void InitializeGraphics()
    {
        if (stopping) return;
        renderThread = Environment.CurrentManagedThreadId;
        try
        {
            UpdateDrawable();
            gl = OpenGLApi.GetApi(TizenEgl.GetProcAddress);
            driver = new OpenGLESGraphicsDriver(this, gl);
            gl.GetInteger(GLEnum.FramebufferBinding, out int framebuffer);
            driver.DefaultFramebuffer = unchecked((uint)framebuffer);
            loop = new AppLoop(() => ui.Post(_ => { if (!stopping) view?.RenderOnce(); }, null));
            audio = options.EnableAudio ? TizenAudio.TryOpen() : null;
            var registry = new TizenRegistry();
            app = AppHostServices.Create(createApp, new AppHostServices(driver, input, registry, request => cursor?.Set(request))
            {
                TextInput = text,
                Audio = audio,
                Loop = loop,
                Presentation = PresentationHost.System("Tizen NUI owns the GLView callback and swap."),
                Storage = storage,
                Interaction = interaction.Create(loop.Lifetime),
                Notifications = notifications?.Create(loop.Lifetime),
                Speech = TizenSpeech.Create(ui),
                OpenMicrophoneAsync = options.EnableMicrophone ? OpenMicrophoneAsync : null,
                OpenResourceFile = OpenResource,
                ResourceFilesWorkerSafe = true,
                SystemLanguageProvider = () => Volatile.Read(ref language)
            });
            if (options.UseSoftwareCursor) cursor = new SoftwareCursor(app.Render);
            app.Resize(width, height, options.Width, options.Height, DrawableInsets());
            app.Initialize();
            lastFrame = 0;
        }
        catch (Exception error) { Fail(error); }
    }

    private Task<IMicrophoneCapture> OpenMicrophoneAsync() =>
        interaction.OnUiAsync<IMicrophoneCapture>(() => new TizenMicrophone(), loop.Lifetime);

    private UiThickness DrawableInsets()
    {
        var value = Volatile.Read(ref metrics);
        float x = (float)width / value.Width, y = (float)height / value.Height;
        return new(value.Insets.Left * x, value.Insets.Top * y, value.Insets.Right * x, value.Insets.Bottom * y);
    }

    private Stream OpenResource(string relativePath)
    {
        if (string.IsNullOrEmpty(relativePath) || relativePath.Contains('\\') || relativePath.Contains(':') ||
            relativePath.Split('/').Any(part => part is "" or "." or ".."))
            throw new InvalidDataException("Use a relative packaged Tizen resource path.");
        return File.OpenRead(System.IO.Path.Combine(resourceRoot, relativePath));
    }

    private int DrawFrame()
    {
        if (stopping || app == null) return 0;
        try
        {
            bool nowActive = active;
            if (app.IsActive != nowActive)
            {
                app.SetActive(nowActive);
                audio?.SetActive(nowActive);
                lastFrame = 0;
            }
            if (!nowActive && !app.RunWhenInactive)
            {
                loop.Pump();
                if (app.ExitRequested) RequestExit();
                return 0;
            }

            gl.GetInteger(GLEnum.FramebufferBinding, out int framebuffer);
            driver.DefaultFramebuffer = unchecked((uint)framebuffer);
            if (UpdateDrawable())
            {
                driver.OnDrawableSizeChanged();
                app.Resize(width, height, options.Width, options.Height, DrawableInsets());
            }
            else app.SetSafeAreaInsets(DrawableInsets());
            long now = Stopwatch.GetTimestamp();
            bool present = app.Tick(lastFrame == 0 ? TimeSpan.Zero : Stopwatch.GetElapsedTime(lastFrame, now));
            lastFrame = now;
            if (present)
            {
                if (cursor != null && input.HasPointer)
                {
                    var pixel = input.GetMouseState().Position;
                    cursor.Draw(app.Viewport.Transform.PixelsToLogical(pixel.X, pixel.Y));
                }
                long start = Stopwatch.GetTimestamp();
                driver.Present();
                app.Presentation.Submitted(start);
            }
            if (app.ExitRequested) RequestExit();
            return present ? 1 : 0; // NUI owns eglSwapBuffers.
        }
        catch (Exception error) { Fail(error); return 0; }
    }

    private bool UpdateDrawable()
    {
        (int w, int h) = TizenEgl.GetDrawableSize(DisplayWidth, DisplayHeight);
        if (w == width && h == height) return false;
        Volatile.Write(ref width, w);
        Volatile.Write(ref height, h);
        input.SetTouchDisplaySize(w, h);
        return true;
    }

    private void ReleaseGraphics()
    {
        try { cursor?.Dispose(); }
        catch (Exception error) { Report(error); }
        cursor = null;
        try { app?.Dispose(); }
        catch (Exception error) { Report(error); }
        finally
        {
            app = null;
            try { loop?.Dispose(); audio?.Dispose(); }
            catch (Exception error) { Report(error); }
            try { driver?.Dispose(); }
            catch (Exception error) { Report(error); }
            finally { gl?.Dispose(); }
            driver = null;
            gl = null;
            audio = null;
            loop = null;
            lastFrame = 0;
        }
    }

    private void RequestExit()
    {
        if (Interlocked.Exchange(ref exitPosted, 1) == 0) ui.Post(_ => Exit(), null);
    }

    private static void Report(Exception error) => global::Tizen.Log.Error("WindEngine", error.ToString());
    private void Fail(Exception error) { Report(error); stopping = true; RequestExit(); }

    nint IGraphicsDriverHost.WindowHandle => 0; // The GLES renderer accesses the current EGL drawable, not a native window handle.
    public int BackBufferWidth => Volatile.Read(ref width);
    public int BackBufferHeight => Volatile.Read(ref height);
    public int DisplayWidth => Volatile.Read(ref metrics).Width;
    public int DisplayHeight => Volatile.Read(ref metrics).Height;
    public bool IsFullScreen => true;
    public bool IsRenderThread => Environment.CurrentManagedThreadId == Volatile.Read(ref renderThread);
    public void InvokeOnRenderThread(Action action)
    {
        if (IsRenderThread) action();
        else (Volatile.Read(ref loop) ?? throw new InvalidOperationException("Tizen GLView is not running.")).Invoke(action);
    }
    public T InvokeOnRenderThread<T>(Func<T> action) => IsRenderThread ? action() :
        (Volatile.Read(ref loop) ?? throw new InvalidOperationException("Tizen GLView is not running.")).Invoke(action);
    public void SetPreferredWindowSize(int width, int height) { }
    public void SetFullScreen(bool fullScreen) { }
    public void ToggleFullScreen() { }
}
