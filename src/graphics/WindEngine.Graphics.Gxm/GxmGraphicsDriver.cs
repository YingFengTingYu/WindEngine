using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Geometry;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using WindEngine.Textures.Pixels;
using WindEngine.Textures.Formats;

namespace WindEngine.Graphics.Gxm;

/// <summary>Single-screen Vita renderer. Runs on the thread that owns the GXM context.</summary>
public sealed unsafe partial class GxmGraphicsDriver : GraphicsImageAccess, IGraphicsDriver, IGraphicsBudgetSource, IGraphicsProfileSource,
    IMultisampleRenderTargetDriver
{
    GraphicsProfile IGraphicsProfileSource.Profile => new(FeatureSupport.Limited);

    private readonly GxmDevice gpu = new();
    private readonly HashSet<Surface> images = new();
    private readonly GxmVertex[] batch = new GxmVertex[GxmDevice.BatchSize];
    private GxmTexture target, source;
    private Transform2D? camera;
    private int count, mode;
    private bool immediate, linear, disposed;
    private GxmTexture Destination => target ?? gpu.BackBuffer;
    public RenderDevice RenderDevice { get; }
    public RenderContext? Context => RenderDevice.Context;
    protected internal override bool IsDisposed => disposed;
    public int BackBufferWidth => GxmDevice.Width;
    public int BackBufferHeight => GxmDevice.Height;
    public int DisplayWidth => BackBufferWidth;
    public int DisplayHeight => BackBufferHeight;
    public int ViewportWidth => Destination.Width;
    public int ViewportHeight => Destination.Height;
    public int PreferredBackBufferWidth { get; private set; } = GxmDevice.Width;
    public int PreferredBackBufferHeight { get; private set; } = GxmDevice.Height;
    public bool IsFullScreen => true;
    public bool SupportsRenderEffects => true;
    private readonly Dictionary<RenderEffectProgram, GxmProgram> effects = new();
    private GxmProgram selected;
    public GxmGraphicsDriver() => RenderDevice = new Device(this);

    GraphicsBudgetEstimate IGraphicsBudgetSource.EstimateBudget(long trackedBytes)
    {
        var free = new SceKernelFreeMemorySizeInfo { size = sizeof(SceKernelFreeMemorySizeInfo) };
        if (disposed || sceKernelGetFreeMemorySize(&free) < 0) return default;
        // Display buffers are already excluded from free CDRAM. Main-memory textures must
        // not increase the CDRAM pool. Count the kernel's actual page-aligned sizes here.
        long resident = 0;
        foreach (var image in images) resident += image.Resource.CdramBytes;
        return GraphicsBudgetEstimate.FromAvailable(resident, free.size_cdram);
    }

    public void SetPreferredBackBufferSize(int width, int height)
    {
        ValidateSize(width, height);
        PreferredBackBufferWidth = width;
        PreferredBackBufferHeight = height;
    }

    // Physical display mode is fixed. Logical resolution is handled by RenderContext.
    public void ApplyScreenChanges() => ObjectDisposedException.ThrowIf(disposed, this);
    public void SetFullScreen(bool fullScreen)
    {
        if (!fullScreen) throw new NotSupportedException("Vita requires fullscreen.");
    }
    public void ToggleFullScreen() => SetFullScreen(false);
    public void SetHardwareModeSwitch(bool enabled)
    {
        if (enabled) throw new NotSupportedException("Vita owns the display mode.");
    }
    public void SetSupportedOrientations(RenderDisplayOrientation orientations)
    {
        if (orientations != RenderDisplayOrientation.Default &&
            (orientations & (RenderDisplayOrientation.LandscapeLeft | RenderDisplayOrientation.LandscapeRight)) == 0)
            throw new NotSupportedException("Vita requires landscape orientation.");
    }

    private sealed class Surface : DeviceImage
    {
        internal readonly GxmTexture Resource;
        private readonly long extraTargetBytes;
        internal Surface(GxmGraphicsDriver owner, int w, int h, bool renderTarget, GxmUpload? asset = null, bool multisample = false)
            : base(owner, w, h, renderTarget, multisample)
        {
            try
            {
                Resource = new GxmTexture(w, h, renderTarget, asset: asset, multisample: multisample);
                owner.images.Add(this);
                if (renderTarget)
                {
                    // DeviceImage includes one logical color surface per sample plus the resolve.
                    // Account only for the remaining depth, row padding and kernel page rounding.
                    extraTargetBytes = Resource.MappedBytes - StorageBytes;
                    owner.RenderDevice.Memory.AccountImage(true, extraTargetBytes);
                }
            }
            catch
            {
                SetStorageBytes(0);
                Resource?.Dispose();
                throw;
            }
        }

        protected override void ReleaseResource()
        {
            var owner = (GxmGraphicsDriver)GraphicsDriver;
            if (extraTargetBytes != 0) owner.RenderDevice.Memory.AccountImage(true, -extraTargetBytes);
            if (!owner.disposed) owner.Synchronize();
            if (owner.target == Resource) owner.target = null;
            if (owner.source == Resource.Sampled) owner.source = null;
            owner.images.Remove(this);
            Resource.Dispose();
        }
    }

    private GxmTexture SurfaceOf(Image image) => ((Surface)RequireDevice(image)).Resource;
    internal GxmTexture TextureOf(Image image) => SurfaceOf(image).Sampled;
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
        if (width > GxmTexture.MaxSide / 2 || height > GxmTexture.MaxSide / 2) return null;
        var memory = RenderDevice.Memory;
        if (GxmTexture.MultisampleBudget(width, height) > memory.BudgetBytes - memory.UsedBytes) return null;
        try { return new Surface(this, width, height, true, multisample: true); }
        catch (OutOfMemoryException) { return null; }
        catch (GxmException error) when (error.Code is SceGxmErrorCode.SCE_GXM_ERROR_OUT_OF_MEMORY
            or SceGxmErrorCode.SCE_GXM_ERROR_OUT_OF_RENDER_TARGETS or SceGxmErrorCode.SCE_GXM_ERROR_UNSUPPORTED)
        {
            return null;
        }
    }

    public DeviceImage CreateImage(ReadOnlySpan<ushort> pixels, int width, int height, PixelFormat format)
    {
        ValidateSize(width, height);
        if (pixels.Length < checked(width * height)) throw new ArgumentException(nameof(pixels));
        var image = new Surface(this, width, height, false);
        try
        {
            var t = image.Resource;
            for (int y = 0; y < height; y++)
            {
                uint* line = (uint*)t.Data.Address + y * t.Stride;
                for (int x = 0; x < width; x++)
                {
                    int p = pixels[y * width + x];
                    static int Five(int v) => (v & 31) * 255 / 31;
                    static uint Pack(int r, int g, int b, int a) => (uint)(r | g << 8 | b << 16 | a << 24);
                    line[x] = format switch
                    {
                        PixelFormat.kPixelFormat_RGB565 => Pack(Five(p >> 11), ((p >> 5) & 63) * 255 / 63, Five(p), 255),
                        PixelFormat.kPixelFormat_RGBA5551 => Pack(Five(p >> 11), Five(p >> 6), Five(p >> 1), (p & 1) * 255),
                        PixelFormat.kPixelFormat_RGBA4444 => Pack((p >> 12) * 17, (p >> 8 & 15) * 17, (p >> 4 & 15) * 17, (p & 15) * 17),
                        PixelFormat.kPixelFormat_LA88 => Pack(p & 255, p & 255, p & 255, p >> 8),
                        _ => throw new NotSupportedException(format.ToString())
                    };
                }
            }
            return image;
        }
        catch { image.Dispose(); throw; }
    }

    protected override void ReadDeviceImage(DeviceImage image, Rect region, int[] data)
    {
        Synchronize();
        var resource = TextureOf(image);
        if (image.IsRenderTarget && resource.NeedsReadbackCopy())
        {
            ReadThroughStaging(resource, region, data);
            return;
        }
        var bytes = new ReadOnlySpan<byte>(resource.Data.Address, checked((int)resource.Data.Length));
        if (resource.Asset is { } asset && (asset.Encoding != "rgba8888" || asset.Swizzled))
        {
            if (asset.Layout.Encoding != BlockEncoding.Pixels)
                throw new NotSupportedException("A block-compressed texture does not expose CPU pixels.");
            int bpp = asset.Layout.BytesPerBlock;
            Span<byte> row = asset.Swizzled ? stackalloc byte[region.Width * bpp] : default;
            var output = MemoryMarshal.AsBytes(data.AsSpan());
            for (int y = region.Y; y < region.Y + region.Height && !output.IsEmpty; y++)
            {
                int n = Math.Min(output.Length / 4, region.Width);
                var dest = output[..(n * 4)];
                scoped ReadOnlySpan<byte> src;
                if (asset.Swizzled)
                {
                    for (int x = 0; x < n; x++)
                    {
                        int index = GxmUpload.Index(resource.Width, resource.Height, region.X + x, y);
                        bytes.Slice(index * bpp, bpp).CopyTo(row[(x * bpp)..]);
                    }
                    src = row[..(n * bpp)];
                }
                else src = bytes.Slice((y * resource.Stride + region.X) * bpp, n * bpp);
                if (bpp == 2) PixelConverter.DecodePackedPixels(asset.Encoding, src, dest);
                else
                {
                    src.CopyTo(dest);
                    if (asset.Encoding == "bgra8888") PixelConverter.SwapRedBlue(dest);
                }
                output = output[dest.Length..];
            }
            return;
        }
        CopyReadback(region, data, resource.Stride, bytes);
    }

    protected override void WriteDeviceImage(DeviceImage image, Rect region, Array data)
    {
        var t = TextureOf(image);
        if (t.Asset is { Encoding: not "rgba8888" } or { Levels: > 1 })
            throw new NotSupportedException("Write through the asset image to replace its immutable backing texture.");
        Synchronize();
        ImagePixels.CopyUpload(data, region, t.Stride, new Span<byte>(t.Data.Address, checked((int)t.Data.Length)));
    }

    public void BeginFrame(int drawMode, RenderSortMode sortMode, RenderRasterizerMode rasterizerMode, Transform2D? transform)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        immediate = sortMode == RenderSortMode.Immediate;
        camera = transform;
        Context.SpriteBatchBegan = true;
    }

    public void FlushDraws()
    {
        if (RenderDevice.Programs.TakeRetired())
        {
            gpu.Finish();
            RenderEffectPrograms.Collect(effects, static key => key, static program => program.Dispose());
        }
        if (count == 0) return;
        int submitted = count;
        count = 0;
        gpu.Draw(Destination, source, batch.AsSpan(0, submitted), mode, linear, mode == Device.ClearMode ? gpu.Sprite : selected ?? gpu.Sprite);
    }

    private void Synchronize()
    {
        FlushDraws();
        gpu.Finish();
    }

    public void EndFrame()
    {
        try { FlushDraws(); }
        finally { Context.SpriteBatchBegan = false; camera = null; immediate = false; }
    }

    public void Present()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        FlushDraws();
        gpu.Present();
    }

    /// <summary>Render a running system dialog on a clean display surface and wait for scanout.</summary>
    public void PresentDialog()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        FlushDraws();
        gpu.Present(dialog: true);
    }

    public void ReadBackBuffer(Span<int> pixels)
    {
        FlushDraws();
        ReadThroughStaging(gpu.BackBuffer, new Rect(0, 0, BackBufferWidth, BackBufferHeight), pixels);
    }

    private void ReadThroughStaging(GxmTexture source, Rect region, Span<int> pixels)
    {
        // Limit temporary memory to one screen even for large images and short reads.
        for (int y = 0; y < region.Height; y += BackBufferHeight)
        for (int x = 0; x < region.Width; x += BackBufferWidth)
        {
            int offset = y * region.Width + x;
            if (offset >= pixels.Length) return;
            int w = Math.Min(BackBufferWidth, region.Width - x);
            int h = Math.Min(BackBufferHeight, region.Height - y);
            var t = gpu.Capture(source, new Rect(region.X + x, region.Y + y, w, h));
            for (int row = 0; row < h && offset < pixels.Length; row++, offset += region.Width)
            {
                int count = Math.Min(w, pixels.Length - offset);
                new ReadOnlySpan<int>((int*)t.Data.Address + row * t.Stride, count).CopyTo(pixels[offset..]);
            }
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        count = 0;
        disposed = true;
        gpu.Finish();
        foreach (var program in effects.Values) program.Dispose();
        effects.Clear();
        foreach (var image in new List<Surface>(images)) image.Dispose();
        gpu.Dispose();
    }

    private sealed class Device(GxmGraphicsDriver owner) : TriangleBatchRenderDevice
    {
        internal const int ClearMode = Replace;
        public override string RenderEffectBackend => "gxm";
        public override bool SupportsRenderEffects => true;
        public override uint RenderEffectApiVersion => 1;
        protected override int ScoreRenderEffectShader(WindFxShader shader, WindFxShaderStage stage) =>
            shader.CodeKind == WindFxShaderCodeKind.Binary && string.Equals(shader.Format, "gxp", StringComparison.OrdinalIgnoreCase)
                ? base.ScoreRenderEffectShader(shader, stage) : -1;

        internal override bool PrepareRenderEffectProgram(RenderEffectPass pass)
            => owner.PrepareEffect(pass.Program);

        protected override void OnRenderEffectStateChanged(RenderEffectPass pass, RenderEffectParameterSnapshot parameters, RenderTargetBinding context)
        {
            owner.FlushDraws();
            owner.selected = null;
            if (pass?.Program == null) return;
            if (pass.NamedTextures != null)
                foreach (var image in pass.NamedTextures.Values) ValidateSample(image);
            owner.selected = owner.SelectEffect(pass, parameters);
        }

        protected override void OnBindTargets(RenderTargetBinding targets)
        {
            if (targets.TargetCount != 1) throw new NotSupportedException("GXM requires a single color target.");
            var next = targets.IsScreen ? null : owner.SurfaceOf(targets.Image);
            if (next == owner.target) return;
            // Defer the actual scene transition until a draw needs the new
            // surface. An empty target binding should not split a scene.
            owner.FlushDraws();
            owner.target = next;
        }

        public override void Clear(Color color)
        {
            // A clear ignores the camera and logical resolution.
            owner.FlushDraws();
            owner.source = owner.TextureOf(Context.WhiteImage);
            owner.mode = Replace;
            owner.linear = false;
            int w = owner.ViewportWidth, h = owner.ViewportHeight;
            var v = new GxmVertex { R = color.Red / 255f, G = color.Green / 255f,
                B = color.Blue / 255f, A = color.Alpha / 255f };
            owner.batch[0] = v;
            v.X = w;
            owner.batch[1] = owner.batch[3] = v;
            v.X = 0; v.Y = h;
            owner.batch[2] = owner.batch[5] = v;
            v.X = w;
            owner.batch[4] = v;
            owner.count = 6;
            owner.FlushDraws();
        }

        protected override void SubmitTriangles(Image texture, Span<TriangleVertices> vertices, int numTriangles,
            Color color, int drawMode, float tx, float ty, bool blend)
        {
            ValidateSample(texture);
            var source = owner.TextureOf(texture ?? Context.WhiteImage);
            if (source != owner.source || owner.mode != drawMode || owner.linear != blend)
            {
                owner.FlushDraws();
                owner.source = source;
                owner.mode = drawMode;
                owner.linear = blend;
            }
            var transform = Context.GetTargetCamera(CurrentTargets) ?? owner.camera;
            var mapping = Context.GetTargetTransform(CurrentTargets);
            for (int i = 0; i < numTriangles; i++)
            {
                if (owner.count == owner.batch.Length) owner.FlushDraws();
                for (int j = 0; j < 3; j++)
                {
                    var v = vertices[i].AsReadOnlySpan()[j];
                    float x = v.X + tx, y = v.Y + ty;
                    if (transform is { } m)
                        (x, y) = (x * m.M00 + y * m.M01 + m.M02, x * m.M10 + y * m.M11 + m.M12);
                    if (mapping.HasValue) mapping.Value.Apply(ref x, ref y);
                    float u = v.U, t = v.V;
                    if (texture != null)
                    {
                        u = (u * texture.Width * texture.InvScale + texture.TextureX) / texture.TextureWidth;
                        t = (t * texture.Height * texture.InvScale + texture.TextureY) / texture.TextureHeight;
                    }
                    uint c = v.Color;
                    float a = (c == 0 ? color.Alpha : (byte)(c >> 24)) / 255f;
                    float scale = a / 255f;
                    owner.batch[owner.count++] = new GxmVertex
                    {
                        X = x, Y = y, U = u, V = t, A = a,
                        R = (c == 0 ? color.Red : (byte)(c >> 16)) * scale,
                        G = (c == 0 ? color.Green : (byte)(c >> 8)) * scale,
                        B = (c == 0 ? color.Blue : (byte)c) * scale
                    };
                }
            }
            if (owner.immediate) owner.FlushDraws();
        }
    }
}
