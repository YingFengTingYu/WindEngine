using WindEngine.Input;
namespace WindEngine.Platforms.Windows.Input
{
    using WindEngine;
    using System;
    using System.Collections.Generic;

    internal sealed class Win32InputSource : IInputSource, IDisposable
    {
        private const int TouchCoordinateScale = 100;
        private readonly HashSet<KeyCode> pressedKeys = [];
        private readonly Win32Gamepad gamepad;
        private Win32GravityInput gravity;
        private bool focused = true;
        internal Win32InputSource(string settingsPath) => this.gamepad = new Win32Gamepad(settingsPath);
        private readonly Dictionary<uint, TrackedTouch> activeTouches = [];
        private readonly List<InputTouch> stationaryTouches = [];
        private readonly Queue<InputEvent> pendingEvents = new();
        private readonly HashSet<uint> ignoredTouches = [];
        private InputMouseState mouse;
        private int touchDisplayWidth = 800;
        private int touchDisplayHeight = 600;
        private bool leftShiftPressed;
        private bool rightShiftPressed;
        private bool leftControlPressed;
        private bool rightControlPressed;
        private bool leftMenuPressed;
        private bool rightMenuPressed;
        public int? MaximumTouchCount
        {
            get
            {
                int maximumTouchCount = Win32Native.GetSystemMetrics(Win32Native.SM_MAXIMUMTOUCHES);
                return maximumTouchCount > 0 ? maximumTouchCount : null;
            }
        }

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

        public InputKeyboardState GetKeyboardState() => pressedKeys.Count == 0 ? InputKeyboardState.Empty : new(pressedKeys);

        public InputMouseState GetMouseState() => mouse;

        private void PublishMouse(InputMouseState next)
        {
            if (mouse == next) return;
            mouse = next;
            pendingEvents.Enqueue(InputEvent.Mouse(mouse));
        }

        public bool SupportsOrderedInput => true;
        public void DiscardPendingInput() => pendingEvents.Clear();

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
            if (mouse.AnyButtonPressed)
            {
                mouse = mouse.Canceled();
                this.pendingEvents.Enqueue(new InputEvent { Kind = InputEventKind.CancelMouse });
            }
        }

        public void OnWindowFocusLost()
        {
            focused = false;
            gravity?.Stop();
            this.gamepad.SetActive(false);
            mouse = mouse.Canceled();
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
            PublishMouse(mouse with { Position = new(x, y) });
        }

        public void OnMouseButton(IntPtr lParam, MouseButton button, bool pressed)
        {
            CancelTouches();
            var position = new InputPoint(GetSignedLowWord(lParam), GetSignedHighWord(lParam));
            PublishMouse(mouse.WithButton(button, pressed) with { Position = position });
        }

        public void OnMouseWheel(IntPtr wParam, bool horizontal)
        {
            CancelTouches();
            short delta = unchecked((short)(((long)wParam >> 16) & 0xFFFF));
            PublishMouse(horizontal ? mouse.Scroll(0, delta) : mouse.Scroll(delta, 0));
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
            if (key != KeyCode.Unknown && (pressed ? pressedKeys.Add(key) : pressedKeys.Remove(key)))
                pendingEvents.Enqueue(InputEvent.Keyboard(GetKeyboardState()));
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
