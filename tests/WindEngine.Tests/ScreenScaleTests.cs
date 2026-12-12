using WindEngine.Input;
using WindEngine.Display;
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
        TranslatedSafeArea();
        TargetClips();
    }

    private static void ScaleGeometry()
    {
        foreach (var (mode, x, y, left, top) in new[]
        {
            (ScreenScaleMode.Expand, 2f, 2f, 20f, 0f), (ScreenScaleMode.Fit, 2f, 2f, 20f, 0f),
            (ScreenScaleMode.Cover, 4f, 4f, 0f, -24f), (ScreenScaleMode.MatchWidth, 4f, 4f, 0f, -24f),
            (ScreenScaleMode.MatchHeight, 2f, 2f, 20f, 0f), (ScreenScaleMode.Stretch, 4f, 2f, 0f, 0f),
            (ScreenScaleMode.Fixed, 1.5f, 1.5f, 0f, 0f)
        })
        {
            var view = Viewport.Create(80, 48, 800, 600, new ScreenScaleOptions(mode, 20, 24, FixedScale: 1.5f));
            var scales = view.Transform;
            Check(scales.ScaleX == x && scales.ScaleY == y && scales.OffsetX == left && scales.OffsetY == top);
            Check(view.TryPixelsToLogical(19, 24, out _) == (mode != ScreenScaleMode.Fit));
        }

        var fit = Viewport.Create(81, 48, 20, 24, new(ScreenScaleMode.Fit));
        Check(fit.ContentPixels == new FRect(20.5, 0, 40, 48));
        Check(fit.TryPixelsToLogical(20.5, 0, out var origin) && origin == default);
        Check(!fit.TryPixelsToLogical(60.5, 0, out _));
        Check(!fit.TryPixelsToLogical(20.49, 0, out _) && !fit.TryPixelsToLogical(21, 48, out _));
        Check(fit.Transform.PixelsToLogical(19.5, 0).X == -.5f);
        Check(fit.Transform.LogicalToPixelBounds(new Rect(0, 0, 1, 1)) == new Rect(20, 0, 3, 2));
        var standard = Viewport.Create(81, 48, 20, 24);
        Check(standard.Transform.OffsetX == 20 && standard.EnclosingLogicalBounds == new Rect(-10, 0, 41, 24));
        var expand = Viewport.Create(81, 48, 20, 24, new(ScreenScaleMode.Expand));
        Check(expand.Transform.OffsetX == 20.5 && expand.LogicalBounds.X == -10.25);
        var stretch = Viewport.Create(1001, 667, 1024, 768, new(ScreenScaleMode.Stretch));
        Check(stretch.EnclosingLogicalBounds == new Rect(0, 0, 1024, 768));
        var pixel = stretch.Transform.LogicalToPixels(123.5, 234.25);
        var logical = stretch.Transform.PixelsToLogical(pixel.X, pixel.Y);
        Check(Math.Abs(logical.X - 123.5) < .0001 && Math.Abs(logical.Y - 234.25) < .0001);
        Check(Viewport.Create(0, 0, 0, 0).LogicalBounds == new FRect(0, 0, 1, 1));
        Check(Viewport.Create(100000, 90000, 50000, 60000).Transform.OffsetX == 12500);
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

        Check(ReferenceEquals(app.Viewport, app.UI.Services.Viewport));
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
        var snapshot = app.Viewport;
        app.Render.FrameResolution = FrameRenderResolution.AtScale(.5);
        app.Tick(step);
        Check(app.DrawSize == (20, 24) && app.Render.FrameRenderSize == (40, 24));
        Check(Pixel(19, 5) == 0xff0e1923 && Pixel(58, 5) == 0xffc81020);
        Check(ReferenceEquals(snapshot, app.Viewport));
        var reduced = new UiAccessibilityTree().Capture(app.UI, new Rect(17, 11, 80, 48), true, true);
        Check(reduced.Nodes.Values.Single(node => node.Info.Name == "Clipped panel").VisibleBounds == new Rect(37, 13, 8, 8));
        Click(33, 10);
        Check(clicks == 2);
        var down = new InputPoint(33, 10);
        app.Input.Dispatch(InputEvent.Touch(new(5, down, default, false, InputTouchState.Pressed)));
        Check(app.UI.HasTouchCapture(5));
        app.Input.Dispatch(InputEvent.Touch(new(5, new(18, 10), down, true, InputTouchState.Moved)));
        Check(app.UI.HasTouchCapture(5));
        app.Input.Dispatch(InputEvent.Touch(new(5, new(18, 10), down, true, InputTouchState.Released)));
        Check(!app.UI.HasTouchCapture(5) && clicks == 2);
        app.Input.Dispatch(InputEvent.Touch(new(6, new(19.9f, 5), default, false, InputTouchState.Pressed)));
        Check(!app.UI.HasTouchCapture(6));

        app.Scale = new(ScreenScaleMode.Fixed, FixedScale: 2);
        app.Render.FrameResolution = FrameRenderResolution.Native;
        app.Resize(80, 48, 800, 600, UiThickness.Zero);
        app.Tick(step);
        Check(snapshot.Transform.OffsetX == 20 && app.Viewport.Transform.OffsetX == 0);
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

    private static void TargetClips()
    {
        var fit = Viewport.Create(81, 48, 20, 24, new(ScreenScaleMode.Fit));
        var reduced = RenderTargetTransform.FromOutput(fit.Transform, fit.ContentPixels, 20, 24);
        Check(reduced == RenderTargetTransform.Identity);
        var camera = Transform2D.Identity;
        camera.M02 = .25f;
        var stretch = new RenderTargetTransform(2, 3, .5f, 1);
        var clip = new Rect(1, 2, 4, 3);
        Check(RenderTargetTransform.Clip(clip, stretch, camera, 40, 40) == new Rect(3, 7, 8, 9));
        Check(RenderTargetTransform.Clip(clip, null, camera, 4, 4) == new Rect(1, 2, 3, 2));
        Check(RenderTargetTransform.Clip(Rect.Empty, stretch, camera, 4, 4).IsEmpty());
    }

    private static void TranslatedSafeArea()
    {
        using var driver = TestGraphics.Create(new TestHost(80, 48));
        using var app = CreateApp(driver);
        app.Resize(80, 48, 80, 48);
        app.Scale = new(ScreenScaleMode.Expand, Offset: new(6, 4));
        app.Resize(80, 48, 40, 24);
        var scales = app.Viewport.Transform;
        app.SetSafeAreaInsets(new UiThickness(10, 8, 2, 4));
        Check(scales.ScaleX == 2 && scales.OffsetX == 6 && scales.OffsetY == 4);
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
