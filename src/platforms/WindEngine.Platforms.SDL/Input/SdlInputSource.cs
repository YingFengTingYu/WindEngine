using WindEngine.Input;
namespace WindEngine.Platforms.SDL.Input
{
    using WindEngine;
    using System;
    using System.Collections.Generic;
    using System.Runtime.InteropServices;
    using EngineKeyCode = WindEngine.Input.KeyCode;

    internal unsafe sealed class SdlInputSource : IInputSource
    {
        private readonly HashSet<EngineKeyCode> pressedKeys = [];
        private readonly Dictionary<long, TrackedTouch> activeTouches = [];
        private readonly List<InputTouch> stationaryTouches = [];
        private readonly Dictionary<int, nint> gameControllers = [];
        private int? activeControllerId;
        public int? ActiveGamepadId => activeControllerId;
        internal void SelectController(int deviceId)
        {
            if (gameControllers.ContainsKey(deviceId)) activeControllerId = deviceId;
        }
        private int logicalWidth = 800;
        private int logicalHeight = 600;
        private int drawableWidth = 800;
        private int drawableHeight = 600;
        private int nextTouchId = 1;
        private InputMouseState mouse;
        private readonly HashSet<int> physicalKeys = [];
        private readonly HashSet<long> ignoredTouches = [];
        private readonly Queue<InputEvent> pendingEvents = [];
        public bool SupportsOrderedInput => true;
        public void DiscardPendingInput() => pendingEvents.Clear();

        public bool TryDequeueInputEvent(out InputEvent inputEvent)
        {
            return pendingEvents.TryDequeue(out inputEvent);
        }

        private void QueueTouch(InputTouch touch)
        {
            pendingEvents.Enqueue(InputEvent.Touch(touch));
        }

        public int? MaximumTouchCount => null;
        internal SdlGravityInput GravityInput { get; set; }
        public System.Numerics.Vector3? GetGravity() => GravityInput?.Value;
        public bool SupportsGamepadVibration => true;

        public bool SetGamepadVibration(int deviceId, float low, float high, TimeSpan duration)
        {
            if (!gameControllers.TryGetValue(deviceId, out nint handle)) return false;
            uint ms = (uint)Math.Clamp(Math.Ceiling(duration.TotalMilliseconds), 0, 5000);
            return SdlNative.GameControllerRumble((SdlGameController*)handle,
                ms == 0 ? (ushort)0 : (ushort)(low * 65535), ms == 0 ? (ushort)0 : (ushort)(high * 65535), ms) == 0;
        }

        public GamepadCapabilities GetGamepadCapabilities(InputGamePadState state)
        {
            if (!gameControllers.TryGetValue(state.DeviceId, out nint handle)) return default;
            var controller = (SdlGameController*)handle;
            InputGamePadButtons buttons = 0;
            foreach (var (native, flag) in ButtonMap)
                if (SdlNative.GameControllerHasButton(controller, native) == SdlBool.True) buttons |= flag;
            GamepadAxes axes = 0;
            if (Has(SdlGameControllerAxis.LeftX) || Has(SdlGameControllerAxis.LeftY)) axes |= GamepadAxes.LeftStick;
            if (Has(SdlGameControllerAxis.RightX) || Has(SdlGameControllerAxis.RightY)) axes |= GamepadAxes.RightStick;
            if (Has(SdlGameControllerAxis.TriggerLeft)) axes |= GamepadAxes.LeftTrigger;
            if (Has(SdlGameControllerAxis.TriggerRight)) axes |= GamepadAxes.RightTrigger;
            return new(true, GetControllerName(controller),
                SdlNative.GameControllerHasRumble(controller) == SdlBool.True ? GamepadRumble.DualMotor : GamepadRumble.None,
                GamepadButtonMapping.FromPositions(buttons, state.Type is InputGamePadType.Switch or InputGamePadType.JoyConLeft or InputGamePadType.JoyConRight), axes);
            bool Has(SdlGameControllerAxis axis) => SdlNative.GameControllerHasAxis(controller, axis) == SdlBool.True;
        }

        private static readonly (SdlGameControllerButton, InputGamePadButtons)[] ButtonMap =
        [
            (SdlGameControllerButton.A, InputGamePadButtons.A),
            (SdlGameControllerButton.B, InputGamePadButtons.B),
            (SdlGameControllerButton.X, InputGamePadButtons.X),
            (SdlGameControllerButton.Y, InputGamePadButtons.Y),
            (SdlGameControllerButton.Start, InputGamePadButtons.Start),
            (SdlGameControllerButton.Back, InputGamePadButtons.Back),
            (SdlGameControllerButton.DPadUp, InputGamePadButtons.DPadUp),
            (SdlGameControllerButton.DPadDown, InputGamePadButtons.DPadDown),
            (SdlGameControllerButton.DPadLeft, InputGamePadButtons.DPadLeft),
            (SdlGameControllerButton.DPadRight, InputGamePadButtons.DPadRight),
            (SdlGameControllerButton.LeftStick, InputGamePadButtons.LeftStick),
            (SdlGameControllerButton.RightStick, InputGamePadButtons.RightStick),
            (SdlGameControllerButton.LeftShoulder, InputGamePadButtons.LeftShoulder),
            (SdlGameControllerButton.RightShoulder, InputGamePadButtons.RightShoulder),
        ];

        public InputGamePadFrame GetGamePads()
        {
            InputGamePadFrame frame = default;
            int count = 0;
            foreach (var entry in gameControllers)
            {
                if (SdlNative.GameControllerGetAttached((SdlGameController*)entry.Value) != SdlBool.True) continue;
                frame[count++] = ReadController(entry.Key, (SdlGameController*)entry.Value);
                if (count == InputGamePadFrame.Capacity) break;
            }
            return frame;
        }

        public InputKeyboardState GetKeyboardState()
        {
            return pressedKeys.Count == 0 ? InputKeyboardState.Empty : new InputKeyboardState(pressedKeys);
        }

        public InputMouseState GetMouseState() => mouse;

        private void PublishMouse(InputMouseState next)
        {
            if (mouse == next) return;
            mouse = next;
            pendingEvents.Enqueue(InputEvent.Mouse(mouse));
        }

        public IReadOnlyList<InputTouch> GetTouchState()
        {
            if (activeTouches.Count == 0)
            {
                return Array.Empty<InputTouch>();
            }

            stationaryTouches.Clear();
            foreach (TrackedTouch touch in activeTouches.Values)
            {
                stationaryTouches.Add(new InputTouch(touch.InputTouchId, touch.Position, touch.Position, true, InputTouchState.Moved));
            }

            return stationaryTouches;
        }

        public void SetTouchDisplaySize(int width, int height)
        {
            drawableWidth = Math.Max(1, width);
            drawableHeight = Math.Max(1, height);
        }

        public void SetWindowSize(int windowWidth, int windowHeight, int backBufferWidth, int backBufferHeight)
        {
            logicalWidth = Math.Max(1, windowWidth);
            logicalHeight = Math.Max(1, windowHeight);
            SetTouchDisplaySize(backBufferWidth, backBufferHeight);
        }

        public void OnWindowLeave()
        {
            pendingEvents.Enqueue(new InputEvent { Kind = InputEventKind.CancelMouse });
            mouse = mouse.Canceled();
        }

        public void OnWindowFocusLost()
        {
            OnWindowLeave();
            pressedKeys.Clear();
            physicalKeys.Clear();
            CancelTouches();
            pendingEvents.Clear();
            pendingEvents.Enqueue(new InputEvent { Kind = InputEventKind.Reset, MouseState = GetMouseState() });
        }

        public void OnKeyDown(SdlKeyboardEvent keyEvent)
        {
            SetKeyState(keyEvent.Keysym.Sym, true);
        }

        public void OnKeyUp(SdlKeyboardEvent keyEvent)
        {
            SetKeyState(keyEvent.Keysym.Sym, false);
        }

        public void OnMouseMotion(SdlMouseMotionEvent motionEvent)
        {
            SetMousePosition(motionEvent.X, motionEvent.Y);
        }

        public void OnMouseButton(SdlMouseButtonEvent buttonEvent)
        {
            MouseButton? button = buttonEvent.Button switch
            {
                SdlNative.ButtonLeft => MouseButton.Primary,
                SdlNative.ButtonRight => MouseButton.Secondary,
                SdlNative.ButtonMiddle => MouseButton.Middle,
                SdlNative.ButtonX1 => MouseButton.XButton1,
                SdlNative.ButtonX2 => MouseButton.XButton2,
                _ => null
            };
            if (button == null) return;
            CancelTouches();
            PublishMouse(mouse.WithButton(button.Value, buttonEvent.State == SdlNative.Pressed) with
            {
                Position = ToDrawable(buttonEvent.X, buttonEvent.Y)
            });
        }

        public void OnMouseWheel(SdlMouseWheelEvent wheelEvent)
        {
            CancelTouches();
            int direction = wheelEvent.Direction == 1 ? -1 : 1;
            int step = direction * InputMouseState.WheelDeltaPerStep;
            PublishMouse(mouse.Scroll(wheelEvent.Y * step, wheelEvent.X * step));
        }

        public void OnTouchFinger(SdlTouchFingerEvent fingerEvent, SdlEventType eventType)
        {
            if (eventType != SdlEventType.FingerDown && ignoredTouches.Contains(fingerEvent.FingerId))
            {
                if (eventType == SdlEventType.FingerUp)
                {
                    ignoredTouches.Remove(fingerEvent.FingerId);
                }

                return;
            }

            if (eventType == SdlEventType.FingerDown && activeTouches.Count == 0) OnWindowLeave();
            InputPoint position = new(Math.Clamp(fingerEvent.X, 0f, 1f) * drawableWidth, Math.Clamp(fingerEvent.Y, 0f, 1f) * drawableHeight);
            switch (eventType)
            {
                case SdlEventType.FingerDown:
                    BeginTouch(fingerEvent.FingerId, position);
                    break;
                case SdlEventType.FingerMotion:
                    MoveTouch(fingerEvent.FingerId, position);
                    break;
                case SdlEventType.FingerUp:
                    EndTouch(fingerEvent.FingerId, position, InputTouchState.Released);
                    break;
            }
        }

        public void InitializeGameControllers()
        {
            // 明确要求位置输出，避免 SDL2 默认字母布局与其他后端相反。
            SdlNative.SetHintWithPriority("SDL_GAMECONTROLLER_USE_BUTTON_LABELS", "0", SdlHintPriority.Override);
            int joystickCount = Math.Max(0, SdlNative.NumJoysticks());
            for (int i = 0; i < joystickCount; i++)
            {
                OpenGameController(i);
            }
        }

        public void OnControllerDevice(SdlControllerDeviceEvent deviceEvent, SdlEventType eventType)
        {
            if (eventType == SdlEventType.ControllerDeviceAdded)
            {
                OpenGameController(deviceEvent.Which);
                return;
            }

            if (!gameControllers.Remove(deviceEvent.Which, out nint controllerHandle))
            {
                return;
            }

            if (activeControllerId == deviceEvent.Which)
            {
                activeControllerId = null;
            }

            SdlNative.GameControllerClose((SdlGameController*)controllerHandle);
        }

        private static string GetControllerName(SdlGameController* controller) =>
            Marshal.PtrToStringUTF8((nint)SdlNative.GameControllerName(controller));

        private InputGamePadState ReadController(int id, SdlGameController* controller)
        {
            InputGamePadButtons buttons = InputGamePadButtons.None;
            foreach (var (native, flag) in ButtonMap) AddButton(native, flag);
            SdlGameControllerType type = SdlNative.GameControllerGetType(controller);
            string name = GetControllerName(controller);
            int vendor = SdlNative.GameControllerGetVendor(controller);
            int product = SdlNative.GameControllerGetProduct(controller);
            bool nintendo = GamepadButtonMapping.IsNintendoLayout(name, vendor, product, type is SdlGameControllerType.NintendoSwitchPro or SdlGameControllerType.NintendoSwitchJoyconLeft or SdlGameControllerType.NintendoSwitchJoyconRight or SdlGameControllerType.NintendoSwitchJoyconPair);
            buttons = GamepadButtonMapping.FromPositions(buttons, nintendo);
            return new InputGamePadState(id, buttons, new InputPoint(ReadAxis(SdlGameControllerAxis.LeftX), -ReadAxis(SdlGameControllerAxis.LeftY)), Math.Max(0f, ReadAxis(SdlGameControllerAxis.TriggerLeft)), Math.Max(0f, ReadAxis(SdlGameControllerAxis.TriggerRight)), new InputPoint(ReadAxis(SdlGameControllerAxis.RightX), -ReadAxis(SdlGameControllerAxis.RightY)))
            {
                Type = type switch
                {
                    SdlGameControllerType.NintendoSwitchJoyconLeft => InputGamePadType.JoyConLeft,
                    SdlGameControllerType.NintendoSwitchJoyconRight => InputGamePadType.JoyConRight,
                    SdlGameControllerType.NintendoSwitchPro or SdlGameControllerType.NintendoSwitchJoyconPair => InputGamePadType.Switch,
                    SdlGameControllerType.PS3 or SdlGameControllerType.PS4 or SdlGameControllerType.PS5 => InputGamePadType.PlayStation,
                    _ => GamepadButtonMapping.Classify(name, vendor, product)
                }
            };
            void AddButton(SdlGameControllerButton nativeButton, InputGamePadButtons button)
            {
                if (SdlNative.GameControllerGetButton(controller, nativeButton) != 0)
                {
                    buttons |= button;
                }
            }

            float ReadAxis(SdlGameControllerAxis axis)
            {
                short value = SdlNative.GameControllerGetAxis(controller, axis);
                return value < 0 ? value / 32768f : value / 32767f;
            }
        }

        public void DisposeGameControllers()
        {
            foreach (nint controllerHandle in gameControllers.Values)
            {
                SdlNative.GameControllerClose((SdlGameController*)controllerHandle);
            }

            gameControllers.Clear();
            activeControllerId = null;
        }

        private void OpenGameController(int deviceIndex)
        {
            if (deviceIndex < 0 || SdlNative.IsGameController(deviceIndex) == SdlBool.False)
            {
                return;
            }

            SdlGameController* controller = SdlNative.GameControllerOpen(deviceIndex);
            if (controller == null)
            {
                return;
            }

            SdlJoystick* joystick = SdlNative.GameControllerGetJoystick(controller);
            int instanceId = joystick == null ? -1 : SdlNative.JoystickInstanceId(joystick);
            if (instanceId < 0 || gameControllers.ContainsKey(instanceId))
            {
                SdlNative.GameControllerClose(controller);
                return;
            }

            gameControllers.Add(instanceId, (nint)controller);
        }

        private void SetMousePosition(int logicalX, int logicalY)
        {
            CancelTouches();
            PublishMouse(mouse with { Position = ToDrawable(logicalX, logicalY) });
        }

        private InputPoint ToDrawable(int x, int y) => new(
            (int)Math.Round((double)x * drawableWidth / logicalWidth),
            (int)Math.Round((double)y * drawableHeight / logicalHeight));

        private void BeginTouch(long fingerId, InputPoint position)
        {
            ignoredTouches.Remove(fingerId);
            if (activeTouches.TryGetValue(fingerId, out TrackedTouch existingTouch))
            {
                EndTouch(fingerId, existingTouch.Position, InputTouchState.Invalid);
            }

            int inputTouchId = nextTouchId++;
            if (nextTouchId <= 0)
            {
                nextTouchId = 1;
            }

            TrackedTouch touch = new(inputTouchId, position);
            activeTouches.Add(fingerId, touch);
            QueueTouch(new InputTouch(inputTouchId, position, position, false, InputTouchState.Pressed));
        }

        private void MoveTouch(long fingerId, InputPoint position)
        {
            if (ignoredTouches.Contains(fingerId))
            {
                return;
            }

            if (!activeTouches.TryGetValue(fingerId, out TrackedTouch touch))
            {
                BeginTouch(fingerId, position);
                return;
            }

            InputPoint previousPosition = touch.Position;
            touch.Position = position;
            QueueTouch(new InputTouch(touch.InputTouchId, position, previousPosition, true, InputTouchState.Moved));
        }

        private void EndTouch(long fingerId, InputPoint position, InputTouchState state)
        {
            if (ignoredTouches.Remove(fingerId))
            {
                return;
            }

            if (!activeTouches.Remove(fingerId, out TrackedTouch touch))
            {
                return;
            }

            QueueTouch(new InputTouch(touch.InputTouchId, position, touch.Position, true, state));
        }

        private void CancelTouches()
        {
            ignoredTouches.UnionWith(activeTouches.Keys);
            foreach (TrackedTouch touch in activeTouches.Values)
            {
                QueueTouch(new InputTouch(touch.InputTouchId, touch.Position, touch.Position, true, InputTouchState.Invalid));
            }

            activeTouches.Clear();
        }

        private void SetKeyState(int symbol, bool pressed)
        {
            EngineKeyCode key = ToKeyCode(symbol);
            if (key == EngineKeyCode.Unknown || !(pressed ? physicalKeys.Add(symbol) : physicalKeys.Remove(symbol))) return;
            // Both sides of Control/Alt map to one logical key. Releasing either must preserve the other.
            pressedKeys.Clear();
            foreach (int held in physicalKeys)
            {
                var mapped = ToKeyCode(held);
                pressedKeys.Add(mapped);
                if (mapped is EngineKeyCode.LShift or EngineKeyCode.RShift) pressedKeys.Add(EngineKeyCode.Shift);
            }
            pendingEvents.Enqueue(InputEvent.Keyboard(GetKeyboardState()));
        }

        private static EngineKeyCode ToKeyCode(int key)
        {
            SdlKeyCode sdlKey = (SdlKeyCode)key;
            if (sdlKey >= SdlKeyCode.A && sdlKey <= SdlKeyCode.Z)
            {
                return (EngineKeyCode)('A' + (key - (int)SdlKeyCode.A));
            }

            if (sdlKey >= SdlKeyCode.Digit0 && sdlKey <= SdlKeyCode.Digit9)
            {
                return (EngineKeyCode)key;
            }

            return sdlKey switch
            {
                SdlKeyCode.Backspace => EngineKeyCode.Back,
                SdlKeyCode.Tab => EngineKeyCode.Tab,
                SdlKeyCode.Return => EngineKeyCode.Return,
                SdlKeyCode.Escape => EngineKeyCode.Escape,
                SdlKeyCode.Space => EngineKeyCode.Space,
                SdlKeyCode.Delete => EngineKeyCode.Delete,
                SdlKeyCode.Left => EngineKeyCode.Left,
                SdlKeyCode.Up => EngineKeyCode.Up,
                SdlKeyCode.Right => EngineKeyCode.Right,
                SdlKeyCode.Down => EngineKeyCode.Down,
                SdlKeyCode.Insert => EngineKeyCode.Insert,
                SdlKeyCode.Home => EngineKeyCode.Home,
                SdlKeyCode.End => EngineKeyCode.End,
                SdlKeyCode.PageUp => EngineKeyCode.Prior,
                SdlKeyCode.PageDown => EngineKeyCode.Next,
                SdlKeyCode.LeftShift => EngineKeyCode.LShift,
                SdlKeyCode.RightShift => EngineKeyCode.RShift,
                SdlKeyCode.LeftControl => EngineKeyCode.Control,
                SdlKeyCode.RightControl => EngineKeyCode.Control,
                SdlKeyCode.LeftAlt => EngineKeyCode.Menu,
                SdlKeyCode.RightAlt => EngineKeyCode.Menu,
                SdlKeyCode.LeftGui => EngineKeyCode.Lwin,
                SdlKeyCode.RightGui => EngineKeyCode.Rwin,
                SdlKeyCode.Pause => EngineKeyCode.Pause,
                SdlKeyCode.CapsLock => EngineKeyCode.Capital,
                SdlKeyCode.NumLockClear => EngineKeyCode.Numlock,
                SdlKeyCode.ScrollLock => EngineKeyCode.Scroll,
                SdlKeyCode.Keypad0 => EngineKeyCode.Numpad0,
                SdlKeyCode.Keypad1 => EngineKeyCode.Numpad1,
                SdlKeyCode.Keypad2 => EngineKeyCode.Numpad2,
                SdlKeyCode.Keypad3 => EngineKeyCode.Numpad3,
                SdlKeyCode.Keypad4 => EngineKeyCode.Numpad4,
                SdlKeyCode.Keypad5 => EngineKeyCode.Numpad5,
                SdlKeyCode.Keypad6 => EngineKeyCode.Numpad6,
                SdlKeyCode.Keypad7 => EngineKeyCode.Numpad7,
                SdlKeyCode.Keypad8 => EngineKeyCode.Numpad8,
                SdlKeyCode.Keypad9 => EngineKeyCode.Numpad9,
                SdlKeyCode.KeypadMultiply => EngineKeyCode.Multiply,
                SdlKeyCode.KeypadPlus => EngineKeyCode.Add,
                SdlKeyCode.KeypadMinus => EngineKeyCode.Subtract,
                SdlKeyCode.KeypadPeriod => EngineKeyCode.Decimal,
                SdlKeyCode.KeypadDivide => EngineKeyCode.Divide,
                SdlKeyCode.KeypadEnter => EngineKeyCode.Return,
                SdlKeyCode.F1 => EngineKeyCode.F1,
                SdlKeyCode.F2 => EngineKeyCode.F2,
                SdlKeyCode.F3 => EngineKeyCode.F3,
                SdlKeyCode.F4 => EngineKeyCode.F4,
                SdlKeyCode.F5 => EngineKeyCode.F5,
                SdlKeyCode.F6 => EngineKeyCode.F6,
                SdlKeyCode.F7 => EngineKeyCode.F7,
                SdlKeyCode.F8 => EngineKeyCode.F8,
                SdlKeyCode.F9 => EngineKeyCode.F9,
                SdlKeyCode.F10 => EngineKeyCode.F10,
                SdlKeyCode.F11 => EngineKeyCode.F11,
                SdlKeyCode.F12 => EngineKeyCode.F12,
                _ when key is >= 32 and <= 126 => (EngineKeyCode)char.ToUpperInvariant((char)key),
                _ => EngineKeyCode.Unknown
            };
        }

        private sealed class TrackedTouch
        {
            public TrackedTouch(int inputTouchId, InputPoint position)
            {
                InputTouchId = inputTouchId;
                Position = position;
            }

            public int InputTouchId { get; }
            public InputPoint Position { get; set; }
        }
    }
}
