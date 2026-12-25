using WindEngine.Assets.Storage;
using WindEngine.Resources.Loaders;
using WindEngine.App;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Geometry;
using WindEngine.Graphics.Rendering;
using WindEngine;
using WindEngine.Assets;
using WindEngine.Resources;

var effectDirectory = args.FirstOrDefault(a => a.StartsWith("--effects="))?["--effects=".Length..];
bool msaa = args.Contains("--msaa") || args.Contains("--msaa-fallback");
Action<RenderContext> checks = args.Contains("--memory") ? MemoryReadback.Run : args.Contains("--textures") ? TextureReadback.Run
    : args.Contains("--legacy") ? LegacyReadback.Run : msaa ? context => MultisampleReadback.Run(context, args.Contains("--msaa-fallback"))
    : args.Contains("--fonts") ? FontReadback.Run : args.Contains("--compute") ? context => ComputeReadback.Run(context, effectDirectory) : RunChecks;
#if SDL3
if (args.Contains("--offline-only"))
{
    System.Runtime.InteropServices.NativeLibrary.SetDllImportResolver(typeof(WindEngine.Graphics.SDLGPU.SdlGpuGraphicsDriver).Assembly,
        static (name, _, _) => name == "SDL3_shadercross"
            ? throw new InvalidOperationException("Attempted runtime conversion of an offline SDL GPU shader.") : 0);
}
var backend = Enum.Parse<GraphicsBackend>(args.FirstOrDefault(a => !a.StartsWith("--")) ?? "Auto", true);
var options = new WindEngine.Hosts.SDL3.SdlWindowOptions("SDL GPU render test", Path.GetTempPath()) { Width = 64, Height = 32, Backend = backend, EnableAudio = false, DebugGpu = args.Contains("--debug") };
using var sdl = new WindEngine.Hosts.SDL3.SdlHost(options);
Console.WriteLine(sdl.GraphicsBackendName);
sdl.Run(services => new ProbeApp(services, checks));
#elif VISIONOS
using var host = new WindEngine.Platforms.visionOS.VisionOSHost(
    services => args.Contains("--editor") ? new VisionEditorProbe(services) :
        args.Contains("--services") ? new VisionServicesProbe(services) : new ProbeApp(services, checks),
    new() { EnableAudio = args.Contains("--services"), EnableDiagnostics = args.Contains("--diagnostics") });
Environment.ExitCode = host.Run();
#elif !MACOS && !IOS && !METAL
string requestedApi = args.FirstOrDefault() ?? (OperatingSystem.IsLinux() ? "OpenGL" : "Direct3D9");
if (OperatingSystem.IsLinux() || requestedApi is "OpenGLES" or "SdlCapture")
{
    bool capture = requestedApi == "SdlCapture";
    if (capture && WindEngine.Hosts.SDL2.SdlNative.SetHintWithPriority("SDL_AUDIODRIVER", "dummy",
        WindEngine.Hosts.SDL2.SdlHintPriority.Override) != WindEngine.Hosts.SDL2.SdlBool.True)
        throw new InvalidOperationException("Could not select SDL's dummy capture driver.");
    var api = capture ? GraphicsBackend.OpenGLES : Enum.Parse<GraphicsBackend>(requestedApi);
    var options = new WindEngine.Hosts.SDL2.SdlWindowOptions("SDL2 render test", Path.GetTempPath())
    {
        Width = 64,
        Height = 32,
        Backend = api,
        EnableAudio = false
    };
    using var sdl = new WindEngine.Hosts.SDL2.SdlHost(options);
    sdl.Run(services => capture ? new CaptureProbe(services) : new ProbeApp(services, checks));
    return;
}
#endif
#if WINDOWS
if (requestedApi == "Direct3D8" && args.Contains("--process"))
{
    D3D8Readback.CheckProcess();
    return;
}
if (requestedApi is "Direct3D10" or "Direct3D11" or "Direct3D12" &&
    (args.Contains("--levels") || args.Contains("--fl9") || args.Any(a => a.StartsWith("--level="))))
{
    using var levelHost = new GraphicsHost(args);
    Direct3DLevelReadback.Run(levelHost, requestedApi, args, RunChecks);
    return;
}
if (requestedApi is "OpenGL" or "Vulkan" || (requestedApi is "Direct3D8" or "Direct3D10" or "Direct3D11" or "Direct3D12") && args.Contains("--host"))
{
    if (requestedApi == "Direct3D8" && args.Length == 2) checks = LegacyReadback.VerifyDrawing;
    var requested = Enum.Parse<GraphicsBackend>(args[0]);
    var options = new WindEngine.Platforms.Windows.WindowOptions("Render effect test", Path.GetTempPath())
    {
        Width = 64,
        Height = 32,
        Backend = requested,
        EnableAudio = false
    };
    var drivers = requested == GraphicsBackend.OpenGL && args.Contains("--legacy")
        ? new WindEngine.Platforms.Windows.WindowsGraphicsDrivers().Register(requested,
            app => new WindEngine.Platforms.Windows.OpenGLWindowsGraphicsBackend(app, fixedFunction: true))
        : null;
    using var windows = new WindEngine.Platforms.Windows.WindowsHost(options, drivers);
    windows.Run(services => new ProbeApp(services, checks));
    return;
}
#endif
#if WINDOWS || MACOS || IOS || METAL
using var host = new GraphicsHost(args);
#if MACOS || IOS || METAL
if (args.Contains("--legacy"))
{
    MetalLegacyReadback.Run(host, RunChecks);
    return;
}
#endif
using var standalone = new RenderContext(host.CreateDriver());
#if WINDOWS
if (requestedApi == "Direct3D9" && args.Contains("--recovery"))
{
    D3D9Recovery.Run(standalone, host, args.Contains("--legacy"));
    return;
}
if (standalone.GraphicsDriver is WindEngine.Graphics.Direct3D8.D3D8GraphicsDriver &&
    args.Skip(1).All(a => a is "--legacy" or "--16bit" or "--no-targets"))
{
    D3D8Readback.Run(standalone, host, args.Contains("--legacy"), args.Contains("--16bit"), args.Contains("--no-targets"));
    return;
}
#endif
checks(standalone);
#endif

void RunChecks(RenderContext context)
{
    if (effectDirectory != null && args.Contains("--shader-checks"))
    {
        ShaderReadback.Run(context, effectDirectory, !args.Contains("--sm2"));
        return;
    }
    var driver = context.GraphicsDriver;
    var caps = context.Capabilities;
#if MACOS || IOS || METAL || VISIONOS
    var metal = (WindEngine.Graphics.Metal.MetalGraphicsDriver)driver;
    Console.WriteLine($"Metal command queue {(metal.UsesMetal4 ? "4" : "classic")}, MSL {metal.ShaderApiVersion}");
    if (!caps.Device.Supports(GraphicsFeature.ComputeShader)) throw new Exception("Missing Metal device compute capability.");
#endif
    var formats = caps.GetTextureFormats(32, 32);
    if (!caps.Pipeline.RenderEffects || !caps.QueryTexture(56, 8, TextureUsage.RenderTarget).Available ||
        !formats.Any(f => !f.Compressed && f.SourceEncoding == "rgba8888") ||
        !formats.Any(f => f.Compressed && f.SourceEncoding == "bc3") ||
        caps.QueryTexture(caps.Textures.MaxWidth + 1, 1).Available)
        throw new InvalidOperationException("Reported capabilities disagree with the rendering path.");
    Console.WriteLine($"Texture limit {caps.Textures.MaxWidth}x{caps.Textures.MaxHeight}, " +
        $"{formats.Count(f => f.Upload.Support == FeatureSupport.Native)} native formats, {caps.Geometry}");
    using var resources = new ResourceManager();
    resources.Register(new RenderEffectResourceLoader());
    var catalog = args.FirstOrDefault(a => a.StartsWith("--effect-catalog="))?["--effect-catalog=".Length..];
    if (catalog == null)
    {
        var storage = new LooseAssetStorage(name => typeof(ProbeApp).Assembly.GetManifestResourceStream(name)
            ?? throw new FileNotFoundException(name));
        resources.Mount(new AssetPackage("wind.spine", "spine.catalog", storage));
    }
    else
    {
        ShaderReadback.RunCatalog(context, resources, catalog);
    }
    using var shader = catalog == null ? resources.Get<RenderEffectDefinition>(new ResourceId("wind.spine", "TwoColor")).Load()
        : ShaderReadback.LoadEffect(resources, "SpineTwoColor");
    using var targets = catalog == null ? null : ShaderReadback.LoadEffect(resources, "TwoTargets");
    if (targets != null && context.RenderDevice.GetEffect(targets.Value).IsSupported != (driver.MaxColorTargets > 1))
        throw new InvalidOperationException("TwoTargets support disagrees with the available color targets.");

    using var external = effectDirectory == null || args.Contains("--embedded-spine") ? null : new RenderEffectDefinition();
    if (external != null && !external.LoadFromMemory(File.ReadAllBytes(Path.Combine(effectDirectory!, "SpineTwoColor.windfx"))))
        throw new InvalidDataException(external.LastError);
    EffectLifetimeReadback.Run(context, external ?? shader.Value, args.Contains("--effect-stress") ? 128 : 2);
    if (args.Contains("--effect-stress")) EffectLifetimeReadback.SpriteBatches(context, external ?? shader.Value);

    // GetImageData returns packed ABGR. Start each pixel at opaque gray and shade the source half red.
    (DrawMode Mode, uint Pixel)[] cases =
    [
        (DrawMode.Normal, 0xff000080),
        (DrawMode.Multiply, 0xff000040),
        (DrawMode.Screen, 0xff8080c0),
        (DrawMode.SourceAlphaDestinationAlpha, 0xff8080ff),
        (DrawMode.Additive, 0xff8080ff),
        (DrawMode.Multiply, 0xff000040)
    ];
    const int cell = 8;
    int width = (cases.Length + 1) * cell;
    using var target = driver.CreateRenderTarget(width, cell);
    using var texture = driver.CreateImage(1, 1);
    driver.SetImageData(texture, [unchecked((int)0xff000000)]);
    using var graphicsScope = context.BorrowGraphics(target);
    var graphics = graphicsScope.Graphics;
    var effect = graphics.GetEffect(external ?? shader.Value);
    driver.BeginFrame((int)DrawMode.Normal, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
    graphics.Clear(new Color(128, 128, 128));
    if (!effect.IsSupported || !effect.IsTechniqueSupported("Default"))
        throw new InvalidOperationException("SpineTwoColor has no compatible Default technique.");
    effect.SetColor("DarkColor", new Color(128, 0, 0));
    using (var state = new RenderEffectAutoState(graphics, effect))
    {
        if (state.IsDone) throw new InvalidOperationException("Missing SpineTwoColor GPU pass.");
        for (int i = 0; i < cases.Length; i++)
        {
            graphics.DrawMode = cases[i].Mode;
            graphics.DrawImage(texture, new Rect(i * cell, 0, cell, cell), new Rect(0, 0, 1, 1));
        }
        graphics.ClearRect(cases.Length * cell, 0, cell, cell);
    }
    driver.EndFrame();
    var pixels = new int[width * cell];
    driver.GetImageData(target, pixels);
    for (int i = 0; i <= cases.Length; i++)
    {
        uint actual = unchecked((uint)pixels[(cell / 2) * width + i * cell + cell / 2]);
        uint expected = i < cases.Length ? cases[i].Pixel : 0;
        if (actual != expected)
        {
            string operation = i < cases.Length ? cases[i].Mode.ToString() : "ClearRect";
            throw new InvalidOperationException($"{operation} returned {actual:X8}, expected {expected:X8}.");
        }
    }
    if (driver.MaxColorTargets > 1)
    {
        using var first = driver.CreateRenderTarget(4, 2);
        using var second = driver.CreateRenderTarget(4, 2);
        using var detail = driver.CreateImage(1, 1);
        driver.SetImageData(detail, [unchecked((int)0xff00ff00)]);
        using var definition = targets == null ? new RenderEffectDefinition() : null;
        if (definition != null)
        {
            using var bytes = new MemoryStream();
            using var embedded = effectDirectory == null ? typeof(ProbeApp).Assembly.GetManifestResourceStream("TwoTargets.windfx")!
                : File.OpenRead(Path.Combine(effectDirectory, "TwoTargets.windfx"));
            embedded.CopyTo(bytes);
            if (!definition.LoadFromMemory(bytes.ToArray())) throw new InvalidDataException(definition.LastError);
        }
        using var mrtScope = context.BorrowGraphics(first, second);
        var mrt = mrtScope.Graphics;
        if (driver.RenderDevice.CurrentTargets != mrt.Targets || mrt.Targets.TargetCount != 2)
            throw new Exception("MRT acquisition did not bind both attachments.");
        var two = mrt.GetEffect(targets?.Value ?? definition);
        if (!two.IsSupported) throw new InvalidOperationException("Missing compatible MRT shaders.");
        driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
        using (var copy = mrt.Borrow())
        {
            if (copy.Graphics.Targets != mrt.Targets) throw new Exception("Copied MRT lost an attachment.");
            copy.Graphics.Clear(new Color(0,0,255));
            copy.Graphics.ClearRect(0, 0, 1, 1);
            if (driver.RenderDevice.CurrentTargets != mrt.Targets) throw new Exception("MRT clear left a single target bound.");
        }
        driver.EndFrame();
        int[] cleared = new int[8];
        foreach (var attachment in new[] { first, second })
        {
            driver.GetImageData(attachment, cleared);
            if (cleared[0] != 0 || cleared.Skip(1).Any(v => (uint)v != 0xffff0000)) throw new Exception("MRT clear failed.");
        }
        driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
        // A failed pass must unwind its run and leave both attachments usable.
        using var feedback = driver.CreateImage(second, 1, 0, 1, 1);
        two.SetTexture("DetailTexture", feedback);
        bool rejected = false;
        try { using var invalid = new RenderEffectAutoState(mrt, two); }
        catch (InvalidOperationException) { rejected = true; }
        if (!rejected || driver.RenderDevice.CurrentTargets != mrt.Targets)
            throw new Exception("Effect sampling a subregion of the second output was not rejected cleanly.");
        two.SetTexture("DetailTexture", detail);
        using (var pass = new RenderEffectAutoState(mrt, two))
        {
            if (pass.IsDone) throw new InvalidOperationException("No MRT pass.");
            using (var copy = mrt.Borrow())
                copy.Graphics.DrawImage(texture, new Rect(0, 0, 2, 2), new Rect(0, 0, 1, 1));
            two.SetTexture("DetailTexture", texture);
            mrt.DrawImage(detail, new Rect(2, 0, 2, 2), new Rect(0, 0, 1, 1));
        }
        driver.EndFrame();
        int[] output = new int[8];
        driver.GetImageData(first, output);
        if ((uint)output[0] != 0xff000000 || (uint)output[3] != 0xff00ff00) throw new Exception($"Primary output mismatch: {string.Join(", ", output.Select(v => v.ToString("X8")))}.");
        driver.GetImageData(second, output);
        if ((uint)output[0] != 0xff00ff00 || (uint)output[3] != 0xff000000) throw new Exception($"Second output mismatch {output[0]:X8}/{output[3]:X8}.");
        driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
        two.SetTexture("DetailTexture", null);
        using (var pass = new RenderEffectAutoState(mrt, two))
            mrt.DrawImage(texture, new Rect(0,0,4,2), new Rect(0,0,1,1));
        driver.EndFrame();
        driver.GetImageData(second, output);
        if (output.Any(pixel => (uint)pixel != 0xffffffff)) throw new Exception("Clearing a named texture left stale samples.");
    }
    RunMeshChecks(context);
#if SDL3
    CheckSkinning(context);
#elif MACOS || IOS || METAL || VISIONOS
    if (context.Capabilities.Mesh.Skinning == FeatureSupport.Native) CheckSkinning(context);
#elif WINDOWS
    if (context.RenderDevice.RenderEffectBackend is "d3d10" or "d3d11" or "d3d12" &&
        context.Capabilities.Mesh.Skinning == FeatureSupport.Native)
        CheckSkinning(context);
#endif
}

#if SDL3 || WINDOWS || MACOS || IOS || METAL || VISIONOS
static void CheckSkinning(RenderContext context)
{
    var device = (ISkinnedMeshDevice)context.GraphicsDriver;
    var white = System.Numerics.Vector4.One;
    MeshVertex3D[] vertices =
    [
        new(new(-.3f, -.6f, .5f), default, default, white),
        new(new(.3f, -.6f, .5f), default, default, white),
        new(new(0, .6f, .5f), default, default, white)
    ];
    MeshSkinWeights weight = new(1, 0, 0, 0, System.Numerics.Vector4.UnitX);
    using var skin = device.CreateSkinnedMesh(vertices, [0, 1, 2], [weight, weight, weight], 2);
    using var target = context.GraphicsDriver.CreateRenderTarget(32, 16);
    using var scope = context.BorrowGraphics(target);
    context.GraphicsDriver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
    scope.Graphics.Clear(Color.Black);
    device.ClearDepth();
    var identity = System.Numerics.Matrix4x4.Identity;
    foreach (float offset in new[] { -.5f, .5f })
        device.DrawSkinnedMesh(skin, [identity, System.Numerics.Matrix4x4.CreateTranslation(offset, 0, 0)], identity, null, white);
    context.GraphicsDriver.EndFrame();
    int[] pixels = new int[512];
    context.GraphicsDriver.GetImageData(target, pixels);
    if (pixels[264] != -1 || pixels[280] != -1 || (uint)pixels[272] != 0xff000000)
        throw new Exception("Each skinned draw must retain its joint palette.");
    Console.WriteLine($"PASS {context.RenderDevice.RenderEffectBackend} GPU skinning");
}
#endif

static void RunMeshChecks(RenderContext context)
{
    var driver = context.GraphicsDriver;
    if (driver is IStaticMeshDevice meshDevice)
    {
        float[] points = [-.38f, -.6f, .5f, .38f, -.6f, .5f, 0f, .6f, .5f];
        byte[] positions = System.Runtime.InteropServices.MemoryMarshal.AsBytes(points.AsSpan()).ToArray();
        byte[] colors = [255, 0, 0, 255, 255, 0, 0, 255, 255, 0, 0, 255];
        long initialBytes = context.Memory.BufferBytes;
        using var mesh = VertexGeometry.Upload(meshDevice, 3, [new(positions, 12), new(colors, 4)],
            [new(MeshAttribute.Position, VertexFormat3D.Float3, 0, 0), new(MeshAttribute.Color, VertexFormat3D.Rgba8Normalized, 1, 0)], [0, 1, 2]);
        if (context.Memory.BufferBytes < initialBytes + 3 * 48) throw new Exception("Missing mesh storage.");
        using var surface = driver.CreateRenderTarget(32, 16);
        using var gScope = context.BorrowGraphics(surface);
        var g = gScope.Graphics;
        driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
        g.Clear(Color.Black);
        driver.RenderDevice.BindTargets(new RenderTargetBinding(surface));
        meshDevice.ClearDepth();
        meshDevice.DrawInstances(mesh, [System.Numerics.Matrix4x4.CreateTranslation(-.5f, 0, 0), System.Numerics.Matrix4x4.CreateTranslation(.5f, 0, 0)],
            System.Numerics.Matrix4x4.Identity, null, System.Numerics.Vector4.One);
        driver.EndFrame();
        var image = new int[32 * 16];
        driver.GetImageData(surface, image);
        if ((uint)image[8 * 32 + 8] != 0xff0000ff || (uint)image[8 * 32 + 24] != 0xff0000ff || (uint)image[8 * 32 + 16] != 0xff000000)
            throw new Exception($"Instanced mesh pixel mismatch {image[264]:X8}/{image[280]:X8}/{image[272]:X8}.");
        driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
        g.Clear(Color.Black);
        driver.RenderDevice.BindTargets(new RenderTargetBinding(surface));
        meshDevice.ClearDepth();
        var blended = new MeshMaterial3D(null, new(1, 1, 1, .5f), MeshAlphaMode.Blend);
        meshDevice.DrawMesh(mesh, System.Numerics.Matrix4x4.CreateTranslation(0, 0, -.25f), blended);
        meshDevice.DrawMesh(mesh, System.Numerics.Matrix4x4.CreateTranslation(0, 0, .25f), blended);
        driver.EndFrame();
        driver.GetImageData(surface, image);
        uint center = (uint)image[8 * 32 + 16];
        if ((center & 0xffffff00) != 0xff000000 || (center & 255) is < 190 or > 193)
            throw new Exception($"Transparent color or depth writes incorrect: {center:X8} ({string.Join(",",image.Distinct().Select(v=>v.ToString("X8")))}).");
    }
    if (driver is IDynamicMeshDevice dynamicDevice)
    {
        var verts = new MeshVertex3D[]
        {
            new(new(-.8f,-.8f,.5f), System.Numerics.Vector3.UnitZ, default, System.Numerics.Vector4.One),
            new(new(.8f,-.8f,.5f), System.Numerics.Vector3.UnitZ, default, System.Numerics.Vector4.One),
            new(new(0,.8f,.5f), System.Numerics.Vector3.UnitZ, default, System.Numerics.Vector4.One)
        };
        using var lit = new LitMesh3D(dynamicDevice, verts, [0,1,2]);
        using var target3D = driver.CreateRenderTarget(16,16);
        using var surfaceScope = context.BorrowGraphics(target3D);
        var surface = surfaceScope.Graphics;
        var words = new int[256];
        void CheckLighting(MeshMaterial3D material, MeshLighting3D lighting, uint expected)
        {
            driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
            surface.Clear(Color.Black);
            dynamicDevice.ClearDepth();
            lit.Draw(System.Numerics.Matrix4x4.Identity, System.Numerics.Matrix4x4.Identity, material, lighting);
            driver.EndFrame();
            driver.GetImageData(target3D, words);
            if ((uint)words[136] != expected) throw new Exception($"Lighting/fog pixel {words[136]:X8}, expected {expected:X8}.");
        }
        using var translucent = driver.CreateImage(1,1);
        driver.SetImageData(translucent, [unchecked((int)0x80000080)]);
        CheckLighting(new(translucent, System.Numerics.Vector4.One, MeshAlphaMode.Blend), MeshLighting3D.Unlit, 0xff000080);
        CheckLighting(MeshMaterial3D.Default, new(default, System.Numerics.Vector3.UnitX, System.Numerics.Vector3.UnitZ), 0xff0000ff);
        using var black = driver.CreateImage(1, 1);
        driver.SetImageData(black, [unchecked((int)0xff000000)]);
        CheckLighting(new(black, System.Numerics.Vector4.One), MeshLighting3D.Unlit with
        {
            Fog = new(System.Numerics.Vector3.UnitY, new(0, 0, -10), 0, 2)
        }, 0xff00ff00);
    }
    Console.WriteLine($"{driver.RenderDevice.RenderEffectBackend} API {driver.RenderDevice.RenderEffectApiVersion}, {driver.MaxColorTargets} color targets: PASS");
}

internal sealed class CaptureProbe(AppHostServices services) : Application(services)
{
    protected override void OnInitialize()
    {
        Microphone.StartAsync().GetAwaiter().GetResult();
        var buffer = new short[1024];
        if (!SpinWait.SpinUntil(() => Microphone.Read(buffer) > 0, 2000)) throw new IOException("SDL capture timed out.");
        Console.WriteLine($"SDL2 capture: {Microphone.SampleRate} Hz PCM16");
        Microphone.Stop();
        RequestExit();
    }
    protected override void OnDraw(DrawingContext graphics, double interpolation) { }
}

internal sealed class ProbeApp(AppHostServices services, Action<RenderContext> check) : Application(services)
{
    protected override void OnInitialize()
    {
        try { check(Render); }
        catch (Exception e) { Console.Error.WriteLine(e); throw; }
        RequestExit();
    }
    protected override void OnDraw(DrawingContext graphics, double interpolation) { }
}

#if VISIONOS
internal sealed class VisionServicesProbe(AppHostServices services) : Application(services)
{
    private Task<IReadOnlyList<AccessibilityVoice>> voices;
    private Task<bool> cancel;

    protected override void OnInitialize()
    {
        if (System.Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier is not ("visionos-arm64" or "visionossimulator-arm64") ||
            !Microphone.IsSupported ||
            Notifications.Delivery != WindEngine.App.Services.NotificationDelivery.SystemScheduled)
        {
            throw new Exception("Missing visionOS services.");
        }

        Storage.UserData.Write("vision-probe", "存档"u8);
        if (!Storage.UserData.Read("vision-probe").AsSpan().SequenceEqual("存档"u8))
        {
            throw new Exception("Save data round trip failed.");
        }

        // Exercise the main-queue callbacks without asking for permissions.
        voices = Speech.GetVoicesAsync("zh-CN");
        cancel = Notifications.ReplaceAsync([]);
    }

    protected override void OnUpdate(TimeSpan elapsed)
    {
        if (ExitRequested || !voices.IsCompleted || !cancel.IsCompleted)
        {
            return;
        }

        if (!cancel.GetAwaiter().GetResult())
        {
            throw new Exception("Failed to cancel pending notifications.");
        }

        Console.WriteLine($"visionOS services: PASS, {voices.GetAwaiter().GetResult().Count} voices");
        RequestExit();
    }

    protected override void OnDraw(DrawingContext graphics, double interpolation) { }
}
#endif
