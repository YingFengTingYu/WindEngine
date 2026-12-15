using WindEngine.Input;
using WindEngine.App;
using WindEngine.Graphics.Drawing;
using System.Globalization;
using WindEngine;
using WindEngine.Resources;
using WindEngine.UI.Accessibility;
using WindEngine.UI.Collections;
using WindEngine.UI.Containers;
using WindEngine.UI.Controls;
using WindEngine.UI.Core;
using WindEngine.UI.Geometry;
using WindEngine.UI.Input;
using WindEngine.UI.Layout;
using WindEngine.UI.Overlays;
using WindEngine.UI.Scrolling;

internal static class HostFeatureTests
{
    private sealed class Source : IInputSource
    {
        public InputGamePadFrame Frame;
        public int? MaximumTouchCount => 0;
        public bool SupportsOrderedInput => true;
        public InputGamePadFrame GetGamePads() => Frame;
        public InputKeyboardState GetKeyboardState() => InputKeyboardState.Empty;
        public InputMouseState GetMouseState() => default;
        public IReadOnlyList<InputTouch> GetTouchState() => Array.Empty<InputTouch>();
    }

    private sealed class HostApp(AppHostServices services) : Application(services)
    {
        public int SafeAreaChanges { get; private set; }
        protected override void OnSafeAreaChanged() => SafeAreaChanges++;
        protected override void OnDraw(DrawingContext graphics, double interpolation) { }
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

    private static HostApp Create(Source input, SpeechPlatform speech, Func<string> systemLanguage = null, CommandRecorder recorder = null) => new(new AppHostServices(
        new HeadlessGraphicsDriver(new TestHost(), recorder), input, new TestRegistry(), _ => { }, null)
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

    public static void SafeAreaIgnoredEdgesAtHalfResolution()
    {
        using var app = Create(new Source(), SpeechPlatform.Unavailable);
        app.Resize(400, 200, 200, 100);
        var node = new UiSafeAreaNode();
        var hud = node.Add(new UiNode { Layout = UiLayoutSpec.Fill() });
        using var handle = app.UI.AddRoot(new UiRoot(node) { AutoUpdateViewportFromScreen = false });
        handle.Root.UpdateViewport(200, 100);
        app.SetSafeAreaInsets(new UiThickness(12, 12, 12, 12));
        handle.Root.MouseMove(100, 50);
        Check(app.SafeAreaBounds == new UiRect(6, 6, 188, 88));
        Check(hud.Bounds == app.SafeAreaBounds);
        node.IgnoredEdges = UiSafeAreaEdges.Bottom;
        handle.Root.MouseMove(100, 50);
        Check(hud.Bounds == new UiRect(6, 6, 188, 94));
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

    public static void ProjectLocaleSelection()
    {
        string deviceLanguage = "zh_HK";
        using var app = Create(new Source(), SpeechPlatform.Unavailable, () => deviceLanguage);
        app.Initialize();
        Check(app.Localization.Culture == "zh-HK");
        var available = new Dictionary<string, ResourceId[]>
        {
            ["zh-Hant"] = [new("engine", "EngineStrings.zh-hant")],
            ["en"] = [new("engine", "EngineStrings.en")],
        };
        Check(app.SetLocalizationFromSystem(available, new LocalizationFallback(["en"])));
        Check(app.Localization.Culture == "zh-Hant" && app.Localization.Translate("ui.edit.copy") == "複製");
        deviceLanguage = "en-US";
        Check(app.Localization.Culture == "zh-Hant", "Changing the host preference doesn't implicitly switch an active game.");
        app.Localization.SetCulture("ja");
        Check(app.Localization.ResolveEditorMenuText(2, app.Localization.EngineTextCandidates) == "コピー");
        deviceLanguage = "ko-KR";
        Check(!app.SetLocalizationFromSystem(available) && app.Localization.Culture == "ja");

        using var configured = Create(new Source(), SpeechPlatform.Unavailable, () => "zh-CN");
        configured.Localization.SetCulture("fr");
        configured.Initialize();
        Check(configured.Localization.Culture == "fr", "Initialization preserves the project's explicit locale.");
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

    public static void AccessibilityTree()
    {
        var recorder = new CommandRecorder();
        using var app = Create(new Source(), SpeechPlatform.Unavailable, recorder: recorder);
        app.Resize(200, 100, 200, 100);
        app.Initialize();
        var panel = new UiPanelNode();
        panel.Add(new UiLabelNode { Text = "Volume" });
        var toggle = panel.Add(new UiToggleNode { Text = "Mute" });
        var readOnly = panel.Add(new UiTextInputNode { IsReadOnly = true, AccessibleName = "Code", Text = "123" });
        var password = panel.Add(new UiTextInputNode { PasswordChar = '*', Text = "secret",
            AccessibilityInfoProvider = () => new("Password", AccessibilityRole.TextInput, "secret", Details: "secret") });
        var list = panel.Add(new UiVirtualListNode { Layout = UiLayoutSpec.Absolute(0, 0, 120, 50) });
        list.SetItems(100, (row, index) => row.Text = $"Item {index}");
        var modals = panel.Add(new UiModalLayerNode());
        var root = new UiRoot(panel) { UpdateWithManager = true, DrawWithManager = true };
        app.UI.AddRoot(root);
        app.Tick(TimeSpan.FromMilliseconds(35));
        Check(recorder.Commands.Any(c => !c.IsClear && c.Vertices.Length >= 3 && c.Tint.Alpha > 0));
        root.InputRouter.SetFocus(toggle);
        var tree = new UiAccessibilityTree();
        var client = new Rect(20, 30, 200, 100);
        var initial = tree.Capture(app.UI, client, visible: true, focused: true);

        Check(initial.Nodes.Values.Any(node => node.Info is { Name: "Volume", Role: AccessibilityRole.Text }));
        var mute = initial.Nodes[initial.Focus];
        Check(mute.Info.Name == "Mute" && mute.Enabled);
        var protectedEdit = initial.Nodes.Values.Single(node => node.Info.Name == "Password");
        var code = initial.Nodes.Values.Single(node => node.Info.Name == "Code");
        Check(!code.Actions.HasFlag(AccessibilityAction.SetText) && code.Info.Value == "123");
        Check(tree.Perform(app.UI, code.Id, AccessibilityAction.SetText, 0, "456") == AccessibilityActionResult.Unsupported);
        Check(readOnly.Text == "123");
        Check(protectedEdit.Info is { Password: true, Value: null, Details: null } &&
            !protectedEdit.Actions.HasFlag(AccessibilityAction.SetText));
        Check(tree.Perform(app.UI, protectedEdit.Id, AccessibilityAction.SetText, 0, "different") == AccessibilityActionResult.Unsupported);
        Check(password.Text == "secret");
        Check(tree.Perform(app.UI, mute.Id, AccessibilityAction.Toggle, 0, null) == AccessibilityActionResult.Applied && toggle.IsChecked);
        Check(initial.Nodes[mute.Id].Info.Checked == false);
        Check(tree.Capture(app.UI, client, true, true).Nodes[mute.Id].Info.Checked == true);

        int oldRow = initial.Nodes.Values.Single(node => node.Info.Name == "Item 0").Id;
        list.SelectIndex(70);
        Check(tree.Perform(app.UI, oldRow, AccessibilityAction.Invoke, 0, null) == AccessibilityActionResult.Unavailable);
        Check(!tree.Capture(app.UI, client, true, true).Nodes.ContainsKey(oldRow));

        var dialog = new UiDialogNode { Title = "Settings" };
        dialog.DefaultFocus = dialog.Add(new UiButtonNode { Text = "Close" });
        modals.PushModal(root.InputRouter, dialog);
        Check(tree.Perform(app.UI, mute.Id, AccessibilityAction.Toggle, 0, null) == AccessibilityActionResult.Unavailable);
        var modal = tree.Capture(app.UI, client, true, true);
        Check(!modal.Nodes.ContainsKey(mute.Id) && modal.Nodes.Values.Any(node => node.Info.Name == "Settings"));
        modals.PopTopModal(root.InputRouter);
        var restored = tree.Capture(app.UI, client, true, true);
        Check(restored.Nodes.ContainsKey(mute.Id) && restored.Focus == mute.Id);

        panel.RemoveChild(toggle);
        panel.AddChild(toggle);
        Check(tree.Perform(app.UI, mute.Id, AccessibilityAction.Toggle, 0, null) == AccessibilityActionResult.Unavailable);
        Check(toggle.IsChecked && !tree.Capture(app.UI, client, true, true).Nodes.ContainsKey(mute.Id));
    }

    private static void Check(bool value, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(value))] string expression = "")
    {
        if (!value) throw new InvalidOperationException(expression);
    }
}
