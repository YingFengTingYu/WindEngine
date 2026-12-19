using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using WindEngine.Textures.Pixels;
using static WindEngine.Graphics.Gnm.GnmNative;

namespace WindEngine.Graphics.Gnm;

/// <summary>Single-threaded OpenOrbis renderer. Call Present after drawing a frame.</summary>
public sealed unsafe partial class GnmGraphicsDriver : GraphicsImageAccess, IGraphicsDriver, IGraphicsProfileSource
{
    private const int DisplayPixelsX = 1280, DisplayPixelsY = 720;
    private const int BatchSize = 12288; // 2,048 quads
    private readonly nint device;
    private readonly HashSet<Surface> images = new();
    private readonly GnmVertex[] batch = new GnmVertex[BatchSize];
    private Surface target, source;
    private Transform2D? camera;
    private int count, mode;
    private bool linear, immediate, disposed;

    public GnmGraphicsDriver()
    {
        RenderDevice = new Device(this);
        Check(Open(out device), "open");
    }

    GraphicsProfile IGraphicsProfileSource.Profile => new(FeatureSupport.Native, ShaderPipeline: true,
        MaxPrimitivesPerBatch: BatchSize / 3);
    public RenderDevice RenderDevice { get; }
    public RenderContext Context => RenderDevice.Context;
    protected internal override bool IsDisposed => disposed;
    public int BackBufferWidth => DisplayPixelsX;
    public int BackBufferHeight => DisplayPixelsY;
    public int DisplayWidth => BackBufferWidth;
    public int DisplayHeight => BackBufferHeight;
    public int ViewportWidth => target?.PixelWidth ?? BackBufferWidth;
    public int ViewportHeight => target?.PixelHeight ?? BackBufferHeight;
    public int PreferredBackBufferWidth { get; private set; } = DisplayPixelsX;
    public int PreferredBackBufferHeight { get; private set; } = DisplayPixelsY;
    public bool IsFullScreen => true;
    public bool SupportsRenderEffects => true;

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
        internal readonly bool Compressed;

        internal Surface(GnmGraphicsDriver owner, int width, int height, bool renderTarget,
            GnmFormat format = GnmFormat.Rgba8, ReadOnlySpan<byte> blocks = default)
            : base(owner, width, height, renderTarget)
        {
            try
            {
                Compressed = format != GnmFormat.Rgba8;
                if (Compressed)
                {
                    ulong storage;
                    fixed (byte* data = blocks)
                        Check(CreateBc(owner.device, width, height, format, data, blocks.Length, out Handle, out storage),
                            "upload BC image");
                    SetStorageBytes(checked((long)storage));
                }
                else
                {
                    Check(GnmNative.CreateImage(owner.device, width, height, out Handle), "create image");
                    // The native allocator rounds each row to 64 texels and each mapping to 16 KiB.
                    long bytes = ((width + 63) & ~63) * 4L * height;
                    SetStorageBytes((bytes + 16383) & ~16383L);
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
            if (this == owner.target || this == owner.source) owner.FlushDraws();
            if (this == owner.source) owner.source = null;
            if (this == owner.target) owner.target = null;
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
        if (surface?.Compressed == true)
            throw new NotSupportedException("BC textures are immutable. Draw to an RGBA8 target for readback.");
        // First enqueue ordered draws which reference this image. The native map waits
        // only for referenced images, so unrelated atlas uploads do not stall the GPU.
        if (surface == source || surface == target) FlushDraws();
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
        if (rasterizerMode != RenderRasterizerMode.Default)
            throw new NotSupportedException("Use WindEngine's drawing clip rectangle for GNM.");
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
            fixed (GnmVertex* vertices = batch)
            {
                if (selected == null || mode < 0)
                    Check(Draw(device, target?.Handle ?? 0, source.Handle, vertices, submitted, mode, linear ? 1 : 0), "draw");
                else
                {
                    fixed (float* data = selected.Constants)
                        Check(DrawEffect(device, target?.Handle ?? 0, source.Handle, vertices, submitted, mode,
                            linear ? 1 : 0, selected.Handle, data, selected.Constants.Length * sizeof(float)), "draw effect");
                }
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
            namedSource = null;
            programs.Clear();
            foreach (var image in new List<Surface>(images)) image.Dispose();
        }
        finally { Check(Close(device), "close"); }
    }
}
