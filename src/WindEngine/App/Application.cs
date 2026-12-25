#nullable enable annotations
using WindEngine.Video;
using WindEngine.Input;
using WindEngine.Display;
using WindEngine.App.Services;
using WindEngine.App.Storage;
using WindEngine.Audio;
using WindEngine.Audio.Devices;
using WindEngine.Fonts;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Rendering;
using WindEngine.Resources;
using WindEngine.UI.Core;
using WindEngine.UI.Geometry;

namespace WindEngine.App;

/// <summary>One game instance bound to its host thread. Override the On... methods to participate in its lifecycle.</summary>
public abstract class Application : IDisposable
{
    private enum State { Created, Initializing, Running, Disposing, Disposed }

    private readonly ApplicationServices services;
    private readonly ApplicationFrameDriver driver;
    private readonly Func<string>? systemLanguageProvider;
    private UiThickness safeAreaInsets;
    private State state;
    private bool disposeRequested;
    private readonly Action? beginDraw;

    /// <summary>Only available within a synchronous callback on the owning loop.</summary>
    public static Application? Current => AppLoop.Current?.Application;
    public AppLoop Loop { get; }
    public FrameScheduler Frames => driver.Scheduler;
    public PresentationController Presentation { get; }
    public Animation.TweenPlayer Tweens => driver.Tweens;
    public Diagnostics.RuntimeDiagnostics Diagnostics => driver.Diagnostics;
    public RenderContext Render => services.Render;
    /// <summary>Current drawable and logical bounds. A resize publishes a new immutable snapshot.</summary>
    public Viewport Viewport { get; private set; }
    public ResourceManager Resources => services.Resources;
    public Microphone Microphone => services.Microphone;
    public GameStorage? Storage => services.Storage;
    public SystemNotifications Notifications => services.Notifications;
    public SystemInteraction Interaction => services.Interaction;
    public Localization Localization => services.Localization;
    public FontCatalog Fonts => services.Fonts;
    public IRegistry Registry => services.Registry;
    public CursorService Cursor => services.Cursor;
    public UiManager UI => services.UI;
    public AccessibilitySession Narration => services.Narration;
    public SpeechPlatform Speech => services.Speech;
    public InputDispatcher Input => services.Input;
    public AudioService? Audio => services.Audio;
    public VideoService Videos => services.Videos;
    /// <summary>The unobscured part of the current window in logical game coordinates.</summary>
    public UiRect SafeAreaBounds => UI.Services.SafeAreaBounds;
    public bool IsActive { get; private set; } = true;
    public bool IsDisposed => state == State.Disposed;
    public bool RunWhenInactive
    {
        get => Presentation.RunWhenInactive;
        set { VerifyAlive(); Presentation.SetRunWhenInactive(value); }
    }
    public bool ExitRequested { get; private set; }

    protected Application(AppHostServices host, int updatesPerSecond = 60)
        : this(host, new FrameScheduleOptions { UpdatesPerSecond = updatesPerSecond }) { }

    protected Application(AppHostServices host, FrameScheduleOptions frameSchedule)
    {
        BclCompat.ThrowIfNull(host);
        BclCompat.ThrowIfNull(frameSchedule);
        Loop = host.Loop ?? new AppLoop();
        Loop.Attach(this);
        try
        {
            systemLanguageProvider = host.SystemLanguageProvider;
            services = new(host, Loop);
            Viewport = UI.Services.Viewport;
            driver = new(services, frameSchedule, OnUpdate, OnDraw);
            Presentation = new(this, host);
            beginDraw = host.Presentation?.BeginDraw;
        }
        catch (Exception error)
        {
            throw DisposalBatch.Preserve(error, AbortConstruction);
        }
    }

    /// <summary>Gets the current host UI language on the application thread, or "und" if the host has no language information.</summary>
    public string GetSystemLanguage()
    {
        VerifyAlive();
        string language = systemLanguageProvider?.Invoke()?.Trim();
        return string.IsNullOrEmpty(language) ? "und" : language.Replace('_', '-');
    }

    /// <summary>Selects a project language from the host UI preference using the project's registered tables and fallback policy.</summary>
    public bool SetLocalizationFromSystem(IReadOnlyDictionary<string, ResourceId[]> tablesByCulture,
        LocalizationFallback? fallback = null, System.Globalization.NumberFormatInfo? numberFormat = null) =>
        Localization.SetPreferredCulture([GetSystemLanguage()], tablesByCulture, fallback, numberFormat);

    public void Initialize()
    {
        VerifyAlive();
        if (state != State.Created || Loop.InCallback)
            throw new InvalidOperationException("Initialize the application exactly once, outside a lifecycle callback.");

        Execute(static (app, _) =>
        {
            app.state = State.Initializing;
            if (string.IsNullOrEmpty(app.Localization.Culture))
            {
                string language = app.GetSystemLanguage();
                if (LocalizationFallback.Normalize(language) is string tag && tag != "und")
                    app.Localization.SetCulture(language);
            }
            app.OnInitialize();
            app.state = State.Running;
        }, 0);
    }

    /// <summary>Pumps pending work, then runs at most one frame. Returns true if a frame is ready to present.</summary>
    public bool Tick(TimeSpan elapsed) => Tick(elapsed, pump: true);

    // Native loops that already dispatched a bounded snapshot for this iteration.
    internal bool TickAfterPump(TimeSpan elapsed) => Tick(elapsed, pump: false);

    // A paused embedded view may still get a fresh, empty framebuffer (for example on resize).
    // Do not poll input, run even a zero-duration variable update, or advance media.
    internal bool RedrawAfterPump()
    {
        VerifyAlive();
        if (state != State.Running || ExitRequested || Loop.InCallback || Loop.IsPumping) return false;
        try { Execute(static (app, _) => app.driver.Draw(), 0); }
        finally { if (!IsDisposed) Resources.EndPreloadFrame(Render.Memory.Pressure); }
        return !IsDisposed;
    }

    private bool Tick(TimeSpan elapsed, bool pump)
    {
        VerifyAlive();
        if (state != State.Running)
            throw new InvalidOperationException("Initialize the application before ticking.");
        BclCompat.ThrowIfLessThan(elapsed, TimeSpan.Zero);
        if (Loop.InCallback || Loop.IsPumping) return false;

        bool endFrame = true;
        try
        {
            if (pump && !ExitRequested) Loop.Pump();
            if (ExitRequested || (!IsActive && !RunWhenInactive)) return false;

            bool render = Presentation.Begin(elapsed);
            endFrame = render;
            TimeSpan drawElapsed = Presentation.AcceptElapsed(elapsed, render);
            if (render || Frames.Fixed)
            {
                if (render) beginDraw?.Invoke();
                Execute(static (app, frame) => app.driver.Run(frame.elapsed, frame.render, frame.drawElapsed),
                    (elapsed: Frames.Fixed ? elapsed : drawElapsed, render, drawElapsed));
                if (render && !IsDisposed) Presentation.Drew();
            }
            return render && !IsDisposed;
        }
        // Task pumps and update-only ticks do not restore a rendered frame's preload credit.
        finally { if (endFrame && !IsDisposed) Resources.EndPreloadFrame(Render.Memory.Pressure); }
    }

    public void SetActive(bool active)
    {
        VerifyAlive();
        if (IsActive == active) return;
        Execute(static (app, value) =>
        {
            app.IsActive = value;
            app.Presentation.ResetTiming(!value && !app.RunWhenInactive);
            app.driver.SetActive(value);
            app.OnActiveChanged(value);
        }, active);
    }

    public void Resize(int drawableWidth, int drawableHeight, int logicalWidth, int logicalHeight)
        => Resize(drawableWidth, drawableHeight, logicalWidth, logicalHeight, safeAreaInsets);

    /// <summary>Initial sizing may precede Initialize. Insets are in drawable pixels.</summary>
    public void Resize(int drawableWidth, int drawableHeight, int logicalWidth, int logicalHeight, UiThickness insets)
    {
        VerifyAlive();
        Execute(static (app, size) => app.ApplySize(size.drawableWidth, size.drawableHeight,
            size.logicalWidth, size.logicalHeight, size.insets),
            (drawableWidth, drawableHeight, logicalWidth, logicalHeight, insets));
    }

    private void ApplySize(int drawableWidth, int drawableHeight, int logicalWidth, int logicalHeight, UiThickness insets)
    {
        var options = ChooseScreenScale(Math.Max(1, drawableWidth), Math.Max(1, drawableHeight));
        var next = Viewport.Create(drawableWidth, drawableHeight, logicalWidth, logicalHeight, options);
        float scale = (float)Math.Max(next.Transform.ScaleX, next.Transform.ScaleY);
        if (scale != Resources.Selection.Scale) Resources.SetDisplay(scale, Resources.Selection.Quality);
        Input.BeforeViewportChange(Viewport);
        if (state == State.Running && (Viewport.PixelWidth != next.PixelWidth || Viewport.PixelHeight != next.PixelHeight))
            Presentation.DrawableChanged();
        Viewport = next;
        safeAreaInsets = insets;
        Render.SetOutput(next.Transform, next.ContentPixels, next.BarColor, next.EnclosingLogicalBounds);
        UI.Services.Viewport = next;
        UI.UpdateSafeArea(UiViewport.CalculateSafeArea(next, insets));
        UI.RefreshScreenViewports();
        OnResize();
    }

    /// <summary>Updates the window's edge insets, measured in drawable pixels.</summary>
    public void SetSafeAreaInsets(UiThickness insets)
    {
        VerifyAlive();
        if (safeAreaInsets == insets) return;
        Execute(static (app, value) =>
        {
            app.safeAreaInsets = value;
            if (app.UI.UpdateSafeArea(UiViewport.CalculateSafeArea(app.Viewport, value)))
                app.OnSafeAreaChanged();
        }, insets);
    }

    /// <summary>Finish the current frame and ask the host to exit.</summary>
    public void RequestExit()
    {
        VerifyAlive();
        ExitRequested = true;
    }

    protected virtual ScreenScaleOptions? ChooseScreenScale(int drawableWidth, int drawableHeight) => null;
    protected virtual void OnInitialize() { }
    protected virtual void OnUpdate(TimeSpan elapsed) { }
    protected abstract void OnDraw(DrawingContext graphics, double interpolation);
    protected virtual void OnActiveChanged(bool active) { }
    protected virtual void OnResize() { }
    /// <summary>Called when the safe area changes without a drawable resize.</summary>
    protected virtual void OnSafeAreaChanged() { }
    protected virtual void OnDispose() { }

    private void VerifyAlive()
    {
        Loop.VerifyAccess();
        BclCompat.ThrowIfDisposed(state >= State.Disposing, this);
    }

    private void Execute<T>(Action<Application, T> callback, T argument)
    {
        using var scope = Loop.Enter();
        Loop.BeginCallback();
        try
        {
            try { callback(this, argument); }
            catch
            {
                Loop.CloseQueue();
                throw;
            }
            finally { Loop.EndCallback(); }
        }
        catch (Exception error)
        {
            Exception failure = DisposalBatch.Preserve(error, () => DisposeCore(true));
            if (ReferenceEquals(error, failure)) throw;
            throw failure;
        }
        if (disposeRequested) DisposeCore(true);
    }

    public void Dispose()
    {
        Loop.VerifyAccess();
        if (state >= State.Disposing) return;
        if (Loop.InCallback)
        {
            // Never tear down the renderer while the driver is recording a frame.
            disposeRequested = true;
            Loop.CloseQueue();
            driver.RequestStop();
            ExitRequested = true;
            return;
        }
        DisposeCore(true);
    }

    internal void AbortConstruction() => DisposeCore(false);

    private void DisposeCore(bool notify)
    {
        if (state >= State.Disposing) return;
        using var scope = Loop.Enter();
        state = State.Disposing;
        Presentation?.ResetTiming(suspended: true);
        services?.Input?.Stop();
        ExitRequested = true;
        DisposalBatch cleanup = new();
        cleanup.Run(Loop.Stop);
        if (driver != null) cleanup.Run(driver.Tweens.CancelAll);
        if (notify) cleanup.Run(OnDispose);
        if (driver != null) cleanup.Run(driver.Diagnostics.Release);
        services?.Release(cleanup);
        cleanup.Run(Loop.Detach);
        state = State.Disposed;
        cleanup.ThrowIfFailed("Application cleanup failed.");
    }
}
