namespace WindEngine.Platforms.SDL
{
    using WindEngine;
    using Silk.NET.SDL;
    using System;
    using System.Collections.Generic;
    using SdlKey = Silk.NET.SDL.KeyCode;
    using EngineKeyCode = WindEngine.KeyCode;

    internal unsafe sealed class SdlInputSource : IInputSource
    {
        private readonly HashSet<EngineKeyCode> pressedKeys = [];
        private readonly Dictionary<long, TrackedTouch> activeTouches = [];
        private readonly List<InputTouch> pendingTouches = [];
        private readonly List<InputTouch> stationaryTouches = [];
        private readonly Dictionary<int, nint> gameControllers = [];
        private readonly Queue<InputMouseState> pendingMouseStates = [];
        private Sdl controllerApi;
        private int? activeControllerId;
        private int logicalWidth = 800;
        private int logicalHeight = 600;
        private int drawableWidth = 800;
        private int drawableHeight = 600;
        private int nextTouchId = 1;
        private int mouseX;
        private int mouseY;
        private bool leftButtonPressed;
        private bool rightButtonPressed;
        private bool middleButtonPressed;
        private bool xButton1Pressed;
        private bool xButton2Pressed;
        private bool leftShiftPressed;
        private bool rightShiftPressed;
        private int horizontalWheelValue;
        private int wheelValue;
        private readonly HashSet<long> ignoredTouches = [];
        private readonly Queue<InputEvent> pendingEvents = [];
        private bool orderedInputActive;
        public bool SupportsOrderedInput => true;

        public bool TryDequeueInputEvent(out InputEvent inputEvent)
        {
            pendingMouseStates.Clear();
            orderedInputActive = true;
            pendingTouches.Clear();
            return pendingEvents.TryDequeue(out inputEvent);
        }

        private void QueueTouch(InputTouch touch)
        {
            if (!orderedInputActive)
            {
                pendingTouches.Add(touch);
            }

            pendingEvents.Enqueue(InputEvent.Touch(touch));
        }

        public int? MaximumTouchCount => null;
        internal SdlGravityInput GravityInput { get; set; }
        public System.Numerics.Vector3? GetGravity() => GravityInput?.Value;
        public bool SupportsGamepadVibration => true;

        public void SetGamepadVibration(int deviceId, TimeSpan duration) => SetGamepadVibration(deviceId, 0.5f, 0.5f, duration);
        public bool SetGamepadVibration(int deviceId, float low, float high, TimeSpan duration)
        {
            if (controllerApi == null || !gameControllers.TryGetValue(deviceId, out nint handle)) return false;
            uint ms = (uint)Math.Clamp(Math.Ceiling(duration.TotalMilliseconds), 0, 5000);
            return controllerApi.GameControllerRumble((GameController*)handle,
                ms == 0 ? (ushort)0 : (ushort)(low * 65535), ms == 0 ? (ushort)0 : (ushort)(high * 65535), ms) == 0;
        }

        public GamepadCapabilities GetGamepadCapabilities(InputGamePadState state)
        {
            if (controllerApi == null || !gameControllers.TryGetValue(state.DeviceId, out nint handle)) return default;
            var controller = (GameController*)handle;
            InputGamePadButtons buttons = 0;
            foreach (var (native, flag) in ButtonMap)
                if (controllerApi.GameControllerHasButton(controller, native) == SdlBool.True) buttons |= flag;
            GamepadAxes axes = 0;
            if (Has(GameControllerAxis.Leftx) || Has(GameControllerAxis.Lefty)) axes |= GamepadAxes.LeftStick;
            if (Has(GameControllerAxis.Rightx) || Has(GameControllerAxis.Righty)) axes |= GamepadAxes.RightStick;
            if (Has(GameControllerAxis.Triggerleft)) axes |= GamepadAxes.LeftTrigger;
            if (Has(GameControllerAxis.Triggerright)) axes |= GamepadAxes.RightTrigger;
            return new(true, controllerApi.GameControllerNameS(controller),
                controllerApi.GameControllerHasRumble(controller) == SdlBool.True ? GamepadRumble.DualMotor : GamepadRumble.None,
                GamepadButtonMapping.FromPositions(buttons, state.Type is InputGamePadType.Switch or InputGamePadType.JoyConLeft or InputGamePadType.JoyConRight), axes);
            bool Has(GameControllerAxis axis) => controllerApi.GameControllerHasAxis(controller, axis) == SdlBool.True;
        }

        private static readonly (GameControllerButton, InputGamePadButtons)[] ButtonMap =
        [
            (GameControllerButton.A, InputGamePadButtons.A),
            (GameControllerButton.B, InputGamePadButtons.B),
            (GameControllerButton.X, InputGamePadButtons.X),
            (GameControllerButton.Y, InputGamePadButtons.Y),
            (GameControllerButton.Start, InputGamePadButtons.Start),
            (GameControllerButton.Back, InputGamePadButtons.Back),
            (GameControllerButton.DpadUp, InputGamePadButtons.DPadUp),
            (GameControllerButton.DpadDown, InputGamePadButtons.DPadDown),
            (GameControllerButton.DpadLeft, InputGamePadButtons.DPadLeft),
            (GameControllerButton.DpadRight, InputGamePadButtons.DPadRight),
            (GameControllerButton.Leftstick, InputGamePadButtons.LeftStick),
            (GameControllerButton.Rightstick, InputGamePadButtons.RightStick),
            (GameControllerButton.Leftshoulder, InputGamePadButtons.LeftShoulder),
            (GameControllerButton.Rightshoulder, InputGamePadButtons.RightShoulder),
        ];

        public InputGamePadState GetGamePadState()
        {
            if (controllerApi == null)
            {
                return default;
            }

            if (activeControllerId.HasValue && gameControllers.TryGetValue(activeControllerId.Value, out nint activeHandle) && controllerApi.GameControllerGetAttached((GameController*)activeHandle) == SdlBool.True)
            {
                return ReadController(activeControllerId.Value, (GameController*)activeHandle);
            }

            activeControllerId = null;
            foreach (KeyValuePair<int, nint> entry in gameControllers)
            {
                if (controllerApi.GameControllerGetAttached((GameController*)entry.Value) == SdlBool.True)
                {
                    activeControllerId = entry.Key;
                    return ReadController(entry.Key, (GameController*)entry.Value);
                }
            }

            return default;
        }

        public InputGamePadPair GetGamePadPair() => GetGamePads().Pair;
        public InputGamePadFrame GetGamePads()
        {
            InputGamePadFrame frame = default;
            frame[0] = GetGamePadState();
            if (controllerApi == null || !frame[0].IsConnected) return frame;
            int count = 1;
            foreach (var entry in gameControllers)
            {
                if (entry.Key == frame[0].DeviceId || controllerApi.GameControllerGetAttached((GameController*)entry.Value) != SdlBool.True) continue;
                frame[count++] = ReadController(entry.Key, (GameController*)entry.Value);
                if (count == InputGamePadFrame.Capacity) break;
            }
            return frame;
        }

        public InputKeyboardState GetKeyboardState()
        {
            return pressedKeys.Count == 0 ? InputKeyboardState.Empty : new InputKeyboardState(pressedKeys);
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
            bool wasPressed = GetMouseState().AnyButtonPressed;
            leftButtonPressed = false;
            middleButtonPressed = xButton1Pressed = xButton2Pressed = false;
            rightButtonPressed = false;
            if (wasPressed)
            {
                pendingMouseStates.Enqueue(GetMouseState());
            }
        }

        public void OnWindowFocusLost()
        {
            OnWindowLeave();
            pendingMouseStates.Clear();
            pressedKeys.Clear();
            leftShiftPressed = false;
            rightShiftPressed = false;
            CancelTouches();
            pendingEvents.Clear();
            pendingEvents.Enqueue(new InputEvent { Kind = InputEventKind.Reset, MouseState = GetMouseState() });
        }

        public void OnKeyDown(KeyboardEvent keyEvent)
        {
            SetKeyState(ToKeyCode(keyEvent.Keysym.Sym), true);
        }

        public void OnKeyUp(KeyboardEvent keyEvent)
        {
            SetKeyState(ToKeyCode(keyEvent.Keysym.Sym), false);
        }

        public void OnMouseMotion(MouseMotionEvent motionEvent)
        {
            SetMousePosition(motionEvent.X, motionEvent.Y);
        }

        public void OnMouseButton(MouseButtonEvent buttonEvent)
        {
            SetMousePosition(buttonEvent.X, buttonEvent.Y);
            InputMouseState previous = GetMouseState();
            bool pressed = buttonEvent.State == Sdl.Pressed;
            if (buttonEvent.Button == Sdl.ButtonLeft)
            {
                leftButtonPressed = pressed;
            }
            else if (buttonEvent.Button == Sdl.ButtonRight)
            {
                rightButtonPressed = pressed;
            }
            else if (buttonEvent.Button == Sdl.ButtonX1) xButton1Pressed = pressed;
            else if (buttonEvent.Button == Sdl.ButtonX2) xButton2Pressed = pressed;
            else if (buttonEvent.Button == Sdl.ButtonMiddle)
            {
                middleButtonPressed = pressed;
            }

            InputMouseState current = GetMouseState();
            if (current != previous)
            {
                pendingMouseStates.Enqueue(current);
                pendingEvents.Enqueue(InputEvent.Mouse(current));
            }
        }

        public void OnMouseWheel(MouseWheelEvent wheelEvent)
        {
            CancelTouches();
            int direction = wheelEvent.Direction == 1 ? -1 : 1;
            wheelValue += direction * wheelEvent.Y * InputMouseState.WheelDeltaPerStep;
            horizontalWheelValue += direction * wheelEvent.X * InputMouseState.WheelDeltaPerStep;
            if (wheelEvent.Y != 0 || wheelEvent.X != 0)
            {
                pendingMouseStates.Enqueue(GetMouseState());
                pendingEvents.Enqueue(InputEvent.Mouse(GetMouseState()));
            }
        }

        public void OnTouchFinger(TouchFingerEvent fingerEvent, EventType eventType)
        {
            if (eventType != EventType.Fingerdown && ignoredTouches.Contains(fingerEvent.FingerId))
            {
                if (eventType == EventType.Fingerup)
                {
                    ignoredTouches.Remove(fingerEvent.FingerId);
                }

                return;
            }

            OnWindowLeave();
            pendingMouseStates.Clear();
            InputPoint position = new(Math.Clamp(fingerEvent.X, 0f, 1f) * drawableWidth, Math.Clamp(fingerEvent.Y, 0f, 1f) * drawableHeight);
            switch (eventType)
            {
                case EventType.Fingerdown:
                    BeginTouch(fingerEvent.FingerId, position);
                    break;
                case EventType.Fingermotion:
                    MoveTouch(fingerEvent.FingerId, position);
                    break;
                case EventType.Fingerup:
                    EndTouch(fingerEvent.FingerId, position, InputTouchState.Released);
                    break;
            }
        }

        public void InitializeGameControllers(Sdl sdl)
        {
            controllerApi = sdl;
            // 明确要求位置输出，避免 SDL2 默认字母布局与其他后端相反。
            sdl.SetHintWithPriority("SDL_GAMECONTROLLER_USE_BUTTON_LABELS", "0", HintPriority.Override);
            int joystickCount = Math.Max(0, sdl.NumJoysticks());
            for (int i = 0; i < joystickCount; i++)
            {
                OpenGameController(sdl, i);
            }
        }

        public void OnControllerDevice(Sdl sdl, ControllerDeviceEvent deviceEvent, EventType eventType)
        {
            if (eventType == EventType.Controllerdeviceadded)
            {
                OpenGameController(sdl, deviceEvent.Which);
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

            sdl.GameControllerClose((GameController*)controllerHandle);
        }

        private InputGamePadState ReadController(int id, GameController* controller)
        {
            InputGamePadButtons buttons = InputGamePadButtons.None;
            foreach (var (native, flag) in ButtonMap) AddButton(native, flag);
            GameControllerType type = controllerApi.GameControllerGetType(controller);
            bool nintendo = GamepadButtonMapping.IsNintendoLayout(controllerApi.GameControllerNameS(controller), controllerApi.GameControllerGetVendor(controller), controllerApi.GameControllerGetProduct(controller), type is GameControllerType.NintendoSwitchPro or GameControllerType.NintendoSwitchJoyconLeft or GameControllerType.NintendoSwitchJoyconRight or GameControllerType.NintendoSwitchJoyconPair);
            buttons = GamepadButtonMapping.FromPositions(buttons, nintendo);
            return new InputGamePadState(id, buttons, new InputPoint(ReadAxis(GameControllerAxis.Leftx), -ReadAxis(GameControllerAxis.Lefty)), Math.Max(0f, ReadAxis(GameControllerAxis.Triggerleft)), Math.Max(0f, ReadAxis(GameControllerAxis.Triggerright)), new InputPoint(ReadAxis(GameControllerAxis.Rightx), -ReadAxis(GameControllerAxis.Righty)))
            {
                Type = type switch
                {
                    GameControllerType.NintendoSwitchJoyconLeft => InputGamePadType.JoyConLeft,
                    GameControllerType.NintendoSwitchJoyconRight => InputGamePadType.JoyConRight,
                    GameControllerType.NintendoSwitchPro or GameControllerType.NintendoSwitchJoyconPair => InputGamePadType.Switch,
                    GameControllerType.PS3 or GameControllerType.PS4 or GameControllerType.PS5 => InputGamePadType.PlayStation,
                    _ => GamepadButtonMapping.Classify(controllerApi.GameControllerNameS(controller), controllerApi.GameControllerGetVendor(controller), controllerApi.GameControllerGetProduct(controller))
                }
            };
            void AddButton(GameControllerButton nativeButton, InputGamePadButtons button)
            {
                if (controllerApi.GameControllerGetButton(controller, nativeButton) != 0)
                {
                    buttons |= button;
                }
            }

            float ReadAxis(GameControllerAxis axis)
            {
                short value = controllerApi.GameControllerGetAxis(controller, axis);
                return value < 0 ? value / 32768f : value / 32767f;
            }
        }

        public void DisposeGameControllers(Sdl sdl)
        {
            foreach (nint controllerHandle in gameControllers.Values)
            {
                sdl.GameControllerClose((GameController*)controllerHandle);
            }

            gameControllers.Clear();
            activeControllerId = null;
            controllerApi = null;
        }

        private void OpenGameController(Sdl sdl, int deviceIndex)
        {
            if (deviceIndex < 0 || sdl.IsGameController(deviceIndex) == SdlBool.False)
            {
                return;
            }

            GameController* controller = sdl.GameControllerOpen(deviceIndex);
            if (controller == null)
            {
                return;
            }

            Joystick* joystick = sdl.GameControllerGetJoystick(controller);
            int instanceId = joystick == null ? -1 : sdl.JoystickInstanceID(joystick);
            if (instanceId < 0 || gameControllers.ContainsKey(instanceId))
            {
                sdl.GameControllerClose(controller);
                return;
            }

            gameControllers.Add(instanceId, (nint)controller);
        }

        private void SetMousePosition(int logicalX, int logicalY)
        {
            CancelTouches();
            mouseX = (int)Math.Round((double)logicalX * drawableWidth / logicalWidth);
            mouseY = (int)Math.Round((double)logicalY * drawableHeight / logicalHeight);
            pendingEvents.Enqueue(InputEvent.Mouse(GetMouseState()));
        }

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

        private void SetKeyState(EngineKeyCode key, bool pressed)
        {
            if (key == EngineKeyCode.Unknown)
            {
                return;
            }

            if (pressed)
            {
                pressedKeys.Add(key);
            }
            else
            {
                pressedKeys.Remove(key);
            }

            if (key == EngineKeyCode.LShift)
            {
                leftShiftPressed = pressed;
                SetAggregateKeyState(EngineKeyCode.Shift, leftShiftPressed || rightShiftPressed);
            }
            else if (key == EngineKeyCode.RShift)
            {
                rightShiftPressed = pressed;
                SetAggregateKeyState(EngineKeyCode.Shift, leftShiftPressed || rightShiftPressed);
            }

            pendingEvents.Enqueue(InputEvent.Keyboard(new InputKeyboardState(pressedKeys)));
        }

        private void SetAggregateKeyState(EngineKeyCode key, bool pressed)
        {
            if (pressed)
            {
                pressedKeys.Add(key);
            }
            else
            {
                pressedKeys.Remove(key);
            }
        }

        private static EngineKeyCode ToKeyCode(int key)
        {
            SdlKey sdlKey = (SdlKey)key;
            if (sdlKey >= SdlKey.KA && sdlKey <= SdlKey.KZ)
            {
                return (EngineKeyCode)('A' + (key - (int)SdlKey.KA));
            }

            if (sdlKey >= SdlKey.K0 && sdlKey <= SdlKey.K9)
            {
                return (EngineKeyCode)key;
            }

            return sdlKey switch
            {
                SdlKey.KBackspace => EngineKeyCode.Back,
                SdlKey.KTab => EngineKeyCode.Tab,
                SdlKey.KReturn => EngineKeyCode.Return,
                SdlKey.KEscape => EngineKeyCode.Escape,
                SdlKey.KSpace => EngineKeyCode.Space,
                SdlKey.KDelete => EngineKeyCode.Delete,
                SdlKey.KLeft => EngineKeyCode.Left,
                SdlKey.KUp => EngineKeyCode.Up,
                SdlKey.KRight => EngineKeyCode.Right,
                SdlKey.KDown => EngineKeyCode.Down,
                SdlKey.KInsert => EngineKeyCode.Insert,
                SdlKey.KHome => EngineKeyCode.Home,
                SdlKey.KEnd => EngineKeyCode.End,
                SdlKey.KPageup => EngineKeyCode.Prior,
                SdlKey.KPagedown => EngineKeyCode.Next,
                SdlKey.KLshift => EngineKeyCode.LShift,
                SdlKey.KRshift => EngineKeyCode.RShift,
                SdlKey.KLctrl => EngineKeyCode.Control,
                SdlKey.KRctrl => EngineKeyCode.Control,
                SdlKey.KLalt => EngineKeyCode.Menu,
                SdlKey.KRalt => EngineKeyCode.Menu,
                SdlKey.KLgui => EngineKeyCode.Lwin,
                SdlKey.KRgui => EngineKeyCode.Rwin,
                SdlKey.KPause => EngineKeyCode.Pause,
                SdlKey.KCapslock => EngineKeyCode.Capital,
                SdlKey.KNumlockclear => EngineKeyCode.Numlock,
                SdlKey.KScrolllock => EngineKeyCode.Scroll,
                SdlKey.KKP0 => EngineKeyCode.Numpad0,
                SdlKey.KKP1 => EngineKeyCode.Numpad1,
                SdlKey.KKP2 => EngineKeyCode.Numpad2,
                SdlKey.KKP3 => EngineKeyCode.Numpad3,
                SdlKey.KKP4 => EngineKeyCode.Numpad4,
                SdlKey.KKP5 => EngineKeyCode.Numpad5,
                SdlKey.KKP6 => EngineKeyCode.Numpad6,
                SdlKey.KKP7 => EngineKeyCode.Numpad7,
                SdlKey.KKP8 => EngineKeyCode.Numpad8,
                SdlKey.KKP9 => EngineKeyCode.Numpad9,
                SdlKey.KKPMultiply => EngineKeyCode.Multiply,
                SdlKey.KKPPlus => EngineKeyCode.Add,
                SdlKey.KKPMinus => EngineKeyCode.Subtract,
                SdlKey.KKPPeriod => EngineKeyCode.Decimal,
                SdlKey.KKPDivide => EngineKeyCode.Divide,
                SdlKey.KKPEnter => EngineKeyCode.Return,
                SdlKey.KF1 => EngineKeyCode.F1,
                SdlKey.KF2 => EngineKeyCode.F2,
                SdlKey.KF3 => EngineKeyCode.F3,
                SdlKey.KF4 => EngineKeyCode.F4,
                SdlKey.KF5 => EngineKeyCode.F5,
                SdlKey.KF6 => EngineKeyCode.F6,
                SdlKey.KF7 => EngineKeyCode.F7,
                SdlKey.KF8 => EngineKeyCode.F8,
                SdlKey.KF9 => EngineKeyCode.F9,
                SdlKey.KF10 => EngineKeyCode.F10,
                SdlKey.KF11 => EngineKeyCode.F11,
                SdlKey.KF12 => EngineKeyCode.F12,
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
