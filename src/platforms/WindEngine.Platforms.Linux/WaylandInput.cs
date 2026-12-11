using System.Runtime.InteropServices;

namespace WindEngine.Platforms.Linux;

internal sealed class WaylandInput : IInputSource, ITextInputEditHandler, IAsyncClipboardReader, IAsyncClipboardHandler, IDisposable
{
    // evdev is independent of the chosen window-system protocol.
    private readonly EvdevGamepads gamepads = new();
    public InputGamePadState GetGamePadState() => gamepads.Frame[0];
    public InputGamePadPair GetGamePadPair() => gamepads.Frame.Pair;
    public InputGamePadFrame GetGamePads() => gamepads.Frame;
    public GamepadCapabilities GetGamepadCapabilities(InputGamePadState state) => gamepads.Capabilities(state);
    public bool SupportsGamepadVibration => RuntimeInformation.ProcessArchitecture is Architecture.X64 or Architecture.Arm64;
    public void SetGamepadVibration(int id, TimeSpan duration) => gamepads.SetRumble(id, 0.5f, 0.5f, duration);
    public bool SetGamepadVibration(int id, float low, float high, TimeSpan duration) => gamepads.SetRumble(id, low, high, duration);
    internal void UpdateGamepads(bool publish) => gamepads.Update(publish);
    internal bool TouchAvailable { get; set; }
    public int? MaximumTouchCount => TouchAvailable ? null : 0;
    private readonly Dictionary<uint, KeyCode> held = new();
    private InputKeyboardState keyboard = InputKeyboardState.Empty;
    public InputKeyboardState GetKeyboardState() => keyboard;

    internal void Key(uint physical, KeyCode logical, bool pressed)
    {
        if (pressed ? logical != KeyCode.Unknown && held.TryAdd(physical, logical) : held.Remove(physical))
            PublishKeyboard();
    }

    internal void ResetKeys()
    {
        if (held.Count == 0) return;
        held.Clear();
        PublishKeyboard();
    }

    private void PublishKeyboard()
    {
        keyboard = held.Count == 0 ? InputKeyboardState.Empty : new(held.Values);
        events.Enqueue(InputEvent.Keyboard(keyboard));
    }
    private readonly record struct PendingInput(InputEvent Input, Action ApplyText = null)
    {
        public static implicit operator PendingInput(InputEvent value) => new(value);
    }

    private readonly Queue<PendingInput> events = new();
    internal WaylandWindow Clipboard { get; set; }
    public string GetClipboardText() => Clipboard?.OwnedClipboardText ?? string.Empty;
    public void SetClipboardText(string text) => _ = Clipboard?.WriteClipboard(text);
    public Task<string> TryGetClipboardTextAsync() => Clipboard?.ReadClipboard() ?? Task.FromResult<string>(null);
    public Task<bool> TrySetClipboardTextAsync(string text) => Task.FromResult(Clipboard?.WriteClipboard(text) == true);

    public bool Enabled => EditorState != null;
    public int VirtualKeyboardHeight => 0;
    internal TextInputState EditorState { get; private set; }
    internal int TextSession { get; private set; }
    public event EventHandler<TextInputReceivedEventArgs> TextInput;
    public event EventHandler<TextCompositionEventArgs> TextComposition;
    public event EventHandler<TextInputEditEventArgs> TextEdit;

    public void StartTextInput(TextInputState state)
    {
        EditorState = state ?? TextInputState.CreateEmpty();
        TextSession++;
    }
    public void UpdateTextInputState(TextInputState state) { if (Enabled && state != null) EditorState = state; }
    public void StopTextInput()
    {
        if (!Enabled) return;
        EditorState = null;
        TextSession++;
    }

    internal void QueueText(string value, Func<bool> stillValid = null) => QueueIme(() =>
    {
        if (Enabled && (stillValid == null || stillValid())) CommitText(value);
    });
    internal void QueueIme(Action apply) => events.Enqueue(new(default, apply));
    internal void CommitText(string value)
    {
        if (!string.IsNullOrEmpty(value)) TextInput?.Invoke(this, new TextInputReceivedEventArgs(value));
    }
    internal void ComposeText(string value, int start, int length) =>
        TextComposition?.Invoke(this, new TextCompositionEventArgs(value, start, length));
    internal void ApplyTextEdit(TextInputEdit edit)
    {
        if (TextEdit == null) return;
        int session = TextSession;
        var args = new TextInputEditEventArgs(edit);
        TextEdit.Invoke(this, args);
        if (Enabled && TextSession == session) EditorState = args.AcceptedState;
    }
    private InputMouseState mouse = new(new(-1, -1), 0, 0, 0);
    public InputMouseState GetMouseState() => mouse;
    public bool SupportsOrderedInput => true;
    public bool TryDequeueInputEvent(out InputEvent entry)
    {
        while (events.TryDequeue(out var pending))
        {
            if (pending.ApplyText == null)
            {
                entry = pending.Input;
                return true;
            }
            // Process commits after the matching key edge and earlier pointer events, so
            // a click followed immediately by typing can focus the proper game editor.
            pending.ApplyText();
        }
        entry = default;
        return false;
    }

    internal void PointerPosition(float x, float y) => UpdateMouse(mouse with { Position = new(x, y) });

    internal void PointerButton(uint code, bool pressed)
    {
        InputButtonState state = pressed ? InputButtonState.Pressed : InputButtonState.Released;
        UpdateMouse(code switch
        {
            0x110 => mouse with { LeftButton = state },
            0x111 => mouse with { RightButton = state },
            0x112 => mouse with { MiddleButton = state },
            0x113 or 0x116 => mouse with { XButton1 = state },
            0x114 or 0x115 => mouse with { XButton2 = state },
            _ => mouse
        });
    }

    internal void PointerWheel(int horizontal, int vertical) => UpdateMouse(mouse with
    {
        ScrollWheelValue = unchecked(mouse.ScrollWheelValue + vertical),
        HorizontalScrollWheelValue = unchecked(mouse.HorizontalScrollWheelValue + horizontal)
    });

    internal void CancelPointer()
    {
        mouse = new InputMouseState(new(-1, -1), 0, 0, mouse.ScrollWheelValue)
        {
            HorizontalScrollWheelValue = mouse.HorizontalScrollWheelValue
        };
        events.Enqueue(new InputEvent { Kind = InputEventKind.CancelMouse, MouseState = mouse });
    }

    private void UpdateMouse(InputMouseState value)
    {
        if (mouse == value) return;
        mouse = value;
        events.Enqueue(InputEvent.Mouse(value));
    }
    private readonly Dictionary<int, InputTouch> touches = new();
    public IReadOnlyList<InputTouch> GetTouchState() => touches.Count == 0 ? Array.Empty<InputTouch>() : touches.Values.ToArray();

    internal void TouchDown(int id, float x, float y)
    {
        var touch = new InputTouch(id, new(x, y), new(x, y), false, InputTouchState.Pressed);
        if (touches.TryAdd(id, touch)) events.Enqueue(InputEvent.Touch(touch));
    }

    internal void TouchMove(int id, float x, float y)
    {
        if (!touches.TryGetValue(id, out var previous)) return;
        var touch = new InputTouch(id, new(x, y), previous.Position, true, InputTouchState.Moved);
        touches[id] = touch;
        events.Enqueue(InputEvent.Touch(touch));
    }

    internal void TouchUp(int id)
    {
        if (!touches.Remove(id, out var touch)) return;
        events.Enqueue(InputEvent.Touch(touch with
        {
            PreviousPosition = touch.Position, HasPreviousPosition = true, State = InputTouchState.Released
        }));
    }

    internal void RescaleTouches(float factor)
    {
        InputPoint Scale(InputPoint point) => new(point.X * factor, point.Y * factor);
        foreach (int id in touches.Keys.ToArray())
        {
            InputTouch previous = touches[id];
            var position = Scale(previous.Position);
            // A buffer-scale change is not actual movement. Keep the stored prior position
            // aligned with the new pixel coordinates for the next real contact event.
            touches[id] = previous with { Position = position, PreviousPosition = position };
        }
    }

    internal void CancelTouches()
    {
        if (touches.Count == 0) return;
        touches.Clear();
        events.Enqueue(InputEvent.Touch(new InputTouch(-1, default, default, false, InputTouchState.CanceledAll)));
    }
    public void SetTouchDisplaySize(int width, int height) { }
    public void Dispose() => gamepads.Dispose();
}
