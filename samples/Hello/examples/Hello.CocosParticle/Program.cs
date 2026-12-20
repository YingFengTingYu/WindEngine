using WindEngine.Assets.Storage;
using WindEngine.Resources.Loaders;
using WindEngine.App;
using WindEngine.Graphics.Direct3D11;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using StbImageWriteSharp;
using WindEngine;
using WindEngine.Particles.Cocos;
using WindEngine.Fonts;
using WindEngine.Platforms.Windows;
using WindEngine.Resources;

string Value(string option, string fallback)
{
    int index = Array.IndexOf(args, option);
    return index >= 0 && index + 1 < args.Length ? args[index + 1] : fallback;
}
if (args.Contains("--verify-blends"))
{
    ParticleBlendVerification.Run(Path.GetFullPath(Value("--output", "artifacts/cocos-particle/blends")));
    return;
}
string catalog = Path.GetFullPath(Value("--catalog", "artifacts/cocos-particle/original.catalog"));
if (!File.Exists(catalog))
{
    throw new FileNotFoundException("Run samples/Hello/examples/Hello.CocosParticle/prepare-original.ps1 -Apk <original.apk> first.", catalog);
}
if (args.Contains("--headless"))
{
    string output = Path.GetFullPath(Value("--output", "artifacts/cocos-particle/frames"));
    Directory.CreateDirectory(output);
    using var headless = new HeadlessHost();
    var driver = new D3D11GraphicsDriver(headless, 0, false);
    using RenderContext render = new(driver);
    using ResourceManager resources = new();
    resources.Register(new ImageResourceLoader(render));
    CocosParticleModule.Register(resources);
    resources.MountAssetCatalog("cocos-original", Path.GetFileName(catalog), new LooseAssetStorage(Path.GetDirectoryName(catalog)!));
    using (ParticleDemo demo = new(render, resources))
    {
        using DeviceImage target = driver.CreateRenderTarget(960, 540);
        using var scope = render.BorrowGraphics(target);
        DrawingContext graphics = scope.Graphics;
        int[] pixels = new int[960 * 540];
        for (int effect = 0; effect < ParticleDemo.Names.Length; effect++)
        {
            demo.Select(effect);
            for (int frame = 0; frame < 180; frame++) { demo.Update(1f / 60, false); }
            driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
            demo.Draw(graphics);
            driver.EndFrame();
            driver.GetImageData(target, pixels);
            byte[] rgba = System.Runtime.InteropServices.MemoryMarshal.AsBytes(pixels.AsSpan()).ToArray();
            string destination = Path.Combine(output, ParticleDemo.Names[effect] + ".png");
            using (FileStream file = File.Create(destination))
            {
                new ImageWriter().WritePng(rgba, 960, 540, ColorComponents.RedGreenBlueAlpha, file);
            }
            int changed = 0;
            foreach (int pixel in pixels) { if (pixel != unchecked((int)0xff27160d)) { changed++; } }
            if (changed < 50 || demo.Current.Count == 0) { throw new InvalidOperationException("Original effect did not produce a visible frame."); }
            Console.WriteLine($"PASS {ParticleDemo.Names[effect]}: live={demo.Current.Count}, rate={demo.Current.EmissionRate:F4}, visiblePixels={changed}, {destination}");
            demo.Current.Stop();
            for (int frame = 0; frame < 600; frame++) { demo.Update(1f / 60, false); }
            if (!demo.Current.IsFinished) { throw new InvalidOperationException("Stopped particles did not drain."); }
        }
    }
    resources.Unmount("cocos-original");
    return;
}
GraphicsBackend backend = Enum.Parse<GraphicsBackend>(Value("--backend", "Direct3D11"), true);
int frames = int.Parse(Value("--frames", "0"));
string storage = Path.Combine(WindowsHost.GetGameDataRoot("WindEngine"), "CocosParticle");
using WindowsHost host = new(new WindowOptions("WindEngine · Cocos particles", storage) { Backend = backend, EnableAudio = false });
host.Run(services => new ParticleApp(services, catalog, frames));
Console.WriteLine($"PASS {host.GraphicsBackendName}: original particle demo exited.");

internal sealed class ParticleApp(AppHostServices services, string catalog, int frameLimit) : Application(services)
{
    private ParticleDemo demo;
    private Font font;
    private int frames;
    protected override void OnInitialize()
    {
        RunWhenInactive = frameLimit > 0;
        CocosParticleModule.Register(this);
        Resources.MountAssetCatalog("cocos-original", Path.GetFileName(catalog), new LooseAssetStorage(Path.GetDirectoryName(catalog)!));
        demo = new(Render, Resources);
        font = Fonts.Create(22);
    }
    protected override void OnUpdate(TimeSpan elapsed) => demo.Update((float)elapsed.TotalSeconds, true);
    protected override void OnDraw(DrawingContext graphics, double interpolation)
    {
        demo.Draw(graphics);
        graphics.Font = font;
        graphics.Color = Color.White;
        graphics.DrawString($"Cocos 3.6 / {ParticleDemo.Names[demo.Selected]} / {demo.Current.Count} particles", 24, 36);
        graphics.DrawString("Original plist + PNG · cycles every 6 seconds", 24, 66);
        if (frameLimit > 0 && ++frames >= frameLimit) { RequestExit(); }
    }
    protected override void OnDispose() { demo?.Dispose(); font?.Dispose(); }
}

internal sealed class HeadlessHost : IGraphicsDriverHost, IDisposable
{
    [System.Runtime.InteropServices.DllImport("user32", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern nint CreateWindowExW(uint exStyle, string cls, string name, uint style, int x, int y, int width, int height, nint parent, nint menu, nint module, nint data);
    [System.Runtime.InteropServices.DllImport("user32")]
    private static extern bool DestroyWindow(nint window);
    public nint WindowHandle { get; } = CreateWindowExW(0, "STATIC", "Particle capture", 0, 0, 0, 960, 540, 0, 0, 0, 0);
    public HeadlessHost()
    {
        if (WindowHandle == 0) throw new InvalidOperationException("Could not create the capture window.");
    }
    public void Dispose() => DestroyWindow(WindowHandle);
    public int BackBufferWidth => 960;
    public int BackBufferHeight => 540;
    public int DisplayWidth => 960;
    public int DisplayHeight => 540;
    public bool IsFullScreen => false;
    public bool IsRenderThread => true;
    public void InvokeOnRenderThread(Action action) => action();
    public T InvokeOnRenderThread<T>(Func<T> action) => action();
    public void SetPreferredWindowSize(int width, int height) { }
    public void SetFullScreen(bool fullScreen) { }
    public void ToggleFullScreen() { }
}
