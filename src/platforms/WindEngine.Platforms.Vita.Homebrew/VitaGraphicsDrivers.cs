using WindEngine.Graphics.Gxm;
using WindEngine.Graphics.Rendering;

namespace WindEngine.Platforms.Vita.Homebrew;

/// <summary>Owns a driver and its Vita display and system dialog submission hooks.</summary>
public sealed class VitaGraphicsBackend : IDisposable
{
    private readonly Action present;
    private readonly Action presentDialog;
    private readonly Action shutdown;
    private bool disposed;

    public IGraphicsDriver Driver { get; }

    public VitaGraphicsBackend(IGraphicsDriver driver, Action present, Action presentDialog, Action? shutdown = null)
    {
        Driver = driver ?? throw new ArgumentNullException(nameof(driver));
        this.present = present ?? throw new ArgumentNullException(nameof(present));
        this.presentDialog = presentDialog ?? throw new ArgumentNullException(nameof(presentDialog));
        this.shutdown = shutdown;
    }

    public void Present() => present();
    public void PresentDialog() => presentDialog();

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        try { Driver.Dispose(); }
        finally { shutdown?.Invoke(); }
    }
}

/// <summary>Auto selects the first registered backend. Creation failures propagate to the caller.</summary>
public sealed class VitaGraphicsDrivers
{
    private readonly Dictionary<GraphicsBackend, Func<IGraphicsDriverHost, VitaGraphicsBackend>> factories = new();
    private GraphicsBackend first;

    public VitaGraphicsDrivers Register(GraphicsBackend backend, Func<IGraphicsDriverHost, VitaGraphicsBackend> factory)
    {
        if (backend == GraphicsBackend.Auto)
            throw new ArgumentException("Register a concrete backend.", nameof(backend));
        factories.Add(backend, factory ?? throw new ArgumentNullException(nameof(factory)));
        if (factories.Count == 1) first = backend;
        return this;
    }

    public VitaGraphicsBackend Create(IGraphicsDriverHost host, GraphicsBackend requested)
    {
        ArgumentNullException.ThrowIfNull(host);
        var key = requested == GraphicsBackend.Auto ? first : requested;
        if (!factories.TryGetValue(key, out var factory))
            throw new NotSupportedException($"Vita graphics backend {key} is not registered.");
        return factory(host) ?? throw new InvalidOperationException($"Vita graphics factory {key} returned null.");
    }

    public static VitaGraphicsDrivers CreateDefault() => new VitaGraphicsDrivers().Register(GraphicsBackend.Gxm, static _ =>
    {
        var driver = new GxmGraphicsDriver();
        return new(driver, driver.Present, driver.PresentDialog);
    });
}
