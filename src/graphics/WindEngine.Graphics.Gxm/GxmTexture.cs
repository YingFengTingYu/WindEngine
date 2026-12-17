namespace WindEngine.Graphics.Gxm;

// Render targets and writable images share CPU-visible linear ABGR storage.
// Immutable assets may keep their packed, block-compressed or swizzled layout.
internal sealed unsafe class GxmTexture : IDisposable
{
    internal readonly int Width, Height, Stride;
    internal readonly GxmUpload? Asset;
    internal readonly GxmMemory Data;
    internal SceGxmTexture Texture;
    internal SceGxmColorSurface Color;
    // SceGxmRenderTarget owns per-scene driver storage. The actual pixels
    // remain in Color, which is passed to sceGxmBeginScene independently.
    private const int ScenesPerTarget = 8;
    private readonly List<nint> targets;
    private ulong lastFrame;
    private int sceneCount;
    internal SceGxmSyncObject* Sync;

    internal GxmTexture(int width, int height, bool target, bool display = false, GxmUpload? asset = null)
    {
        if (width is < 1 or > 4096 || height is < 1 or > 4096)
            throw new ArgumentOutOfRangeException(nameof(width), $"Invalid GXM dimensions {width}x{height}");
        Width = width;
        Height = height;
        Stride = (width + 7) & ~7;
        Asset = asset;
        Data = new GxmMemory(asset?.Size ?? Stride * height * 4, display ? GxmMemory.Kind.Display : GxmMemory.Kind.Texture);
        try
        {
            // Asset uploads initialize every texel and clear row padding themselves.
            if (!asset.HasValue) NativeMemory.Clear(Data.Address, Data.Length);
            SceGxmTexture texture;
            var format = asset?.Format ?? SceGxmTextureFormat.SCE_GXM_TEXTURE_FORMAT_U8U8U8U8_ABGR;
            uint levels = (uint)(asset?.Levels ?? 1);
            Check(asset?.Swizzled == true
                ? sceGxmTextureInitSwizzled(&texture, Data.Address, format, (uint)width, (uint)height, levels)
                : sceGxmTextureInitLinear(&texture, Data.Address, format, (uint)width, (uint)height, levels));
            if (levels > 1)
                Check(sceGxmTextureSetMipFilter(&texture, SceGxmTextureMipFilter.SCE_GXM_TEXTURE_MIP_FILTER_ENABLED));
            Check(sceGxmTextureSetUAddrMode(&texture, SceGxmTextureAddrMode.SCE_GXM_TEXTURE_ADDR_CLAMP));
            Check(sceGxmTextureSetVAddrMode(&texture, SceGxmTextureAddrMode.SCE_GXM_TEXTURE_ADDR_CLAMP));
            Texture = texture;
            if (!target) return;
            SceGxmColorSurface color;
            Check(sceGxmColorSurfaceInit(&color, SceGxmColorFormat.SCE_GXM_COLOR_FORMAT_U8U8U8U8_ABGR,
                SceGxmColorSurfaceType.SCE_GXM_COLOR_SURFACE_LINEAR,
                SceGxmColorSurfaceScaleMode.SCE_GXM_COLOR_SURFACE_SCALE_NONE,
                SceGxmOutputRegisterSize.SCE_GXM_OUTPUT_REGISTER_SIZE_32BIT,
                (uint)width, (uint)height, (uint)Stride, Data.Address));
            Color = color;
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

    private void AddTarget()
    {
        targets.EnsureCapacity(targets.Count + 1);
        var parameters = new SceGxmRenderTargetParams
        {
            width = (ushort)Width, height = (ushort)Height, scenesPerFrame = ScenesPerTarget, driverMemBlock = -1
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
        return (SceGxmRenderTarget*)targets[index];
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
        Data.Dispose();
    }
}
