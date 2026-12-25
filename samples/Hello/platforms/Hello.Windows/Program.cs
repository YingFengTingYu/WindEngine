using WindEngine.Animation.Spine;
using WindEngine.App;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using WindEngine;
using WindEngine.Fonts;
using WindEngine.Platforms.Windows;
using WindEngine.Resources;

GraphicsBackend backend = args.Length > 0 ? Enum.Parse<GraphicsBackend>(args[0], true) : GraphicsBackend.Auto;
int frames = args.Length > 1 ? int.Parse(args[1]) : 0;
bool verticalSync = args.Length < 3 || bool.Parse(args[2]);
int frameRate = args.Length < 4 ? 60 : int.Parse(args[3]);
string storage = args.Length > 4 ? Path.GetFullPath(args[4]) : Path.Combine(WindowsHost.GetGameDataRoot("WindEngine"), "Hello");
using WindowsHost host = new(new WindowOptions(WindEngine.Generated.AppInfo.Title, storage)
{
    Backend = backend,
    FramePacing = new(frameRate, 15, verticalSync)
});
host.Run(services => new HelloApp(services, host.GraphicsBackendName, frames));
Console.WriteLine($"PASS {host.GraphicsBackendName}: application exited and returned ownership to host.");
sealed class HelloApp : Application
{
    private readonly string backend;
    private readonly int frameLimit;
    private Font title, body;
    private int frames;
    private Task loopProbe;
    private double seconds;
    private ResourceLease<RenderEffectDefinition> spineShader;
    private RenderEffect twoColor;
    private DeviceImage blackTexture;
    public HelloApp(AppHostServices host, string backend, int frameLimit) : base(host)
    {
        this.backend = backend;
        this.frameLimit = frameLimit;
        SpineModule.Register(this);
        RunWhenInactive = frameLimit > 0;
    }

    protected override void OnInitialize()
    {
        this.loopProbe = Loop.InvokeAsync(() => WindEngine.Samples.LoopProbe.RunAsync(this));
        Resources.MountAssetCatalog("hello", "Hello.assets.catalog");
        this.title = Fonts.Create(new WindEngine.Samples.HelloResources(Resources).Title, 42);
        this.body = Fonts.Create(23);
        spineShader = new SpineResources(Resources).TwoColor.Load();
        twoColor = Render.GraphicsDriver.RenderDevice.GetEffect(spineShader.Value);
        blackTexture = Render.GraphicsDriver.CreateImage(1, 1);
        Render.GraphicsDriver.SetImageData(blackTexture, [unchecked((int)0xFF000000)]);
    }

    protected override void OnUpdate(TimeSpan elapsed) => this.seconds += elapsed.TotalSeconds;
    protected override void OnDraw(DrawingContext graphics, double interpolation)
    {
        graphics.Clear(new Color(19, 26, 42));
        graphics.Font = this.title;
        graphics.Color = new Color(240, 246, 255);
        graphics.DrawString("WindEngine", 56, 95);
        graphics.Font = this.body;
        graphics.Color = new Color(166, 190, 214);
        graphics.DrawString("独立引擎 · 包内字体 · 原生窗口", 58, 146);
        graphics.DrawString($".NET 10 / {this.backend} / NuGet", 58, 189);
        Transform2D textMatrix = Transform2D.Identity;
        textMatrix.M02 = 58;
        textMatrix.M12 = 452;
        graphics.DrawStringMatrix("Noto：中文 日本語 한글 Ω 😀", textMatrix, this.body, Color.White);
        Transform2D box = Transform2D.Identity;
        box.M00 = 90;
        box.M11 = 90;
        box.M02 = 96 + (float)Math.Sin(this.seconds) * 30;
        box.M12 = 285;
        graphics.BltMatrix(Render.WhiteImage, ref box, new FRect(0, 0, 960, 540), new Color(77, 208, 176), DrawMode.Normal, new Rect(0, 0, 1, 1));
        for (int index = 0; index < 3; index++)
        {
            twoColor.SetColor("DarkColor", index switch
            {
                0 => new Color(255, 0, 0),
                1 => new Color(0, 255, 0),
                _ => new Color(0, 0, 255)
            });
            using RenderEffectAutoState state = new(graphics, twoColor);
            if (state.IsDone)
            {
                throw new InvalidOperationException("Missing Spine shader variant.");
            }

            graphics.DrawImage(blackTexture, new Rect(350 + index * 80, 250, 60, 60), new Rect(0, 0, 1, 1));
        }

        if (this.loopProbe.IsCompleted)
        {
            this.loopProbe.GetAwaiter().GetResult();
        }
        else if (this.seconds > 15)
        {
            throw new TimeoutException("AppLoop continuation did not complete.");
        }

        if (this.frameLimit > 0 && ++this.frames >= this.frameLimit && this.loopProbe.IsCompleted)
        {
            RequestExit();
        }
    }

    protected override void OnDispose()
    {
        blackTexture?.Dispose();
        spineShader?.Dispose();
    }
}
