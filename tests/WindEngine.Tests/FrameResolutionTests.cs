using WindEngine.Display;
using WindEngine.UI.Accessibility;
using WindEngine.App;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using WindEngine;
using WindEngine.Fonts;
using WindEngine.UI.Containers;
using WindEngine.UI.Controls;
using WindEngine.UI.Core;
using WindEngine.UI.Geometry;
using WindEngine.UI.Layout;

internal static class FrameResolutionTests
{
    public static void Run()
    {
        var limit = FrameRenderResolution.FitWithin(1920, 1080);
        Check(limit.GetSize(3840, 2160) == (1920, 1080));
        Check(limit.GetSize(3440, 1440) == (1920, 804));
        Check(limit.GetSize(1600, 1200) == (1440, 1080));
        Check(limit.GetSize(800, 600) == (800, 600));
        Check(FrameRenderResolution.AtScale(0.75).GetSize(3840, 2160) == (2880, 1620));
        Check(FrameRenderResolution.AtScale(0.75).GetSize(1001, 667) == (751, 500));
        Check(FrameRenderResolution.AtScale(0.01).GetSize(1, 99) == (1, 1));

        using var driver = TestGraphics.Create(new TestHost());
        var input = new TouchSource();
        var ime = new TextInputProbe();
        using var app = new ResolutionApp(new(driver, input, new TestRegistry(), _ => { }, ime));
        app.Resize(32, 32, 16, 12, new UiThickness(4, 6, 2, 4));
        app.Initialize();
        var safeArea = app.SafeAreaBounds;
        Check(safeArea == new UiRect(2, 1, 13, 11));
        var step = TimeSpan.FromMilliseconds(20);

        app.Tick(step);
        Check(app.DrawSize == (32, 32) && app.FrameTarget == null);
        CheckPixels();

        app.Render.FrameResolution = FrameRenderResolution.AtScale(0.5);
        input.PressAndRelease(24, 22);
        app.Tick(step);
        Check(app.DrawSize == (16, 16) && app.FrameTarget != null);
        Check(app.Render.ScreenWidth == 32 && app.Render.ScreenHeight == 32);
        Check(app.SafeAreaBounds == safeArea);
        Check(app.Field.IsFocused && ime.Enabled);
        var imeState = ime.State;
        Check(imeState.ControlRectangle == new TextInputRectangle(18, 18, 12, 8));
        Check(imeState.CaretRectangle.Width > 0 && imeState.CaretRectangle.Height > 0);
        CheckPixels();

        var cached = app.FrameTarget;
        app.Tick(step);
        Check(ReferenceEquals(app.FrameTarget, cached));
        app.Render.FrameResolution = FrameRenderResolution.AtScale(0.75);
        app.Tick(step);
        Check(app.DrawSize == (24, 24) && cached.IsDisposed);
        Check(ime.State.CaretRectangle == imeState.CaretRectangle);
        CheckPixels();

        var resized = app.FrameTarget;
        app.Render.FrameResolution = FrameRenderResolution.Native;
        app.Tick(step);
        Check(app.DrawSize == (32, 32) && app.FrameTarget == null && resized.IsDisposed);
        Check(ime.State.ControlRectangle == imeState.ControlRectangle);
        CheckPixels();

        app.Scale = new(ScreenScaleMode.Stretch);
        app.Resize(32, 32, 16, 12, UiThickness.Zero);
        app.Render.FrameResolution = FrameRenderResolution.AtScale(.5);
        input.PressAndRelease(24, 24);
        app.Tick(step);
        Check(app.Field.IsFocused && ime.State.ControlRectangle == new TextInputRectangle(18, 18, 12, 12));
        var point = app.Field.LocalToScreen(new(3, 2));
        Check(point == new UiPoint(24, 24) && app.Field.ScreenToLocal(24, 24) == new UiPoint(3, 2));
        var tree = new UiAccessibilityTree().Capture(app.UI, new Rect(0, 0, 32, 32), true, true);
        Check(tree.Nodes.Values.Single(n => n.Info.Name == "Edit").VisibleBounds == new Rect(18, 18, 12, 12));
        var stretched = ime.State;
        app.Render.FrameResolution = FrameRenderResolution.Native;
        app.Tick(step);
        Check(ime.State.CaretRectangle == stretched.CaretRectangle && ime.State.ControlRectangle == stretched.ControlRectangle);

        void CheckPixels()
        {
            Check(Pixel(4, 8) == 0xFFEE4411); // clipped scene, camera applied
            Check((Pixel(15, 9) & 0xffffff) == 0); // clear follows the current camera and the frame target
            Check(Pixel(10, 8) == 0xFF111166); // outside the clipped scene
            Check(Pixel(23, 9) == 0xFFFFBB00); // explicitly rendered offscreen and composited into the scene
            Check(Pixel(8, 22) == 0xFF008844); // separate UI pass, in the same frame
        }

        uint Pixel(int x, int y) => unchecked((uint)driver.ReadFrame()[y * driver.BackBufferWidth + x]);
    }

    public static void QueuedPointers()
    {
        using var driver = TestGraphics.Create(new TestHost());
        var source = new TouchSource();
        using var app = new ResolutionApp(new(driver, source, new TestRegistry(), _ => { }, null));
        app.Resize(32, 32, 16, 12);
        app.Initialize();
        var initial = app.Viewport;
        List<InputEvent> samples = [];
        app.Input.EventReceived += samples.Add;
        source.PressAndRelease(20, 20);
        app.Scale = new(ScreenScaleMode.Stretch);
        app.Resize(32, 32, 32, 16);
        var middle = app.Viewport;
        source.EnqueueMouse(20, 20);
        app.Scale = new(ScreenScaleMode.Fit);
        app.Resize(32, 32, 8, 16);
        source.EnqueueMouse(6, 20);
        app.Input.Poll(TimeSpan.FromMilliseconds(20));
        Check(samples.Count == 4);
        Check(samples[0].Viewport == initial && samples[1].Viewport == initial);
        Check(samples[0].LogicalPosition == new System.Numerics.Vector2(10, 8));
        Check(samples[2].Viewport == middle && samples[2].LogicalPosition == new System.Numerics.Vector2(20, 10));
        Check(samples[3].Viewport == app.Viewport && !samples[3].IsInsideViewport && samples[3].LogicalPosition.X == -1);
        app.Resize(32, 32, 32, 32);
        app.Input.Dispatch(samples[0]);
        Check(samples[^1] == samples[0]);
    }

    private sealed class ResolutionApp(AppHostServices services) : Application(services)
    {
        internal ScreenScaleOptions Scale { get; set; }
        protected override ScreenScaleOptions ChooseScreenScale(int drawableWidth, int drawableHeight) => Scale;
        public UiTextInputNode Field { get; private set; }
        public (int, int) DrawSize { get; private set; }
        public DeviceImage FrameTarget { get; private set; }
        private DeviceImage sceneTarget;
        private Font font;

        protected override void OnInitialize()
        {
            this.font = Fonts.Create(5);
            this.sceneTarget = Render.CreateSceneRenderTarget(4, 4, enableMsaa: true);
            var root = new UiPanelNode { Layout = UiLayoutSpec.Fill() };
            root.Add(new UiPanelNode { Layout = UiLayoutSpec.Absolute(2, 7, 4, 4), FillColor = new(0, 136, 68) });
            Field = root.Add(new UiTextInputNode { AccessibleName = "Edit", Layout = UiLayoutSpec.Absolute(9, 7, 6, 4), Font = font, Padding = UiThickness.Zero });
            var ui = new UiRoot(root) { DrawWithManager = true, UpdateWithManager = true, AutoUpdateViewportFromScreen = false };
            UI.AddRoot(ui);
            ui.UpdateViewport(16, 12);
        }

        protected override void OnDraw(DrawingContext graphics, double interpolation)
        {
            DrawSize = Render.FrameRenderSize;
            graphics.Clear(new Color(17, 17, 102));
            FrameTarget = Render.RenderDevice.CurrentTargets.Image as DeviceImage;
            Transform2D camera = Transform2D.Identity;
            camera.M02 = 1;
            graphics.PushTransform(camera);
            graphics.ClearRect(5, 1, 3, 3);
            using (var offscreen = Render.BorrowGraphics(sceneTarget))
            {
                offscreen.Graphics.Clear(new Color(255, 187, 0));
                Check(ReferenceEquals(Render.RenderDevice.CurrentTargets.Image, sceneTarget));
            }
            Check(ReferenceEquals(Render.RenderDevice.CurrentTargets.Image, FrameTarget));

            graphics.SetClipRect(0, 0, 3, 5);
            graphics.SetColor(new Color(238, 68, 17));
            graphics.SetColorizeImages(true);
            graphics.DrawImage(Render.WhiteImage, new Rect(0, 0, 10, 5), new Rect(0, 0, 1, 1));
            graphics.SetColorizeImages(false);
            graphics.ClearClipRect();
            graphics.PopTransform();
            graphics.DrawImage(sceneTarget, 10, 1);
        }

        protected override void OnDispose()
        {
            sceneTarget?.Dispose();
            font?.Dispose();
        }
    }

    private sealed class TouchSource : IInputSource
    {
        private readonly Queue<InputEvent> events = new();
        public bool SupportsOrderedInput => true;
        public int? MaximumTouchCount => 1;
        public bool TryDequeueInputEvent(out InputEvent input) => events.TryDequeue(out input);
        public InputGamePadState GetGamePadState() => default;
        public InputKeyboardState GetKeyboardState() => InputKeyboardState.Empty;
        public InputMouseState GetMouseState() => default;
        public IReadOnlyList<InputTouch> GetTouchState() => [];
        public void SetTouchDisplaySize(int width, int height) { }

        public void EnqueueMouse(int x, int y) => events.Enqueue(InputEvent.Mouse(new(new(x, y), default, default, 0)));

        public void PressAndRelease(int x, int y)
        {
            var point = new InputPoint(x, y);
            events.Enqueue(InputEvent.Touch(new(1, point, default, false, InputTouchState.Pressed)));
            events.Enqueue(InputEvent.Touch(new(1, point, point, true, InputTouchState.Released)));
        }
    }

    private sealed class TextInputProbe : ITextInputHandler
    {
        public TextInputState State { get; private set; }
        public bool Enabled => State != null;
        public int VirtualKeyboardHeight => 0;
        public event EventHandler<TextInputReceivedEventArgs> TextInput { add { } remove { } }
        public event EventHandler<TextCompositionEventArgs> TextComposition { add { } remove { } }
        public void StartTextInput(TextInputState state) => State = state;
        public void UpdateTextInputState(TextInputState state) => State = state;
        public void StopTextInput() => State = null;
    }

    private static void Check(bool condition, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(condition))] string expression = "")
    {
        if (!condition) throw new InvalidOperationException(expression);
    }
}
