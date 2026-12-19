namespace WindEngine.Graphics.Gxm;

internal sealed unsafe class GxmDevice : IDisposable
{
    internal const int Width = 960, Height = 544;
    internal const int BatchSize = 6144;
    private const int Capacity = BatchSize * 4;
    private readonly List<GxmMemory> memory = new();
    private readonly GxmTexture[] screen = new GxmTexture[2];
    private int back, cursor;
    private ulong frameNumber;
    private GxmTexture scene, readback;
    private GxmMemory dialogDepth;
    private SceGxmContext* context;
    private SceGxmShaderPatcher* patcher;
    private readonly List<GxmMemory> vertexPages = new();
    private int page;
    private readonly List<GxmMemory> uniformPages = new();
    private int uniformPage, uniformOffset;
    private ushort* indices;
    private void* host;
    private bool initialized, submitted;
    internal GxmProgram Sprite { get; private set; }
    internal GxmTexture BackBuffer => screen[back];

    internal GxmDevice()
    {
        try
        {
            // Queue each flip through GXM. The SDK callback runs entirely on the native side.
            var init = new SceGxmInitializeParams { parameterBufferSize = SCE_GXM_DEFAULT_PARAMETER_BUFFER_SIZE };
            GxmDisplayQueue.Configure(ref init);
            Check(sceGxmInitialize(&init));
            initialized = true;
            CreateContext();
            CreatePatcher();
            Sprite = CreateProgram(GxmProgram.Embedded("texture_v"), GxmProgram.Embedded("texture_f"));
            vertexPages.Add(Allocate(Capacity * sizeof(GxmVertex)));
            indices = (ushort*)Allocate(BatchSize * sizeof(ushort)).Address;
            for (int i = 0; i < BatchSize; i++) indices[i] = (ushort)i;
            for (int i = 0; i < screen.Length; i++) screen[i] = new GxmTexture(Width, Height, true, true);
        }
        catch { Dispose(); throw; }
    }

    internal GxmProgram CreateProgram(ReadOnlySpan<byte> vs, ReadOnlySpan<byte> fs) => new(patcher, vs, fs);

    private GxmMemory Allocate(int size, GxmMemory.Kind kind = GxmMemory.Kind.Data)
    {
        var block = new GxmMemory(size, kind);
        memory.Add(block);
        return block;
    }

    // The native default-uniform rings may wrap within a long scene. Give
    // each draw a distinct mapped range until the GPU has consumed the scene.
    internal void* BindUniforms(uint size, bool fragment)
    {
        int bytes = checked((int)size + 15) & ~15;
        if (bytes == 0) throw new InvalidOperationException("Empty GXM default uniform buffer.");
        while (uniformPage < uniformPages.Count && bytes > uniformPages[uniformPage].Length - uniformOffset)
        {
            uniformPage++;
            uniformOffset = 0;
        }
        if (uniformPage == uniformPages.Count)
            uniformPages.Add(Allocate(Math.Max(64 * 1024, bytes)));
        void* buffer = (byte*)uniformPages[uniformPage].Address + uniformOffset;
        uniformOffset += bytes;
        if (fragment) Check(sceGxmSetFragmentDefaultUniformBuffer(context, buffer));
        else Check(sceGxmSetVertexDefaultUniformBuffer(context, buffer));
        return buffer;
    }

    private void CreateContext()
    {
        host = NativeMemory.AllocZeroed(SCE_GXM_MINIMUM_CONTEXT_HOST_MEM_SIZE);
        var usse = Allocate(SCE_GXM_DEFAULT_FRAGMENT_USSE_RING_BUFFER_SIZE, GxmMemory.Kind.FragmentUsse);
        var p = new SceGxmContextParams
        {
            hostMem = host, hostMemSize = SCE_GXM_MINIMUM_CONTEXT_HOST_MEM_SIZE,
            vdmRingBufferMem = Allocate(SCE_GXM_DEFAULT_VDM_RING_BUFFER_SIZE).Address,
            vdmRingBufferMemSize = SCE_GXM_DEFAULT_VDM_RING_BUFFER_SIZE,
            vertexRingBufferMem = Allocate(SCE_GXM_DEFAULT_VERTEX_RING_BUFFER_SIZE).Address,
            vertexRingBufferMemSize = SCE_GXM_DEFAULT_VERTEX_RING_BUFFER_SIZE,
            fragmentRingBufferMem = Allocate(SCE_GXM_DEFAULT_FRAGMENT_RING_BUFFER_SIZE).Address,
            fragmentRingBufferMemSize = SCE_GXM_DEFAULT_FRAGMENT_RING_BUFFER_SIZE,
            fragmentUsseRingBufferMem = usse.Address, fragmentUsseRingBufferMemSize = usse.Length,
            fragmentUsseRingBufferOffset = usse.Offset
        };
        SceGxmContext* created;
        Check(sceGxmCreateContext(&p, &created));
        context = created;
    }

    [UnmanagedCallersOnly]
    private static void* AllocateHost(void* user, uint bytes) => NativeMemory.Alloc(bytes);
    [UnmanagedCallersOnly]
    private static void FreeHost(void* user, void* address) => NativeMemory.Free(address);

    private void CreatePatcher()
    {
        const int size = 128 * 1024;
        var v = Allocate(size, GxmMemory.Kind.VertexUsse);
        var f = Allocate(size, GxmMemory.Kind.FragmentUsse);
        var p = new SceGxmShaderPatcherParams
        {
            hostAllocCallback = &AllocateHost, hostFreeCallback = &FreeHost,
            bufferMem = Allocate(size).Address, bufferMemSize = size,
            vertexUsseMem = v.Address, vertexUsseMemSize = v.Length, vertexUsseOffset = v.Offset,
            fragmentUsseMem = f.Address, fragmentUsseMemSize = f.Length, fragmentUsseOffset = f.Offset
        };
        SceGxmShaderPatcher* created;
        Check(sceGxmShaderPatcherCreate(&p, &created));
        patcher = created;
    }

    internal void Draw(GxmTexture target, GxmTexture source, ReadOnlySpan<GxmVertex> batch, int mode,
                       bool linear, GxmProgram program)
    {
        if (batch.IsEmpty) return;
        if (batch.Length > BatchSize || batch.Length % 3 != 0) throw new ArgumentException(nameof(batch));
        source = program.Source ?? source;
        if (ReferenceEquals(source, target.Sampled)) throw new InvalidOperationException("Cannot sample the current render target");
        if (scene != null && scene != target) EndScene();
        if (cursor + batch.Length > Capacity)
        {
            // A context finish alone may leave the display surface in flight.
            // Keep distinct addresses for all draws until presentation.
            if (page + 1 == vertexPages.Count) vertexPages.Add(Allocate(Capacity * sizeof(GxmVertex)));
            page++;
            cursor = 0;
        }
        var vertices = (GxmVertex*)vertexPages[page].Address;
        if (scene != target)
        {
            fixed (SceGxmColorSurface* color = &target.Color)
            fixed (SceGxmDepthStencilSurface* depth = &target.Depth)
                Check(sceGxmBeginScene(context, 0, target.NextScene(frameNumber), null, null, target.Sync, color,
                    target.DepthData != null ? depth : null));
            scene = target;
            sceGxmSetCullMode(context, SceGxmCullMode.SCE_GXM_CULL_NONE);
            // The full target is valid. Default region clipping can drop a final
            // one-pixel tile (for instance column 256 of a 257-pixel target).
            sceGxmSetRegionClip(context, SceGxmRegionClipMode.SCE_GXM_REGION_CLIP_NONE,
                0, 0, (uint)target.Width - 1, (uint)target.Height - 1);
            sceGxmSetFrontDepthWriteEnable(context, SceGxmDepthWriteMode.SCE_GXM_DEPTH_WRITE_DISABLED);
            sceGxmSetFrontDepthFunc(context, SceGxmDepthFunc.SCE_GXM_DEPTH_FUNC_ALWAYS);
            float x = target.Width * .5f, y = target.Height * .5f;
            sceGxmSetViewport(context, x, x, y, -y, .5f, .5f);
        }
        program.Bind(this, context, mode, target);
        var descriptor = source.Texture;
        var filter = linear ? SceGxmTextureFilter.SCE_GXM_TEXTURE_FILTER_LINEAR : SceGxmTextureFilter.SCE_GXM_TEXTURE_FILTER_POINT;
        Check(sceGxmTextureSetMinFilter(&descriptor, filter));
        Check(sceGxmTextureSetMagFilter(&descriptor, filter));
        Check(sceGxmSetFragmentTexture(context, 0, &descriptor));
        batch.CopyTo(new Span<GxmVertex>(vertices + cursor, batch.Length));
        Check(sceGxmSetVertexStream(context, 0, vertices + cursor));
        Check(sceGxmDraw(context, SceGxmPrimitiveType.SCE_GXM_PRIMITIVE_TRIANGLES,
            SceGxmIndexFormat.SCE_GXM_INDEX_FORMAT_U16, indices, (uint)batch.Length));
        cursor += batch.Length;
    }

    private void EndScene()
    {
        if (scene == null) return;
        if (scene.Resolved is { } resolved)
        {
            // A linear sample at each 2x2 block center averages all four premultiplied
            // samples. Submit the resolve before exposing this target to other draws.
            var source = scene;
            SubmitScene();
            Blit(source, resolved, new Rect(0, 0, source.Width, source.Height), true);
        }
        SubmitScene();
    }

    private void SubmitScene()
    {
        Check(sceGxmEndScene(context, null, null));
        scene = null;
        submitted = true;
    }

    // Only cross the GPU/CPU boundary for mapped memory access,
    // resource destruction or presentation. An ended scene can still be live.
    internal void Finish()
    {
        EndScene();
        if (!submitted) return;
        sceGxmFinish(context);
        uniformPage = uniformOffset = 0;
        submitted = false;
    }

    // The screen and previously read render targets may remain in a host cache.
    // Use one non-scanout surface, only on explicit CPU readback.
    internal GxmTexture Capture(GxmTexture source, Rect region)
    {
        readback ??= new GxmTexture(Width, Height, true, readback: true);
        readback.PrepareReadback();
        Blit(source, readback, region, false);
        Finish();
        return readback;
    }

    private void Blit(GxmTexture source, GxmTexture target, Rect region, bool linear)
    {
        GxmVertex Corner(float x, float y) => new()
        {
            X = x, Y = y, U = (region.X + x) / source.Width, V = (region.Y + y) / source.Height,
            R = 1, G = 1, B = 1, A = 1
        };
        int w = region.Width, h = region.Height;
        ReadOnlySpan<GxmVertex> quad = [Corner(0, 0), Corner(w, 0), Corner(0, h),
            Corner(w, 0), Corner(0, h), Corner(w, h)];
        Draw(target, source, quad, GxmProgram.Replace, linear, Sprite);
    }

    internal void Present(bool dialog = false)
    {
        Finish();
        var target = BackBuffer;
        if (dialog)
        {
            // Both native dimensions are multiples of the 32x32 tile size.
            dialogDepth ??= Allocate(Width * Height * 4);
            NativeMemory.Clear(target.Data.Address, target.Data.Length);
            var update = new SceCommonDialogUpdateParam
            {
                renderTarget = new()
                {
                    colorSurfaceData = target.Data.Address, depthSurfaceData = dialogDepth.Address,
                    surfaceType = SceGxmColorSurfaceType.SCE_GXM_COLOR_SURFACE_LINEAR,
                    colorFormat = SceGxmColorFormat.SCE_GXM_COLOR_FORMAT_U8U8U8U8_ABGR,
                    width = Width, height = Height, strideInPixels = (uint)target.Stride
                },
                displaySyncObject = target.Sync
            };
            Check(sceCommonDialogUpdate(&update));
        }
        fixed (SceGxmColorSurface* color = &target.Color)
            Check(sceGxmPadHeartbeat(color, target.Sync));
        var frame = new SceDisplayFrameBuf
        {
            Size = (uint)sizeof(SceDisplayFrameBuf), Base = target.Data.Address,
            Pitch = (uint)target.Stride, Width = Width, Height = Height,
            Format = (uint)SceDisplayPixelFormat.SCE_DISPLAY_PIXELFORMAT_A8B8G8R8
        };
        Check(GxmDisplayQueue.Present(screen[back ^ 1].Sync, target.Sync, frame));
        cursor = page = 0;
        frameNumber++;
        back ^= 1;
    }

    public void Dispose()
    {
        if (!initialized) return;
        Finish();
        readback?.Dispose();
        foreach (var buffer in screen) buffer?.Dispose();
        Sprite?.Dispose();
        if (patcher != null) sceGxmShaderPatcherDestroy(patcher);
        if (context != null) sceGxmDestroyContext(context);
        NativeMemory.Free(host);
        for (int i = memory.Count - 1; i >= 0; i--) memory[i].Dispose();
        sceGxmTerminate();
        initialized = false;
    }
}
