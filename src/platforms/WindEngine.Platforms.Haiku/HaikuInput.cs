using System.Text;
using WindEngine.Input;

namespace WindEngine.Platforms.Haiku;

internal sealed unsafe class HaikuInput(HaikuNative native, Func<HaikuGamepadDevice, HaikuGamepadMapping> mapGamepad) : IInputSource, ITextInputHandler, IClipboardHandler
{
    private readonly HaikuGamepads gamepads = new(native, mapGamepad);
    public InputGamePadFrame GetGamePads() => gamepads.Poll();
    public GamepadCapabilities GetGamepadCapabilities(InputGamePadState state) => gamepads.GetCapabilities(state);

    private readonly HashSet<KeyCode> keys = [];
    private readonly Queue<InputEvent> events = new();
    private InputMouseState mouse;
    private double verticalRemainder, horizontalRemainder;

    public int? MaximumTouchCount => 0;
    public bool SupportsOrderedInput => true;
    public InputKeyboardState GetKeyboardState() => new(keys);
    public InputMouseState GetMouseState() => mouse;
    public IReadOnlyList<InputTouch> GetTouchState() => [];
    public bool TryDequeueInputEvent(out InputEvent inputEvent) => events.TryDequeue(out inputEvent);
    public bool Enabled { get; private set; }
    public int VirtualKeyboardHeight => 0;
    public event EventHandler<TextInputReceivedEventArgs> TextInput;
    // Ordinary UTF-8 commits arrive with key messages. Native preedit is not advertised.
    public event EventHandler<TextCompositionEventArgs> TextComposition { add { } remove { } }
    public void StartTextInput(TextInputState state) => Enabled = true;
    public void UpdateTextInputState(TextInputState state) { }
    public void StopTextInput() => Enabled = false;

    internal void Receive(HaikuEvent value)
    {
        switch (value.Kind)
        {
            case 1:
            case 2:
                if (value.Key != 0 && (value.Kind == 1 ? keys.Add((KeyCode)value.Key) : keys.Remove((KeyCode)value.Key)))
                    events.Enqueue(InputEvent.Keyboard(new(keys)));
                if (value.Kind == 1 && Enabled && value.Count is > 0 and <= 64)
                {
                    string text = Encoding.UTF8.GetString(new ReadOnlySpan<byte>(value.Utf8, value.Count));
                    if (!text.Any(char.IsControl)) TextInput?.Invoke(this, new(text));
                }
                break;
            case 3:
                mouse = mouse with { Position = new(value.X, value.Y), LeftButton = Button(value.Buttons, 1),
                    RightButton = Button(value.Buttons, 2), MiddleButton = Button(value.Buttons, 4) };
                events.Enqueue(InputEvent.Mouse(mouse));
                break;
            case 4:
                int vertical = Wheel(value.Vertical, ref verticalRemainder);
                int horizontal = Wheel(value.Horizontal, ref horizontalRemainder);
                if (vertical != 0 || horizontal != 0)
                {
                    mouse = mouse with { ScrollWheelValue = unchecked(mouse.ScrollWheelValue + vertical),
                        HorizontalScrollWheelValue = unchecked(mouse.HorizontalScrollWheelValue + horizontal) };
                    events.Enqueue(InputEvent.Mouse(mouse));
                }
                break;
            case 5:
                keys.Clear();
                mouse = mouse with { LeftButton = 0, RightButton = 0, MiddleButton = 0 };
                verticalRemainder = horizontalRemainder = 0;
                events.Clear();
                events.Enqueue(new() { Kind = InputEventKind.Reset });
                break;
        }
    }

    private static int Wheel(float steps, ref double remainder)
    {
        if (!float.IsFinite(steps)) return 0;
        double delta = Math.Clamp(steps * InputMouseState.WheelDeltaPerStep, -1e6, 1e6) + remainder;
        int whole = (int)delta;
        remainder = delta - whole;
        return whole;
    }

    private static InputButtonState Button(int buttons, int mask) =>
        (buttons & mask) != 0 ? InputButtonState.Pressed : InputButtonState.Released;

    public string GetClipboardText()
    {
        for (int attempt = 0; attempt < 3; ++attempt)
        {
            int size = native.ReadClipboard(null, 0);
            if (size <= 0 || size > 16 * 1024 * 1024) return string.Empty;
            var bytes = new byte[size];
            fixed (byte* p = bytes)
            {
                int actual = native.ReadClipboard(p, size);
                if (actual >= 0 && actual <= size) return Encoding.UTF8.GetString(bytes.AsSpan(0, actual));
            }
        }
        return string.Empty;
    }

    public void SetClipboardText(string text)
    {
        byte[] utf8 = Encoding.UTF8.GetBytes(text ?? string.Empty);
        fixed (byte* p = utf8) native.WriteClipboard(p, utf8.Length);
    }
}
