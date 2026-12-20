using Matrix3x2 = System.Numerics.Matrix3x2;
using System.Runtime.CompilerServices;
using WindEngine;
using WindEngine.App;
using WindEngine.Graphics.Drawing;
using WindEngine.Input;
using WindEngine.UI.Containers;
using WindEngine.UI.Controls;
using WindEngine.UI.Core;
using WindEngine.UI.Input;
using Vec = System.Numerics.Vector2;

internal static class InputReplayTests
{
    private sealed class Clock : TimeProvider
    {
        public long Now = 1;
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => Now;
        public Action TimerTick;
        public override ITimer CreateTimer(TimerCallback callback, object state, TimeSpan dueTime, TimeSpan period)
        {
            TimerTick = () => callback(state);
            return new ManualTimer();
        }

        private sealed class ManualTimer : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;
            public void Dispose() { }
            public ValueTask DisposeAsync() => default;
        }
    }

    private sealed class Device : IInputSource
    {
        public InputGamePadFrame Pads;
        public int? ActiveGamepadId { get; set; }
        public InputGamePadFrame GetGamePads() => Pads;
        public bool SupportsOrderedInput { get; set; } = true;
        public int? MaximumTouchCount => 5;
        public System.Numerics.Vector3? GetGravity() => new(0, -9, 0);
        public readonly Queue<InputEvent> Events = [];
        public readonly Queue<InputMouseState> MouseEdges = [];
        public readonly List<(int Id, float Low, float High, TimeSpan Duration)> Output = [];
        public InputKeyboardState Keys = InputKeyboardState.Empty;
        public IReadOnlyList<InputTouch> Fingers = [];
        public InputMouseState Mouse;
        public int? ThrowOnStop;
        public bool SupportsGamepadVibration => true;
        public bool SetGamepadVibration(int id, float low, float high, TimeSpan duration)
        {
            Output.Add((id, low, high, duration));
            if (duration == TimeSpan.Zero && ThrowOnStop == id) throw new IOException("motor");
            return true;
        }

        public bool TryDequeueInputEvent(out InputEvent input) => Events.TryDequeue(out input);
        public bool TryDequeueMouseState(out InputMouseState state) => MouseEdges.TryDequeue(out state);
        public InputKeyboardState GetKeyboardState() => Keys;
        public InputMouseState GetMouseState() => Mouse;
        public IReadOnlyList<InputTouch> GetTouchState() => Fingers;
    }

    private sealed class Game(Device source, ITextInputHandler text = null)
        : Application(new(new HeadlessGraphicsDriver(new TestHost()), source, new TestRegistry(), _ => { }) { TextInput = text })
    {
        protected override void OnDraw(DrawingContext graphics, double interpolation) { }
    }

    private static void Check(bool ok, [CallerArgumentExpression(nameof(ok))] string expression = "")
    {
        if (!ok) throw new InvalidOperationException(expression);
    }

    private static InputEvent Key(params KeyCode[] keys) => InputEvent.Keyboard(new(keys));
    private static InputEvent Finger(int id, InputTouchState state, long timestamp) =>
        InputEvent.Touch(new(id, new(16, 8), new(12, 6), true, state)) with { EnqueueTimestamp = timestamp };

    internal static void Projection()
    {
        var source = new Device();
        using var game = new Game(source);
        game.Resize(64, 64, 32, 32);
        var clock = new Clock();
        var press = Finger(1, InputTouchState.Pressed, 100);
        var release = Finger(1, InputTouchState.Released, 810);
        foreach (float scale in new[] { 1f, .8f })
        {
            clock.Now = 1;
            using var input = new InputDispatcher(source, game.UI, clock: clock);
            input.Gestures.Enabled = TouchGestureKind.Tap | TouchGestureKind.Hold;
            List<InputEvent> samples = [];
            input.EventReceived += samples.Add;
            input.PointerTransform = Matrix3x2.CreateScale(1 / scale, 1);
            source.Events.Enqueue(press);
            source.Events.Enqueue(release);
            clock.Now = 850;
            input.PointerTransform = Matrix3x2.CreateTranslation(-2, 0);
            source.Events.Enqueue(Finger(2, InputTouchState.Pressed, 870));
            clock.Now = 900;
            input.Poll(TimeSpan.FromMilliseconds(900));
            Check(samples.Count == 3 && samples[0].TouchState == press.TouchState);
            Check(samples[0].EnqueueTimestamp == 100 && samples[1].EnqueueTimestamp == 810);
            Check(samples[0].LogicalPosition == new Vec(8 / scale, 4) && samples[0].PreviousLogicalPosition == new Vec(6 / scale, 3));
            Check(samples[2].LogicalPosition == new Vec(6, 4) && input.Touches.Single().Id == 2);
            Check(input.Gestures.TryRead(out var hold) && hold.Kind == TouchGestureKind.Hold &&
                Math.Abs(hold.Timestamp.TotalMilliseconds - 700) < .01 && hold.Position == samples[0].LogicalPosition);
            Check(!input.Gestures.TryRead(out _));
            input.Dispatch(Finger(2, InputTouchState.Invalid, 900));
            input.Dispatch(Finger(2, InputTouchState.Released, 900));
            Check(input.Touches.Count == 0 && samples.Count == 4 && !input.Gestures.TryRead(out _));
        }
    }

    private sealed class Editor : ITextInputEditHandler
    {
        public bool Enabled { get; private set; }
        public int VirtualKeyboardHeight => 0;
        public event EventHandler<TextInputReceivedEventArgs> TextInput;
        public event EventHandler<TextCompositionEventArgs> TextComposition;
        public event EventHandler<TextInputEditEventArgs> TextEdit;
        public bool Detached => TextInput == null && TextComposition == null && TextEdit == null;
        public void StartTextInput(TextInputState state) => Enabled = true;
        public void UpdateTextInputState(TextInputState state) { }
        public void StopTextInput() => Enabled = false;
        public void Compose(string text) => TextComposition?.Invoke(this, new(text, 0, text.Length));
        public void Commit(string text) => TextInput?.Invoke(this, new(text));
        public TextInputState Edit(TextInputEdit edit)
        {
            var args = new TextInputEditEventArgs(edit);
            TextEdit?.Invoke(this, args);
            return args.AcceptedState;
        }
    }

    internal static void TextSession()
    {
        var editor = new Editor();
        var source = new Device();
        using var game = new Game(source, editor);
        game.Initialize();
        using var font = game.Fonts.Create(18);
        var field = new UiTextInputNode { Font = font };
        var root = new UiRoot(field);
        using var handle = game.UI.AddRoot(root);
        root.UpdateViewport(200, 60);
        root.InputRouter.SetFocus(field);
        editor.Compose("zhong");
        Check(field.IsComposing && field.Text == "");
        editor.Commit("中🙂");
        Check(!field.IsComposing && field.Text == "中🙂");
        var selection = editor.Edit(TextInputEdit.SetSelection(2, 2));
        // The existing editor snaps a collapsed caret forward to the next grapheme boundary.
        Check(selection.SelectionCaret == 3 && selection.SelectionAnchor == 3);
        editor.Edit(TextInputEdit.SetSelection(1, 1));
        editor.Compose("discard");
        game.SetActive(false);
        editor.Commit("ignored");
        Check(!field.IsComposing && field.Text == "中🙂");
        game.SetActive(true);
        editor.Commit("文");
        Check(field.Text == "中文🙂");
        game.Input.Dispose();
        Check(editor.Detached);
        editor.Commit("ignored");
        Check(field.Text == "中文🙂");

        var clock = new Clock();
        using var input = new InputDispatcher(source, game.UI, clock: clock);
        input.Gestures.Enabled = TouchGestureKind.Hold | TouchGestureKind.Tap;
        source.Events.Enqueue(Finger(1, InputTouchState.Pressed, 100));
        source.Events.Enqueue(Finger(1, InputTouchState.Released, 810));
        clock.Now = 900;
        input.FlushPendingEvents();
        Check(input.Gestures.TryRead(out var hold) && hold.Kind == TouchGestureKind.Hold);
    }

    internal static void Order()
    {
        var source = new Device();
        using var game = new Game(source);
        var input = game.Input;
        game.Resize(64, 64, 32, 32);
        var root = new UiRoot(new UiPanelNode());
        game.UI.AddRoot(root);
        root.UpdateViewport(32, 32);
        List<string> log = [];
        root.KeyDownReceived += key =>
        {
            Check(game.UI.Services.KeyDown[(int)KeyCode.Control] && !input.Keyboard.IsKeyUp((KeyCode)'C'));
            log.Add("down " + (int)key);
        };
        input.EventReceived += e =>
        {
            Check(Application.Current == game);
            if (e.Kind == InputEventKind.Mouse)
            {
                Check(input.Mouse == e.MouseState);
                Check(e.LogicalPosition == (source.SupportsOrderedInput ? new Vec(6, 5) : new Vec(1, 2)));
            }
            if (e.Kind == InputEventKind.Touch)
            {
                Check(e.TouchState.Position == new InputPoint(12, 10) && e.LogicalPosition == new Vec(1, 2));
            }
            log.Add(e.Kind.ToString());
        };
        input.GamepadsPolled += _ => log.Add("pads");
        var chord = Key(KeyCode.Control, (KeyCode)'C');
        var mouse = new InputMouseState(new(12, 10), InputButtonState.Pressed, default, 120);
        source.Events.Enqueue(chord);
        source.Events.Enqueue(chord);
        source.Events.Enqueue(InputEvent.Mouse(mouse));
        source.Events.Enqueue(new InputEvent { Kind = InputEventKind.CancelMouse });
        source.Events.Enqueue(Key());
        input.Poll(TimeSpan.Zero);
        Check(string.Join(",", log) == "down 17,down 67,Keyboard,Mouse,CancelMouse,Keyboard,pads");
        Check(!input.Mouse.AnyButtonPressed && input.Mouse.ScrollWheelValue == 120 && input.Keyboard.PressedKeys.Count == 0);
        log.Clear();
        source.SupportsOrderedInput = false;
        input.PointerTransform = Matrix3x2.CreateTranslation(-5, -3);
        source.MouseEdges.Enqueue(mouse);
        source.MouseEdges.Enqueue(mouse with { LeftButton = default });
        source.Mouse = mouse with { LeftButton = default };
        source.Keys = chord.KeyboardState;
        source.Fingers = [new(1, mouse.Position, default, false, InputTouchState.Pressed)];
        input.Poll(TimeSpan.Zero);
        Check(string.Join(",", log) == "Mouse,Mouse,down 17,down 67,Keyboard,Touch,pads");
        source.Fingers = [];
        log.Clear();
        input.Poll(TimeSpan.Zero);
        Check(!log.Contains("Keyboard") && input.Touches.Count == 1);
        input.Reset();
        Check(input.Touches.Count == 0 && !game.UI.Services.KeyDown.Any(k => k));
        Check(input.Mouse.ScrollWheelValue == 120);
        source.MouseEdges.Enqueue(mouse);
        input.Dispatch(new InputEvent { Kind = InputEventKind.Reset });
        Check(source.MouseEdges.Count == 0 && !input.Mouse.AnyButtonPressed);
    }

    internal static void NavigationMapping()
    {
        var source = new Device();
        using var game = new Game(source);
        game.Initialize();
        var page = new UiPanelNode();
        int actions = 0;
        page.Add(new UiButtonNode { Activated = _ => actions++ });
        using var handle = game.UI.AddRoot(page);
        handle.Root.UpdateViewport(160, 120);
        handle.FocusDefault();
        var neutral = new InputGamePadState(12, 0, default);
        InputGamePadState published = default;
        game.Input.GamepadsPolled += frame => published = frame[0];
        void Poll(InputGamePadState state)
        {
            source.Pads[0] = state;
            game.Input.Poll(TimeSpan.FromMilliseconds(16));
        }
        var services = game.UI.Services;
        var circle = neutral with { Buttons = InputGamePadButtons.B };
        Check(services.NavigationState(circle) == circle && services.NavigationGlyph(GamepadGlyph.Confirm) == GamepadGlyph.Confirm);
        services.SwapConfirmAndBack = true;
        Check(services.NavigationGlyph(GamepadGlyph.Confirm) == GamepadGlyph.Back &&
            services.NavigationGlyph(GamepadGlyph.Back) == GamepadGlyph.Confirm);
        var pair = neutral with { Buttons = InputGamePadButtons.A | InputGamePadButtons.B };
        Check(services.NavigationState(pair) == pair);
        var chord = neutral with { Buttons = InputGamePadButtons.A | InputGamePadButtons.LeftShoulder };
        Check(services.NavigationState(chord).Buttons == (InputGamePadButtons.B | InputGamePadButtons.LeftShoulder));
        Poll(neutral);
        Poll(circle);
        Check(actions == 1 && published == circle && game.Input.Controller.ActiveGamepad == circle);
        var keyboard = circle with { IsKeyboard = true };
        Check(services.NavigationState(keyboard) == keyboard);
        Poll(default);
        Poll(neutral with { IsKeyboard = true });
        Poll(circle with { IsKeyboard = true });
        Check(actions == 1);
    }

    internal static void Controllers()
    {
        var source = new Device();
        var clock = new Clock();
        using var game = new Game(source);
        using var input = new InputDispatcher(source, game.UI, clock: clock);
        var pad = input.Controller;
        var a = new InputGamePadState(11, 0, default) { Type = InputGamePadType.Switch };
        var b = new InputGamePadState(22, 0, default) { Type = InputGamePadType.PlayStation };
        void Sample(InputGamePadState first, InputGamePadState second)
        {
            source.Pads[0] = first;
            source.Pads[1] = second;
            input.Poll(TimeSpan.Zero);
        }
        List<int> seen = [];
        input.GamepadsPolled += frame =>
        {
            if (pad.ActivePlayer is int i) Check(frame[i] == pad.ActiveGamepad && frame[i] == input.Gamepads[i]);
            seen.Add(pad.ActiveGamepad.DeviceId);
        };
        Sample(a, b);
        pad.VibrateGamepad(TimeSpan.FromMilliseconds(80));
        Sample(b, a);
        pad.VibrateGamepad(TimeSpan.FromMilliseconds(40));
        Check(source.Output.Count == 1 && source.Output[0].Id == 11 && pad.GamepadType == a.Type);
        source.ActiveGamepadId = 22;
        Sample(b, a);
        Check(pad.ActivePlayer == 1 && pad.GamepadType == b.Type && input.Gamepads[0] == a && source.Output[^1].Duration == TimeSpan.Zero);
        pad.VibrateGamepad(TimeSpan.FromMilliseconds(50));
        Check(source.Output[^1].Id == 22);
        source.ActiveGamepadId = 99;
        Sample(a, b);
        Check(pad.ActivePlayer == 1);
        Check(input.SetGamepadVibration(1, .2f, .8f, TimeSpan.FromMilliseconds(100)));
        pad.StopGamepadVibration();
        clock.Now = 81;
        Sample(a, b);
        Check(source.Output[^1].High == .8f);
        clock.Now = 101;
        Sample(a, b);
        Check(source.Output[^1].Duration == TimeSpan.Zero);
        Sample(a, a);
        Check(pad.ActivePlayer == 0 && !input.Gamepads[1].IsConnected);
        Sample(default, default);
        int count = source.Output.Count;
        pad.VibrateGamepad(TimeSpan.FromSeconds(1));
        Check(source.Output.Count == count && !pad.SupportsGamepadVibration);
        Check(seen.SequenceEqual([11, 11, 22, 22, 22, 22, 11, 0]));
        Sample(a with { LeftStick = new(float.NaN, 2), RightTrigger = float.PositiveInfinity }, b);
        Check(input.GetGamepad(0).LeftStick == new InputPoint(0, 1) && input.Gamepads[0].RightTrigger == 0);
        pad.VibrateGamepad(TimeSpan.FromSeconds(1));
        Check(input.SetGamepadVibration(1, .2f, .8f, TimeSpan.FromSeconds(1)));
        source.ThrowOnStop = 11;
        try { input.Reset(); throw new InvalidOperationException("Missing stop failure"); }
        catch (AggregateException error) { Check(error.Flatten().InnerExceptions.Single() is IOException); }
        Check(source.Output[^1].Id == 22 && source.Output[^1].Duration == TimeSpan.Zero && pad.ActivePlayer == null);
        count = source.Output.Count;
        pad.VibrateGamepad(TimeSpan.FromSeconds(1));
        Check(source.Output.Count == count);
        source.ThrowOnStop = null;
        Sample(b, a);
        pad.VibrateGamepad(TimeSpan.FromSeconds(1));
        input.Dispose();
        count = source.Output.Count;
        input.Dispatch(Key(KeyCode.Space));
        input.Poll(TimeSpan.Zero);
        pad.VibrateGamepad(TimeSpan.FromSeconds(1));
        Check(!input.SetGamepadVibration(0, 1, 1, TimeSpan.FromSeconds(1)) && !input.Gamepads[0].IsConnected);
        Check(source.Output.Count == count && source.Output[^1].Duration == TimeSpan.Zero);
    }

    internal static void Lifetime()
    {
        var source = new Device { Pads = new(new(11, 0, default)) };
        using var game = new Game(source);
        game.Initialize();
        var input = game.Input;
        var pad = input.Controller;
        int events = 0, frames = 0;
        void ResetOnKey(InputEvent _) => input.Reset();
        input.EventReceived += ResetOnKey;
        input.EventReceived += _ => events++;
        input.GamepadsPolled += _ => frames++;
        source.Events.Enqueue(Key(KeyCode.Return));
        source.Events.Enqueue(Key(KeyCode.Space));
        input.Poll(TimeSpan.Zero);
        Check(events == 0 && frames == 0 && source.Events.Count == 0 && input.Keyboard.PressedKeys.Count == 0);
        input.EventReceived -= ResetOnKey;
        input.Poll(TimeSpan.Zero);
        pad.VibrateGamepad(TimeSpan.FromSeconds(1));
        game.SetActive(false);
        Check(events == 1 && source.Output[^1].Duration == TimeSpan.Zero && input.Gravity == null);
        game.RunWhenInactive = true;
        source.Events.Enqueue(Key(KeyCode.Space));
        input.Dispatch(Key(KeyCode.Space));
        game.Tick(TimeSpan.Zero);
        pad.VibrateGamepad(TimeSpan.FromSeconds(1));
        Check(events == 1 && frames == 1 && source.Output.Count == 2);
        game.SetActive(true);
        source.Events.Enqueue(Key(KeyCode.Return));
        game.Tick(TimeSpan.Zero);
        Check(events == 2 && frames == 2 && input.Keyboard.IsKeyUp(KeyCode.Space) && input.Gravity.HasValue);
        Task.Run(() =>
        {
            try { input.Dispatch(Key()); throw new Exception("worker dispatched"); }
            catch (InvalidOperationException) { }
            try { pad.VibrateGamepad(TimeSpan.FromSeconds(1)); throw new Exception("worker vibrated"); }
            catch (InvalidOperationException) { }
        }).GetAwaiter().GetResult();
        input.GamepadsPolled += _ => game.Dispose();
        input.GamepadsPolled += _ => throw new Exception("subscriber survived application shutdown");
        game.Tick(TimeSpan.Zero);
        Check(game.IsDisposed && frames == 3);
        input.Dispatch(Key(KeyCode.Return));
        Check(events == 2);

        using var failed = new Game(source);
        failed.Input.Poll(TimeSpan.Zero);
        failed.Input.Controller.VibrateGamepad(TimeSpan.FromSeconds(1));
        failed.Input.EventReceived += _ => throw new IOException("game callback");
        source.Events.Enqueue(Key(KeyCode.Space));
        source.Events.Enqueue(Key());
        try { failed.Input.Poll(TimeSpan.Zero); throw new Exception("Expected game exception"); }
        catch (IOException error) when (error.Message == "game callback") { }
        Check(failed.Input.Controller.ActivePlayer == null && source.Output[^1].Duration == TimeSpan.Zero &&
            source.Events.Count == 0 && failed.Input.Keyboard.IsKeyUp(KeyCode.Space));

        using var second = new Game(source);
        second.Input.EventReceived += _ => second.Input.Dispose();
        second.Input.EventReceived += _ => throw new Exception("subscriber survived dispatcher disposal");
        source.Events.Enqueue(Key(KeyCode.Return));
        source.Events.Enqueue(Key());
        second.Input.Poll(TimeSpan.Zero);
        Check(source.Events.Count == 0 && second.Input.Keyboard.PressedKeys.Count == 0);
    }

    internal static void BindingsAndTimer()
    {
        Check(KeyCodes.GetKeyNameFromCode((KeyCode)'A') == "A" && KeyCodes.GetKeyCodeFromName("a") == (KeyCode)65);
        Check(KeyCodes.GetKeyCodeFromName("CTRL") == KeyCode.Unknown && KeyCodes.GetKeyCodeFromName("control") == (KeyCode)17);
        Check(KeyCodes.GetKeyCodeFromName("hangul") == KeyCode.Kana && (int)KeyCode.Return == 13 && (int)InputGamePadButtons.A == 4096);
        var keys = new InputKeyboardState([(KeyCode)'J', (KeyCode)'W', (KeyCode)'D', KeyCode.Up, KeyCode.Down]);
        var virtualPad = KeyboardGamepadBindings.CreateState(keys);
        Check(virtualPad.IsKeyboard && virtualPad.Buttons == InputGamePadButtons.A && virtualPad.LeftStick.X is > .70f and < .71f);
        Check(GamepadButtonMapping.FromPositions(InputGamePadButtons.A, true) == InputGamePadButtons.B);
        Check(GamepadButtonMapping.Classify("Xbox Switch") == InputGamePadType.Xbox);
        var clock = new Clock();
        List<int> motors = [];
        using var timer = new GamepadVibrationTimer((id, low, high) => { motors.Add(low > 0 ? id : -id); return true; }, clock);
        timer.SetVibration(11, TimeSpan.FromMilliseconds(30));
        var stale = clock.TimerTick;
        clock.Now = 20;
        timer.SetVibration(22, TimeSpan.FromMilliseconds(80));
        clock.Now = 31;
        stale();
        Check(motors.SequenceEqual([11, -11, 22]));
        clock.Now = 100;
        clock.TimerTick();
        timer.Dispose();
        Check(motors.SequenceEqual([11, -11, 22, -22]) && !timer.SetVibration(11, 1, 1, TimeSpan.FromSeconds(1)));
    }
}
