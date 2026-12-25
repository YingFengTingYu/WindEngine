using System.Runtime.InteropServices;
using WindEngine.App;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using WindEngine.Textures;
using static WindEngine.Graphics.Direct3D8.D3D8Native;

namespace WindEngine.Graphics.Direct3D8;

/// <summary>Optional restrictions for testing the fixed-function renderer against older hardware.</summary>
public sealed class D3D8CompatibilityOptions
{
    public bool ForcePowerOfTwo { get; init; }
    public bool DisableVertexBuffers { get; init; }
    public bool DisableRenderTargets { get; init; }
    public bool Force16BitTextures { get; init; }
    public int MaxPrimitivesPerBatch { get; init; } = int.MaxValue;
}

/// <summary>Windowed Direct3D 8 / 8.1 HAL renderer using pretransformed vertices and one texture stage.</summary>
public sealed unsafe partial class D3D8GraphicsDriver : GraphicsImageAccess, IPresentationBackend, IGraphicsDriver, IGraphicsDeviceFeatureSource,
    IGraphicsProfileSource, IGraphicsBudgetSource, IAssetTextureDriver, IAssetTextureMipLimit
{
    PresentationSupport IPresentationBackend.ApplyPresentation(PresentMode mode) =>
        PresentationSupport.System("Windowed D3D8 uses the default presentation interval.");

    private readonly IGraphicsDriverHost host;
    private readonly D3D8CompatibilityOptions options;
    private readonly HashSet<int> formats = new();
    private readonly HashSet<SurfaceImage> images = new();
    private nint library, api, device, screen, buffer;
    private nint swapChain, swapSurface;
    private Caps caps;
    private TextureCapabilities limits;
    private bool disposed, scene, lost, needsResize, supportsTargets;
    private int displayFormat, targetFormat, batchLimit;
    private SurfaceImage target;
    private uint version;

    public D3D8GraphicsDriver(IGraphicsDriverHost host, D3D8CompatibilityOptions? options = null)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.options = options ?? new();
        if (this.options.MaxPrimitivesPerBatch < 1) throw new ArgumentOutOfRangeException(nameof(options));
        if (host.WindowHandle == 0) throw new ArgumentException("Direct3D 8 requires a window handle.", nameof(host));
        RenderDevice = new BatchDevice(this);
        try
        {
            if (host.IsRenderThread) Initialize();
            else host.InvokeOnRenderThread(Initialize);
        }
        catch { Dispose(); throw; }
    }

    public RenderDevice RenderDevice { get; }
    public RenderContext? Context => RenderDevice.Context;
    protected internal override bool IsDisposed => disposed;
    public int BackBufferWidth { get; private set; }
    public int BackBufferHeight { get; private set; }
    public int DisplayWidth => host.DisplayWidth;
    public int DisplayHeight => host.DisplayHeight;
    public int ViewportWidth => target?.PixelWidth ?? BackBufferWidth;
    public int ViewportHeight => target?.PixelHeight ?? BackBufferHeight;
    public int PreferredBackBufferWidth { get; private set; }
    public int PreferredBackBufferHeight { get; private set; }
    public bool CanToggleFullScreen => host.CanToggleFullScreen;
    public bool IsFullScreen => host.IsFullScreen;
    GraphicsDeviceCapabilities IGraphicsDeviceFeatureSource.DeviceCapabilities => new(GraphicsFeature.None, GraphicsDeviceCapabilities.Direct3DQueries);
    public bool SupportsRenderEffects => false;
    public int MaxColorTargets => supportsTargets ? 1 : 0;
    public int MaxAssetTextureWidth => limits.MaxWidth;
    public int MaxAssetTextureHeight => limits.MaxHeight;
    public void SetFullScreen(bool fullScreen) => host.SetFullScreen(fullScreen);
    public void ToggleFullScreen() => host.ToggleFullScreen();
    public void SetHardwareModeSwitch(bool hardwareModeSwitch) { }
    public void SetSupportedOrientations(RenderDisplayOrientation supportedOrientations) { }

    public void SetPreferredBackBufferSize(int width, int height)
    {
        PreferredBackBufferWidth = Math.Max(1, width);
        PreferredBackBufferHeight = Math.Max(1, height);
    }

    public void ApplyScreenChanges()
    {
        if (!IsFullScreen) host.SetPreferredWindowSize(PreferredBackBufferWidth, PreferredBackBufferHeight);
    }

    GraphicsProfile IGraphicsProfileSource.Profile => new(limits.Npot, FixedFunction: true, NoTargets: !supportsTargets,
        NoMeshes: true, NoMsaa: true, SquareOnly: limits.SquareOnly, PowerOfTwoTargets: limits.PowerOfTwoTargets,
        Submission: buffer != 0 ? GeometrySubmission.DynamicBuffers : GeometrySubmission.UserPrimitives,
        MaxPrimitivesPerBatch: batchLimit, MaxAspectRatio: limits.MaxAspectRatio);

    GraphicsBudgetEstimate IGraphicsBudgetSource.EstimateBudget(long trackedBytes)
    {
        if (disposed || lost) return default;
        uint free = host.IsRenderThread ? Available(device) : host.InvokeOnRenderThread(() => Available(device));
        return free is 0 or uint.MaxValue ? default : GraphicsBudgetEstimate.FromAvailable(trackedBytes, free);
    }

    private Presentation Parameters()
    {
        displayFormat = DisplayFormat(api);
        return new Presentation
        {
            Width = Math.Max(1, host.BackBufferWidth), Height = Math.Max(1, host.BackBufferHeight),
            Window = host.WindowHandle, Format = displayFormat, Count = 1, SwapEffect = 1, Windowed = 1
        };
    }

    private void Initialize()
    {
        api = Open(out library, out version);
        var parameters = Parameters();
        device = CreateDevice(api, parameters);
        caps = GetCaps(device);
        if ((caps.SourceBlend & 0x2) == 0 || (caps.DestinationBlend & 0x20) == 0)
            throw new NotSupportedException("Direct3D 8 requires ONE / INVSRCALPHA blending for 2D.");
        bool pot = (caps.Texture & 2) != 0;
        limits = new(caps.MaxWidth, caps.MaxHeight, options.ForcePowerOfTwo ? FeatureSupport.Emulated :
            !pot ? FeatureSupport.Native : (caps.Texture & 0x100) != 0 && CanClamp
                ? FeatureSupport.Limited : FeatureSupport.Emulated,
            (caps.Texture & 0x20) != 0, pot, caps.MaxAspect);
        foreach (int format in new[] { Argb, Argb4444, Rgb565, Argb1555, Dxt1, Dxt3, Dxt5, Ati1, Ati2 })
            if (Supports(api, displayFormat, 0, format) && !(options.Force16BitTextures && format == Argb))
                formats.Add(format);
        if (!formats.Contains(Argb) && !formats.Contains(Argb4444))
            throw new NotSupportedException("Direct3D 8 requires a writable alpha texture format.");
        targetFormat = Supports(api, displayFormat, 1, Argb) ? Argb :
            Supports(api, displayFormat, 1, Argb4444) ? Argb4444 : 0;
        supportsTargets = !options.DisableRenderTargets && targetFormat != 0;
        batchLimit = Math.Max(1, (int)Math.Min(caps.MaxPrimitives, (uint)Math.Min(options.MaxPrimitivesPerBatch, 4096)));
        vertices = new Vertex[batchLimit * 3];
        SetPreferredBackBufferSize(parameters.Width, parameters.Height);
        RestoreDevice(parameters);
    }

    private bool CanClamp => (caps.Address & 4) != 0;

    private void RestoreDevice(Presentation parameters)
    {
        BackBufferWidth = parameters.Width;
        BackBufferHeight = parameters.Height;
        screen = CurrentTarget(device);
        if (!options.DisableVertexBuffers) buffer = TryCreateBuffer(device, vertices.Length * sizeof(Vertex));
        State(device, 7, 0);     // ZENABLE
        State(device, 22, 1);    // CULL_NONE
        State(device, 137, 0);   // LIGHTING
        SetFormat(device);
        Stage(device, 1, 4);     // MODULATE texture * diffuse for color and alpha
        Stage(device, 2, 2);
        Stage(device, 3, 0);
        Stage(device, 4, 4);
        Stage(device, 5, 2);
        Stage(device, 6, 0);
        if (CanClamp)
        {
            Stage(device, 13, 3);    // CLAMP
            Stage(device, 14, 3);
        }
        foreach (var image in images)
            if (image.IsRenderTarget) image.RestoreTarget();
        BindTarget(target);
        needsResize = lost = false;
    }

    private void BindTarget(SurfaceImage next)
    {
        Texture(device, 0);
        Target(device, next?.Level ?? (swapSurface != 0 ? swapSurface : screen),
            next?.PixelWidth ?? BackBufferWidth, next?.PixelHeight ?? BackBufferHeight);
        target = next;
    }

    public void OnClientSizeChanged()
    {
        if (disposed) return;
        if (!host.IsRenderThread) { host.InvokeOnRenderThread(OnClientSizeChanged); return; }
        if (host.BackBufferWidth < 1 || host.BackBufferHeight < 1) return;
        needsResize = host.BackBufferWidth != BackBufferWidth || host.BackBufferHeight != BackBufferHeight;
        if (needsResize && !scene && !lost) Resize();
    }

    private void Resize()
    {
        if (host.BackBufferWidth < 1 || host.BackBufferHeight < 1) return;
        EndScene();
        // Keep the implicit back buffer for Reset. Changing only the presentation chain
        // leaves every offscreen surface, including the current drawing target, intact.
        int previousFormat = displayFormat;
        var parameters = Parameters();
        if (parameters.Format != previousFormat) { ResetDevice(); return; }
        int hr = CreateSwapChain(device, parameters, out var chain, out var surface);
        try
        {
            if (hr is DeviceLost or DeviceNotReset) { lost = true; return; }
            if (hr >= 0)
            {
                if (target == null) Target(device, surface, parameters.Width, parameters.Height);
                ReleasePresentation();
                swapChain = chain;
                swapSurface = surface;
                chain = surface = 0;
                BackBufferWidth = parameters.Width;
                BackBufferHeight = parameters.Height;
                needsResize = false;
                return;
            }
        }
        finally
        {
            Release(ref surface);
            Release(ref chain);
        }
        // A legacy adapter may reject a second chain. Retain the original reset path.
        ResetDevice();
    }

    private void ReleasePresentation()
    {
        Release(ref swapSurface);
        Release(ref swapChain);
    }

    private void ResetDevice()
    {
        EndScene();
        var pool = Context?.RenderTargets;
        pool?.BeginDeviceReset();
        var parameters = Parameters();
        // Preserve owned targets on a planned reset. Temporary targets are always redrawable.
        if (!lost && screen != 0)
        {
            Texture(device, 0);
            SetSurface(device, screen);
            foreach (var image in images)
                if (image.IsRenderTarget && pool?.IsBorrowed(image) != true) image.SaveTarget();
        }
        if (buffer != 0) Stream(device, 0, 0);
        Release(ref buffer);
        ReleasePresentation();
        Release(ref screen);
        foreach (var image in images)
            if (image.IsRenderTarget) image.ReleaseHandles();
        int hr = Reset(device, parameters);
        if (hr is DeviceLost or DeviceNotReset) { lost = true; return; }
        Check(hr, "Reset");
        RestoreDevice(parameters);
        pool?.EndDeviceReset();
    }

    private void CheckDevice()
    {
        if (lost)
        {
            int status = CooperativeLevel(device);
            if (status == DeviceLost) return;
            if (status != DeviceNotReset) Check(status, "TestCooperativeLevel");
            ResetDevice();
        }
        else if (needsResize) Resize();
    }

    public void Present()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!host.IsRenderThread) { host.InvokeOnRenderThread(Present); return; }
        EndScene();
        if (lost) return;
        int hr = swapChain != 0 ? PresentSwapChain(swapChain) : D3D8Native.Present(device);
        if (hr is DeviceLost or DeviceNotReset) { lost = true; return; }
        Check(hr, "Present");
    }

    public void Dispose()
    {
        if (disposed) return;
        if (!host.IsRenderThread) { host.InvokeOnRenderThread(Dispose); return; }
        disposed = true;
        count = 0;
        if (scene) { try { End(device); } catch (InvalidOperationException) { } }
        foreach (var image in new List<SurfaceImage>(images)) image.Dispose();
        Release(ref buffer);
        ReleasePresentation();
        Release(ref screen);
        Release(ref device);
        Release(ref api);
        if (library != 0) NativeLibrary.Free(library);
        library = 0;
    }
}
