namespace WindEngine.Platforms.Linux;

internal sealed unsafe class X11Input : IInputSource, IDisposable
{
    private readonly record struct Pending(InputEvent Input, X11.PointerEvent Key = default);
    private readonly Queue<Pending> events = new();
    private string pendingCommit;
    private int pendingSession;
    internal X11TextInput Text { get; set; }
    private readonly Dictionary<uint, KeyCode> held = new();
    private InputKeyboardState keyboard = InputKeyboardState.Empty;
    private InputMouseState mouse;

    internal bool TouchAvailable { get; set; }
    public int? MaximumTouchCount => TouchAvailable ? null : 0;
    private readonly Dictionary<(int Source, int Detail), InputTouch> contacts = new();
    private int nextTouchId;
    public bool SupportsOrderedInput => true;
    private readonly EvdevGamepads gamepads = new();
    public InputGamePadState GetGamePadState() => gamepads.Frame[0];
    public InputGamePadPair GetGamePadPair() => gamepads.Frame.Pair;
    public InputGamePadFrame GetGamePads() => gamepads.Frame;
    public GamepadCapabilities GetGamepadCapabilities(InputGamePadState state) => gamepads.Capabilities(state);
    public bool SupportsGamepadVibration => EvdevGamepads.IsSupported;
    public void SetGamepadVibration(int id, TimeSpan duration) =>
        gamepads.SetRumble(id, 0.5f, 0.5f, duration);
    public bool SetGamepadVibration(int id, float low, float high, TimeSpan duration) =>
        gamepads.SetRumble(id, low, high, duration);
    internal void UpdateGamepads(bool publish) => gamepads.Update(publish);
    public void Dispose() => gamepads.Dispose();
    public InputKeyboardState GetKeyboardState() => keyboard;
    public InputMouseState GetMouseState() => mouse;
    public IReadOnlyList<InputTouch> GetTouchState() => contacts.Count == 0 ? Array.Empty<InputTouch>() : contacts.Values.ToArray();
    public void SetTouchDisplaySize(int width, int height) { }
    public bool TryDequeueInputEvent(out InputEvent entry)
    {
        if (pendingCommit is { } committed)
        {
            pendingCommit = null;
            Text?.Commit(committed, pendingSession);
        }
        while (events.TryDequeue(out var item))
        {
            if (item.Key.Header.Type == 0)
            {
                entry = item.Input;
                return true;
            }

            X11.PointerEvent key = item.Key;
            bool pressed = key.Header.Type == X11.KeyPress;
            uint code = key.Detail;
            bool filtered = Text?.FilterKey(ref key) == true;
            if (pressed && !filtered)
            {
                pendingSession = Text?.Session ?? 0;
                pendingCommit = Text?.Lookup(&key);
                Text?.FlushComposition();
            }

            bool changed = pressed
                ? !filtered && code != 0 && TryPress(code, LogicalSymbol(&key))
                : held.Remove(code); // release even if the IM consumed this edge
            if (changed)
            {
                keyboard = held.Count == 0 ? InputKeyboardState.Empty : new(held.Values);
                entry = InputEvent.Keyboard(keyboard);
                return true;
            }
            if (pendingCommit is { } text)
            {
                pendingCommit = null;
                Text?.Commit(text, pendingSession);
            }
        }
        entry = default;
        return false;
    }

    private static unsafe nuint LogicalSymbol(X11.PointerEvent* key)
    {
        // The core event carries the effective XKB group in bits 13–14. Match shortcuts
        // using level 0 of that group, except numeric keys where Num Lock chooses the symbol.
        if (key->Detail > byte.MaxValue) return 0;
        byte code = (byte)key->Detail;
        nuint symbol = X11.XkbKeycodeToKeysym(key->Header.Display, code, (int)((key->State >> 13) & 3), 0);
        if ((LinuxKeySymbols.IsKeypad(symbol) || symbol == 0) &&
            X11.XkbLookupKeySym(key->Header.Display, code, key->State, out _, out nuint effective) != 0)
            symbol = effective;
        return symbol != 0 ? symbol : X11.XLookupKeysym(key, 0);
    }

    internal void QueueKey(X11.PointerEvent key) => events.Enqueue(new(default, key));

    private bool TryPress(uint hardwareCode, nuint symbol)
    {
        KeyCode mapped = LinuxKeySymbols.Map(symbol);
        return mapped != KeyCode.Unknown && held.TryAdd(hardwareCode, mapped);
    }

    public void Pointer(int x, int y, uint button, bool pressed)
    {
        mouse = mouse with { Position = new(x, y) };
        InputButtonState state = pressed ? InputButtonState.Pressed : InputButtonState.Released;
        mouse = button switch
        {
            1 => mouse with { LeftButton = state },
            2 => mouse with { MiddleButton = state },
            3 => mouse with { RightButton = state },
            4 when pressed => mouse with { ScrollWheelValue = unchecked(mouse.ScrollWheelValue + InputMouseState.WheelDeltaPerStep) },
            5 when pressed => mouse with { ScrollWheelValue = unchecked(mouse.ScrollWheelValue - InputMouseState.WheelDeltaPerStep) },
            6 when pressed => mouse with { HorizontalScrollWheelValue = unchecked(mouse.HorizontalScrollWheelValue - InputMouseState.WheelDeltaPerStep) },
            7 when pressed => mouse with { HorizontalScrollWheelValue = unchecked(mouse.HorizontalScrollWheelValue + InputMouseState.WheelDeltaPerStep) },
            8 => mouse with { XButton1 = state },
            9 => mouse with { XButton2 = state },
            _ => mouse
        };
        events.Enqueue(new(InputEvent.Mouse(mouse)));
    }

    internal void Contact(int type, int source, int detail, float x, float y)
    {
        var key = (source, detail);
        if (type == X11Touch.Begin)
        {
            if (contacts.Count >= 64 || contacts.ContainsKey(key)) return;
            var touch = new InputTouch(++nextTouchId, new(x, y), new(x, y), false, InputTouchState.Pressed);
            contacts.Add(key, touch);
            events.Enqueue(new(InputEvent.Touch(touch)));
        }
        else if (contacts.TryGetValue(key, out var before))
        {
            var state = type == X11Touch.End ? InputTouchState.Released : InputTouchState.Moved;
            var touch = new InputTouch(before.Id, new(x, y), before.Position, true, state);
            if (state == InputTouchState.Released) contacts.Remove(key);
            else contacts[key] = touch;
            events.Enqueue(new(InputEvent.Touch(touch)));
        }
    }

    internal void CancelTouches()
    {
        if (contacts.Count == 0) return;
        contacts.Clear();
        events.Enqueue(new(InputEvent.Touch(new InputTouch(-1, default, default, false, InputTouchState.CanceledAll))));
    }

    public void Reset()
    {
        events.Clear();
        pendingCommit = null;
        held.Clear();
        contacts.Clear();
        keyboard = InputKeyboardState.Empty;
        mouse = new(mouse.Position, 0, 0, mouse.ScrollWheelValue)
        {
            HorizontalScrollWheelValue = mouse.HorizontalScrollWheelValue
        };
        events.Enqueue(new(new InputEvent { Kind = InputEventKind.Reset }));
    }

}
