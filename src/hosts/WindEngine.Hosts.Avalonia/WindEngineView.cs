using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using WindEngine.App;
using WindEngine.App.Storage;
using WindEngine.Input;
using WindEngine.UI.Geometry;
using GameApplication = WindEngine.App.Application;

namespace WindEngine.Hosts.Avalonia;

/// <summary>Hosts one game in an Avalonia OpenGL surface. Use the control from its UI thread.</summary>
public partial class WindEngineView : OpenGlControlBase
{
    public static readonly StyledProperty<int> LogicalWidthProperty =
        AvaloniaProperty.Register<WindEngineView, int>(nameof(LogicalWidth), 960, validate: value => value > 0);
    public static readonly StyledProperty<int> LogicalHeightProperty =
        AvaloniaProperty.Register<WindEngineView, int>(nameof(LogicalHeight), 540, validate: value => value > 0);

    private Func<AppHostServices, GameApplication>? factory;
    private AvaloniaHost? host;
    private Cursor? gameCursor;
    private Visual[] ancestors = [];
    private bool stopping;
    internal MemoryRegistry Preferences { get; } = new();

    public int LogicalWidth
    {
        get => GetValue(LogicalWidthProperty);
        set => SetValue(LogicalWidthProperty, value);
    }

    public int LogicalHeight
    {
        get => GetValue(LogicalHeightProperty);
        set => SetValue(LogicalHeightProperty, value);
    }

    public bool IsRunning => host != null && !stopping;
    public bool IsPaused { get; private set; }

    /// <summary>Raised on the UI thread after initialization, including following a reattachment.</summary>
    public event EventHandler? Started;
    /// <summary>Raised when the game exits or Stop completes. The containing window remains open.</summary>
    public event EventHandler? Stopped;

    public WindEngineView()
    {
        Focusable = true;
        TextInputMethodClientRequested += (_, e) =>
        {
            if (Input != null && host?.Text is { Enabled: true } text) e.Client = text;
        };
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        // IsEffectivelyVisibleChanged is internal to Avalonia. An ancestor can hide the
        // view without changing the view's own IsVisible or detaching it.
        ancestors = this.GetVisualAncestors().ToArray();
        foreach (var visual in ancestors) visual.PropertyChanged += AncestorChanged;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        foreach (var visual in ancestors) visual.PropertyChanged -= AncestorChanged;
        ancestors = [];
        base.OnDetachedFromVisualTree(e);
        if (stopping) Finish();
    }

    private void AncestorChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == IsVisibleProperty || e.Property == Window.WindowStateProperty)
            RequestNextFrameRendering();
        if (e.Property == WindowBase.IsActiveProperty && sender is Window { IsActive: false })
        {
            ReleasePointers();
            Input?.Reset();
        }
    }

    /// <summary>Registers a factory for the first visible GL frame. Detaching releases the game.
    /// Reattaching or recovering a lost context constructs a fresh instance from this factory.</summary>
    public void Start(Func<AppHostServices, GameApplication> createApp)
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(createApp);
        if (factory != null) throw new InvalidOperationException("The view already has a game.");
        factory = createApp;
        IsPaused = false;
        RequestNextFrameRendering();
    }

    /// <summary>Releases the game on the next GL callback and forgets its factory.</summary>
    public void Stop()
    {
        VerifyAccess();
        if (factory == null || stopping) return;
        if (host == null) Finish();
        else
        {
            stopping = true;
            RequestNextFrameRendering();
        }
    }

    public void Pause()
    {
        VerifyAccess();
        if (factory == null || IsPaused) return;
        IsPaused = true;
        RequestNextFrameRendering();
    }

    public void Resume()
    {
        VerifyAccess();
        if (!IsPaused) return;
        IsPaused = false;
        RequestNextFrameRendering();
    }

    /// <summary>Queues work for the game loop with this view's GL context current, even when paused.</summary>
    public Task InvokeAsync(Action<GameApplication> action, CancellationToken cancellationToken = default)
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(action);
        if (host == null || stopping) throw new InvalidOperationException("Wait for the view's Started event.");
        var game = host.Game;
        return game.Loop.InvokeAsync(() => action(game), cancellationToken);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == LogicalWidthProperty || change.Property == LogicalHeightProperty || change.Property == IsVisibleProperty)
            RequestNextFrameRendering();
    }

    private void Wake() => Dispatcher.Post(() =>
    {
        if (host != null) RequestNextFrameRendering();
    }, DispatcherPriority.Render);

    internal double Scaling => TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;

    // The window may already have applied padding, or the game may occupy only part of it.
    private UiThickness GetSafeArea(double scale)
    {
        var top = TopLevel.GetTopLevel(this);
        if (top?.InsetsManager?.SafeAreaPadding is not { } padding || padding == default ||
            this.TranslatePoint(default, top) is not { } origin) return default;
        float Inset(double value, double limit) => (float)(Math.Clamp(value, 0, limit) * scale);
        return new(Inset(padding.Left - origin.X, Bounds.Width), Inset(padding.Top - origin.Y, Bounds.Height),
            Inset(origin.X + Bounds.Width - top.ClientSize.Width + padding.Right, Bounds.Width),
            Inset(origin.Y + Bounds.Height - top.ClientSize.Height + padding.Bottom, Bounds.Height));
    }

    public override void Render(global::Avalonia.Media.DrawingContext context)
    {
        // The GL child visual alone has no Avalonia drawing geometry for pointer hit testing.
        context.FillRectangle(global::Avalonia.Media.Brushes.Transparent, new global::Avalonia.Rect(Bounds.Size));
        base.Render(context);
    }

    protected override void OnOpenGlRender(GlInterface gl, int fb)
    {
        if (factory == null || stopping)
        {
            if (stopping) Finish();
            gl.ClearColor(0, 0, 0, 0);
            gl.Clear(GlConsts.GL_COLOR_BUFFER_BIT);
            return;
        }

        bool visible = IsEffectivelyVisible && Bounds.Width > 0 && Bounds.Height > 0 &&
            TopLevel.GetTopLevel(this) is not Window { WindowState: WindowState.Minimized };
        bool active = visible && !IsPaused;
        if (!active) ReleasePointers();
        if (!active && host == null) return;

        // Match OpenGlControlBase.GetPixelSize (truncation, including fractional scale factors).
        double scale = Scaling;
        int width = Math.Max(1, (int)(Bounds.Width * scale));
        int height = Math.Max(1, (int)(Bounds.Height * scale));
        bool starting = host == null;
        try
        {
            host ??= new AvaloniaHost(this, gl, GlVersion.Type == GlProfileType.OpenGLES, (uint)fb,
                width, height, factory, SetCursor, Wake);
            host.Frame((uint)fb, width, height, LogicalWidth, LogicalHeight, GetSafeArea(scale), visible, IsPaused);
        }
        catch (Exception error)
        {
            throw DisposalBatch.Preserve(error, Finish);
        }

        if (host.Game.ExitRequested || host.Game.IsDisposed || stopping)
        {
            Finish();
            return;
        }
        if (active) RequestNextFrameRendering();
        if (starting) Started?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnOpenGlDeinit(GlInterface gl) => Release(false);
    protected override void OnOpenGlLost()
    {
        Release(true);
        if (stopping) Finish();
    }

    private void Finish()
    {
        factory = null;
        stopping = false;
        IsPaused = false;
        Release(false);
        Stopped?.Invoke(this, EventArgs.Empty);
    }

    private void Release(bool lost)
    {
        var session = host;
        host = null;
        try
        {
            if (lost) session?.ContextLost();
            else session?.Dispose();
        }
        finally
        {
            ReleasePointers();
            if (gameCursor != null)
            {
                ClearValue(CursorProperty);
                gameCursor.Dispose();
                gameCursor = null;
            }
        }
    }

    private void SetCursor(CursorRequest request)
    {
        Cursor next;
        if (!request.Png.IsEmpty)
        {
            using var data = new MemoryStream(request.Png.ToArray());
            using var bitmap = new Bitmap(data);
            var size = new PixelSize(request.Width, request.Height);
            using var scaled = bitmap.PixelSize == size ? null : bitmap.CreateScaledBitmap(size);
            next = new Cursor(scaled ?? bitmap, new PixelPoint(request.HotSpotX, request.HotSpotY));
        }
        else
        {
            next = new Cursor(request.Type switch
            {
                MouseCursorType.Link => StandardCursorType.Hand,
                MouseCursorType.Text => StandardCursorType.Ibeam,
                _ => StandardCursorType.Arrow
            });
        }
        Cursor = next;
        gameCursor?.Dispose();
        gameCursor = next;
    }
}
