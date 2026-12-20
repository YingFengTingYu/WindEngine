using WindEngine.Resources.Loaders;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.OpenGL.WebGL;
using WindEngine.Graphics.Rendering;
using WindEngine.Graphics.WebGPU;
using WindEngine;
using WindEngine.Resources;
using WindEngine.Build;

internal static class BrowserTextureTests
{
    public static void EffectPrograms(bool webGpu)
    {
        var host = new TextureHost();
        using var context = new RenderContext(webGpu ? new WebGPUGraphicsDriver(host, 16, 16) : new WebGLGraphicsDriver(host, 16, 16));
        var driver = context.GraphicsDriver;
        var device = context.RenderDevice;
        var graphics = context.CreateGraphics();
        void Submit()
        {
            if (driver is WebGPUGraphicsDriver gpu) gpu.Present();
            else ((WebGLGraphicsDriver)driver).Present();
        }

        WindFxShader Stage(WindFxShaderStage stage, string source, int offset) => new()
        {
            Stage = stage, Backend = "webgl, webgpu", EntryPoint = "main", Format = "test",
            Data = System.Text.Encoding.UTF8.GetBytes(source),
            Parameters = [new() { Name = "Id", Type = WindFxParameterType.Int, Offset = offset, Size = 4 }]
        };
        WindFxPass Pass(string text, int offset = 0) => new()
        {
            Name = text, Shaders = [Stage(WindFxShaderStage.Vertex, "v", offset), Stage(WindFxShaderStage.Fragment, text, offset)]
        };
        byte[] Build(string name, int offset = 0) => WindFxDocument.Write(new()
        {
            Name = name, Parameters = [new() { Name = "Id", Type = WindFxParameterType.Int }],
            Techniques =
            [
                new() { Name = "Default", Passes = [Pass("ok", offset)] },
                new() { Name = "Broken", Passes = [Pass("ok"), Pass("fail")], Fallback = "Default" }
            ]
        });
        using var first = new RenderEffectDefinition();
        using var second = new RenderEffectDefinition();
        Check(first.LoadFromMemory(Build("first")) && second.LoadFromMemory(Build("second")), "test WindFX");
        var a = device.GetEffect(first);
        var b = device.GetEffect(second);
        driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
        void Draw(RenderEffect effect, int value)
        {
            effect.SetInt("Id", value);
            using var state = new RenderEffectAutoState(graphics, effect);
            graphics.FillRect(0, 0, 4, 4);
            Check(!state.NextPass(), "fallback must publish its own pass count");
        }

        a.SetCurrentTechnique("Broken");
        Draw(a, 16777217);
        Check(!a.IsTechniqueSupported("Broken") && a.GetCurrentTechniqueName() == "Default", "native failure fallback");
        Draw(b, int.MaxValue);
        Draw(a, int.MinValue);
        Check(host.Created == 1 && device.Programs.Count == 1, "shader programs should be shared");
        first.Dispose();
        Check(device.Programs.Count == 1 && !second.LoadFromMemory(new byte[3]), "failed reload must preserve old program");
        Draw(b, -1);
        Check(second.LoadFromMemory(Build("changed", 4)), "replacement effect");
        Check(device.Programs.Count == 0, "reload did not release all previous owners");
        Check(host.ProgramDeletes == 0, "program deleted before pending draws were submitted");
        driver.EndFrame();
        Submit();
        Check(host.ProgramDeletes == 1 && host.Constants.SequenceEqual([16777217, int.MaxValue, int.MinValue, -1]),
            "queued native integer constants were corrupted");
        Check(!ReferenceEquals(device.GetEffect(second), b), "reload must invalidate the cached effect");

        using var third = new RenderEffectDefinition();
        Check(third.LoadFromMemory(Build("third")), "second layout");
        driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
        Draw(device.GetEffect(second), 2);
        Draw(device.GetEffect(third), 3);
        Check(device.Programs.Count == 2 && host.Created == 3, "different reflection cannot share a program");
        driver.EndFrame();
        Submit();
        third.Dispose();
        second.Dispose();
        Submit();
        Submit();
        Check(host.ProgramDeletes == 3 && device.Programs.Count == 0, "empty frame must collect each native program once");
    }

    public static void Capabilities()
    {
        var host = new TextureHost { Api = 100, MaxSide = 8192, NativeRgba = true };
        using var gl = new WebGLGraphicsDriver(host, 32, 32);
        var caps = gl.GetCapabilities();
        Check(caps.Textures.MaxSize == 8192 && caps.Textures.MaxAssetWidth == 8192, "device and asset limits");
        Check((caps.Textures with { MaxWidth = 16384 }).MaxAssetWidth == 8192, "storage limit");
        Check(caps.Textures.Npot == FeatureSupport.Limited && caps.Targets.Msaa4x == FeatureSupport.Unsupported, "WebGL 1 profile");
        Check(caps.QueryTextureFormat("rgba8888", 3, 5, 3) == new AssetTextureSupport(FeatureSupport.Limited, "rgba8888", 1), "WebGL1 NPOT mips");
        Check(caps.QueryTextureFormat("bc3", 8, 8) == new AssetTextureSupport(FeatureSupport.Emulated, "rgba8888", 1), "compressed fallback");
        Check(caps.QueryTextureFormat("rgb565", 8, 8).Encoding == "rgba8888", "packed fallback");
        Check(caps.QueryTextureFormat("unknown", 8, 8).Support == FeatureSupport.Unsupported, "unknown encoding");
        Check(caps.QueryTextureFormat("pvrtc1-4", 5, 3).Support == FeatureSupport.Unsupported, "invalid compressed dimensions");
        Check(!caps.QueryTexture(8193, 1).Available && caps.QueryTexture(5000, 1).Available, "image limits");
        var formats = caps.GetTextureFormats(16, 16);
        Check(formats.Any(f => !f.Compressed && f.SourceEncoding == "rgba8888" && f.Upload.Support == FeatureSupport.Native) &&
            formats.Any(f => f.Compressed && f.SourceEncoding == "astc6x6" && f.Upload.Encoding == "rgba8888"), "format listing");
        Check(caps.QueryTextureFormat("rgba8888", 8, 8, 2).Levels == 1, "incomplete WebGL1 mips");
        Check(caps.Geometry.Instancing == FeatureSupport.Emulated, "individual mesh draws");
        int w = 2, h = 1;
        var padded = TexturePadding.ExtendBorder([1,2,3,4,5,6,7,8], ref w, ref h, true, true);
        Check(w == 3 && h == 2 && padded.Length == 24 && padded[8] == 5 && padded[12] == 1 && padded[23] == 8, "bilinear borders");
        var pot = new TextureCapabilities(512, 256, FeatureSupport.Emulated);
        Check(pot.Query(300, 200) == new TextureAllocation(FeatureSupport.Emulated, 512, 256), "padded allocation");
        Check(!pot.Query(300, 257).Available, "oversize allocation");
        Check(!new TextureCapabilities(512, 256, FeatureSupport.Emulated, true).Query(300, 200).Available, "square overflow");
        var wide = new TextureCapabilities(1024, 1024, FeatureSupport.Emulated, MaxAspectRatio: 8);
        Check(wide.Query(513, 2) == new TextureAllocation(FeatureSupport.Emulated, 1024, 128), "aspect ratio after POT expansion");
        host.Api = 200;
        using var gl2 = new WebGLGraphicsDriver(host, 32, 32);
        Check(gl2.GetCapabilities().QueryTextureFormat("rgba8888", 3, 5, 3).Levels == 3, "WebGL 2 mips");
        using var gpu = new WebGPUGraphicsDriver(host, 32, 32);
        Check(gpu.GetCapabilities().Textures.MaxWidth == 8192, "WebGPU device limit");

        using var screen = new RenderContext(new WebGLGraphicsDriver(new TextureHost { Api = 100, MaxSide = 8 }, 32, 32));
        screen.FrameResolution = FrameRenderResolution.AtScale(0.5);
        screen.BeginAppFrame();
        Check(screen.FrameRenderSize == (32, 32), "oversize frame target falls back to the window");
        screen.EndAppFrame();
        try
        {
            using var invalid = screen.CreateSceneRenderTarget(16, 16, true);
            throw new Exception("Oversize explicit render target accepted.");
        }
        catch (NotSupportedException) { }
    }

    public static void FullScreenState()
    {
        var host = new TextureHost();
        using var gl = new WebGLGraphicsDriver(host, 16, 16);
        using var gpu = new WebGPUGraphicsDriver(host, 16, 16);
        foreach (IGraphicsDriver driver in new IGraphicsDriver[] { gl, gpu })
        {
            Check(driver.CanToggleFullScreen && !driver.IsFullScreen, "available in windowed mode");
            driver.SetFullScreen(true);
            Check(!driver.IsFullScreen, "pending or rejected request must stay windowed");
        }
        gl.SetFullScreenState(true);
        gpu.SetFullScreenState(true);
        Check(gl.IsFullScreen && gpu.IsFullScreen, "browser confirmed fullscreen");
        gl.SetFullScreenState(false);
        gpu.SetFullScreenState(false);
        Check(!gl.IsFullScreen && !gpu.IsFullScreen, "user exited fullscreen");
    }

    public static void ResizePreservesTextures()
    {
        var glHost = new TextureHost();
        using var gl = new WebGLGraphicsDriver(glHost, 64, 48);
        VerifyResize(glHost, gl, gl.ResizeBackBuffer, gl.Present);
        var gpuHost = new TextureHost();
        using var gpu = new WebGPUGraphicsDriver(gpuHost, 64, 48);
        VerifyResize(gpuHost, gpu, gpu.ResizeBackBuffer, gpu.Present);
    }

    private static void VerifyResize(TextureHost host, IGraphicsDriver driver, Action<int, int> resize, Action present)
    {
        using var app = new TestApp(driver);
        using var font = app.Fonts.Create(12);
        using var target = driver.CreateRenderTarget(32, 20);

        void Draw()
        {
            driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
            using (var offscreen = app.Render.BorrowGraphics(target))
            {
                offscreen.Graphics.Font = font;
                offscreen.Graphics.DrawString("A", 0, 14);
            }
            using (var screen = app.Render.BorrowGraphics())
            {
                screen.Graphics.DrawImage(app.Render.WhiteImage, 0, 0);
                screen.Graphics.DrawImage(target, 0, 0);
            }
            driver.EndFrame();
            present();
        }

        Draw();
        Check(app.Fonts.AtlasBytes > 0, "The first frame must populate the glyph atlas");
        int uploads = host.Uploads;
        foreach (int height in new[] { 24, 48 })
        {
            int deletes = host.Deletes;
            int draws = host.Draws;
            resize(64, height);
            Check(driver.BackBufferHeight == height && host.Deletes == deletes + 1, "Resize must release only the old back buffer");
            Draw();
            Check(host.Draws > draws && host.Uploads == uploads, "Resize must reuse live textures and cached glyphs");
        }
    }

    public static void DynamicBudgets()
    {
        const long mib = 1L << 20;
        var host = new TextureHost();
        using var render = new RenderContext(new WebGLGraphicsDriver(host, 16, 16));
        var memory = render.Memory;
        Check(memory.AutomaticBudgetSource == GraphicsBudgetSource.Fallback && memory.BudgetBytes == 128 * mib, "missing hint");
        host.SystemBytes = 2L << 30;
        memory.RefreshDeviceMemory();
        Check(memory.AutomaticBudgetSource == GraphicsBudgetSource.SystemMemory && memory.BudgetBytes == 256 * mib &&
            memory.DeviceMemory == default, "estimated RAM tier must not claim OS GPU usage");
        memory.BudgetBytes = 48 * mib;
        host.SystemBytes = 4L << 30;
        for (int i = 0; i < 120; i++)
        {
            render.BeginAppFrame();
            render.EndAppFrame();
        }
        Check(memory.HasBudgetOverride && memory.BudgetBytes == 48 * mib && memory.AutomaticBudgetBytes == 512 * mib,
            "periodic refresh preserves the override");
        memory.BudgetBytes = 0;
        Check(!memory.HasBudgetOverride && memory.BudgetBytes == 512 * mib, "restore latest automatic estimate");
        host.SystemBytes = -1;
        memory.RefreshDeviceMemory();
        Check(memory.AutomaticBudgetSource == GraphicsBudgetSource.Fallback && memory.BudgetBytes == 128 * mib, "failed refresh");
        host.SystemBytes = 1L << 30;
        using var gpu = new RenderContext(new WebGPUGraphicsDriver(host, 16, 16));
        Check(gpu.Memory.BudgetBytes == 128 * mib && gpu.Memory.AutomaticBudgetSource == GraphicsBudgetSource.SystemMemory,
            "WebGPU system memory hint");
        Check(GraphicsBudgetEstimate.FromAvailable(16 * mib, 80 * mib).Bytes == 72 * mib &&
            GraphicsBudgetEstimate.FromAvailable(32 * mib, 64 * mib).Bytes == 72 * mib, "usage and availability are not counted twice");
        Check(GraphicsBudgetEstimate.FromAvailable(16 * mib, 80 * mib, 64 * mib).Bytes == 48 * mib &&
            GraphicsBudgetEstimate.FromAvailable(1, long.MaxValue).Bytes == 0, "cap estimates and reject invalid counters");
    }

    public static void MemoryBudget()
    {
        var host = new TextureHost();
        using var gpu = new WebGPUGraphicsDriver(host, 16, 16);
        using var render = new RenderContext(gpu);
        var memory = render.Memory;
        long baseline = memory.UsedBytes;
        using (var target = gpu.CreateRenderTarget(8, 4))
        {
            Check(memory.RenderTargetBytes == 8 * 4 * 4 && memory.UsedBytes == baseline + 128, "target allocation");
            memory.Trim();
            Check(target.IsResident && target.Residency == TextureResidency.Pinned, "targets are protected");
        }
        using var resources = new ResourceManager { DiagnosticsLevel = ResourceDiagnosticsLevel.Detailed };
        resources.Register(new ImageResourceLoader(render));
        byte[] pixels = [255,0,0,255, 0,255,0,255];
        resources.Mount(new TestCatalog("test", [
            TestCatalog.Image("A", "one", 2, 1, pixels),
            TestCatalog.Image("B", "two", 2, 1, pixels),
            TestCatalog.Image("C", "three", 2, 1, pixels),
            new("Sprite", "three", "wind.image", 1, ReadOnlyMemory<byte>.Empty,
                new WindEngine.Assets.Catalog.AtlasRegion("C", 1, 0, 1, 1).ToProperties(), Dependencies: ["C"])]).Open());
        ResourceResidency Status(string name) => resources.CaptureResidency("test").Single(x => x.Id.Name == name);
        using (var a = resources.Load<Image>("test", "A"))
        using (var b = resources.Load<Image>("test", "B"))
        {
            using var view = gpu.CreateImage(a.Value, 1, 0, 1, 1);
            Check(memory.UsedBytes == baseline + 16 && memory.ReclaimableTextureCount == 2, "views share storage");
            memory.BudgetBytes = baseline + 8;
            Check(memory.Pressure == GraphicsMemoryPressure.OverBudget, "budget pressure");
            render.BeginAppFrame();
            var current = view.GetRenderSource();
            render.EndAppFrame();
            Check(current.IsResident && !b.Value.IsResident && !b.Value.IsDisposed && memory.EvictionCount == 1 &&
                memory.UsedBytes == baseline + 8, "protect the working set while evicting a leased page");
            Check(Status("A") is { IsTextureResident: true, ResidentTextureBytes: 8, RetainedPayloadBytes: 0 } &&
                Status("B") is { IsLoaded: true, IsTextureResident: false, ResidentTextureBytes: 0,
                    Statistics.TextureEvictionCount: 1 }, "snapshot separates leases from device residency");
            view.Residency = TextureResidency.Pinned;
            memory.BudgetBytes = 0;
            memory.Trim();
            Check(a.Value.Residency == TextureResidency.Pinned && current.IsResident, "pin the entire atlas");
            host.FailUpload = true;
            try { b.Value.GetRenderSource(); throw new Exception("Expected restoration failure."); }
            catch (InvalidOperationException) { }
            Check(!b.Value.IsResident && memory.UsedBytes == baseline + 8 && memory.RestorationCount == 0, "failed upload rolled back");
            host.FailUpload = false;
            b.Value.GetRenderSource();
            Check(memory.RestorationCount == 1 && host.LastUpload.AsSpan().SequenceEqual(pixels), "restore bytes on retry");
            memory.IdleFrames = 1;
            render.BeginAppFrame();
            render.EndAppFrame();
            Check(!b.Value.IsResident && a.Value.IsResident, "age-based reclamation");
            Check(Status("B").Statistics is { TextureRestorationCount: 1, TextureEvictionCount: 2 } history &&
                history.TotalTextureRestorationTime > TimeSpan.Zero, "successful restoration timing and idle eviction");
            a.Value.Residency = TextureResidency.Automatic;
            render.BeginAppFrame();
            view.GetRenderSource();
            memory.Trim();
            Check(current.IsResident, "in-frame trim defers");
            render.EndAppFrame();
            Check(current.IsResident, "do not thrash this frame's pages");
            memory.Trim();
            Check(current.IsDisposed && !view.IsResident && !view.IsDisposed && view.TextureX == 1, "logical view survives trim");
            Check(view.GetRenderSource() == a.Value.GetRenderSource() && memory.RestorationCount == 2, "one restoration per page");
            gpu.SetImageData(view, new int[] { -1 });
            memory.Trim();
            Check(view.IsResident && a.Value.Residency == TextureResidency.Pinned, "keep user edits");
            memory.DefaultResidency = TextureResidency.OnDemand;
            int uploads = host.Uploads;
            using var c = resources.Load<Image>("test", "C");
            using var child = gpu.CreateImage(c.Value, 1, 0, 1, 1);
            Check(!child.IsResident && child.Width == 1 && host.Uploads == uploads, "defer loading even for a view");
            using var sprite = resources.Load<Image>("test", "Sprite");
            Check(resources.CaptureLeases().Any(x => x.Kind == ResourceLeaseKind.Dependency &&
                x.Id.Name == "C" && x.Owner?.Name == "Sprite"), "dependency lease identifies its sprite");
            Check(Status("C") is { IsLoaded: true, IsTextureResident: false, ResidentTextureBytes: 0 } &&
                !Status("Sprite").IsTextureResident && host.Uploads == uploads, "sampling must not upload on-demand pages");
            child.Residency = TextureResidency.Pinned;
            Check(c.Value.IsResident && host.Uploads == uploads + 1 && memory.RestorationCount == 2, "pin triggers first upload");
            Check(Status("C") is { ResidentTextureBytes: 8, Statistics.TextureRestorationCount: 0 } page &&
                page.Statistics.TotalDeferredUploadTime > TimeSpan.Zero &&
                Status("Sprite") is { IsTextureResident: true, ResidentTextureBytes: 0 } &&
                resources.CaptureResidency("test").Sum(r => r.ResidentTextureBytes) == memory.UsedBytes - baseline,
                "charge the physical atlas once");
        }
        Check(memory.UsedBytes == baseline && memory.ReclaimableTextureCount == 0, "last lease releases all storage");
        Check(Status("B") is { ResidentTextureBytes: 0, IsLoaded: false, Statistics.TextureEvictionCount: 2,
            Statistics.UnloadCount: 1 }, "unload preserves eviction history");

        // A cancelled lookahead must not keep a deferred plan for the next, immediate load.
        resources.Mount(new TestCatalog("lookahead", [
            TestCatalog.Image("A", "all", 2, 1, pixels), TestCatalog.Image("B", "all", 2, 1, pixels)]).Open());
        using (var preload = resources.Get<Image>(new("lookahead", "A")).BeginGroupPreload())
            Check(!preload.Advance(TimeSpan.Zero), "leave the second planned page unconsumed");
        memory.DefaultResidency = TextureResidency.Automatic;
        using var fresh = resources.Load<Image>("lookahead", "B");
        Check(fresh.Value.IsResident && fresh.Value.Residency == TextureResidency.Automatic,
            "cancelled plans must not leak into the next load");
        resources.DiagnosticsLevel = ResourceDiagnosticsLevel.Off;
        memory.Trim();
        fresh.Value.GetRenderSource();
        Check(fresh.Value.IsResident && fresh.Value.AssetOwner.Statistics == null &&
            resources.CaptureLeases().Length == 0, "eviction and restore still work without collecting timings");
        resources.DiagnosticsLevel = ResourceDiagnosticsLevel.Basic;
        memory.Trim();
        fresh.Value.GetRenderSource();
        var simple = resources.CaptureResidency("lookahead").Single(x => x.Id.Name == "B").Statistics;
        Check(simple.TextureEvictionCount == 1 && simple.TextureRestorationCount == 1 &&
            simple.TotalTextureRestorationTime == default, "already loaded images follow the new mode");
    }

    public static void ImmutablePage()
    {
        var host = new TextureHost();
        using var gpu = new WebGPUGraphicsDriver(host, 16, 16);
        using var render = new RenderContext(gpu);
        using var resources = new ResourceManager();
        resources.Register(new ImageResourceLoader(render));
        var catalog = new TestCatalog("test", [TestCatalog.Image("Page", "group", 2, 2,
            [1, 2, 3, 255, 4, 5, 6, 255, 7, 8, 9, 255, 10, 11, 12, 255])]);
        resources.Mount(catalog.Open());
        using var lease = resources.Load<Image>("test", "Page");
        var original = lease.Value.GetRenderSource();
        using var child = gpu.CreateImage(lease.Value, 1, 0, 1, 2);
        var read = new int[2];
        gpu.GetImageDataAsync(child, read).GetAwaiter().GetResult();
        Check((uint)read[0] == 0xff060504 && (uint)read[1] == 0xff0c0b0a, "immutable WebGPU region read");
        host.FailUpload = true;
        int deletes = host.Deletes;
        try { gpu.SetImageData(child, [1, 2]); throw new Exception("Upload failure ignored."); }
        catch (InvalidOperationException) { }
        Check(host.Deletes == deletes + 1 && !original.IsDisposed && child.GetRenderSource() == original,
            "failed replacement must retire only the new allocation");
        host.FailUpload = false;
        int uploads = host.Uploads;
        gpu.SetImageData(child, [1, 2]);
        Check(original.IsDisposed && host.Uploads == uploads + 1 && child.GetRenderSource() == lease.Value.GetRenderSource(),
            "first partial write must upload the patched page once");
        Check(host.LastUpload.AsSpan().SequenceEqual(new byte[] { 1, 2, 3, 255, 1, 0, 0, 0, 7, 8, 9, 255, 2, 0, 0, 0 }),
            "patched page and untouched neighbors");
    }

    public static void GroupLifetime()
    {
        var glHost = new TextureHost();
        using var gl = new WebGLGraphicsDriver(glHost, 16, 16);
        Verify(glHost, gl, gl.Present);
        var gpuHost = new TextureHost();
        using var gpu = new WebGPUGraphicsDriver(gpuHost, 16, 16);
        Verify(gpuHost, gpu, gpu.Present);
        try
        {
            using var invalid = gpu.CreateImage(1, 1);
            throw new InvalidOperationException("The context did not release the WebGPU driver.");
        }
        catch (ObjectDisposedException) { }

        using var updates = new WebGPUGraphicsDriver(gpuHost, 16, 16);
        byte[] pair = [255,0,0,255,0,255,0,255];
        using var image = updates.CreateAssetTexture("rgba8888",[new(2,1,0,8,8)],pair);
        int deletes = gpuHost.Deletes;
        updates.SetImageData(image,new Rect(1,0,1,1),new byte[]{0,0,255,255});
        Check(gpuHost.Deletes == deletes,"A partial update destroyed the original WebGPU allocation");
        updates.Dispose();
        Check(image.IsDisposed && gpuHost.Deletes == deletes + 2, "Device shutdown releases outstanding textures and its back buffer");
    }

    private static void Verify(TextureHost host, IGraphicsDriver driver, Action present)
    {
        byte[] pixels = [255, 0, 0, 255, 0, 255, 0, 255];
        var packed = new TestCatalog("actors", [TestCatalog.Image("Page", "hero", 2, 1, pixels)]);
        using var render = new RenderContext(driver);
        using var resources = new ResourceManager();
        resources.Register(new ImageResourceLoader(render));
        resources.Register(new BinaryResourceLoader());
        resources.Mount(packed.Open());
        var page = resources.Get<Image>(new("actors", "Page"));
        Image owner;
        var graphics = render.CreateGraphics();
        using (page.Load())
        {
            Image released;
            using (var preview = page.Load())
            {
                released = preview.Value;
                owner = released.GetRenderSource();
                Check(!owner.IsDisposed && released.Width == 2, "independent image view");
            }
            Check(!released.IsDisposed && !owner.IsDisposed, "the other lease pins the same page");
            int uploads = host.Uploads;
            using (var reselected = page.Load())
            {
                Check(!owner.IsDisposed && ReferenceEquals(owner, reselected.Value.GetRenderSource()), "reselection reuses the group texture");
                driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
                graphics.DrawImage(reselected.Value, 0, 0);
                driver.EndFrame();
                present();
                Check(host.Draws > 0, "reacquired texture submitted to the browser backend");
                Check(host.Deletes == 0 && uploads > 0 && host.Uploads == uploads, "no delete or reupload while another group lease is held");
            }
        }
        Check(owner.IsDisposed && host.Deletes == 1, "last group release deletes exactly one texture");
        int firstUploads = host.Uploads;
        using (var battle = page.Load())
            Check(!battle.Value.IsDisposed && !ReferenceEquals(owner, battle.Value.GetRenderSource()) && host.Uploads > firstUploads, "group reload uploads a fresh texture");
        Check(host.Deletes == 2, "reloaded texture released once");
        graphics.PrepareForReuse();
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class TextureHost : IWebGLGraphicsHost, IWebGPUGraphicsHost, IGraphicsBudgetSource
    {
        internal long SystemBytes;
        GraphicsBudgetEstimate IGraphicsBudgetSource.EstimateBudget(long trackedBytes)
            => SystemBytes < 0 ? throw new NotSupportedException() : GraphicsBudgetEstimate.FromSystemMemory(SystemBytes);

        internal int Api = 200, MaxSide = 4096;
        internal bool NativeRgba;
        public int GetApiVersion() => Api;
        public int GetMaxTextureSize() => MaxSide;
        public bool SupportsAssetTexture(string encoding) => NativeRgba && encoding == "rgba8888";
        public int Deletes { get; private set; }
        public int Uploads { get; private set; }
        public int Draws { get; private set; }
        public bool FailUpload;
        public byte[] LastUpload;
        public bool IsTextureFormatSupported(uint format) => true;
        public bool AllocateTexture(int id, int width, int height) => true;
        public bool UploadTexture(int id, int width, int height, uint format, nint data, int byteLength, int x, int y, int uploadWidth, int uploadHeight)
        {
            Uploads++;
            if (FailUpload) return false;
            LastUpload = new byte[byteLength];
            System.Runtime.InteropServices.Marshal.Copy(data, LastUpload, 0, byteLength);
            return data != 0 && byteLength > 0;
        }
        public bool UploadAssetMip(int id, string encoding, int level, int levels, int width, int height, nint data, int length)
        {
            Uploads++;
            return data != 0 && length > 0;
        }
        public void DeleteTexture(int id) => Deletes++;
        public bool ReadTexture(int id, int width, int height, nint destination, int byteLength) => throw new NotSupportedException();
        public void Clear(int targetId, int targetWidth, int targetHeight, int x, int y, int width, int height, float red, float green, float blue, float alpha) => throw new NotSupportedException();
        public void SubmitDraws(nint vertices, int vertexCount, nint commands, int commandCount)
        {
            if (vertexCount > 0 && commandCount > 0) Draws++;
            // WebGL and WebGPU share a packed command header followed by 64 constant words.
            for (int i = 0; i < commandCount; i++)
            {
                int offset = i * (56 + 64 * 4 + 8 * 4 + 32 * 4);
                int id = System.Runtime.InteropServices.Marshal.ReadInt32(commands, offset);
                if (id == 0) continue;
                Check(live.Contains(id), "drawing with a released program");
                Constants.Add(System.Runtime.InteropServices.Marshal.ReadInt32(commands, offset + 56));
            }
        }
        internal int Created, ProgramDeletes;
        internal readonly List<int> Constants = [];
        private readonly HashSet<int> live = [];
        private int Create(string fragment)
        {
            if (fragment == "fail") return 0;
            live.Add(++Created);
            return Created;
        }
        public int CreateRenderEffectProgram(string vertexShaderSource, string fragmentShaderSource, string parameterLayout) => Create(fragmentShaderSource);
        public int CreateRenderEffectProgram(string vertexShaderSource, string vertexEntryPoint, string fragmentShaderSource, string fragmentEntryPoint) => Create(fragmentShaderSource);
        public void DeleteRenderEffectProgram(int programId)
        {
            Check(live.Remove(programId), "double program release");
            ProgramDeletes++;
        }
        public void Flush() { }
        public void SetCursor(string cursor) { }
        public bool CanToggleFullScreen => true;
        public void SetFullScreen(bool fullScreen) { }
    }
}
