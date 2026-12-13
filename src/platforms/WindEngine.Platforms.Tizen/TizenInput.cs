using WindEngine.Input;
using Tizen.NUI;

namespace WindEngine.Platforms.Tizen;

/// <summary>Copies NUI event data on the UI thread. The engine only receives managed snapshots.</summary>
internal sealed class TizenInput : IInputSource
{
    private readonly object sync = new();
    private readonly HashSet<KeyCode> held = [];
    private readonly Queue<InputEvent> events = new();
    private readonly Dictionary<int, InputTouch> touches = new();
    private readonly Dictionary<string, (int Id, InputGamePadButtons Buttons)> pads = new();
    private InputMouseState mouse;
    private volatile bool hasPointer;
    public bool HasPointer => hasPointer;
    private int windowWidth = 1, windowHeight = 1, drawWidth = 1, drawHeight = 1;
    private int nextDevice;

    public TizenGamepads Gamepads { get; set; }
    public GamepadCapabilities GetGamepadCapabilities(InputGamePadState state) =>
        Gamepads?.Capabilities(state) ?? new(state.IsConnected, null, GamepadRumble.None);
    public bool SetGamepadVibration(int deviceId, float low, float high, TimeSpan duration) =>
        Gamepads?.Vibrate(deviceId, low, high, duration) ?? false;

    public int? MaximumTouchCount => null;
    public bool SupportsOrderedInput => true;
    public bool TryDequeueInputEvent(out InputEvent inputEvent)
    {
        lock (sync) return events.TryDequeue(out inputEvent);
    }
    public InputKeyboardState GetKeyboardState()
    {
        lock (sync) return new(held);
    }
    public InputMouseState GetMouseState()
    {
        lock (sync) return mouse;
    }
    public IReadOnlyList<InputTouch> GetTouchState()
    {
        lock (sync) return touches.Values.ToArray();
    }

    public InputGamePadFrame GetGamePads()
    {
        if (Gamepads?.UsesPolling == true) return Gamepads.GetFrame();
        lock (sync)
        {
            InputGamePadFrame result = default;
            int i = 0;
            foreach (var pad in pads.Values)
            {
                if (i == InputGamePadFrame.Capacity) break;
                result[i++] = new(pad.Id, pad.Buttons, default);
            }
            return result;
        }
    }

    public void SetTouchDisplaySize(int width, int height)
    {
        lock (sync) (drawWidth, drawHeight) = (Math.Max(1, width), Math.Max(1, height));
    }
    public void SetWindowSize(int width, int height)
    {
        lock (sync) (windowWidth, windowHeight) = (Math.Max(1, width), Math.Max(1, height));
    }
    private InputPoint Scale(float x, float y) => new(x * drawWidth / windowWidth, y * drawHeight / windowHeight);

    public void Key(Key key)
    {
        if (key.State is not (global::Tizen.NUI.Key.StateType.Down or global::Tizen.NUI.Key.StateType.Up)) return;
        bool down = key.State == global::Tizen.NUI.Key.StateType.Down;
        string name = key.KeyPressedName;
        lock (sync)
        {
            if (key.DeviceClass == DeviceClassType.Gamepad)
            {
                if (Gamepads?.UsesPolling == true) return;
                // NUI exposes digital key edges here, not a physical device ID or an analog axis.
                InputGamePadButtons button = ToGamepadButton(name);
                if (button == InputGamePadButtons.None) return;
                string device = key.DeviceName ?? string.Empty;
                if (!pads.TryGetValue(device, out var pad))
                {
                    if (!down || pads.Count >= InputGamePadFrame.Capacity) return;
                    pad = (++nextDevice, 0);
                }
                pads[device] = (pad.Id, down ? pad.Buttons | button : pad.Buttons & ~button);
                return;
            }

            KeyCode mapped = ToKey(name);
            if (mapped != KeyCode.Unknown && (down ? held.Add(mapped) : held.Remove(mapped)))
                Enqueue(InputEvent.Keyboard(new(held)));
        }
    }

    internal static KeyCode ToKey(string name)
    {
        if (string.IsNullOrEmpty(name)) return KeyCode.Unknown;
        if (name.Length == 1)
        {
            char c = char.ToUpperInvariant(name[0]);
            if (char.IsAsciiLetterOrDigit(c)) return (KeyCode)c;
        }
        if (name.Length <= 3 && name[0] == 'F' && int.TryParse(name.AsSpan(1), out int f) && f is >= 1 and <= 24)
            return (KeyCode)((int)KeyCode.F1 + f - 1);
        return name switch
        {
            "Left" => KeyCode.Left, "Right" => KeyCode.Right, "Up" => KeyCode.Up, "Down" => KeyCode.Down,
            "Return" or "Enter" or "KP_Enter" or "XF86Select" => KeyCode.Return,
            "XF86Back" or "Escape" or "Back" => KeyCode.Escape,
            "BackSpace" => KeyCode.Back, "Tab" or "ISO_Left_Tab" => KeyCode.Tab,
            "Shift_L" or "Shift_R" => KeyCode.Shift, "Control_L" or "Control_R" => KeyCode.Control,
            "Alt_L" or "Alt_R" => KeyCode.Menu, "space" => KeyCode.Space, "Delete" => KeyCode.Delete,
            "Insert" => KeyCode.Insert, "Home" => KeyCode.Home, "End" => KeyCode.End,
            "Prior" => KeyCode.Prior, "Next" => KeyCode.Next,
            _ => KeyCode.Unknown
        };
    }

    private static InputGamePadButtons ToGamepadButton(string name) => name switch
    {
        "Up" => InputGamePadButtons.DPadUp, "Down" => InputGamePadButtons.DPadDown,
        "Left" => InputGamePadButtons.DPadLeft, "Right" => InputGamePadButtons.DPadRight,
        "Gamepad_A" or "Button_A" or "Return" => InputGamePadButtons.A,
        "Gamepad_B" or "Button_B" or "XF86Back" => InputGamePadButtons.B,
        "Gamepad_X" or "Button_X" => InputGamePadButtons.X,
        "Gamepad_Y" or "Button_Y" => InputGamePadButtons.Y,
        "Gamepad_Start" => InputGamePadButtons.Start, "Gamepad_Select" => InputGamePadButtons.Back,
        "Gamepad_L1" => InputGamePadButtons.LeftShoulder, "Gamepad_R1" => InputGamePadButtons.RightShoulder,
        _ => 0
    };

    public void Touch(global::Tizen.NUI.Touch touch)
    {
        lock (sync)
        for (uint i = 0; i < touch.GetPointCount(); i++)
        {
            using global::Tizen.NUI.Vector2 point = touch.GetScreenPosition(i);
            InputPoint pos = Scale(point.X, point.Y);
            PointStateType state = touch.GetState(i);
            if (touch.GetDeviceClass(i) is DeviceClassType.Mouse or DeviceClassType.Pointer)
            {
                hasPointer = true;
                mouse = mouse with { Position = pos };
                if (state is PointStateType.Down or PointStateType.Up)
                {
                    InputButtonState button = state == PointStateType.Down ? InputButtonState.Pressed : InputButtonState.Released;
                    mouse = touch.GetMouseButton(i) switch
                    {
                        global::Tizen.NUI.MouseButton.Secondary => mouse with { RightButton = button },
                        global::Tizen.NUI.MouseButton.Tertiary => mouse with { MiddleButton = button },
                        _ => mouse with { LeftButton = button }
                    };
                }
                if (state == PointStateType.Interrupted) CancelMouse();
                else Enqueue(InputEvent.Mouse(mouse));
                continue;
            }

            if (state == PointStateType.Interrupted)
            {
                touches.Clear();
                Enqueue(InputEvent.Touch(new(0, default, default, false, InputTouchState.CanceledAll)));
                continue;
            }
            if (state is not (PointStateType.Down or PointStateType.Up or PointStateType.Motion)) continue;
            int id = touch.GetDeviceId(i);
            bool had = touches.TryGetValue(id, out InputTouch prior);
            if (!had && state != PointStateType.Down) continue;
            var next = new InputTouch(id, pos, prior.Position, had, state switch
            {
                PointStateType.Down => InputTouchState.Pressed,
                PointStateType.Up => InputTouchState.Released,
                _ => InputTouchState.Moved
            });
            if (state == PointStateType.Up) touches.Remove(id);
            else touches[id] = next;
            Enqueue(InputEvent.Touch(next));
        }
    }

    public void Hover(Hover hover)
    {
        if (hover.GetPointCount() == 0 ||
            hover.GetDeviceClass(0) is not (DeviceClassType.Mouse or DeviceClassType.Pointer)) return;
        lock (sync)
        {
            if (hover.GetState(0) is PointStateType.Leave or PointStateType.Interrupted) CancelMouse();
            else
            {
                hasPointer = true;
                using global::Tizen.NUI.Vector2 point = hover.GetScreenPosition(0);
                mouse = mouse with { Position = Scale(point.X, point.Y) };
                Enqueue(InputEvent.Mouse(mouse));
            }
        }
    }

    public void Wheel(Wheel wheel)
    {
        if (wheel.Type != global::Tizen.NUI.Wheel.WheelType.MouseWheel) return;
        lock (sync)
        {
            using global::Tizen.NUI.Vector2 point = wheel.Point;
            int value = unchecked(wheel.Z * InputMouseState.WheelDeltaPerStep);
            mouse = wheel.Direction == 0
                ? mouse with { Position = Scale(point.X, point.Y), ScrollWheelValue = unchecked(mouse.ScrollWheelValue + value) }
                : mouse with { Position = Scale(point.X, point.Y), HorizontalScrollWheelValue = unchecked(mouse.HorizontalScrollWheelValue + value) };
            Enqueue(InputEvent.Mouse(mouse));
        }
    }

    public void Reset()
    {
        lock (sync)
        {
            events.Clear();
            held.Clear();
            touches.Clear();
            pads.Clear();
            hasPointer = false;
            ClearMouseButtons();
            Enqueue(new InputEvent { Kind = InputEventKind.Reset });
        }
    }

    private void ClearMouseButtons() => mouse = mouse with { LeftButton = 0, RightButton = 0, MiddleButton = 0 };
    private void CancelMouse() { hasPointer = false; ClearMouseButtons(); Enqueue(new InputEvent { Kind = InputEventKind.CancelMouse }); }
    private void Enqueue(InputEvent entry)
    {
        if (events.Count >= 2048)
        {
            Reset();
            return;
        }
        events.Enqueue(entry);
    }
}
