namespace WindEngine.Graphics.Gxm;

// Render targets and writable images share CPU-visible linear ABGR storage.
// Immutable assets may keep their packed, block-compressed or swizzled layout.
internal sealed unsafe class GxmTexture : IDisposable
{
    internal const int MaxSide = 4096;
    internal readonly int Width, Height;
    internal int Stride { get; private set; }
    internal readonly GxmUpload? Asset;
    internal readonly GxmMemory Data;
    internal SceGxmTexture Texture;
    internal SceGxmColorSurface Color;
    internal SceGxmDepthStencilSurface Depth;
    internal readonly GxmMemory DepthData;
    internal readonly SceGxmMultisampleMode Multisample;
    internal readonly GxmTexture Resolved;
    internal GxmTexture Sampled => Resolved ?? this;
    internal long MappedBytes => Data.Length + (DepthData?.Length ?? 0) + (Resolved?.Data.Length ?? 0);
    // Depth is allocated from main memory.
    internal long CdramBytes => (Data.InCdram ? Data.Length : 0) +
        (Resolved?.Data.InCdram == true ? Resolved.Data.Length : 0);
    // SceGxmRenderTarget owns per-scene driver storage. The actual pixels
    // remain in Color, which is passed to sceGxmBeginScene independently.
    private const int ScenesPerTarget = 8;
    private readonly List<nint> targets;
    private ulong lastFrame;
    private int sceneCount;
    private bool cpuRead, redrawn;
    private readonly int paddedStride;
    internal SceGxmSyncObject* Sync;

    private static int RowStride(int width) => (width + 7) & ~7;
    private static int DepthSamples(int pixels) => ((pixels + 31) & ~31) * 2;
    private static int DepthBytes(int width, int height) => DepthSamples(width) * DepthSamples(height) * sizeof(float);

    internal static long MultisampleBudget(int width, int height) =>
        GxmMemory.TextureBudget(RowStride(width * 2) * height * 2 * 4) +
        GxmMemory.TextureBudget(RowStride(width) * height * 4) + DepthBytes(width, height);

    internal GxmTexture(int width, int height, bool target, bool display = false, GxmUpload? asset = null,
        bool multisample = false, bool readback = false)
    {
        if (width is < 1 or > MaxSide || height is < 1 or > MaxSide)
            throw new ArgumentOutOfRangeException(nameof(width), $"Invalid GXM dimensions {width}x{height}");
        Width = width;
        Height = height;
        // Keep the render target and viewport in pixels. With downscale disabled
        // each pixel writes its four samples into a 2x2 block in the color surface.
        int columns = multisample ? width * 2 : width;
        int lines = multisample ? height * 2 : height;
        Stride = RowStride(columns);
        Asset = asset;
        if (readback) paddedStride = Stride + 8;
        int bytes = asset?.Size ?? (readback ? paddedStride : Stride) * lines * 4;
        Data = new GxmMemory(bytes, display ? GxmMemory.Kind.Display : GxmMemory.Kind.Texture);
        try
        {
            // Asset uploads initialize every texel and clear row padding themselves.
            if (!asset.HasValue) NativeMemory.Clear(Data.Address, Data.Length);
            SceGxmTexture texture;
            var format = asset?.Format ?? SceGxmTextureFormat.SCE_GXM_TEXTURE_FORMAT_U8U8U8U8_ABGR;
            uint levels = (uint)(asset?.Levels ?? 1);
            Check(asset?.Swizzled == true
                ? sceGxmTextureInitSwizzled(&texture, Data.Address, format, (uint)width, (uint)height, levels)
                : sceGxmTextureInitLinear(&texture, Data.Address, format, (uint)columns, (uint)lines, levels));
            if (levels > 1)
                Check(sceGxmTextureSetMipFilter(&texture, SceGxmTextureMipFilter.SCE_GXM_TEXTURE_MIP_FILTER_ENABLED));
            Check(sceGxmTextureSetUAddrMode(&texture, SceGxmTextureAddrMode.SCE_GXM_TEXTURE_ADDR_CLAMP));
            Check(sceGxmTextureSetVAddrMode(&texture, SceGxmTextureAddrMode.SCE_GXM_TEXTURE_ADDR_CLAMP));
            Texture = texture;
            if (!target) return;
            if (multisample)
            {
                Multisample = SceGxmMultisampleMode.SCE_GXM_MULTISAMPLE_4X;
                // Depth has four entries per pixel including the full edge tiles.
                DepthData = new GxmMemory(DepthBytes(width, height));
                SceGxmDepthStencilSurface depth;
                Check(sceGxmDepthStencilSurfaceInit(&depth, SceGxmDepthStencilFormat.SCE_GXM_DEPTH_STENCIL_FORMAT_DF32,
                    SceGxmDepthStencilSurfaceType.SCE_GXM_DEPTH_STENCIL_SURFACE_TILED, (uint)DepthSamples(width), DepthData.Address, null));
                Depth = depth;
                Resolved = new GxmTexture(width, height, true);
            }
            if (!readback) InitColor(columns, lines);
            targets = new List<nint>(1);
            AddTarget();
            if (display)
            {
                SceGxmSyncObject* sync;
                Check(sceGxmSyncObjectCreate(&sync));
                Sync = sync;
            }
        }
        catch { Dispose(); throw; }
    }

    internal void PrepareReadback()
    {
        // Vita3K's Vulkan surface cache can return the first CPU snapshot after
        // a redraw. Alternate two legal pitches on this write-only staging surface
        // so each copy gets a fresh mapping without allocating another buffer.
        if (paddedStride == 0) throw new InvalidOperationException("Not a readback surface.");
        Stride = Stride == paddedStride ? RowStride(Width) : paddedStride;
        InitColor(Width, Height);
    }

    private void InitColor(int columns, int lines)
    {
        SceGxmColorSurface color;
        Check(sceGxmColorSurfaceInit(&color, SceGxmColorFormat.SCE_GXM_COLOR_FORMAT_U8U8U8U8_ABGR,
            SceGxmColorSurfaceType.SCE_GXM_COLOR_SURFACE_LINEAR,
            SceGxmColorSurfaceScaleMode.SCE_GXM_COLOR_SURFACE_SCALE_NONE,
            SceGxmOutputRegisterSize.SCE_GXM_OUTPUT_REGISTER_SIZE_32BIT,
            (uint)columns, (uint)lines, (uint)Stride, Data.Address));
        Color = color;
    }

    private void AddTarget()
    {
        targets.EnsureCapacity(targets.Count + 1);
        var parameters = new SceGxmRenderTargetParams
        {
            width = (ushort)Width, height = (ushort)Height, scenesPerFrame = ScenesPerTarget, driverMemBlock = -1,
            multisampleMode = (ushort)Multisample
        };
        SceGxmRenderTarget* rt;
        Check(sceGxmCreateRenderTarget(&parameters, &rt));
        targets.Add((nint)rt);
    }

    // Count actual scene submissions, including splits for CPU access or
    // readback. The device ends the previous scene before this
    // call. Reuse allocated handles on the next display frame.
    internal SceGxmRenderTarget* NextScene(ulong frame)
    {
        if (frame != lastFrame)
        {
            lastFrame = frame;
            sceneCount = 0;
        }
        int index = sceneCount / ScenesPerTarget;
        if (index == targets.Count) AddTarget();
        sceneCount++;
        redrawn |= cpuRead;
        return (SceGxmRenderTarget*)targets[index];
    }

    internal bool NeedsReadbackCopy()
    {
        cpuRead = true;
        return redrawn;
    }

    public void Dispose()
    {
        if (Sync != null) sceGxmSyncObjectDestroy(Sync);
        Sync = null;
        if (targets != null)
        {
            foreach (var target in targets) sceGxmDestroyRenderTarget((SceGxmRenderTarget*)target);
            targets.Clear();
        }
        Resolved?.Dispose();
        DepthData?.Dispose();
        Data.Dispose();
    }
}
