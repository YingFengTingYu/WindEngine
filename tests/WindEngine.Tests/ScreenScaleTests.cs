using WindEngine.App;
using WindEngine.Graphics.Direct3D11;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Rendering;
using WindEngine;
using WindEngine.UI.Accessibility;
using WindEngine.UI.Containers;
using WindEngine.UI.Controls;
using WindEngine.UI.Core;
using WindEngine.UI.Geometry;
using WindEngine.UI.Layout;

internal static class ScreenScaleTests
{
    public static void Run()
    {
        ScaleGeometry();
        SharedViewport();
        LegacySafeArea();
    }

    private static void ScaleGeometry()
    {
        var scales = new ScreenScales();
        foreach (var (mode, x, y, left, top) in new[]
        {
            (ScreenScaleMode.Expand, 2f, 2f, 20f, 0f), (ScreenScaleMode.Fit, 2f, 2f, 20f, 0f),
            (ScreenScaleMode.Cover, 4f, 4f, 0f, -24f), (ScreenScaleMode.MatchWidth, 4f, 4f, 0f, -24f),
            (ScreenScaleMode.MatchHeight, 2f, 2f, 20f, 0f), (ScreenScaleMode.Stretch, 4f, 2f, 0f, 0f),
            (ScreenScaleMode.Fixed, 1.5f, 1.5f, 0f, 0f)
        })
        {
            scales.Init(80, 48, 800, 600, new ScreenScaleOptions(mode, 20, 24, FixedScale: 1.5f));
            Check(scales.ScaleRatioX == x && scales.ScaleRatioY == y && scales.TranslationX == left && scales.TranslationY == top);
            Check(scales.TryMapPoint(new FPoint(19, 24), out _) == (mode != ScreenScaleMode.Fit));
        }

        scales.Init(81, 48, 20, 24, new ScreenScaleOptions(ScreenScaleMode.Fit));
        Check(scales.ContentPixels == new FRect(20.5, 0, 40, 48));
        Check(scales.TryMapPoint(new FPoint(20.5, 0), out var origin) && origin == new FPoint(0, 0));
        Check(!scales.TryMapPoint(new FPoint(60.5, 0), out _));
    }

    private static void SharedViewport()
    {
        var host = new TestHost(80, 48);
        using var driver = TestGraphics.Create(host);
        using var app = CreateApp(driver);
        app.Scale = new(ScreenScaleMode.Fit, 20, 24, BarColor: new Color(14, 25, 35));
        app.Resize(80, 48, 800, 600, new UiThickness(4, 0, 0, 0));
        app.Initialize();

        int clicks = 0;
        var root = new UiPanelNode { Layout = UiLayoutSpec.Fill() };
        root.Add(new UiPanelNode
        {
            Layout = UiLayoutSpec.Absolute(-4, 1, 8, 4),
            FillColor = new(0, 200, 40),
            AccessibleName = "Clipped panel"
        });
        root.Add(new UiButtonNode { Layout = UiLayoutSpec.Absolute(6, 4, 4, 5), Activated = _ => clicks++ });
        using var handle = app.UI.AddRoot(new UiRoot(root) { DrawWithManager = true, UpdateWithManager = true });
        var step = TimeSpan.FromMilliseconds(20);
        app.Tick(step);

        Check(ReferenceEquals(app.Render.ScreenScales, app.UI.Services.ScreenScales));
        Check(app.DrawSize == (40, 48) && app.Render.FrameRenderSize == (80, 48));
        Check(root.Bounds.Width == 20 && root.Bounds.Height == 24);
        Check(app.SafeAreaBounds == new UiRect(0, 0, 20, 24));
        Check(Pixel(19, 5) == 0xff0e1923 && Pixel(60, 5) == 0xff0e1923);
        Check(Pixel(20, 5) == 0xff00c828 && Pixel(57, 5) == 0xffc81020);
        var accessible = new UiAccessibilityTree().Capture(app.UI, new Rect(0, 0, 80, 48), true, true);
        Check(accessible.Nodes.Values.Single(node => node.Info.Name == "Clipped panel").VisibleBounds == new Rect(20, 2, 8, 8));
        Click(19, 5);
        Click(31, 10);
        Click(33, 10);
        Check(clicks == 1);

        app.SetSafeAreaInsets(new UiThickness(24, 0, 0, 0));
        Check(app.SafeAreaBounds == new UiRect(2, 0, 18, 24));
        app.Render.FrameResolution = FrameRenderResolution.AtScale(.5);
        app.Tick(step);
        Check(app.DrawSize == (20, 24) && app.Render.FrameRenderSize == (40, 24));
        Check(Pixel(19, 5) == 0xff0e1923 && Pixel(58, 5) == 0xffc81020);
        Click(33, 10);
        Check(clicks == 2);

        app.Scale = new(ScreenScaleMode.Fixed, FixedScale: 2);
        app.Render.FrameResolution = FrameRenderResolution.Native;
        app.Resize(80, 48, 800, 600, UiThickness.Zero);
        app.Tick(step);
        Check(root.Bounds.Width == 40 && app.DrawSize == (80, 48));
        Check(Pixel(7, 5) == 0xff00c828 && Pixel(8, 5) == 0xffc81020);

        host.BackBufferWidth = 48;
        host.BackBufferHeight = 32;
        ((D3D11GraphicsDriver)driver).OnClientSizeChanged();
        app.Resize(48, 32, 800, 600);
        app.Tick(step);
        Check(root.Bounds.Width == 24 && root.Bounds.Height == 16 && app.DrawSize == (48, 32));
        Check(Pixel(7, 5) == 0xff00c828 && Pixel(8, 5) == 0xffc81020);
        Click(13, 10);
        Check(clicks == 3);

        uint Pixel(int x, int y) => unchecked((uint)driver.ReadFrame()[y * driver.BackBufferWidth + x]);
        void Click(int x, int y)
        {
            var mouse = new InputMouseState(new(x, y), default, default, 0);
            app.Input.Dispatch(InputEvent.Mouse(mouse with { LeftButton = InputButtonState.Pressed }));
            app.Input.Dispatch(InputEvent.Mouse(mouse));
        }
    }

    private static void LegacySafeArea()
    {
        using var driver = TestGraphics.Create(new TestHost(80, 48));
        using var app = CreateApp(driver);
        app.Resize(80, 48, 80, 48);
        ScreenScales scales = app.Render.ScreenScales;
        scales.Init(80, 48, 40, 24, 6, 4);
        app.SetSafeAreaInsets(new UiThickness(10, 8, 2, 4));
        Check(scales.ScaleRatioX == 2 && scales.TranslationX == 6 && scales.TranslationY == 4);
        Check(app.SafeAreaBounds == new UiRect(2, 2, 34, 18));
    }

    private static ScaleApp CreateApp(IGraphicsDriver driver) =>
        new(new AppHostServices(driver, new EmptyInput(), new TestRegistry(), _ => { }, null));

    private sealed class ScaleApp(AppHostServices services) : Application(services)
    {
        public ScreenScaleOptions Scale { get; set; }
        public (int Width, int Height) DrawSize { get; private set; }

        protected override ScreenScaleOptions ChooseScreenScale(int drawableWidth, int drawableHeight) => Scale;

        protected override void OnDraw(DrawingContext graphics, double interpolation)
        {
            graphics.Clear(new Color(200, 16, 32));
            DrawSize = (Render.GraphicsDriver.ViewportWidth, Render.GraphicsDriver.ViewportHeight);
        }
    }

    private static void Check(bool condition, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(condition))] string expression = "")
    {
        if (!condition) throw new InvalidOperationException(expression);
    }
}
