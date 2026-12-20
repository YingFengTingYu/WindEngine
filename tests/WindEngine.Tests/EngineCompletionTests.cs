using WindEngine.Input;
using WindEngine.App;
using WindEngine.App.Storage;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Rendering;
using System.Text;
using WindEngine;
using WindEngine.Build;
using WindEngine.Fonts;
using WindEngine.Resources;
using WindEngine.UI.Containers;
using WindEngine.UI.Controls;
using WindEngine.UI.Core;
using WindEngine.UI.Layout;

internal static class EngineCompletionTests
{
    public static void TouchAfterMouseCancel()
    {
        using TestApp app = new(new HeadlessGraphicsDriver(new TestHost()));
        app.Initialize();
        app.Resize(120, 60, 120, 60);
        int firstClicks = 0, secondClicks = 0;
        UiPanelNode panel = new();
        panel.AddChild(new UiButtonNode { Layout = UiLayoutSpec.Absolute(0, 0, 60, 60), Activated = _ => firstClicks++ });
        panel.AddChild(new UiButtonNode { Layout = UiLayoutSpec.Absolute(60, 0, 60, 60), Activated = _ => secondClicks++ });
        UiRoot root = new(panel);
        app.UI.RegisterRoot(root);
        root.UpdateViewport(120, 60);
        InputEvent cancelMouse = new() { Kind = InputEventKind.CancelMouse };
        void Finger(int id, int x, InputTouchState state)
        {
            // Android drops the mouse state before delivering each finger event.
            app.Input.Dispatch(cancelMouse);
            InputPoint point = new(x, 30);
            app.Input.Dispatch(InputEvent.Touch(new(id, point, point, state != InputTouchState.Pressed, state)));
        }

        app.Input.Dispatch(InputEvent.Keyboard(new InputKeyboardState([KeyCode.Shift])));
        int handledPresses = 0;
        void Observe(InputEvent e)
        {
            if (e.Kind == InputEventKind.Touch && e.TouchState.State == InputTouchState.Pressed && e.HandledByUI)
                handledPresses++;
        }
        app.Input.EventReceived += Observe;
        Finger(1, 30, InputTouchState.Pressed);
        Finger(2, 90, InputTouchState.Pressed);
        app.Input.EventReceived -= Observe;
        Check(handledPresses == 2, "Game observers must see each captured touch once, with UI consumption recorded.");
        Finger(1, 31, InputTouchState.Moved);
        Finger(1, 31, InputTouchState.Released);
        Finger(2, 90, InputTouchState.Released);
        Check(firstClicks == 1 && secondClicks == 1, "Finger releases must activate both captured buttons.");
        Check(app.UI.Services.KeyDown[(int)KeyCode.Shift], "Mouse cancellation must preserve held keyboard input.");

        Finger(1, 90, InputTouchState.Pressed);
        InputPoint mousePoint = new(30, 30);
        app.Input.Dispatch(InputEvent.Mouse(new(mousePoint, InputButtonState.Pressed, InputButtonState.Released, 0)));
        app.Input.Dispatch(cancelMouse);
        app.Input.Dispatch(InputEvent.Mouse(new(mousePoint, InputButtonState.Released, InputButtonState.Released, 0)));
        Finger(1, 90, InputTouchState.Released);
        Check(firstClicks == 1 && secondClicks == 2, "A mouse cancel must drop its click and preserve a simultaneous finger.");

        Finger(2, 30, InputTouchState.Pressed);
        app.Input.Dispatch(new InputEvent { Kind = InputEventKind.Reset });
        Finger(2, 30, InputTouchState.Released);
        Check(firstClicks == 1 && root.InputRouter.CapturedPointerCount == 0 && !app.UI.Services.KeyDown[(int)KeyCode.Shift],
            "Deactivation must still cancel every captured input.");

        Finger(0, 30, InputTouchState.Pressed);
        Finger(2, 90, InputTouchState.Pressed);
        Check(app.Input.Touches.Count == 2, "Both contacts should be visible to gameplay.");
        Finger(0, 30, InputTouchState.Invalid);
        Check(app.Input.Touches.Single().Id == 2, "Canceled contacts should disappear from gameplay.");
        Check(root.InputRouter.CapturedPointerCount == 1, "Cancel must release exactly the identified contact, including ID zero.");
        Finger(2, 91, InputTouchState.Moved);
        Finger(2, 91, InputTouchState.Released);
        Check(firstClicks == 1 && secondClicks == 3, "The surviving contact can still finish its gesture.");
        Finger(1, 30, InputTouchState.Pressed);
        Finger(2, 90, InputTouchState.Pressed);
        Finger(0, 0, InputTouchState.CanceledAll);
        Check(root.InputRouter.CapturedPointerCount == 0, "A device-wide cancel must clear all touch captures.");

        Finger(1, 30, InputTouchState.Pressed);
        for (int i = 0; i < 512; i++) Finger(1, 31, InputTouchState.Moved);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 4096; i++) Finger(1, 31, InputTouchState.Moved);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Console.WriteLine($"Active finger move with mouse cancellation: {bytes} bytes, 512 warmup, 4096 samples, thread {Environment.CurrentManagedThreadId}.");
        Finger(1, 30, InputTouchState.Released);
    }

    public static void TouchGestures()
    {
        using TestApp app = new(new HeadlessGraphicsDriver(new TestHost()));
        app.Initialize();
        app.Resize(120, 60, 120, 60);
        var input = app.Input;
        var gestures = input.Gestures;
        gestures.Enabled = TouchGestureKind.Tap | TouchGestureKind.DoubleTap | TouchGestureKind.Hold |
            TouchGestureKind.Flick | TouchGestureKind.Pinch | TouchGestureKind.PinchComplete;
        void Finger(int id, int x, InputTouchState phase) =>
            input.Dispatch(InputEvent.Touch(new(id, new(x, 30), default, false, phase)));
        void Wait(int milliseconds) => input.Poll(TimeSpan.FromMilliseconds(milliseconds));
        TouchGesture Read(TouchGestureKind kind)
        {
            Check(gestures.TryRead(out var sample) && sample.Kind == kind, $"Expected {kind}, got {sample.Kind}.");
            return sample;
        }
        Finger(0, 15, InputTouchState.Pressed);
        Wait(50);
        Finger(0, 15, InputTouchState.Released);
        Read(TouchGestureKind.Tap);
        Wait(100);
        Finger(2, 16, InputTouchState.Pressed);
        Finger(2, 16, InputTouchState.Released);
        Read(TouchGestureKind.DoubleTap);
        Finger(2, 16, InputTouchState.Pressed);
        Wait(650);
        Read(TouchGestureKind.Hold);
        Finger(2, 16, InputTouchState.Released);
        Finger(1, 10, InputTouchState.Pressed);
        Wait(40);
        Finger(1, 60, InputTouchState.Moved);
        Finger(1, 60, InputTouchState.Released);
        Check(Read(TouchGestureKind.Flick).Delta.X > 400, "Flick velocity should point right.");
        Finger(4, 20, InputTouchState.Pressed);
        Finger(8, 70, InputTouchState.Pressed);
        Finger(8, 85, InputTouchState.Moved);
        var pinch = Read(TouchGestureKind.Pinch);
        Check(pinch.Id == 4 && pinch.SecondId == 8 && pinch.SecondDelta.X > 0, "Pinch preserves both contact IDs and their deltas.");
        Finger(8, 85, InputTouchState.Released);
        Read(TouchGestureKind.PinchComplete);
        Finger(4, 20, InputTouchState.Released);
        Finger(0, 20, InputTouchState.Pressed);
        Finger(0, 20, InputTouchState.Invalid);
        Wait(700);
        Check(!gestures.TryRead(out _), "No tap, hold or flick after cancellation or pinch release.");
    }

    public static void PlayerGamepads()
    {
        using TestApp app = new(new HeadlessGraphicsDriver(new TestHost()));
        app.Initialize();
        var source = new PlayerInput();
        using InputDispatcher input = new(source, app.UI);
        var first = new InputGamePadState(11, InputGamePadButtons.LeftStick, new(0.15f, 0.1f), rightStick: new(0.6f, 0));
        var other = new InputGamePadState(22, InputGamePadButtons.RightStick, default);
        source.Pads[0] = first;
        source.Pads[1] = other;
        input.Poll(TimeSpan.Zero);
        var filtered = input.GetGamepad(0, new(GamepadDeadZone.Circular, 0.2f), new(GamepadDeadZone.IndependentAxes, 0.2f));
        Check(filtered.LeftStick == default && Math.Abs(filtered.RightStick.X - 0.5f) < 0.0001f, "The two sticks use independent dead zones.");
        Check(input.Gamepads[0] == first && input.GetGamepad(0) == first, "Filtering must preserve the unfiltered snapshot.");
        Check(input.GetGamepadCapabilities(1).Buttons == InputGamePadButtons.RightStick && !input.GetGamepadCapabilities(3).IsConnected,
            "Capabilities should describe the requested player.");
        Check(input.SetGamepadVibration(0, 0.25f, 0.75f, TimeSpan.FromSeconds(12)), "First pad should accept rumble.");
        Check(input.SetGamepadVibration(1, 0, 1, TimeSpan.FromSeconds(1)), "A second player can vibrate concurrently.");
        Check(source.Output[11] == (0.25f, 0.75f, TimeSpan.FromSeconds(5)) && source.Output[22].High == 1, "Independent motors and duration clamp.");
        source.Pads = default;
        source.Pads[0] = other;
        input.Poll(TimeSpan.Zero);
        Check(input.GetGamepad(1).DeviceId == 22 && source.Output[11].Duration == TimeSpan.Zero && source.Output[22].High == 1,
            "Unplugging player one must preserve the other player's slot and running motors.");
        input.Reset();
        Check(source.Output[22].Duration == TimeSpan.Zero, "Reset must silence every playing pad.");
    }

    private sealed class PlayerInput : IInputSource
    {
        internal InputGamePadFrame Pads;
        internal readonly Dictionary<int, (float Low, float High, TimeSpan Duration)> Output = new();
        public int? MaximumTouchCount => 0;
        public InputGamePadFrame GetGamePads() => Pads;
        public bool SetGamepadVibration(int id, float low, float high, TimeSpan duration)
        {
            Output[id] = (low, high, duration);
            return true;
        }
        public GamepadCapabilities GetGamepadCapabilities(InputGamePadState pad) => new(true, "Test pad", GamepadRumble.DualMotor, pad.Buttons);
        public InputKeyboardState GetKeyboardState() => InputKeyboardState.Empty;
        public InputMouseState GetMouseState() => default;
        public IReadOnlyList<InputTouch> GetTouchState() => Array.Empty<InputTouch>();
    }

    public static void Fonts()
    {
        using TestApp app = new(new HeadlessGraphicsDriver(new TestHost()));
        string folder = Path.Combine(Path.GetTempPath(), "wind-fonts-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            using (ResourceLease<FontAsset> engine = new EngineResources(app.Resources).Unifont.Load())
            {
                File.WriteAllBytes(Path.Combine(folder, "symbols.otf"), engine.Value.Bytes.ToArray());
            }

            File.WriteAllText(Path.Combine(folder, "style.json"), """{"font":"Symbols","layers":[{"name":"shadow","offset":[1,1],"color":[0,0,0,255]},{"name":"text"}],"layout_layer":"text"}""");
            FontCompiler fonts = new();
            FontStyleCompiler styles = new();
            Dictionary<string, string> properties = new();
            CompiledResource font = fonts.Compile(new("Symbols", "font-data", Path.Combine(folder, "symbols.otf"), properties));
            CompiledResource style = styles.Compile(new("Body", "styles", Path.Combine(folder, "style.json"), properties));
            Check(style.Dependencies.SequenceEqual(new[] { "Symbols" }), "Style compilation must declare font dependencies.");
            app.Resources.Mount(new TestCatalog("game", new[] { font, style }).Open());
            ResourceRef<FontStyle> reference = app.Resources.Get<FontStyle>(new ResourceId("game", "Body"));
            TrueTypeFont first = app.Fonts.Create(reference, 18);
            TrueTypeFont second = app.Fonts.Create(reference, 24);
            using var fontData = new FontCache(app.Render);
            FontFace symbols = fontData.Sources.LoadFace(File.ReadAllBytes(Path.Combine(folder, "symbols.otf")));
            int expectedHeight = symbols.GetHeight(18);
            Check(first.GetHeight() == expectedHeight, "A requested font size is an em size in logical pixels.");
            Check(first.GetLayerCount() == 2 && first.GetLayerName(1) == "text", "Resource style layers must reach rendering.");
            float width = first.StringWidth("中文日本語한글ABC😀");
            Check(width > 0, "Engine fallback must remain available with a business font.");
            app.Fonts.SetCulture("ja-JP");
            Check(first.GetHeight() == expectedHeight, "Replacing fallback fonts must preserve the requested pixel size.");
            Check(first.StringWidth("中文日本語한글ABC😀") > 0, "Culture switches must preserve custom font sources.");
            Throws<InvalidOperationException>(() => app.Resources.Unmount("game"));
            first.Dispose();
            Throws<InvalidOperationException>(() => app.Resources.Unmount("game"));
            second.Dispose();
            app.Resources.Unmount("game");
            Throws<InvalidOperationException>(() => app.Fonts.Create(reference));
            Throws<InvalidDataException>(() => FontStyleDefinition.Parse("""{"sources":[{"resource":""}]}""").Resolve(16));
            Throws<System.Text.Json.JsonException>(() => FontStyleDefinition.Parse("""{"sources":[{"path":"fonts/a.ttf"}]}"""));
            Throws<InvalidDataException>(() => new FontAsset(new byte[16]));
            Check(ResourceCodeGenerator.Generate("game", "Game", "Assets", new[] { ("Body", styles.CSharpType), ("Symbols", fonts.CSharpType) }).Contains("ResourceRef<global::WindEngine.Resources.FontStyle>"), "Generated font references must be typed.");
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    public static void Cleanup()
    {
        foreach (bool failInitialization in new[]
        {
            false,
            true
        }

        )
        {
            ProbeRegistry registry = new();
            HeadlessGraphicsDriver driver = new(new TestHost());
            FailingApp app = new(driver, registry, failInitialization);
            if (failInitialization)
            {
                Throws<AggregateException>(app.Initialize);
            }
            else
            {
                app.Initialize();
                Throws<AggregateException>(app.Dispose);
            }

            Check(app.Loader.Unloaded == 2 && registry.Flushes == 1, "Every dependent asset and registry cleanup must run after failure.");
            Check(driver.RenderDevice.Context == null, "The render context must be detached after failure.");
            app.Dispose();
            app.Lease.Dispose();
            Throws<ObjectDisposedException>(() => _ = app.Lease.Value);
            Check(registry.Flushes == 1, "Dispose must remain idempotent after an error.");
        }

        HeadlessGraphicsDriver invalidDriver = new(new TestHost());
        Throws<ArgumentOutOfRangeException>(() => new InvalidScheduleApp(invalidDriver));
        Check(invalidDriver.RenderDevice.Context == null, "A constructor failure must release the render context.");
    }

    public static void Timing()
    {
        FrameScheduler keep = new(new FrameScheduleOptions { UpdatesPerSecond = 100, MaxUpdatesPerFrame = 2, MaxElapsedTime = null, DiscardBacklog = false });
        int updates = 0;
        keep.Advance(TimeSpan.FromMilliseconds(100), _ => updates++);
        Check(updates == 2 && keep.Interpolation == 1, "Backlog must respect the per-frame budget and bound interpolation.");
        for (int frame = 0; frame < 4; frame++)
        {
            keep.Advance(TimeSpan.Zero, _ => updates++);
        }

        Check(updates == 10 && keep.DroppedTime == TimeSpan.Zero, "Keeping backlog must not lose simulation ticks.");
        FrameScheduler discard = new(new FrameScheduleOptions { UpdatesPerSecond = 100, MaxUpdatesPerFrame = 2, MaxElapsedTime = TimeSpan.FromMilliseconds(50) });
        discard.Advance(TimeSpan.FromMilliseconds(100), _ =>
        {
        });
        Check(discard.DroppedTime == TimeSpan.FromMilliseconds(80), "Clamping and discarded backlog must be observable.");
        FramePacingOptions pacing = new(0, 10, false);
        Check(pacing.GetInterval(true) == TimeSpan.Zero && pacing.GetInterval(false) == TimeSpan.FromMilliseconds(100), "Inactive pacing must work with an unlimited foreground.");
        Throws<ArgumentOutOfRangeException>(() => new FramePacingOptions(-1).Validate());
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private static void Throws<T>(Action action)
        where T : Exception
    {
        try
        {
            action();
        }
        catch (T)
        {
            return;
        }

        throw new InvalidOperationException($"Expected {typeof(T).Name}.");
    }

    private sealed class ProbeRegistry : IRegistry
    {
        public int Flushes;
        public bool Flush()
        {
            Flushes++;
            throw new IOException("Registry failure");
        }

        public void SetBool(string name, bool value)
        {
        }

        public bool? GetBool(string name) => null;
        public void SetInt(string name, int value)
        {
        }

        public int? GetInt(string name) => null;
        private readonly Dictionary<string, string> strings = new(StringComparer.Ordinal);
        public string GetString(string name) => strings.GetValueOrDefault(name);
        public void SetString(string name, string value) => strings[name] = value;
        public void SetDouble(string name, double value)
        {
        }

        public double? GetDouble(string name) => null;
    }

    private sealed class ProbeAsset;
    private sealed class ProbeLoader : IResourceLoader<ProbeAsset>
    {
        public int Unloaded;
        public string Type => "test.shutdown";
        public int FormatVersion => 1;

        public ProbeAsset Load(ResourceLoadContext context, ResourcePayload payload)
        {
            if (!payload.Bytes.IsEmpty)
            {
                context.Require<ProbeAsset>(new ResourceId("test", "Child"));
            }

            return new();
        }

        public void Unload(ProbeAsset asset)
        {
            Unloaded++;
            throw new IOException("Unload failure");
        }
    }

    private sealed class FailingApp : Application
    {
        private readonly bool failInitialization;
        public ProbeLoader Loader { get; } = new();

        public ResourceLease<ProbeAsset> Lease;
        public FailingApp(IGraphicsDriver driver, IRegistry registry, bool fail) : base(new(driver, new EmptyInput(), registry, _ => { }))
        {
            failInitialization = fail;
        }

        protected override void OnInitialize()
        {
            _ = Fonts.Create(12);
            Resources.Register(Loader);
            Resources.Mount(new TestCatalog("test", new CompiledResource[] { new("Parent", "parent", Loader.Type, 1, new byte[] { 1 }), new("Child", "child", Loader.Type, 1, ReadOnlyMemory<byte>.Empty) }).Open());
            Lease = Resources.Get<ProbeAsset>(new ResourceId("test", "Parent")).Load();
            if (failInitialization)
            {
                throw new InvalidOperationException("Initialization failure");
            }
        }

        protected override void OnDraw(DrawingContext graphics, double interpolation)
        {
        }

        protected override void OnDispose() => throw new InvalidOperationException("User disposal failure");
    }

    private sealed class InvalidScheduleApp : Application
    {
        public InvalidScheduleApp(IGraphicsDriver driver) : base(new(driver, new EmptyInput(), new TestRegistry(), _ => { }), updatesPerSecond: 0)
        {
        }

        protected override void OnDraw(DrawingContext graphics, double interpolation)
        {
        }
    }
}
