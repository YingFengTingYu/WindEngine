using System.Globalization;
using WindEngine;
using WindEngine.UI;

internal static class HostFeatureTests
{
    private sealed class Source : IInputSource
    {
        public InputGamePadFrame Frame;
        public int? MaximumTouchCount => 0;
        public bool SupportsOrderedInput => true;
        public InputGamePadState GetGamePadState() => Frame[0];
        public InputGamePadFrame GetGamePads() => Frame;
        public InputKeyboardState GetKeyboardState() => InputKeyboardState.Empty;
        public InputMouseState GetMouseState() => default;
        public IReadOnlyList<InputTouch> GetTouchState() => Array.Empty<InputTouch>();
        public void SetTouchDisplaySize(int width, int height) { }
    }

    private sealed class HostApp(AppHostServices services) : App(services)
    {
        public int SafeAreaChanges { get; private set; }
        protected override void OnSafeAreaChanged() => SafeAreaChanges++;
        protected override void OnDraw(Graphics graphics, double interpolation) { }
    }

    private sealed class Speaker : IAccessibilityOutput
    {
        public List<string> Messages { get; } = [];
        public int Stops;
        public bool Disposed;
        public AccessibilityOutputState State => AccessibilityOutputState.Ready;
        public void Configure(AccessibilitySpeechSettings settings) { }
        public void Speak(string text, bool interrupt) => Messages.Add(text);
        public void Stop() => Stops++;
        public void Dispose() => Disposed = true;
    }

    private static HostApp Create(Source input, SpeechPlatform speech, Func<string> systemLanguage = null) => new(new AppHostServices(
        new SoftwareGraphicsDriver(new TestHost()), input, new TestRegistry(), _ => { }, null)
    {
        Speech = speech,
        SystemLanguageProvider = systemLanguage
    });

    public static void SafeArea()
    {
        using var app = Create(new Source(), SpeechPlatform.Unavailable);
        app.Resize(4000, 2000, 1000, 1000);
        var full = new UiRect(-500, 0, 2000, 1000);
        Check(app.SafeAreaBounds == full);

        var node = new UiSafeAreaNode();
        var nested = node.Add(new UiSafeAreaNode());
        int activations = 0;
        var button = nested.Add(new UiButtonNode
        {
            Layout = UiLayoutSpec.Absolute(0, 0, 20, 20),
            Activated = _ => activations++
        });
        using var rootHandle = app.UI.AddRoot(new UiRoot(node) { AutoUpdateViewportFromScreen = false });
        var root = rootHandle.Root;
        root.UpdateViewport(-500, 0, 2000, 1000);
        Click(-495, 5);
        Check(activations == 1);

        var insets = new UiThickness(200, 100, 400, 100);
        app.SetSafeAreaInsets(insets);
        app.SetSafeAreaInsets(insets);
        Check(app.SafeAreaChanges == 1 && app.SafeAreaBounds == new UiRect(-400, 50, 1700, 900));
        Click(-495, 5);
        Click(-395, 55);
        Check(activations == 2);
        Check(node.ContentBounds == new UiRect(100, 50, 1700, 900));
        Check(nested.ContentBounds == new UiRect(0, 0, 1700, 900));
        Check(button.GetAbsoluteBounds() == new UiRect(100, 50, 20, 20));

        Check(app.UI.Services.ConstrainToSafeArea(full, UiSafeAreaEdges.Left) == new UiRect(-500, 50, 1800, 900));
        Check(app.UI.Services.ConstrainToSafeArea(full, UiSafeAreaEdges.Top) == new UiRect(-400, 0, 1700, 950));
        Check(app.UI.Services.ConstrainToSafeArea(full, UiSafeAreaEdges.Right) == new UiRect(-400, 50, 1900, 900));
        Check(app.UI.Services.ConstrainToSafeArea(full, UiSafeAreaEdges.Bottom) == new UiRect(-400, 50, 1700, 950));
        Check(app.UI.Services.ConstrainToSafeArea(full, UiSafeAreaEdges.All) == full);

        node.IgnoredEdges = UiSafeAreaEdges.Top | UiSafeAreaEdges.Bottom;
        Click(-395, 5);
        Check(node.ContentBounds == new UiRect(100, 0, 1700, 1000));
        Check(nested.ContentBounds == new UiRect(0, 50, 1700, 900) && activations == 2);

        nested.IgnoredEdges = node.IgnoredEdges;
        Click(-495, 5);
        Click(-395, 5);
        Check(nested.ContentBounds == new UiRect(0, 0, 1700, 1000) && activations == 3);
        Check(app.SafeAreaBounds == new UiRect(-400, 50, 1700, 900));

        node.IgnoredEdges = nested.IgnoredEdges = UiSafeAreaEdges.None;
        root.UpdateViewport(-200, 0, 800, 800);
        Check(node.ContentBounds == new UiRect(0, 50, 800, 750));

        app.Resize(1000, 1000, 1000, 1000, UiThickness.Zero);
        root.UpdateViewport(1000, 1000);
        Check(app.SafeAreaBounds == new UiRect(0, 0, 1000, 1000));
        Check(node.ContentBounds == app.SafeAreaBounds);
        Click(5, 5);
        Check(activations == 4);

        void Click(int x, int y)
        {
            root.MouseDown(x, y, 0, 1);
            root.MouseUp(x, y, 0, 1);
        }
    }

    public static void RoundedSafeArea()
    {
        using var app = Create(new Source(), SpeechPlatform.Unavailable);
        app.Resize(800, 400, 200, 200);
        var container = new UiNode { Layout = UiLayoutSpec.Fill() };
        var background = container.Add(new UiNode { Layout = UiLayoutSpec.Fill() });
        var node = container.Add(new UiSafeAreaNode());
        int activations = 0;
        var bottomLeft = node.Add(new UiButtonNode
        {
            Layout = UiLayoutSpec.Absolute(0, 180, 20, 20),
            Activated = _ => activations++
        });
        var bottomRight = node.Add(new UiNode { Layout = UiLayoutSpec.Absolute(380, 180, 20, 20) });
        var bottomCenter = node.Add(new UiNode { Layout = UiLayoutSpec.Absolute(190, 180, 20, 20) });
        var alreadySafe = node.Add(new UiNode { Layout = UiLayoutSpec.Absolute(10, 170, 20, 20) });
        var topLeft = node.Add(new UiNode { Layout = UiLayoutSpec.Absolute(0, 0, 20, 20) });
        var topRight = node.Add(new UiNode { Layout = UiLayoutSpec.Absolute(380, 0, 20, 20) });
        using var rootHandle = app.UI.AddRoot(new UiRoot(container) { AutoUpdateViewportFromScreen = false });
        var root = rootHandle.Root;
        root.UpdateViewport(-100, 0, 400, 200);

        Click(-99, 199);
        Check(activations == 1);
        var corners = new UiRoundedCorners(new UiRect(0, 0, 80, 80), new UiRect(720, 0, 80, 80),
            new UiRect(720, 320, 80, 80), new UiRect(0, 320, 80, 80));
        app.SetSafeAreaInsets(UiThickness.Zero, corners);
        app.SetSafeAreaInsets(UiThickness.Zero, corners);
        Click(-99, 199);
        Check(activations == 1 && app.SafeAreaChanges == 1);
        Check(app.SafeAreaBounds == new UiRect(-100, 0, 400, 200));
        Check(node.ContentBounds == new UiRect(0, 0, 400, 200) && background.Bounds == node.ContentBounds);
        Check(bottomLeft.Bounds.X is > 5 and < 6 && bottomLeft.Bounds.Bottom is > 194 and < 195);
        Check(bottomRight.Bounds.Right is > 394 and < 395 && bottomRight.Bounds.Bottom is > 194 and < 195);
        Check(topLeft.Bounds.X is > 5 and < 6 && topLeft.Bounds.Y is > 5 and < 6);
        Check(topRight.Bounds.Right is > 394 and < 395 && topRight.Bounds.Y is > 5 and < 6);
        var manuallyPlaced = app.UI.Services.AvoidRoundedCorners(new UiRect(-100, 180, 20, 20), app.SafeAreaBounds);
        Check(Math.Abs(manuallyPlaced.X + 100 - bottomLeft.Bounds.X) < 0.001f && manuallyPlaced.Y == bottomLeft.Bounds.Y);
        Check(bottomCenter.Bounds == new UiRect(190, 180, 20, 20));
        Check(alreadySafe.Bounds == new UiRect(10, 170, 20, 20));
        Click(-93, 193);
        Check(activations == 2);

        node.IgnoredEdges = UiSafeAreaEdges.Bottom;
        Click(-99, 199);
        Check(activations == 3 && bottomLeft.Bounds == new UiRect(0, 180, 20, 20));
        Check(topLeft.Bounds.X > 5 && topLeft.Bounds.Y > 5);

        // A system bar that already covers the arc does not get extra corner padding.
        node.IgnoredEdges = UiSafeAreaEdges.None;
        app.SetSafeAreaInsets(new UiThickness(0, 0, 0, 40), corners);
        Click(-99, 199);
        Check(activations == 3 && node.ContentBounds.Bottom == 180);
        // Absolute layout uses the top edge, so anchor this assertion to the new bottom.
        bottomLeft.Layout = UiLayoutSpec.Absolute(0, 160, 20, 20);
        Click(-99, 179);
        Check(activations == 4 && bottomLeft.Bounds == new UiRect(0, 160, 20, 20));

        // A subsequent size/geometry update can remove the platform's rounded corners.
        app.Resize(800, 400, 200, 200, UiThickness.Zero, default);
        Click(-99, 179);
        Check(activations == 5 && topLeft.Bounds == new UiRect(0, 0, 20, 20));

        void Click(int x, int y)
        {
            root.MouseDown(x, y, 0, 1);
            root.MouseUp(x, y, 0, 1);
        }
    }

    public static void MouseDraggingAndWheel()
    {
        using var app = Create(new Source(), SpeechPlatform.Unavailable);
        app.Initialize();
        app.Resize(120, 80, 120, 80);
        var scroll = new UiScrollViewNode { InertiaEnabled = false, WheelScrollAmount = 10 };
        var target = scroll.Add(new UiButtonNode { Layout = UiLayoutSpec.Absolute(0, 0, 400, 300) });
        using var handle = app.UI.AddRoot(new UiRoot(scroll));
        handle.Root.UpdateViewport(120, 80);
        List<UiPointerEvent> events = [];
        target.PointerEventReceived += (_, e) => events.Add(e);
        var mouse = new InputMouseState(new(20, 20), default, default, 0);
        void Send(InputMouseState state) => app.Input.Dispatch(InputEvent.Mouse(state));

        Send(mouse with { MiddleButton = InputButtonState.Pressed });
        Send(mouse with { LeftButton = InputButtonState.Pressed, MiddleButton = InputButtonState.Pressed });
        Send(mouse with { MiddleButton = InputButtonState.Pressed });
        Check(handle.Root.InputRouter.CapturedPointerCount == 1);
        Send(mouse with { Position = new(-15, 10), MiddleButton = InputButtonState.Pressed });
        Send(mouse with { Position = new(-15, 10) });
        var edges = events.Where(e => e.Phase is UiPointerPhase.Down or UiPointerPhase.Up).ToArray();
        Check(edges.Length == 2 && edges.All(e => e.Button == UiPointerButton.Middle));
        Check(edges[1].Phase == UiPointerPhase.Up && edges[1].Position.X == -15);
        Check(handle.Root.InputRouter.CapturedPointerCount == 0);

        Send(mouse with { MiddleButton = InputButtonState.Pressed });
        app.Input.Dispatch(new InputEvent { Kind = InputEventKind.CancelMouse });
        Check(events[^1].Phase == UiPointerPhase.Cancel && events[^1].Button == UiPointerButton.Middle);
        Check(handle.Root.InputRouter.CapturedPointerCount == 0);

        mouse = mouse with { ScrollWheelValue = -120, HorizontalScrollWheelValue = 240 };
        Send(mouse);
        Check(scroll.ScrollX == 20 && scroll.ScrollY == 10);
        app.Input.Dispatch(new InputEvent { Kind = InputEventKind.Reset, MouseState = mouse });
        Send(mouse);
        Check(scroll.ScrollX == 20 && scroll.ScrollY == 10);
    }

    public static void SystemLanguage()
    {
        string language = " zh_Hant_HK ";
        using var app = Create(new Source(), SpeechPlatform.Unavailable, () => language);
        Check(app.GetSystemLanguage() == "zh-Hant-HK");
        app.Localization.SetCulture("ja-JP");
        Check(app.GetSystemLanguage() == "zh-Hant-HK");
        language = "en-GB";
        Check(app.GetSystemLanguage() == "en-GB");
        language = " ";
        Check(app.GetSystemLanguage() == "und");
    }

    public static void Gamepads()
    {
        var source = new Source();
        using var app = Create(source, SpeechPlatform.Unavailable);
        app.Initialize();
        var interval = TimeSpan.FromMilliseconds(17);
        int polls = 0;
        InputGamePadFrame last = default;
        app.Input.GamepadsPolled += frame => { polls++; last = frame; };
        void Set(int slot, int id) => source.Frame[slot] = new(id, InputGamePadButtons.A, new(id / 100f, 0));
        for (int i = 0; i < 4; i++) Set(i, i + 11);
        app.Input.Poll(interval);
        for (int i = 0; i < 4; i++) Check(last[i].DeviceId == 11 + i && last[i].Buttons == InputGamePadButtons.A);
        Set(0, 14); Set(1, 13); Set(2, 11); source.Frame[3] = default;
        app.Input.Poll(interval);
        Check(last[0].DeviceId == 11 && !last[1].IsConnected && last[2].DeviceId == 13 && last[3].DeviceId == 14);
        Set(3, 14);
        app.Input.Poll(interval);
        Check(!last[1].IsConnected);
        Set(3, 24);
        app.Input.Poll(interval);
        Check(last[1].DeviceId == 24 && app.Input.Gamepads[3].DeviceId == 14);
        for (int i = 0; i < 512; i++) app.Input.Poll(interval);
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 4096; i++) app.Input.Poll(interval);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        Console.WriteLine($"Four-pad ordered input dispatch with subscriber: {bytes} B, 512 warmup, 4096 samples, thread {Environment.CurrentManagedThreadId}.");
        Check(bytes == 0 && polls == 4612);
        app.Input.Reset();
        for (int i = 0; i < 4; i++) Check(!app.Input.Gamepads[i].IsConnected);
    }

    public static void Narration()
    {
        var speaker = new Speaker();
        var speech = SpeechPlatform.Unavailable with { Open = () => speaker };
        using var app = Create(new Source(), speech);
        app.Initialize();
        app.Resize(32, 32, 32, 32);
        var panel = new UiPanelNode();
        var toggle = panel.Add(new UiToggleNode { AccessibleName = "朗读" });
        var field = panel.Add(new UiTextInputNode { AccessibleName = "密码", PasswordChar = '*', Text = "secret" });
        var root = new UiRoot(panel);
        app.UI.AddRoot(root);
        root.InputRouter.SetFocus(toggle);
        void Tick() => app.Tick(TimeSpan.FromMilliseconds(35));
        Tick();
        Check(speaker.Messages.Count == 0);
        app.Narration.Configure(true, new("zh-CN", 80, 0));
        Tick(); Tick();
        Check(speaker.Messages.SequenceEqual(["朗读 未选中"]));
        toggle.SetChecked(true);
        Tick();
        Check(speaker.Messages[^1] == "朗读 已选中");
        root.InputRouter.SetFocus(field);
        Tick();
        Check(speaker.Messages[^1] == "密码");
        app.SetActive(false);
        Check(speaker.Stops > 0);
        app.Narration.Repeat();
        Check(speaker.Messages.Count == 3);
        app.Narration.Configure(false, default);
        Check(speaker.Disposed);
    }

    public static void LocalizedSliderNarration()
    {
        var speaker = new Speaker();
        var speech = SpeechPlatform.Unavailable with { Open = () => speaker };
        using var app = Create(new Source(), speech);
        app.Initialize();
        app.Resize(32, 32, 32, 32);
        app.Localization.SetCulture("en-US");

        var panel = new UiPanelNode();
        var slider = panel.Add(new UiSliderNode { AccessibleName = "Volume", Value = 0.5 });
        var root = new UiRoot(panel);
        app.UI.AddRoot(root);
        root.InputRouter.SetFocus(slider);
        app.Narration.Configure(true, new("en-US", 80, 0));
        app.Tick(TimeSpan.FromMilliseconds(35));
        Check(speaker.Messages.SequenceEqual(["Volume 0.5"]));

        var numbers = new NumberFormatInfo { NumberDecimalSeparator = "," };
        app.Localization.SetCulture("fr-FR", [], numbers);
        numbers.NumberDecimalSeparator = ".";
        app.Tick(TimeSpan.FromMilliseconds(35));
        Check(speaker.Messages.SequenceEqual(["Volume 0.5", "Volume 0,5"]));

        app.Localization.SetCulture("en-US");
        app.Tick(TimeSpan.FromMilliseconds(35));
        Check(speaker.Messages.SequenceEqual(["Volume 0.5", "Volume 0,5", "Volume 0.5"]));
    }

    private static void Check(bool value, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(value))] string expression = "")
    {
        if (!value) throw new InvalidOperationException(expression);
    }
}
