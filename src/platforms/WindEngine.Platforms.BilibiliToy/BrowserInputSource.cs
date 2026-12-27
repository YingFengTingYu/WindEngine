using WindEngine.Input;
using WindEngine;

namespace WindEngine.Platforms.BilibiliToy
{
    public sealed class BrowserInputSource : IInputSource
    {
        internal System.Numerics.Vector3? Gravity { get; set; }
        public System.Numerics.Vector3? GetGravity() => Gravity;
        private readonly Func<int, int, float, float, bool> setMotors;
        private readonly Func<int, int> readCapabilities;
        internal BrowserInputSource(Func<int, int, float, float, bool> setMotors, Func<int, int> readCapabilities)
        {
            this.setMotors = setMotors;
            this.readCapabilities = readCapabilities;
        }

        public GamepadCapabilities GetGamepadCapabilities(InputGamePadState pad)
        {
            int bits = readCapabilities(pad.DeviceId);
            return bits < 0 ? default : new(true, null, (GamepadRumble)(bits >> 20),
                (InputGamePadButtons)(bits & 0xffff), (GamepadAxes)((bits >> 16) & 15));
        }

        public bool SetGamepadVibration(int id, float low, float high, TimeSpan duration) =>
            setMotors(id, (int)Math.Clamp(Math.Ceiling(duration.TotalMilliseconds), 0, 5000), low, high);

        private readonly HashSet<KeyCode> pressedKeys = [];
        private readonly Dictionary<int, InputTouch> activeTouches = [];
        private readonly List<InputTouch> stationaryTouches = [];
        private int nextTouchId = 1;
        private InputMouseState mouse;
        private InputGamePadFrame pads;
        public bool MouseAvailable { get; private set; } = true;

        private readonly Queue<(InputEvent Input, Action? Apply)> pendingEvents = [];
        public bool SupportsOrderedInput => true;
        public void DiscardPendingInput() => pendingEvents.Clear();

        public bool TryDequeueInputEvent(out InputEvent inputEvent)
        {
            while (pendingEvents.TryDequeue(out var entry))
            {
                if (entry.Apply == null)
                {
                    inputEvent = entry.Input;
                    return true;
                }

                entry.Apply();
            }

            inputEvent = default;
            return false;
        }

        private void QueueInput(InputEvent input) => pendingEvents.Enqueue((input, null));

        internal void QueueInputAction(Action apply) => pendingEvents.Enqueue((default, apply));

        private void QueueTouch(InputTouch touch)
        {
            QueueInput(InputEvent.Touch(touch));
        }

        public int? MaximumTouchCount => null;
        public bool SupportsGamepadVibration => true;

        public InputGamePadFrame GetGamePads() => pads;
        public void SetGamepadSlot(int slot, InputGamePadState state) { if ((uint)slot < InputGamePadFrame.Capacity) pads[slot] = state; }

        public InputKeyboardState GetKeyboardState() => pressedKeys.Count == 0 ? InputKeyboardState.Empty : new(pressedKeys);

        public InputMouseState GetMouseState() => mouse;

        public IReadOnlyList<InputTouch> GetTouchState()
        {
            stationaryTouches.Clear();
            foreach (InputTouch touch in activeTouches.Values)
            {
                stationaryTouches.Add(touch with { PreviousPosition = touch.Position, HasPreviousPosition = true, State = InputTouchState.Moved });
            }

            return stationaryTouches;
        }

        // Browser pointer messages already contain all five buttons and both wheel deltas.
        internal void UpdateMouse(InputPoint position, int buttons, int vertical, int horizontal)
        {
            if (!MouseAvailable)
            {
                CancelTouches();
                MouseAvailable = true;
            }

            var next = mouse.Scroll(vertical, horizontal) with
            {
                Position = position,
                LeftButton = Button(1),
                RightButton = Button(2),
                MiddleButton = Button(4),
                XButton1 = Button(8),
                XButton2 = Button(16)
            };
            if (mouse == next) return;
            mouse = next;
            QueueInput(InputEvent.Mouse(mouse));

            InputButtonState Button(int mask) => (buttons & mask) != 0 ? InputButtonState.Pressed : default;
        }

        public void ClearMouseState()
        {
            mouse = mouse.Canceled();
            QueueInput(new InputEvent { Kind = InputEventKind.CancelMouse, MouseState = mouse });
        }

        public void UpdateTouch(int pointerId, int x, int y, InputTouchState state)
        {
            InputPoint position = new(x, y);
            if (state == InputTouchState.Pressed)
            {
                if (activeTouches.ContainsKey(pointerId))
                {
                    return;
                }

                if (MouseAvailable)
                {
                    ClearMouseState();
                    MouseAvailable = false;
                }

                // 不直接使用 pointerId：浏览器 ID 可复用，且核心保留 -1 给虚拟鼠标。
                InputTouch touch = new(nextTouchId++, position, position, false, state);
                activeTouches.Add(pointerId, touch);
                QueueTouch(touch);
                return;
            }

            if (!activeTouches.TryGetValue(pointerId, out InputTouch previous))
            {
                return;
            }

            InputTouch updated = new(previous.Id, position, previous.Position, true, state);
            if (state is InputTouchState.Released or InputTouchState.Invalid)
            {
                activeTouches.Remove(pointerId);
            }
            else if (state == InputTouchState.Moved)
            {
                activeTouches[pointerId] = updated;
            }
            else
            {
                return;
            }

            QueueTouch(updated);
        }

        public void ResetInput()
        {
            pads = default;
            ClearPointerState();
            ClearKeys();
            pendingEvents.Clear();
            QueueInput(new InputEvent { Kind = InputEventKind.Reset, MouseState = GetMouseState() });
        }

        public void ClearPointerState()
        {
            ClearMouseState();
            CancelTouches();
        }

        private void CancelTouches()
        {
            bool hadTouches = activeTouches.Count > 0;
            activeTouches.Clear();
            if (hadTouches)
            {
                // 核心 TouchesCanceled 是整组取消，浏览器端也同时丢弃全部触点。
                QueueTouch(new InputTouch(0, default, default, false, InputTouchState.CanceledAll));
            }
        }

        public void SetKey(KeyCode key, bool pressed)
        {
            if (key != KeyCode.Unknown && (pressed ? pressedKeys.Add(key) : pressedKeys.Remove(key)))
                QueueInput(InputEvent.Keyboard(GetKeyboardState()));
        }

        public void PulseTextInputShortcut(KeyCode key) => PulseTextInputShortcut(key, QueueInput);

        internal void PulseTextInputShortcut(KeyCode key, Action<InputEvent> dispatch)
        {
            if ((uint)key is not ('A' or 'C' or 'V' or 'X' or 'Y' or 'Z'))
            {
                return;
            }

            HashSet<KeyCode> shortcut = new(pressedKeys)
            {
                KeyCode.Control,
                key
            };
            dispatch(InputEvent.Keyboard(new InputKeyboardState(shortcut)));
            dispatch(InputEvent.Keyboard(new InputKeyboardState(pressedKeys)));
        }

        public void ClearKeys()
        {
            pressedKeys.Clear();
            QueueInput(InputEvent.Keyboard(InputKeyboardState.Empty));
        }
    }
}
