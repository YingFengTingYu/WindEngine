using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using WindEngine.Textures.Pixels;
using static WindEngine.Graphics.Gnm.GnmNative;

namespace WindEngine.Graphics.Gnm;

/// <summary>Single-threaded OpenOrbis renderer. Call Present after drawing a frame.</summary>
public sealed unsafe partial class GnmGraphicsDriver : GraphicsImageAccess, IGraphicsDriver, IGraphicsProfileSource,
    IMultisampleRenderTargetDriver, IGraphicsBudgetSource
{
    private const int DisplayPixelsX = 1280, DisplayPixelsY = 720;
    private const int BatchSize = 12288; // 2,048 quads
    private readonly nint device;
    private readonly int renderThread = Environment.CurrentManagedThreadId;
    private readonly HashSet<Surface> images = new();
    private readonly GnmVertex[] batch = new GnmVertex[BatchSize];
    private Surface target, secondTarget, source, detail;
    private Transform2D? camera;
    private GnmScissor? scissor;
    private int count, mode;
    private bool linear, immediate, disposed;

    public GnmGraphicsDriver() : this(DisplayPixelsX, DisplayPixelsY) { }

    /// <summary>Choose the VideoOut scanout at startup. Supported sizes are 1280×720 and 1920×1080.</summary>
    public GnmGraphicsDriver(int outputWidth, int outputHeight)
    {
        if ((outputWidth, outputHeight) is not ((1280, 720) or (1920, 1080)))
            throw new ArgumentException("Choose 1280×720 or 1920×1080 for GNM VideoOut.");
        PreferredBackBufferWidth = BackBufferWidth = outputWidth;
        PreferredBackBufferHeight = BackBufferHeight = outputHeight;
        RenderDevice = new Device(this);
        compute = new Compute(this);
        Check(Open(outputWidth, outputHeight, out device), "open");
    }

    GraphicsProfile IGraphicsProfileSource.Profile => new(FeatureSupport.Native, ShaderPipeline: true,
        MaxPrimitivesPerBatch: BatchSize / 3);
    public RenderDevice RenderDevice { get; }
    public RenderContext? Context => RenderDevice.Context;
    protected internal override bool IsDisposed => disposed;
    public int BackBufferWidth { get; }
    public int BackBufferHeight { get; }
    public int DisplayWidth => BackBufferWidth;
    public int DisplayHeight => BackBufferHeight;
    public int ViewportWidth => target?.PixelWidth ?? BackBufferWidth;
    public int ViewportHeight => target?.PixelHeight ?? BackBufferHeight;
    public int PreferredBackBufferWidth { get; private set; }
    public int PreferredBackBufferHeight { get; private set; }
    public bool IsFullScreen => true;
    public bool SupportsRenderEffects => true;
    public int MaxColorTargets => 2;

    /// <summary>Direct memory is shared with the runtime. The largest block measures contiguous space only.</summary>
    public (long CapacityBytes, long? LargestFreeBlockBytes) GetDirectMemoryInfo()
    {
        CheckRenderThread();
        int status = DirectMemory(out long capacity, out long largest);
        return (Math.Max(0, capacity), status == 0 ? largest : null);
    }

    GraphicsBudgetEstimate IGraphicsBudgetSource.EstimateBudget(long trackedBytes)
    {
        if (disposed || Environment.CurrentManagedThreadId != renderThread) return default;
        var (capacity, largest) = GetDirectMemoryInfo();
        // Avoid promising the entire shared pool to automatic texture residency.
        // The contiguous range already excludes scanout, command buffers and GC.
        var shared = GraphicsBudgetEstimate.FromSharedLimit(capacity);
        if (shared.Bytes <= 0 || largest is not long bytes) return shared;
        var available = GraphicsBudgetEstimate.FromAvailable(trackedBytes, bytes, capacity);
        // A zero estimate would cause GraphicsMemory to select its generic fallback.
        return available.Bytes < shared.Bytes ? available with { Bytes = Math.Max(1, available.Bytes) } : shared;
    }

    // VideoOut has a fixed scanout size. RenderContext handles logical resolution.
    public void SetPreferredBackBufferSize(int width, int height)
    {
        ValidateSize(width, height);
        PreferredBackBufferWidth = width;
        PreferredBackBufferHeight = height;
    }

    public void ApplyScreenChanges() => ObjectDisposedException.ThrowIf(disposed, this);
    public void SetFullScreen(bool fullScreen)
    {
        if (!fullScreen) throw new NotSupportedException("VideoOut requires fullscreen.");
    }
    public void ToggleFullScreen() => SetFullScreen(false);
    public void SetHardwareModeSwitch(bool enabled)
    {
        if (enabled) throw new NotSupportedException("VideoOut owns the display mode.");
    }
    public void SetSupportedOrientations(RenderDisplayOrientation orientations)
    {
        if (orientations != RenderDisplayOrientation.Default &&
            (orientations & (RenderDisplayOrientation.LandscapeLeft | RenderDisplayOrientation.LandscapeRight)) == 0)
            throw new NotSupportedException("VideoOut requires landscape orientation.");
    }

    private sealed class Surface : DeviceImage
    {
        internal readonly nint Handle;
        internal readonly bool Immutable;
        internal bool StorageImage { get; init; }

        internal Surface(GnmGraphicsDriver owner, int width, int height, bool renderTarget,
            GnmFormat format = GnmFormat.Rgba8, ReadOnlySpan<byte> bytes = default, ReadOnlySpan<int> offsets = default,
            bool multisample = false)
            : base(owner, width, height, renderTarget, multisample)
        {
            try
            {
                Immutable = !offsets.IsEmpty;
                if (multisample)
                {
                    int status = CreateScene(owner.device, width, height, out Handle, out ulong storage);
                    if (status == -2) throw new OutOfMemoryException("Could not allocate a GNM multisample target.");
                    Check(status, "create scene");
                    // DeviceImage counts four samples plus the resolved color.
                    SetStorageBytes(checked((long)storage));
                }
                else if (Immutable)
                {
                    ulong storage;
                    fixed (byte* data = bytes)
                    fixed (int* levels = offsets)
                        Check(CreateTexture(owner.device, width, height, format, data, bytes.Length, levels,
                            offsets.Length, out Handle, out storage), "upload texture");
                    SetStorageBytes(checked((long)storage));
                }
                else
                {
                    Check(GnmNative.CreateImage(owner.device, width, height, out Handle), "create image");
                    // The native allocator rounds each row to 64 texels and each mapping to 16 KiB.
                    long allocation = ((width + 63) & ~63) * 4L * height;
                    SetStorageBytes((allocation + 16383) & ~16383L);
                }
                owner.images.Add(this);
            }
            catch
            {
                SetStorageBytes(0);
                if (Handle != 0) FreeImage(owner.device, Handle);
                throw;
            }
        }

        protected override void ReleaseResource()
        {
            var owner = (GnmGraphicsDriver)GraphicsDriver;
            owner.images.Remove(this);
            if (owner.disposed) return; // Close releases all remaining native mappings.
            if (this == owner.target || this == owner.secondTarget || this == owner.source || this == owner.detail)
                owner.FlushDraws();
            if (this == owner.source) owner.source = null;
            if (this == owner.detail) owner.detail = null;
            if (this == owner.target) owner.target = null;
            if (this == owner.secondTarget) owner.secondTarget = null;
            Check(FreeImage(owner.device, Handle), "free image");
        }
    }

    public override DeviceImage CreateImage(int width, int height)
    {
        ValidateSize(width, height);
        return new Surface(this, width, height, false);
    }

    public DeviceImage CreateRenderTarget(int width, int height)
    {
        ValidateSize(width, height);
        return new Surface(this, width, height, true);
    }

    DeviceImage IMultisampleRenderTargetDriver.TryCreateMultisampleRenderTarget(int width, int height)
    {
        ValidateSize(width, height);
        try { return new Surface(this, width, height, true, multisample: true); }
        catch (OutOfMemoryException) { return null; }
    }

    public DeviceImage CreateImage(ReadOnlySpan<ushort> pixels, int width, int height, PixelFormat format)
    {
        ValidateSize(width, height);
        var rgba = PixelConverter.ExpandPackedPixels(pixels, width, height, format);
        var image = CreateImage(width, height);
        try
        {
            WriteDeviceImage(image, new Rect(0, 0, width, height), rgba);
            return image;
        }
        catch
        {
            image.Dispose();
            throw;
        }
    }

    private Span<byte> Pixels(Surface surface, out int pitch)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (surface?.Immutable == true)
            throw new NotSupportedException("BC and mipmapped textures are immutable. Draw to RGBA8 for readback.");
        // First enqueue ordered draws which reference this image. The native map waits
        // only for referenced images, so unrelated atlas uploads do not stall the GPU.
        if (surface == source || surface == target || surface == detail || surface == secondTarget) FlushDraws();
        Check(Map(device, surface?.Handle ?? 0, out nint address, out pitch), "map image");
        return new Span<byte>((void*)address, checked(pitch * (surface?.PixelHeight ?? BackBufferHeight) * 4));
    }

    protected override void ReadDeviceImage(DeviceImage image, Rect region, int[] data)
    {
        var pixels = Pixels((Surface)image, out int pitch);
        CopyReadback(region, data, pitch, pixels);
    }

    protected override void WriteDeviceImage(DeviceImage image, Rect region, Array data)
    {
        var pixels = Pixels((Surface)image, out int pitch);
        ImagePixels.CopyUpload(data, region, pitch, pixels);
    }

    /// <summary>Read the current frame before Present. Pixels are top-down packed ABGR.</summary>
    public void ReadBackBuffer(Span<int> pixels)
    {
        var rgba = Pixels(null, out int pitch);
        CopyReadback(new Rect(0, 0, BackBufferWidth, BackBufferHeight), pixels, pitch, rgba);
    }

    public void BeginFrame(int drawMode, RenderSortMode sortMode, RenderRasterizerMode rasterizerMode, Transform2D? transform)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (rasterizerMode is not (RenderRasterizerMode.Default or RenderRasterizerMode.Scissor))
            throw new ArgumentOutOfRangeException(nameof(rasterizerMode));
        camera = transform;
        immediate = sortMode == RenderSortMode.Immediate;
        Context.SpriteBatchBegan = true;
    }

    public void FlushDraws()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (count != 0)
        {
            int submitted = count;
            count = 0;
            var program = mode < 0 ? null : selected;
            var rect = scissor.GetValueOrDefault();
            fixed (GnmVertex* vertices = batch)
            fixed (float* data = program?.Constants)
            {
                Check(DrawMaterial(device, target?.Handle ?? 0, source.Handle, vertices, submitted, mode,
                    linear ? 1 : 0, program?.Handle ?? 0, data, (program?.Constants.Length ?? 0) * sizeof(float),
                    scissor.HasValue ? &rect : null, detail?.Handle ?? 0,
                    program?.Dual == true ? secondTarget?.Handle ?? 0 : 0), "draw batch");
                // A clear or erase applies to every attachment, even without a custom shader.
                if (mode < 0 && secondTarget != null)
                    Check(DrawMaterial(device, secondTarget.Handle, source.Handle, vertices, submitted, mode,
                        linear ? 1 : 0, 0, null, 0, scissor.HasValue ? &rect : null, 0, 0), "clear second target");
            }
        }
        if (RenderDevice.Programs.TakeRetired())
            RenderEffectPrograms.Collect(programs, static key => key,
                program => Check(FreeProgram(device, program.Handle), "free WindFX program"));
    }

    public void EndFrame()
    {
        try { FlushDraws(); }
        finally
        {
            Context.SpriteBatchBegan = false;
            camera = null;
            immediate = false;
        }
    }

    public void Present()
    {
        FlushDraws();
        Check(GnmNative.Present(device), "present");
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        count = 0;
        try
        {
            selected = null;
            namedSource = namedDetail = null;
            programs.Clear();
            compute.DisposeResources();
            foreach (var mesh in meshes) mesh.Release();
            meshes.Clear();
            foreach (var image in new List<Surface>(images)) image.Dispose();
        }
        finally { Check(Close(device), "close"); }
    }
}
