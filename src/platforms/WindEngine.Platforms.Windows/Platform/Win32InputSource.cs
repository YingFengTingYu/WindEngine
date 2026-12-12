namespace WindEngine.Platforms.Windows
{
    using WindEngine;
    using System;
    using System.Collections.Generic;

    internal sealed class Win32InputSource : IInputSource, IDisposable
    {
        private const int TouchCoordinateScale = 100;
        private readonly HashSet<KeyCode> pressedKeys = [];
        private readonly HashSet<KeyCode> pendingKeyPresses = [];
        private readonly Win32Gamepad gamepad;
        private Win32GravityInput gravity;
        private bool focused = true;
        internal Win32InputSource(string settingsPath) => this.gamepad = new Win32Gamepad(settingsPath);
        private readonly Dictionary<uint, TrackedTouch> activeTouches = [];
        private readonly List<InputTouch> stationaryTouches = [];
        private readonly Queue<InputEvent> pendingEvents = new();
        private readonly HashSet<uint> ignoredTouches = [];
        private int mouseX;
        private int mouseY;
        private int touchDisplayWidth = 800;
        private int touchDisplayHeight = 600;
        private bool leftButtonPressed;
        private bool rightButtonPressed;
        private bool middleButtonPressed;
        private bool xButton1Pressed;
        private bool xButton2Pressed;
        private bool leftShiftPressed;
        private bool rightShiftPressed;
        private bool leftControlPressed;
        private bool rightControlPressed;
        private bool leftMenuPressed;
        private bool rightMenuPressed;
        private int horizontalWheelValue;
        private int wheelValue;
        public int? MaximumTouchCount
        {
            get
            {
                int maximumTouchCount = Win32Native.GetSystemMetrics(Win32Native.SM_MAXIMUMTOUCHES);
                return maximumTouchCount > 0 ? maximumTouchCount : null;
            }
        }

        public InputGamePadState GetGamePadState()
        {
            return this.gamepad.GetState();
        }

        public InputGamePadPair GetGamePadPair() => this.gamepad.GetPair();
        public InputGamePadFrame GetGamePads() => this.gamepad.GetGamePads();
        public void InitializeGamepad(nint window) => this.gamepad.Initialize(window);
        public void OnGamepadDeviceChange(nint reason, nint data) => this.gamepad.OnDeviceChange(reason, data);
        public void SetReady(bool ready) => this.gamepad.SetReady(ready);
        internal void EnableGravity(nint window) => gravity = new(window);
        public System.Numerics.Vector3? GetGravity() => focused ? gravity?.Read() : null;
        public void OnWindowFocusGained()
        {
            focused = true;
            this.gamepad.SetActive(true);
        }
        public void Dispose()
        {
            gravity?.Stop();
            this.gamepad.Dispose();
        }
        public bool SupportsGamepadVibration => this.gamepad.SupportsVibration;

        public GamepadCapabilities GetGamepadCapabilities(InputGamePadState state) => gamepad.GetCapabilities(state);
        public bool SetGamepadVibration(int id, float low, float high, TimeSpan duration) => gamepad.SetVibration(id, low, high, duration);

        public void SetGamepadVibration(int deviceId, TimeSpan duration)
        {
            this.gamepad.SetVibration(deviceId, duration);
        }

        public InputKeyboardState GetKeyboardState()
        {
            // 消息泵可能在两帧之间同时收到按下和抬起；至少提交一次按下快照。
            this.pendingKeyPresses.UnionWith(this.pressedKeys);
            InputKeyboardState state = new(this.pendingKeyPresses);
            this.pendingKeyPresses.Clear();
            return state;
        }

        public InputMouseState GetMouseState()
        {
            return new InputMouseState(new InputPoint(this.mouseX, this.mouseY), this.leftButtonPressed ? InputButtonState.Pressed : InputButtonState.Released, this.rightButtonPressed ? InputButtonState.Pressed : InputButtonState.Released, this.wheelValue)
            {
                XButton1 = xButton1Pressed ? InputButtonState.Pressed : InputButtonState.Released,
                XButton2 = xButton2Pressed ? InputButtonState.Pressed : InputButtonState.Released,
                MiddleButton = middleButtonPressed ? InputButtonState.Pressed : InputButtonState.Released,
                HorizontalScrollWheelValue = horizontalWheelValue
            };
        }

        public bool SupportsOrderedInput => true;

        internal bool HasActiveTouches => this.activeTouches.Count != 0;

        public bool TryDequeueInputEvent(out InputEvent inputEvent) => this.pendingEvents.TryDequeue(out inputEvent);
        public IReadOnlyList<InputTouch> GetTouchState()
        {
            if (this.activeTouches.Count == 0)
            {
                return Array.Empty<InputTouch>();
            }

            this.stationaryTouches.Clear();
            foreach (TrackedTouch touch in this.activeTouches.Values)
            {
                this.stationaryTouches.Add(new InputTouch(touch.InputTouchId, touch.Position, touch.Position, true, InputTouchState.Moved));
            }

            return this.stationaryTouches;
        }

        public void SetTouchDisplaySize(int width, int height)
        {
            this.touchDisplayWidth = Math.Max(1, width);
            this.touchDisplayHeight = Math.Max(1, height);
        }

        public void OnWindowLeave()
        {
            bool wasPressed = GetMouseState().AnyButtonPressed;
            this.leftButtonPressed = false;
            this.middleButtonPressed = xButton1Pressed = xButton2Pressed = false;
            this.rightButtonPressed = false;
            if (wasPressed)
            {
                this.pendingEvents.Enqueue(new InputEvent { Kind = InputEventKind.CancelMouse });
            }
        }

        public void OnWindowFocusLost()
        {
            focused = false;
            gravity?.Stop();
            this.gamepad.SetActive(false);
            this.leftButtonPressed = false;
            this.middleButtonPressed = xButton1Pressed = xButton2Pressed = false;
            this.rightButtonPressed = false;
            this.activeTouches.Clear();
            this.ignoredTouches.Clear();
            this.pendingEvents.Clear();
            this.pendingEvents.Enqueue(new InputEvent { Kind = InputEventKind.Reset, MouseState = GetMouseState() });
            this.leftShiftPressed = false;
            this.rightShiftPressed = false;
            this.leftControlPressed = false;
            this.rightControlPressed = false;
            this.leftMenuPressed = false;
            this.rightMenuPressed = false;
            this.pressedKeys.Clear();
            this.pendingKeyPresses.Clear();
        }

        public void OnKeyDown(int virtualKey, IntPtr lParam)
        {
            // 系统长按重复不切换暂停；真实的抬起后再次按下仍完整入队。
            if (((long)lParam & (1L << 30)) == 0)
            {
                UpdateKeyState(virtualKey, lParam, true);
            }
        }

        public void OnKeyUp(int virtualKey, IntPtr lParam)
        {
            UpdateKeyState(virtualKey, lParam, false);
        }

        public void OnMouseMove(IntPtr lParam)
        {
            SetMousePosition(GetSignedLowWord(lParam), GetSignedHighWord(lParam));
        }

        public void SetMousePosition(int x, int y)
        {
            CancelTouches();
            this.mouseX = x;
            this.mouseY = y;
            this.pendingEvents.Enqueue(InputEvent.Mouse(GetMouseState()));
        }

        public void OnMouseButton(IntPtr lParam, UI.Input.UiPointerButton button, bool pressed)
        {
            OnMouseMove(lParam);
            InputMouseState previous = GetMouseState();
            switch (button)
            {
                case UI.Input.UiPointerButton.Primary: this.leftButtonPressed = pressed; break;
                case UI.Input.UiPointerButton.Secondary: this.rightButtonPressed = pressed; break;
                case UI.Input.UiPointerButton.XButton1: xButton1Pressed = pressed; break;
                case UI.Input.UiPointerButton.XButton2: xButton2Pressed = pressed; break;
                case UI.Input.UiPointerButton.Middle: this.middleButtonPressed = pressed; break;
            }

            if (previous != GetMouseState())
            {
                this.pendingEvents.Enqueue(InputEvent.Mouse(GetMouseState()));
            }
        }

        public void OnMouseWheel(IntPtr wParam, bool horizontal)
        {
            CancelTouches();
            short delta = unchecked((short)(((long)wParam >> 16) & 0xFFFF));
            if (horizontal) this.horizontalWheelValue += delta;
            else this.wheelValue += delta;
            this.pendingEvents.Enqueue(InputEvent.Mouse(GetMouseState()));
        }

        public void OnTouchInput(IntPtr windowHandle, Win32Native.TOUCHINPUT[] touchInputs)
        {
            foreach (Win32Native.TOUCHINPUT touchInput in touchInputs)
            {
                InputTouchState? state = touchInput.dwFlags switch
                {
                    var flags when (flags & Win32Native.TOUCHEVENTF_DOWN) != 0 => InputTouchState.Pressed,
                    var flags when (flags & Win32Native.TOUCHEVENTF_UP) != 0 => InputTouchState.Released,
                    var flags when (flags & Win32Native.TOUCHEVENTF_MOVE) != 0 => InputTouchState.Moved,
                    _ => null
                };
                if (state is { } touchState)
                {
                    var point = new Win32Native.POINT
                    {
                        x = touchInput.x / TouchCoordinateScale,
                        y = touchInput.y / TouchCoordinateScale
                    };
                    OnTouchContact(windowHandle, touchInput.dwID, point, touchState);
                }
            }
        }

        internal bool IsTrackingTouch(uint touchId) => this.activeTouches.ContainsKey(touchId) || this.ignoredTouches.Contains(touchId);

        internal void OnTouchCaptureLost(uint touchId)
        {
            this.ignoredTouches.Remove(touchId);
            if (this.activeTouches.TryGetValue(touchId, out TrackedTouch touch))
            {
                EndTouch(touchId, touch.Position, InputTouchState.Invalid);
            }
        }

        internal void OnTouchContact(IntPtr windowHandle, uint touchId, Win32Native.POINT point, InputTouchState state)
        {
            if (state == InputTouchState.Pressed)
            {
                this.ignoredTouches.Remove(touchId);
            }
            else if (this.ignoredTouches.Contains(touchId))
            {
                if (state is InputTouchState.Released or InputTouchState.Invalid) this.ignoredTouches.Remove(touchId);
                return;
            }

            OnWindowLeave();
            if (windowHandle != IntPtr.Zero)
            {
                Win32Native.ScreenToClient(windowHandle, ref point);
            }

            var position = new InputPoint(Clamp(point.x, this.touchDisplayWidth), Clamp(point.y, this.touchDisplayHeight));
            switch (state)
            {
                case InputTouchState.Pressed:
                    BeginTouch(touchId, position);
                    break;
                case InputTouchState.Moved:
                    MoveTouch(touchId, position);
                    break;
                case InputTouchState.Released:
                case InputTouchState.Invalid:
                    EndTouch(touchId, position, state);
                    break;
            }
        }

        public static int GetSignedLowWord(IntPtr value)
        {
            return unchecked((short)((long)value & 0xFFFF));
        }

        public static int GetSignedHighWord(IntPtr value)
        {
            return unchecked((short)(((long)value >> 16) & 0xFFFF));
        }

        private void BeginTouch(uint touchId, InputPoint position)
        {
            TrackedTouch touch = new(touchId, position);
            this.activeTouches[touchId] = touch;
            this.pendingEvents.Enqueue(InputEvent.Touch(new InputTouch(touch.InputTouchId, position, position, false, InputTouchState.Pressed)));
        }

        private void MoveTouch(uint touchId, InputPoint position)
        {
            if (!this.activeTouches.TryGetValue(touchId, out TrackedTouch touch))
            {
                BeginTouch(touchId, position);
                return;
            }

            InputPoint previousPosition = touch.Position;
            touch.Position = position;
            this.pendingEvents.Enqueue(InputEvent.Touch(new InputTouch(touch.InputTouchId, position, previousPosition, true, InputTouchState.Moved)));
        }

        private void EndTouch(uint touchId, InputPoint position, InputTouchState state)
        {
            if (!this.activeTouches.Remove(touchId, out TrackedTouch touch))
            {
                this.pendingEvents.Enqueue(InputEvent.Touch(new InputTouch(ToInputTouchId(touchId), position, position, false, state)));
                return;
            }

            this.pendingEvents.Enqueue(InputEvent.Touch(new InputTouch(touch.InputTouchId, position, touch.Position, true, state)));
        }

        private void CancelTouches()
        {
            foreach (uint touchId in this.activeTouches.Keys)
            {
                this.ignoredTouches.Add(touchId);
            }

            foreach (TrackedTouch touch in this.activeTouches.Values)
            {
                this.pendingEvents.Enqueue(InputEvent.Touch(new InputTouch(touch.InputTouchId, touch.Position, touch.Position, true, InputTouchState.Invalid)));
            }

            this.activeTouches.Clear();
        }

        private static int Clamp(int value, int upperBound)
        {
            if (value <= 0)
            {
                return 0;
            }

            if (value >= upperBound)
            {
                return upperBound;
            }

            return value;
        }

        private static int ToInputTouchId(uint touchId)
        {
            if (touchId < int.MaxValue)
            {
                return (int)touchId + 1;
            }

            return unchecked((int)touchId);
        }

        private void UpdateKeyState(int virtualKey, IntPtr lParam, bool pressed)
        {
            switch (virtualKey)
            {
                case Win32Native.VK_SHIFT:
                case Win32Native.VK_LSHIFT:
                case Win32Native.VK_RSHIFT:
                    UpdateShiftState(virtualKey, lParam, pressed);
                    return;
                case Win32Native.VK_CONTROL:
                case Win32Native.VK_LCONTROL:
                case Win32Native.VK_RCONTROL:
                    UpdateControlState(virtualKey, lParam, pressed);
                    return;
                case Win32Native.VK_MENU:
                case Win32Native.VK_LMENU:
                case Win32Native.VK_RMENU:
                    UpdateMenuState(virtualKey, lParam, pressed);
                    return;
            }

            SetKeyState(ToKeyCode(virtualKey), pressed);
        }

        private void SetKeyState(KeyCode key, bool pressed)
        {
            if (key == KeyCode.Unknown)
            {
                return;
            }

            if (pressed)
            {
                if (this.pressedKeys.Add(key))
                {
                    this.pendingKeyPresses.Add(key);
                    this.pendingEvents.Enqueue(InputEvent.Keyboard(new InputKeyboardState(this.pressedKeys)));
                }
            }
            else
            {
                if (this.pressedKeys.Remove(key))
                {
                    this.pendingEvents.Enqueue(InputEvent.Keyboard(new InputKeyboardState(this.pressedKeys)));
                }
            }
        }

        private void UpdateShiftState(int virtualKey, IntPtr lParam, bool pressed)
        {
            KeyCode shiftKey = GetShiftKey(virtualKey, lParam);
            if (shiftKey == KeyCode.RShift)
            {
                this.rightShiftPressed = pressed;
            }
            else
            {
                this.leftShiftPressed = pressed;
            }

            SetKeyState(shiftKey, pressed);
            SetKeyState(KeyCode.Shift, this.leftShiftPressed || this.rightShiftPressed);
        }

        private void UpdateControlState(int virtualKey, IntPtr lParam, bool pressed)
        {
            if (IsRightModifier(virtualKey, lParam, Win32Native.VK_RCONTROL, Win32Native.VK_LCONTROL))
            {
                this.rightControlPressed = pressed;
            }
            else
            {
                this.leftControlPressed = pressed;
            }

            SetKeyState(KeyCode.Control, this.leftControlPressed || this.rightControlPressed);
        }

        private void UpdateMenuState(int virtualKey, IntPtr lParam, bool pressed)
        {
            if (IsRightModifier(virtualKey, lParam, Win32Native.VK_RMENU, Win32Native.VK_LMENU))
            {
                this.rightMenuPressed = pressed;
            }
            else
            {
                this.leftMenuPressed = pressed;
            }

            SetKeyState(KeyCode.Menu, this.leftMenuPressed || this.rightMenuPressed);
        }

        private static KeyCode GetShiftKey(int virtualKey, IntPtr lParam)
        {
            if (virtualKey == Win32Native.VK_LSHIFT)
            {
                return KeyCode.LShift;
            }

            if (virtualKey == Win32Native.VK_RSHIFT)
            {
                return KeyCode.RShift;
            }

            uint scanCode = unchecked((uint)(((long)lParam >> 16) & 0xFF));
            uint mappedVirtualKey = Win32Native.MapVirtualKey(scanCode, Win32Native.MAPVK_VSC_TO_VK_EX);
            return mappedVirtualKey == Win32Native.VK_RSHIFT ? KeyCode.RShift : KeyCode.LShift;
        }

        private static bool IsRightModifier(int virtualKey, IntPtr lParam, int rightVirtualKey, int leftVirtualKey)
        {
            if (virtualKey == rightVirtualKey)
            {
                return true;
            }

            if (virtualKey == leftVirtualKey)
            {
                return false;
            }

            return (((long)lParam >> 24) & 1) != 0;
        }

        private static KeyCode ToKeyCode(int virtualKey)
        {
            if ((virtualKey >= '0' && virtualKey <= '9') || (virtualKey >= 'A' && virtualKey <= 'Z') || (virtualKey >= (int)KeyCode.Back && virtualKey <= (int)KeyCode.Help) || (virtualKey >= (int)KeyCode.Numpad0 && virtualKey <= (int)KeyCode.F24) || virtualKey == (int)KeyCode.Numlock || virtualKey == (int)KeyCode.Scroll)
            {
                return (KeyCode)virtualKey;
            }

            return KeyCode.Unknown;
        }

        private sealed class TrackedTouch
        {
            public TrackedTouch(uint touchId, InputPoint position)
            {
                InputTouchId = ToInputTouchId(touchId);
                Position = position;
            }

            public int InputTouchId { get; }
            public InputPoint Position { get; set; }
        }
    }
}
