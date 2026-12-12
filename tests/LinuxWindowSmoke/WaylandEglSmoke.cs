using WindEngine.Input;
using WindEngine.App;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.OpenGL;
using WindEngine.Graphics.Rendering;
using WindEngine.Graphics.Vulkan;
using WindEngine;
using WindEngine.Platforms.Linux;

internal static unsafe class WaylandEglSmoke
{
    internal static void Draw(WaylandEglWindow window, int width, int height)
    {
        if (window.Size != (width, height))
            throw new InvalidOperationException($"Incorrect EGL drawable size: {window.Size}.");
        var clearColor = (delegate* unmanaged<float, float, float, float, void>)window.GetProcAddress("glClearColor");
        var clear = (delegate* unmanaged<uint, void>)window.GetProcAddress("glClear");
        if (clearColor == null || clear == null)
            throw new InvalidOperationException("Could not load GLES procedures.");
        clearColor(21 / 255f, 67 / 255f, 131 / 255f, 1);
        clear(0x4000);
        window.Swap();
    }
    internal static void RunHost(GraphicsBackend backend, bool customAppearance = false)
    {
        bool desktop = backend == GraphicsBackend.OpenGL;
        var host = new LinuxHost(new LinuxWindowOptions
        {
            Title = "WindEngine 窗口", ApplicationId = "org.windengine.smoke", Width = 320,
            Height = 200, StartFullScreen = true, WindowSystem = LinuxWindowSystem.Wayland,
            Backend = backend,
            EnableAudio = false, EnableMicrophone = false, FramePacing = new FramePacingOptions(30, 15, false)
        });
        HostApp app = null;
        ObservedInput observed = null;
        var text = new System.Text.StringBuilder();
        host.Run(services =>
        {
            if (host.WindowHandle == 0 || !host.IsRenderThread || !host.IsFullScreen ||
                !host.CanToggleFullScreen ||
                (backend is GraphicsBackend.Auto or GraphicsBackend.Vulkan) != (services.Graphics is VulkanGraphicsDriver) ||
                (backend == GraphicsBackend.OpenGLES) != (services.Graphics is OpenGLESGraphicsDriver))
                throw new InvalidOperationException("The public Linux host did not select native Wayland.");
            if (customAppearance)
            {
                if (host.ActivePortalParent != "wayland:wind_fixture_parent")
                    throw new InvalidOperationException("Wayland dialog parent was not exported.");
                host.SetIcon(AppearanceSmoke.Png, 2, 2);
                services.SetCursor(new CursorRequest(MouseCursorType.Link, AppearanceSmoke.Png, 2, 2, 1, 0));
            }
            else services.SetCursor(new CursorRequest(desktop ? MouseCursorType.Text : MouseCursorType.Link,
                default, 0, 0, 0, 0));
            observed = new ObservedInput(services.Input);
            services.TextInput.TextInput += (_, e) => text.Append(e.Text);
            services.TextInput.StartTextInput(TextInputState.CreateEmpty());
            return app = new HostApp(services with { Input = observed }, host);
        });
        if (app is not { Resized: true, Disposed: true } || host.WindowHandle != 0)
            throw new InvalidOperationException("The public Wayland host did not finish resizing and dispose cleanly.");
        observed.VerifyPointer();
        observed.VerifyKeyboard();
        observed.VerifyTouch();
        if (text.ToString() != "ZYaü")
            throw new InvalidOperationException($"Wrong committed keyboard text: {text}");
        Console.WriteLine("PASS client: layout-based Unicode text and no text for Alt+X");
        Console.WriteLine("PASS public LinuxHost: native Wayland App draw, resize and clean compositor close");
    }

    internal static void RunClipboard()
    {
        var host = new LinuxHost(new LinuxWindowOptions
        {
            Title = "WindEngine 窗口", ApplicationId = "org.windengine.smoke", Width = 320,
            Height = 200, StartFullScreen = true, WindowSystem = LinuxWindowSystem.Wayland,
            EnableAudio = false, EnableMicrophone = false, FramePacing = new FramePacingOptions(30, 15, false)
        });
        ClipboardApp app = null;
        host.Run(services =>
        {
            var paste = (IAsyncClipboardReader)services.TextInput;
            var copy = (IAsyncClipboardHandler)services.TextInput;
            if (paste.TryGetClipboardTextAsync().GetAwaiter().GetResult() != null ||
                copy.TrySetClipboardTextAsync("no native input serial yet").GetAwaiter().GetResult())
                throw new InvalidOperationException("Clipboard access succeeded without a focused seat/user event.");
            return app = new ClipboardApp(services, paste, copy);
        });
        if (app is not { Verified: true })
            throw new InvalidOperationException("Clipboard test did not verify read/copy/owner cancellation.");
        Console.WriteLine("PASS client: external UTF-8 paste, large copy, missing serial, owner cancellation and timeout");
    }

    private sealed class ClipboardApp(AppHostServices services, IAsyncClipboardReader paste, IAsyncClipboardHandler copy) : Application(services)
    {
        private Task<string> reading;
        private string sentText;
        private System.Diagnostics.Stopwatch stallTimer;
        internal bool Verified { get; private set; }

        protected override void OnUpdate(TimeSpan step)
        {
            if (sentText != null)
            {
                if (Verified || paste.GetClipboardText().Length != 0) return;
                if (reading == null)
                {
                    reading = paste.TryGetClipboardTextAsync();
                    stallTimer = System.Diagnostics.Stopwatch.StartNew();
                }
                if (!reading.IsCompletedSuccessfully) return;
                if (reading.Result != null || stallTimer.ElapsedMilliseconds is < 1800 or > 3050)
                    throw new InvalidOperationException("A stalled native clipboard source did not time out safely.");
                Verified = true;
                return;
            }
            reading ??= paste.TryGetClipboardTextAsync();
            if (!reading.IsCompletedSuccessfully) return;
            string text = reading.Result;
            reading = null;
            if (text == null) return;
            if (text != "另一应用的剪贴板 🌱") throw new InvalidOperationException("Invalid incoming clipboard contents.");
            sentText = string.Concat(Enumerable.Repeat("庄🌱z", 20000));
            if (!copy.TrySetClipboardTextAsync(sentText).GetAwaiter().GetResult() || paste.GetClipboardText() != sentText)
                throw new InvalidOperationException("Could not publish native clipboard text.");
        }
        protected override void OnDraw(DrawingContext graphics, double interpolation) => graphics.Clear(new Color(21, 67, 131));
    }

    internal static void RunTyping()
    {
        var host = new LinuxHost(new LinuxWindowOptions
        {
            Title = "WindEngine 窗口", ApplicationId = "org.windengine.smoke", Width = 320,
            Height = 200, StartFullScreen = true, WindowSystem = LinuxWindowSystem.Wayland,
            Backend = GraphicsBackend.OpenGLES, EnableAudio = false, EnableMicrophone = false
        });
        var observed = new System.Text.StringBuilder();
        host.Run(services =>
        {
            services.TextInput.TextInput += (_, e) => observed.Append(e.Text);
            services.TextInput.StartTextInput(TextInputState.CreateEmpty());
            return new TypingApp(services);
        });
        string text = observed.ToString();
        if (!text.StartsWith("y1á", StringComparison.Ordinal) || !text.EndsWith('z')
            || text.Length < 7 || text.Length > 16 || text[3..^1].Any(c => c != 'e'))
            throw new InvalidOperationException($"Incorrect layout/Compose/repeat commit sequence: {text}");
        Console.WriteLine($"PASS client: layout, Num Lock, Compose and compositor repeat ({text}).");
    }

    private sealed class TypingApp(AppHostServices services) : Application(services)
    {
        protected override void OnDraw(DrawingContext graphics, double interpolation) => graphics.Clear(new Color(21, 67, 131));
    }

    internal static void RunFractional(bool vulkan)
    {
        var host = new LinuxHost(new LinuxWindowOptions
        {
            Title = "WindEngine 窗口", ApplicationId = "org.windengine.smoke", Width = 320,
            Height = 200, StartFullScreen = true, WindowSystem = LinuxWindowSystem.Wayland,
            Backend = vulkan ? GraphicsBackend.Vulkan : GraphicsBackend.OpenGLES,
            EnableAudio = false, EnableMicrophone = false
        });
        FractionalApp app = null;
        host.Run(services => app = new FractionalApp(services, host));
        if (app is not { Verified: true }) throw new InvalidOperationException("Missing fractional-scaling reference frames.");
        Console.WriteLine("PASS client: 125%, 150%, normal scale and scaled pointer coordinates.");
    }

    private sealed class FractionalApp(AppHostServices services, LinuxHost host) : Application(services)
    {
        private int state;
        private bool sawPointer;
        internal bool Verified => state == 3 && sawPointer;
        protected override void OnResize()
        {
            (int w, int h) = (host.BackBufferWidth, host.BackBufferHeight);
            if (state == 0 && (w,h) == (403,253)) state = 1;
            else if (state == 1 && (w,h) == (483,303)) state = 2;
            else if (state == 2 && (w,h) == (322,202)) state = 3;
        }
        protected override void OnDraw(DrawingContext graphics, double interpolation)
        {
            if (state == 1) sawPointer |= Input.Mouse.Position is { X: > 54 and < 55, Y: > 83 and < 85 };
            graphics.Clear(new Color(21, 67, 131));
        }
    }

    internal static void RunScale(bool vulkan)
    {
        var host = new LinuxHost(new LinuxWindowOptions
        {
            Title = "WindEngine 窗口", ApplicationId = "org.windengine.smoke", Width = 320,
            Height = 200, StartFullScreen = true, WindowSystem = LinuxWindowSystem.Wayland,
            Backend = vulkan ? GraphicsBackend.Vulkan : GraphicsBackend.OpenGLES,
            EnableAudio = false, EnableMicrophone = false, FramePacing = new FramePacingOptions(30, 15, false)
        });
        ScaleApp app = null;
        host.Run(services => app = new ScaleApp(services, host));
        if (app is not { Verified: true }) throw new InvalidOperationException("Wayland scale roundtrip failed.");
        Console.WriteLine("PASS client: two output scales, rotated pixel metrics and scaled pointer coordinates");
    }

    private sealed class ScaleApp(AppHostServices services, LinuxHost host) : Application(services)
    {
        private int stage;
        internal bool Verified => stage == 2;
        protected override void OnResize()
        {
            if (stage == 0 && host.BackBufferWidth == 640 && host.BackBufferHeight == 480)
            {
                if (host.DisplayWidth != 1080 || host.DisplayHeight != 1920)
                    throw new InvalidOperationException("Wayland did not select the rotated high-scale output.");
                stage = 1;
            }
            else if (stage == 1 && host.BackBufferWidth == 320 && host.BackBufferHeight == 200)
            {
                if (host.DisplayWidth != 1280 || host.DisplayHeight != 800)
                    throw new InvalidOperationException("Wayland did not return to the normal-scale output.");
                stage = 2;
            }
        }
        protected override void OnDraw(DrawingContext graphics, double interpolation)
        {
            if (stage == 1 && Input.Mouse.Position is not { X: 87, Y: 134 })
                throw new InvalidOperationException($"Wayland 2x pointer position was {Input.Mouse.Position}.");
            if (stage == 2 && Input.Mouse.Position is not { X: 45, Y: 70 })
                throw new InvalidOperationException($"Wayland restored pointer position was {Input.Mouse.Position}.");
            graphics.Clear(new Color(21, 67, 131));
        }
    }

    internal static void RunIme()
    {
        var host = new LinuxHost(new LinuxWindowOptions
        {
            Title = "WindEngine 窗口", ApplicationId = "org.windengine.smoke", Width = 320,
            Height = 200, StartFullScreen = true, WindowSystem = LinuxWindowSystem.Wayland,
            EnableAudio = false, EnableMicrophone = false, FramePacing = new FramePacingOptions(30, 15, false)
        });
        ImeApp app = null;
        host.Run(services => app = new ImeApp(services));
        if (app is not { Verified: true })
            throw new InvalidOperationException("The Wayland IME test did not complete.");
        Console.WriteLine("PASS client: UTF-16 preedit, surrounding edit, stale serial isolation, secure field and blur");
    }

    private sealed class ImeApp : Application
    {
        private readonly ITextInputEditHandler ime;
        private int stage;
        internal bool Verified => stage == 6;
        private static TextInputState State(string value, int caret, bool moved, bool secure = false) =>
            new(value, caret, caret, 200, default, moved ? new(42, 58, 2, 14) : new(12, 28, 2, 15))
            { IsSecure = secure };

        internal ImeApp(AppHostServices services) : base(services)
        {
            ime = (ITextInputEditHandler)services.TextInput;
            ime.TextComposition += (_, e) =>
            {
                if (stage == 0 && e.Text == "水🌱" && e.SelectionStart == 1 && e.SelectionLength == 2)
                {
                    stage = 1;
                    ime.UpdateTextInputState(State("A🌱旧Z", 4, true));
                }
                else if (stage == 1 && e.Text.Length == 0) stage = 2;
                else if (stage == 4 && e.Text == "密") stage = 5;
                else if (stage == 5 && e.Text.Length == 0) stage = 6;
                else throw new InvalidOperationException($"Unexpected IME composition stage {stage}: {e.Text}");
            };
            ime.TextEdit += (_, e) =>
            {
                if (stage != 2 || e.Edit.ReplacementStart != 3 || e.Edit.ReplacementEnd != 5 ||
                    e.Edit.Text != "新" || e.Edit.SelectionCaret != 4)
                    throw new InvalidOperationException("Invalid IME byte-range deletion and commit.");
                e.AcceptedState = State("A🌱新", 4, true);
                stage = 3;
            };
            ime.TextInput += (_, e) =>
            {
                if (stage != 3 || e.Text != "✓")
                    throw new InvalidOperationException($"Duplicate or stale input at stage {stage}: {e.Text}");
                stage = 4;
                ime.StartTextInput(State("never-send-secret", 17, true, secure: true));
            };
        }

        protected override void OnInitialize() => ime.StartTextInput(State("A🌱旧Z", 4, false));
        protected override void OnDraw(DrawingContext graphics, double interpolation) => graphics.Clear(new Color(21, 67, 131));
    }

    private sealed class ObservedInput(IInputSource source) : IInputSource
    {
        private readonly List<InputMouseState> mouse = new();
        private readonly List<int> cancellations = new();
        private readonly List<KeyCode[]> keys = new();
        private readonly List<InputTouch> touches = new();
        public int? MaximumTouchCount => source.MaximumTouchCount;
        public InputGamePadFrame GetGamePads() => source.GetGamePads();
        public int? ActiveGamepadId => source.ActiveGamepadId;
        public System.Numerics.Vector3? GetGravity() => source.GetGravity();
        public void DiscardPendingInput() => source.DiscardPendingInput();
        public GamepadCapabilities GetGamepadCapabilities(InputGamePadState pad) => source.GetGamepadCapabilities(pad);
        public bool SupportsGamepadVibration => source.SupportsGamepadVibration;
        public float DefaultVibrationStrength => source.DefaultVibrationStrength;
        public bool SetGamepadVibration(int id, float low, float high, TimeSpan duration) => source.SetGamepadVibration(id, low, high, duration);
        public InputKeyboardState GetKeyboardState() => source.GetKeyboardState();
        public InputMouseState GetMouseState() => source.GetMouseState();
        public IReadOnlyList<InputTouch> GetTouchState() => source.GetTouchState();
        public bool SupportsOrderedInput => source.SupportsOrderedInput;
        public bool TryDequeueInputEvent(out InputEvent e)
        {
            if (!source.TryDequeueInputEvent(out e)) return false;
            if (e.Kind == InputEventKind.Touch) touches.Add(e.TouchState);
            if (e.Kind == InputEventKind.Keyboard) keys.Add(e.KeyboardState.PressedKeys.Order().ToArray());
            if (e.Kind == InputEventKind.CancelMouse) cancellations.Add(mouse.Count);
            if (e.Kind is InputEventKind.Mouse or InputEventKind.CancelMouse) mouse.Add(e.MouseState);
            return true;
        }

        internal void VerifyTouch()
        {
            if (touches.Count != 7 ||
                touches[0] is not { Id: 11, State: InputTouchState.Pressed } ||
                touches[1] is not { Id: 12, State: InputTouchState.Pressed } ||
                touches[2] is not { Id: 11, State: InputTouchState.Moved, Position: { X: 24.25f, Y: 35 },
                    PreviousPosition: { X: 22, Y: 33 }, HasPreviousPosition: true } ||
                touches[3] is not { Id: 12, State: InputTouchState.Released, Position: { X: 141, Y: 88 } } ||
                touches[4].State != InputTouchState.CanceledAll ||
                touches[5] is not { Id: 13, State: InputTouchState.Pressed } ||
                touches[6].State != InputTouchState.CanceledAll)
                throw new InvalidOperationException("Unexpected native Wayland touch snapshots: " + string.Join("; ", touches));
            Console.WriteLine("PASS client: native Wayland two contacts, fractional motion, release, cancellation and removal");
        }

        internal void VerifyKeyboard()
        {
            KeyCode[][] expected =
            [
                [KeyCode.Shift], [KeyCode.Shift, (KeyCode)'Z'], [KeyCode.Shift],
                [KeyCode.Shift, (KeyCode)'Y'], [], [(KeyCode)'A'],
                [(KeyCode)'A', KeyCode.Menu], [(KeyCode)'A', KeyCode.Menu, (KeyCode)'X'], []
            ];
            if (keys.Count != expected.Length || !keys.Zip(expected).All(pair => pair.First.SequenceEqual(pair.Second.Order())))
                throw new InvalidOperationException("Unexpected native Wayland keyboard snapshots: " +
                    string.Join("; ", keys.Select(k => string.Join(",", k))));
            Console.WriteLine("PASS client: compositor QWERTZ layout, focused key edges, leave and device removal");
        }

        internal void VerifyPointer()
        {
            if (mouse.Count != 10 || !cancellations.SequenceEqual(new[] { 6, 9 }) ||
                mouse[0].Position is not { X: 43.5f, Y: 67 } ||
                mouse[1].LeftButton != InputButtonState.Pressed ||
                mouse[2].Position is not { X: 475, Y: 310 } || !mouse[2].AnyButtonPressed ||
                mouse[3].AnyButtonPressed ||
                mouse[4].ScrollWheelValue != 120 || mouse[4].HorizontalScrollWheelValue != 60 ||
                mouse[5].RightButton != InputButtonState.Pressed || mouse[6].AnyButtonPressed ||
                mouse[7].Position is not { X: 20, Y: 22 } ||
                mouse[8].MiddleButton != InputButtonState.Pressed || mouse[9].AnyButtonPressed)
                throw new InvalidOperationException("Native Wayland pointer edges were dropped or out of order: " + string.Join("; ", mouse));
            Console.WriteLine("PASS client: fractional motion, outside drag/release, two-axis scroll, leave and device removal");
        }
    }

    private sealed class HostApp(AppHostServices services, LinuxHost host) : Application(services)
    {
        internal bool Resized { get; private set; }
        internal bool Disposed { get; private set; }

        protected override void OnResize()
        {
            if (host.BackBufferWidth == 640 && host.BackBufferHeight == 480)
            {
                Resized = true;
                host.SetFullScreen(false);
            }
        }

        protected override void OnDraw(DrawingContext graphics, double interpolation) => graphics.Clear(new Color(21, 67, 131));
        protected override void OnDispose() => Disposed = true;
    }
}
