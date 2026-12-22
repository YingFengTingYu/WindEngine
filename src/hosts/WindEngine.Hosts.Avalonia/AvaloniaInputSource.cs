using Avalonia.Input;
using WindEngine.Input;

namespace WindEngine.Hosts.Avalonia;

internal sealed class AvaloniaInputSource : IInputSource
{
    private readonly Queue<(InputEvent Event, Action? Text)> pending = new();
    private readonly HashSet<Key> keys = [];
    private readonly Dictionary<int, InputTouch> touches = [];
    private InputMouseState mouse = new(new(-1, -1), default, default, 0);
    private InputKeyboardState keyboard = InputKeyboardState.Empty;
    private double wheelX, wheelY;

    public int? MaximumTouchCount => null;
    public bool SupportsOrderedInput => true;
    public InputKeyboardState GetKeyboardState() => keyboard;
    public InputMouseState GetMouseState() => mouse;
    public IReadOnlyList<InputTouch> GetTouchState() => touches.Values.ToArray();
    public void DiscardPendingInput() => pending.Clear();

    public bool TryDequeueInputEvent(out InputEvent inputEvent)
    {
        while (pending.TryDequeue(out var item))
        {
            if (item.Text == null)
            {
                inputEvent = item.Event;
                return true;
            }
            item.Text();
        }
        inputEvent = default;
        return false;
    }

    // Keep text and preedit callbacks ordered relative to the click that focuses a text field.
    public void EnqueueText(Action callback) => pending.Enqueue((default, callback));

    public void Reset()
    {
        pending.Clear();
        keys.Clear();
        keyboard = InputKeyboardState.Empty;
        touches.Clear();
        mouse = mouse.Canceled();
        pending.Enqueue((new InputEvent { Kind = InputEventKind.Reset, MouseState = mouse }, null));
    }

    public void CancelMouse()
    {
        mouse = mouse.Canceled();
        pending.Enqueue((new InputEvent { Kind = InputEventKind.CancelMouse }, null));
    }

    public void Mouse(InputPoint position, PointerPointProperties buttons, double dx = 0, double dy = 0)
    {
        static InputButtonState Button(bool down) => down ? InputButtonState.Pressed : InputButtonState.Released;
        static int Delta(ref double remainder, double amount)
        {
            remainder += amount * InputMouseState.WheelDeltaPerStep;
            int delta = (int)Math.Round(remainder);
            remainder -= delta;
            return delta;
        }
        var scrolled = mouse.Scroll(Delta(ref wheelY, dy), Delta(ref wheelX, dx));
        var next = new InputMouseState(position, Button(buttons.IsLeftButtonPressed),
            Button(buttons.IsRightButtonPressed), scrolled.ScrollWheelValue)
        {
            MiddleButton = Button(buttons.IsMiddleButtonPressed),
            XButton1 = Button(buttons.IsXButton1Pressed),
            XButton2 = Button(buttons.IsXButton2Pressed),
            HorizontalScrollWheelValue = scrolled.HorizontalScrollWheelValue
        };
        if (next == mouse) return;
        mouse = next;
        pending.Enqueue((InputEvent.Mouse(mouse), null));
    }

    public void Touch(int id, InputPoint position, InputTouchState state)
    {
        bool tracked = touches.TryGetValue(id, out var previous);
        if (!tracked && state != InputTouchState.Pressed) return;
        if (state == InputTouchState.Invalid) position = previous.Position;
        var touch = new InputTouch(id, position, tracked ? previous.Position : position, tracked, state);
        if (state is InputTouchState.Invalid or InputTouchState.Released) touches.Remove(id);
        else touches[id] = touch;
        pending.Enqueue((InputEvent.Touch(touch), null));
    }

    public bool SetKey(Key key, bool pressed)
    {
        if (Map(key) == KeyCode.Unknown) return false;
        if (!(pressed ? keys.Add(key) : keys.Remove(key))) return true;
        // Both Ctrl keys map to Control, so retain the logical key until both are released.
        var snapshot = new List<KeyCode>(keys.Count + 1);
        foreach (var held in keys)
        {
            var code = Map(held);
            snapshot.Add(code);
            if (code is KeyCode.LShift or KeyCode.RShift) snapshot.Add(KeyCode.Shift);
        }
        keyboard = new InputKeyboardState(snapshot);
        pending.Enqueue((InputEvent.Keyboard(keyboard), null));
        return true;
    }

    private static KeyCode Map(Key key) => key switch
    {
        >= Key.A and <= Key.Z => (KeyCode)('A' + (key - Key.A)),
        >= Key.D0 and <= Key.D9 => (KeyCode)('0' + (key - Key.D0)),
        >= Key.NumPad0 and <= Key.NumPad9 => KeyCode.Numpad0 + (key - Key.NumPad0),
        >= Key.F1 and <= Key.F24 => KeyCode.F1 + (key - Key.F1),
        Key.LeftShift => KeyCode.LShift,
        Key.RightShift => KeyCode.RShift,
        Key.LeftCtrl or Key.RightCtrl => KeyCode.Control,
        Key.LeftAlt or Key.RightAlt => KeyCode.Menu,
        Key.LWin => KeyCode.Lwin,
        Key.RWin => KeyCode.Rwin,
        Key.OemSemicolon => (KeyCode)';',
        Key.OemPlus => (KeyCode)'=',
        Key.OemComma => (KeyCode)',',
        Key.OemMinus => (KeyCode)'-',
        Key.OemPeriod => (KeyCode)'.',
        Key.OemQuestion => (KeyCode)'/',
        Key.OemTilde => (KeyCode)'`',
        Key.OemOpenBrackets => (KeyCode)'[',
        Key.OemPipe or Key.OemBackslash => (KeyCode)'\\',
        Key.OemCloseBrackets => (KeyCode)']',
        Key.OemQuotes => (KeyCode)'\'',
        Key.PageUp => KeyCode.Prior,
        Key.PageDown => KeyCode.Next,
        Key.CapsLock => KeyCode.Capital,
        Key.Enter => KeyCode.Return,
        Key.Back or Key.Tab or Key.Clear or Key.Pause or Key.Escape or Key.Space or Key.End or
        Key.Home or Key.Left or Key.Up or Key.Right or Key.Down or Key.Insert or Key.Delete or
        Key.Multiply or Key.Add or Key.Subtract or Key.Decimal or Key.Divide or Key.NumLock or
        Key.Scroll or Key.Apps => KeyCodes.GetKeyCodeFromName(key.ToString()),
        _ => KeyCode.Unknown
    };
}
