using WindEngine;

namespace WindEngine.Platforms.Web
{
    public sealed class BrowserInputSource : IInputSource
    {
        internal System.Numerics.Vector3? Gravity { get; set; }
        public System.Numerics.Vector3? GetGravity() => Gravity;
        private readonly Action<int, int> setVibration;
        internal Func<int, int, float, float, bool> SetMotors { get; init; }
        internal Func<int, int> ReadCapabilities { get; init; }
        public GamepadCapabilities GetGamepadCapabilities(InputGamePadState pad)
        {
            int bits = ReadCapabilities?.Invoke(pad.DeviceId) ?? -1;
            return bits < 0 ? default : new(true, null, (GamepadRumble)(bits >> 20),
                (InputGamePadButtons)(bits & 0xffff), (GamepadAxes)((bits >> 16) & 15));
        }

        public bool SetGamepadVibration(int id, float low, float high, TimeSpan duration)
        {
            if (SetMotors != null) return SetMotors(id, (int)Math.Clamp(Math.Ceiling(duration.TotalMilliseconds), 0, 5000), low, high);
            SetGamepadVibration(id, duration);
            return true;
        }

        public BrowserInputSource(Action<int, int> setVibration) => this.setVibration = setVibration;
        private readonly HashSet<KeyCode> pressedKeys = [];
        private readonly HashSet<KeyCode> syntheticPressedKeys = [];
        private readonly Dictionary<int, InputTouch> activeTouches = [];
        private readonly List<InputTouch> pendingTouches = [];
        private readonly List<InputTouch> stationaryTouches = [];
        private int nextTouchId = 1;
        private readonly Queue<InputMouseState> pendingMouseStates = [];
        private int mouseX;
        private int mouseY;
        private bool leftButtonPressed;
        private bool rightButtonPressed;
        private bool middleButtonPressed;
        private bool xButton1Pressed;
        private bool xButton2Pressed;
        private int horizontalWheelValue;
        private int wheelValue;
        private InputGamePadFrame pads;
        public bool MouseAvailable { get; private set; } = true;

        private readonly Queue<(InputEvent Input, Action? Apply)> pendingEvents = [];
        private bool orderedInputActive;
        public bool SupportsOrderedInput => true;

        public bool TryDequeueInputEvent(out InputEvent inputEvent)
        {
            pendingMouseStates.Clear();
            orderedInputActive = true;
            pendingTouches.Clear();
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
            if (!orderedInputActive)
            {
                pendingTouches.Add(touch);
            }

            QueueInput(InputEvent.Touch(touch));
        }

        public int? MaximumTouchCount => null;
        public bool SupportsGamepadVibration => true;

        public void SetGamepadVibration(int deviceId, TimeSpan duration)
        {
            setVibration(deviceId, (int)Math.Clamp(Math.Ceiling(duration.TotalMilliseconds), 0, 5000));
        }

        public InputGamePadState GetGamePadState()
        {
            return pads[0];
        }

        public InputGamePadPair GetGamePadPair() => pads.Pair;
        public InputGamePadFrame GetGamePads() => pads;
        public void SetGamepadSlot(int slot, InputGamePadState state) { if ((uint)slot < InputGamePadFrame.Capacity) pads[slot] = state; }
        public void SetSecondGamepadState(InputGamePadState state) => pads[1] = state;
        public void SetGamepadState(InputGamePadState state)
        {
            pads[0] = state;
        }

        public InputKeyboardState GetKeyboardState()
        {
            if (syntheticPressedKeys.Count == 0)
            {
                return new InputKeyboardState(pressedKeys);
            }

            HashSet<KeyCode> snapshot = new(pressedKeys);
            snapshot.UnionWith(syntheticPressedKeys);
            syntheticPressedKeys.Clear();
            return new InputKeyboardState(snapshot);
        }

        public InputMouseState GetMouseState()
        {
            return new InputMouseState(new InputPoint(mouseX, mouseY), leftButtonPressed ? InputButtonState.Pressed : InputButtonState.Released, rightButtonPressed ? InputButtonState.Pressed : InputButtonState.Released, wheelValue)
            {
                XButton1 = xButton1Pressed ? InputButtonState.Pressed : InputButtonState.Released,
                XButton2 = xButton2Pressed ? InputButtonState.Pressed : InputButtonState.Released,
                MiddleButton = middleButtonPressed ? InputButtonState.Pressed : InputButtonState.Released,
                HorizontalScrollWheelValue = horizontalWheelValue
            };
        }

        public bool TryDequeueMouseState(out InputMouseState state) => pendingMouseStates.TryDequeue(out state);
        public IReadOnlyList<InputTouch> GetTouchState()
        {
            if (!orderedInputActive && pendingTouches.Count > 0)
            {
                InputTouch[] snapshot = pendingTouches.ToArray();
                pendingTouches.Clear();
                return snapshot;
            }

            stationaryTouches.Clear();
            foreach (InputTouch touch in activeTouches.Values)
            {
                stationaryTouches.Add(touch with { PreviousPosition = touch.Position, HasPreviousPosition = true, State = InputTouchState.Moved });
            }

            return stationaryTouches;
        }

        public void SetTouchDisplaySize(int width, int height)
        {
        }

        public void SetMousePosition(int x, int y)
        {
            if (!MouseAvailable)
            {
                CancelTouches();
                pendingMouseStates.Clear();
                MouseAvailable = true;
            }

            mouseX = x;
            mouseY = y;
            QueueInput(InputEvent.Mouse(GetMouseState()));
        }

        public void SetMouseButton(bool leftPressed, bool rightPressed) => SetMouseButton(leftPressed, rightPressed, false);

        internal void SetMouseButton(bool leftPressed, bool rightPressed, bool middlePressed, bool x1 = false, bool x2 = false)
        {
            bool changed = leftPressed != leftButtonPressed || rightPressed != rightButtonPressed || middlePressed != middleButtonPressed || xButton1Pressed != x1 || xButton2Pressed != x2;
            xButton1Pressed = x1;
            xButton2Pressed = x2;
            middleButtonPressed = middlePressed;
            leftButtonPressed = leftPressed;
            rightButtonPressed = rightPressed;
            if (changed)
            {
                pendingMouseStates.Enqueue(GetMouseState());
                QueueInput(InputEvent.Mouse(GetMouseState()));
            }
        }

        public void AddMouseWheelDelta(int delta) => AddMouseWheelDelta(delta, 0);

        internal void AddMouseWheelDelta(int delta, int horizontalDelta)
        {
            wheelValue += delta;
            horizontalWheelValue += horizontalDelta;
            if (delta != 0 || horizontalDelta != 0)
            {
                pendingMouseStates.Enqueue(GetMouseState());
            QueueInput(InputEvent.Mouse(GetMouseState()));
            }
        }

        public void ClearMouseState()
        {
            QueueInput(new InputEvent { Kind = InputEventKind.CancelMouse });
            pendingMouseStates.Clear();
            // 先移出窗口再释放，取消不能变成原位置的有效点击。
            mouseX = -1;
            mouseY = -1;
            if (GetMouseState().AnyButtonPressed)
            {
                pendingMouseStates.Enqueue(GetMouseState());
            }

            leftButtonPressed = false;
            middleButtonPressed = xButton1Pressed = xButton2Pressed = false;
            rightButtonPressed = false;
            pendingMouseStates.Enqueue(GetMouseState());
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
            bool hadTouches = activeTouches.Count > 0 || pendingTouches.Count > 0;
            pendingTouches.Clear();
            activeTouches.Clear();
            if (hadTouches)
            {
                // 核心 TouchesCanceled 是整组取消，浏览器端也同时丢弃全部触点。
                QueueTouch(new InputTouch(0, default, default, false, InputTouchState.CanceledAll));
            }
        }

        public void SetKey(KeyCode key, bool pressed)
        {
            if (pressed)
            {
                pressedKeys.Add(key);
            }
            else
            {
                pressedKeys.Remove(key);
            }

            QueueInput(InputEvent.Keyboard(new InputKeyboardState(pressedKeys)));
        }

        public void PulseTextInputShortcut(KeyCode key) => PulseTextInputShortcut(key, QueueInput);

        internal void PulseTextInputShortcut(KeyCode key, Action<InputEvent> dispatch)
        {
            if ((uint)key is not ('A' or 'C' or 'V' or 'X' or 'Y' or 'Z'))
            {
                return;
            }

            syntheticPressedKeys.Add(KeyCode.Control);
            syntheticPressedKeys.Add(key);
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
            syntheticPressedKeys.Clear();
            QueueInput(InputEvent.Keyboard(InputKeyboardState.Empty));
        }
    }
}
