using WindEngine.Animation.Spine;
using WindEngine.Input;
using WindEngine.App;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using WindEngine;
using WindEngine.Fonts;
using WindEngine.Resources;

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
    private bool scaleKeyDown, rateKeyDown;
    public HelloApp(AppHostServices host, string backend, int frameLimit) : base(host)
    {
        this.backend = backend;
        this.frameLimit = frameLimit;
        SpineModule.Register(this);
        RunWhenInactive = frameLimit > 0;
    }

    protected override void OnInitialize()
    {
        Input.EventReceived += OnInput;
        this.loopProbe = Loop.InvokeAsync(() => WindEngine.Samples.LoopProbe.RunAsync(this));
        this.title = Fonts.Create(42);
        this.body = Fonts.Create(23);
        spineShader = new SpineResources(Resources).TwoColor.Load();
        twoColor = Render.GraphicsDriver.RenderDevice.GetEffect(spineShader.Value);
        blackTexture = Render.GraphicsDriver.CreateImage(1, 1);
        Render.GraphicsDriver.SetImageData(blackTexture, [unchecked((int)0xFF000000)]);
    }

    private void OnInput(InputEvent input)
    {
        if (input.Kind != InputEventKind.Keyboard || input.KeyboardState is not { } keyboardState) return;
        bool ratePressed = !keyboardState.IsKeyUp(KeyCode.F2);
        if (ratePressed && !rateKeyDown)
        {
            var policy = Presentation.Requested;
            Presentation.Request(policy with
            {
                Rate = policy.Rate == RenderRate.Cap(30) ? RenderRate.FollowDisplay : RenderRate.Cap(30)
            });
        }
        rateKeyDown = ratePressed;

        bool pressed = !keyboardState.IsKeyUp(KeyCode.F4);
        if (pressed && !scaleKeyDown)
            Render.FrameResolution = Render.FrameResolution == FrameRenderResolution.Native
                ? FrameRenderResolution.AtScale(0.75) : FrameRenderResolution.Native;
        scaleKeyDown = pressed;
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
        graphics.DrawString("独立引擎 · 包内字体 · 浏览器画布", 58, 146);
        graphics.DrawString($".NET 10 / {this.backend} / WebAssembly", 58, 189);
        graphics.DrawString($"F4 · 渲染分辨率 {Render.FrameRenderSize.Width}×{Render.FrameRenderSize.Height}", 58, 225);
        string cadence = Presentation.Status.RateLimit is double cap ? $"≤ {cap:0.##} FPS" : "跟随浏览器";
        graphics.DrawString($"F2 · 渲染节奏 {cadence}", 510, 225);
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
