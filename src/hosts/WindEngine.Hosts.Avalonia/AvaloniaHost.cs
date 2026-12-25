using System.Diagnostics;
using Avalonia.OpenGL;
using WindEngine.App;
using WindEngine.App.Storage;
using WindEngine.Graphics.OpenGL;
using WindEngine.Graphics.OpenGL.Bindings;
using WindEngine.Graphics.Rendering;
using WindEngine.Input;
using WindEngine.UI.Geometry;

namespace WindEngine.Hosts.Avalonia;

// One session per control and GL context. Avalonia owns the context, framebuffer and presentation.
internal sealed class AvaloniaHost : IGraphicsDriverHost, IDisposable
{
    private readonly AppLoop loop;
    private readonly OpenGLApi gl;
    private readonly OpenGLGraphicsDriver driver;
    private (int Width, int Height) logicalSize;
    private UiThickness insets;
    private long lastTimestamp;
    private bool inCallback = true;
    public Application Game { get; }
    public AvaloniaInputSource Input { get; } = new();
    public AvaloniaTextInput Text { get; }
    public int BackBufferWidth { get; private set; }
    public int BackBufferHeight { get; private set; }
    public int DisplayWidth => BackBufferWidth;
    public int DisplayHeight => BackBufferHeight;
    public nint WindowHandle => 0;
    public bool IsFullScreen => false;
    public bool IsRenderThread => loop.CheckAccess() && inCallback;

    public AvaloniaHost(WindEngineView view, GlInterface api, bool embedded, uint framebuffer, int width, int height,
        Func<AppHostServices, Application> factory, Action<CursorRequest> setCursor, Action wake)
    {
        BackBufferWidth = width;
        BackBufferHeight = height;
        Text = new(view, Input);
        loop = new AppLoop(wake);
        try
        {
            gl = OpenGLApi.GetApi(api.GetProcAddress);
            driver = embedded ? new OpenGLESGraphicsDriver(this, gl) : new OpenGLGraphicsDriver(this, gl);
            driver.DefaultFramebuffer = framebuffer;
            using var scope = loop.Enter();
            var platform = new AvaloniaServices(view);
            Game = AppHostServices.Create(factory, new(driver, Input, view.Preferences, setCursor)
            {
                Loop = loop,
                Presentation = PresentationHost.System("Avalonia owns the framebuffer and presentation.",
                    beginDraw: BeginDraw),
                TextInput = Text,
                Storage = new GameStorage(new KeyValueUserData(view.Preferences), null, null),
                Interaction = platform.Interaction,
                Notifications = platform.Notifications,
                SystemLanguageProvider = static () =>
                    global::Avalonia.Application.Current?.PlatformSettings?.PreferredApplicationLanguage ?? "und"
            });
        }
        catch (Exception error)
        {
            throw DisposalBatch.Preserve(error, Dispose);
        }
        finally { inCallback = false; }
    }

    private void BeginDraw() =>
        Game.Render.RetainAppFrame = Game.Presentation.Enabled && Game.Presentation.Status.RateLimit.HasValue;

    public void Frame(uint framebuffer, int width, int height, int logicalWidth, int logicalHeight,
        UiThickness safeArea, bool visible, bool paused)
    {
        inCallback = true;
        try
        {
            driver.BeginExternalFrame(framebuffer);
            bool first = logicalSize == default;
            if (BackBufferWidth != width || BackBufferHeight != height || logicalSize != (logicalWidth, logicalHeight))
            {
                BackBufferWidth = width;
                BackBufferHeight = height;
                logicalSize = (logicalWidth, logicalHeight);
                driver.OnDrawableSizeChanged();
                insets = safeArea;
                Game.Resize(width, height, logicalWidth, logicalHeight, insets);
            }
            else if (insets != safeArea)
            {
                insets = safeArea;
                Game.SetSafeAreaInsets(insets);
            }
            if (first && !Game.IsDisposed) Game.Initialize();
            if (Game.IsDisposed || Game.ExitRequested) return;

            bool active = visible && !paused;
            if (Game.IsActive != active) Input.Reset();
            Game.SetActive(active);
            if (Game.IsDisposed || Game.ExitRequested) return;
            if (!active)
            {
                lastTimestamp = 0;
                loop.Pump();
                if (visible && !Game.IsDisposed && Game.RedrawAfterPump()) driver.Present();
                return;
            }

            long now = Stopwatch.GetTimestamp();
            var elapsed = lastTimestamp == 0 ? TimeSpan.Zero : Stopwatch.GetElapsedTime(lastTimestamp, now);
            lastTimestamp = now;
            // Avalonia can rotate the external color attachment without changing its FBO name.
            // Replay the last scene without updating, polling input or calling the game draw again.
            bool drawn = Game.Tick(elapsed);
            if (Game.IsDisposed || Game.ExitRequested) return;
            if (drawn || Game.Render.ReplayAppFrame() || Game.RedrawAfterPump())
            {
                long start = Stopwatch.GetTimestamp();
                driver.Present();
                Game.Presentation.Submitted(start);
            }
        }
        finally { inCallback = false; }
    }

    public void Dispose()
    {
        inCallback = true;
        try
        {
            DisposalBatch cleanup = new();
            cleanup.Dispose(loop);
            cleanup.Dispose(driver);
            cleanup.Dispose(gl);
            cleanup.ThrowIfFailed();
        }
        finally { inCallback = false; }
    }

    public void ContextLost()
    {
        driver.OnContextLost();
        Dispose();
    }

    // Same UI thread does not imply a current GL context. Workers may wait for the next GL pump.
    private void VerifyDispatch()
    {
        if (loop.CheckAccess() && !inCallback)
            throw new InvalidOperationException("Use WindEngineView.InvokeAsync to access graphics during a GL callback.");
    }

    public void InvokeOnRenderThread(Action action)
    {
        VerifyDispatch();
        loop.Invoke(action);
    }

    public T InvokeOnRenderThread<T>(Func<T> action)
    {
        VerifyDispatch();
        return loop.Invoke(action);
    }

    // Size and fullscreen belong to the containing Avalonia layout/window.
    public void SetPreferredWindowSize(int width, int height) { }
    public void SetFullScreen(bool fullScreen) { }
    public void ToggleFullScreen() { }
}
