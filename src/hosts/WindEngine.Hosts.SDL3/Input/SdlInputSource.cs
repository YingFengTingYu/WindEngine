using SDL;
using static SDL.SDL3;
using WindEngine.Input;
namespace WindEngine.Hosts.SDL3.Input
{
    using WindEngine;
    using System;
    using System.Collections.Generic;
    using System.Runtime.InteropServices;
    using EngineKeyCode = WindEngine.Input.KeyCode;

    internal unsafe sealed class SdlInputSource : IInputSource
    {
        private readonly HashSet<EngineKeyCode> pressedKeys = [];
        private readonly Dictionary<(SDL_TouchID, SDL_FingerID), TrackedTouch> activeTouches = [];
        private readonly List<InputTouch> stationaryTouches = [];
        private readonly Dictionary<int, nint> gameControllers = [];
        private int? activeControllerId;
        public int? ActiveGamepadId => activeControllerId;
        internal void SelectController(int deviceId)
        {
            if (gameControllers.ContainsKey(deviceId))
            {
                activeControllerId = deviceId;
            }
        }
        private int logicalWidth = 800;
        private int logicalHeight = 600;
        private int drawableWidth = 800;
        private int drawableHeight = 600;
        private int nextTouchId = 1;
        private InputMouseState mouse;
        private readonly HashSet<int> physicalKeys = [];
        private readonly HashSet<(SDL_TouchID, SDL_FingerID)> ignoredTouches = [];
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
            if (!gameControllers.TryGetValue(deviceId, out nint handle))
            {
                return false;
            }

            uint ms = (uint)Math.Clamp(Math.Ceiling(duration.TotalMilliseconds), 0, 5000);
            return SDL_RumbleGamepad((SDL_Gamepad*)handle,
                ms == 0 ? (ushort)0 : (ushort)(low * 65535), ms == 0 ? (ushort)0 : (ushort)(high * 65535), ms);
        }

        public GamepadCapabilities GetGamepadCapabilities(InputGamePadState state)
        {
            if (!gameControllers.TryGetValue(state.DeviceId, out nint handle))
            {
                return default;
            }

            var controller = (SDL_Gamepad*)handle;
            InputGamePadButtons buttons = 0;
            foreach (var (native, flag) in ButtonMap)
            {
                if (SDL_GamepadHasButton(controller, native))
                {
                    buttons |= flag;
                }
            }

            GamepadAxes axes = 0;
            if (Has(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFTX) || Has(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFTY))
            {
                axes |= GamepadAxes.LeftStick;
            }

            if (Has(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHTX) || Has(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHTY))
            {
                axes |= GamepadAxes.RightStick;
            }

            if (Has(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFT_TRIGGER))
            {
                axes |= GamepadAxes.LeftTrigger;
            }

            if (Has(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHT_TRIGGER))
            {
                axes |= GamepadAxes.RightTrigger;
            }

            return new(true, SDL_GetGamepadName(controller),
                            SDL_GetBooleanProperty(SDL_GetGamepadProperties(controller), SDL_PROP_GAMEPAD_CAP_RUMBLE_BOOLEAN, false) ? GamepadRumble.DualMotor : GamepadRumble.None,
                            GamepadButtonMapping.FromPositions(buttons, state.Type is InputGamePadType.Switch or InputGamePadType.JoyConLeft or InputGamePadType.JoyConRight), axes);
            bool Has(SDL_GamepadAxis axis) => SDL_GamepadHasAxis(controller, axis);
        }

        private static readonly (SDL_GamepadButton, InputGamePadButtons)[] ButtonMap =
        [
            (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_SOUTH, InputGamePadButtons.A),
            (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_EAST, InputGamePadButtons.B),
            (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_WEST, InputGamePadButtons.X),
            (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_NORTH, InputGamePadButtons.Y),
            (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_START, InputGamePadButtons.Start),
            (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_BACK, InputGamePadButtons.Back),
            (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_UP, InputGamePadButtons.DPadUp),
            (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_DOWN, InputGamePadButtons.DPadDown),
            (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_LEFT, InputGamePadButtons.DPadLeft),
            (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_RIGHT, InputGamePadButtons.DPadRight),
            (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_LEFT_STICK, InputGamePadButtons.LeftStick),
            (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_RIGHT_STICK, InputGamePadButtons.RightStick),
            (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_LEFT_SHOULDER, InputGamePadButtons.LeftShoulder),
            (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_RIGHT_SHOULDER, InputGamePadButtons.RightShoulder),
        ];

        public InputGamePadFrame GetGamePads()
        {
            InputGamePadFrame frame = default;
            int count = 0;
            foreach (var entry in gameControllers)
            {
                if (!SDL_GamepadConnected((SDL_Gamepad*)entry.Value))
                {
                    continue;
                }

                frame[count++] = ReadController(entry.Key, (SDL_Gamepad*)entry.Value);
                if (count == InputGamePadFrame.Capacity)
                {
                    break;
                }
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
            if (mouse == next)
            {
                return;
            }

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

        public void OnKeyDown(SDL_KeyboardEvent keyEvent)
        {
            SetKeyState((int)keyEvent.key, true);
        }

        public void OnKeyUp(SDL_KeyboardEvent keyEvent)
        {
            SetKeyState((int)keyEvent.key, false);
        }

        public void OnMouseMotion(SDL_MouseMotionEvent motionEvent)
        {
            SetMousePosition(motionEvent.x, motionEvent.y);
        }

        public void OnMouseButton(SDL_MouseButtonEvent buttonEvent)
        {
            MouseButton? button = buttonEvent.button switch
            {
                SDL_BUTTON_LEFT => MouseButton.Primary,
                SDL_BUTTON_RIGHT => MouseButton.Secondary,
                SDL_BUTTON_MIDDLE => MouseButton.Middle,
                SDL_BUTTON_X1 => MouseButton.XButton1,
                SDL_BUTTON_X2 => MouseButton.XButton2,
                _ => null
            };
            if (button == null)
            {
                return;
            }

            CancelTouches();
            PublishMouse(mouse.WithButton(button.Value, buttonEvent.down) with
            {
                Position = ToDrawable(buttonEvent.x, buttonEvent.y)
            });
        }

        public void OnMouseWheel(SDL_MouseWheelEvent wheelEvent)
        {
            CancelTouches();
            int direction = wheelEvent.direction == SDL_MouseWheelDirection.SDL_MOUSEWHEEL_FLIPPED ? -1 : 1;
            int step = direction * InputMouseState.WheelDeltaPerStep;
            PublishMouse(mouse.Scroll((int)Math.Round(wheelEvent.y * step), (int)Math.Round(wheelEvent.x * step)));
        }

        public void OnTouchFinger(SDL_TouchFingerEvent fingerEvent, SDL_EventType eventType)
        {
            var fingerId = (fingerEvent.touchID, fingerEvent.fingerID);
            if (eventType == SDL_EventType.SDL_EVENT_FINGER_CANCELED)
            {
                EndTouch(fingerId, default, InputTouchState.Invalid);
                return;
            }
            if (eventType != SDL_EventType.SDL_EVENT_FINGER_DOWN && ignoredTouches.Contains(fingerId))
            {
                if (eventType == SDL_EventType.SDL_EVENT_FINGER_UP)
                {
                    ignoredTouches.Remove(fingerId);
                }

                return;
            }

            if (eventType == SDL_EventType.SDL_EVENT_FINGER_DOWN && activeTouches.Count == 0)
            {
                OnWindowLeave();
            }

            InputPoint position = new(Math.Clamp(fingerEvent.x, 0f, 1f) * drawableWidth, Math.Clamp(fingerEvent.y, 0f, 1f) * drawableHeight);
            switch (eventType)
            {
                case SDL_EventType.SDL_EVENT_FINGER_DOWN:
                    BeginTouch(fingerId, position);
                    break;
                case SDL_EventType.SDL_EVENT_FINGER_MOTION:
                    MoveTouch(fingerId, position);
                    break;
                case SDL_EventType.SDL_EVENT_FINGER_UP:
                    EndTouch(fingerId, position, InputTouchState.Released);
                    break;
            }
        }

        public void InitializeGameControllers()
        {
            int count;
            SDL_JoystickID* devices = SDL_GetGamepads(&count);
            if (devices == null)
            {
                return;
            }

            try
            {
                for (int i = 0; i < count; i++)
                {
                    OpenGameController(devices[i]);
                }
            }
            finally { SDL_free(devices); }
        }

        public void OnControllerDevice(SDL_GamepadDeviceEvent deviceEvent, SDL_EventType eventType)
        {
            if (eventType == SDL_EventType.SDL_EVENT_GAMEPAD_ADDED)
            {
                OpenGameController(deviceEvent.which);
                return;
            }
            int id = (int)deviceEvent.which;
            if (!gameControllers.Remove(id, out nint handle))
            {
                return;
            }

            if (activeControllerId == id)
            {
                activeControllerId = null;
            }

            SDL_CloseGamepad((SDL_Gamepad*)handle);
        }

        private InputGamePadState ReadController(int id, SDL_Gamepad* controller)
        {
            InputGamePadButtons buttons = InputGamePadButtons.None;
            foreach (var (native, flag) in ButtonMap)
            {
                AddButton(native, flag);
            }

            SDL_GamepadType type = SDL_GetGamepadType(controller);
            string name = SDL_GetGamepadName(controller);
            int vendor = SDL_GetGamepadVendor(controller);
            int product = SDL_GetGamepadProduct(controller);
            bool nintendo = GamepadButtonMapping.IsNintendoLayout(name, vendor, product, type is SDL_GamepadType.SDL_GAMEPAD_TYPE_NINTENDO_SWITCH_PRO or SDL_GamepadType.SDL_GAMEPAD_TYPE_NINTENDO_SWITCH_JOYCON_LEFT or SDL_GamepadType.SDL_GAMEPAD_TYPE_NINTENDO_SWITCH_JOYCON_RIGHT or SDL_GamepadType.SDL_GAMEPAD_TYPE_NINTENDO_SWITCH_JOYCON_PAIR);
            buttons = GamepadButtonMapping.FromPositions(buttons, nintendo);
            return new InputGamePadState(id, buttons, new InputPoint(ReadAxis(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFTX), -ReadAxis(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFTY)), Math.Max(0f, ReadAxis(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFT_TRIGGER)), Math.Max(0f, ReadAxis(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHT_TRIGGER)), new InputPoint(ReadAxis(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHTX), -ReadAxis(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHTY)))
            {
                Type = type switch
                {
                    SDL_GamepadType.SDL_GAMEPAD_TYPE_NINTENDO_SWITCH_JOYCON_LEFT => InputGamePadType.JoyConLeft,
                    SDL_GamepadType.SDL_GAMEPAD_TYPE_NINTENDO_SWITCH_JOYCON_RIGHT => InputGamePadType.JoyConRight,
                    SDL_GamepadType.SDL_GAMEPAD_TYPE_NINTENDO_SWITCH_PRO or SDL_GamepadType.SDL_GAMEPAD_TYPE_NINTENDO_SWITCH_JOYCON_PAIR => InputGamePadType.Switch,
                    SDL_GamepadType.SDL_GAMEPAD_TYPE_PS3 or SDL_GamepadType.SDL_GAMEPAD_TYPE_PS4 or SDL_GamepadType.SDL_GAMEPAD_TYPE_PS5 => InputGamePadType.PlayStation,
                    _ => GamepadButtonMapping.Classify(name, vendor, product)
                }
            };
            void AddButton(SDL_GamepadButton nativeButton, InputGamePadButtons button)
            {
                if (SDL_GetGamepadButton(controller, nativeButton))
                {
                    buttons |= button;
                }
            }

            float ReadAxis(SDL_GamepadAxis axis)
            {
                short value = SDL_GetGamepadAxis(controller, axis);
                return value < 0 ? value / 32768f : value / 32767f;
            }
        }

        public void DisposeGameControllers()
        {
            foreach (nint controllerHandle in gameControllers.Values)
            {
                SDL_CloseGamepad((SDL_Gamepad*)controllerHandle);
            }

            gameControllers.Clear();
            activeControllerId = null;
        }

        private void OpenGameController(SDL_JoystickID id)
        {
            if (gameControllers.ContainsKey((int)id))
            {
                return;
            }

            SDL_Gamepad* controller = SDL_OpenGamepad(id);
            if (controller != null)
            {
                gameControllers.Add((int)id, (nint)controller);
            }
        }

        private void SetMousePosition(float logicalX, float logicalY)
        {
            CancelTouches();
            PublishMouse(mouse with { Position = ToDrawable(logicalX, logicalY) });
        }

        private InputPoint ToDrawable(float x, float y) => new(
            (int)Math.Round((double)x * drawableWidth / logicalWidth),
            (int)Math.Round((double)y * drawableHeight / logicalHeight));

        private void BeginTouch((SDL_TouchID, SDL_FingerID) fingerId, InputPoint position)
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

        private void MoveTouch((SDL_TouchID, SDL_FingerID) fingerId, InputPoint position)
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

        private void EndTouch((SDL_TouchID, SDL_FingerID) fingerId, InputPoint position, InputTouchState state)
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
            if (key == EngineKeyCode.Unknown || !(pressed ? physicalKeys.Add(symbol) : physicalKeys.Remove(symbol)))
            {
                return;
            }
            // Both sides of Control/Alt map to one logical key. Releasing either must preserve the other.
            pressedKeys.Clear();
            foreach (int held in physicalKeys)
            {
                var mapped = ToKeyCode(held);
                pressedKeys.Add(mapped);
                if (mapped is EngineKeyCode.LShift or EngineKeyCode.RShift)
                {
                    pressedKeys.Add(EngineKeyCode.Shift);
                }
            }
            pendingEvents.Enqueue(InputEvent.Keyboard(GetKeyboardState()));
        }

        private static EngineKeyCode ToKeyCode(int key)
        {
            SDL_Keycode sdlKey = (SDL_Keycode)key;
            if (sdlKey >= SDL_Keycode.SDLK_A && sdlKey <= SDL_Keycode.SDLK_Z)
            {
                return (EngineKeyCode)('A' + (key - (int)SDL_Keycode.SDLK_A));
            }

            if (sdlKey >= SDL_Keycode.SDLK_0 && sdlKey <= SDL_Keycode.SDLK_9)
            {
                return (EngineKeyCode)key;
            }

            return sdlKey switch
            {
                SDL_Keycode.SDLK_BACKSPACE => EngineKeyCode.Back,
                SDL_Keycode.SDLK_TAB => EngineKeyCode.Tab,
                SDL_Keycode.SDLK_RETURN => EngineKeyCode.Return,
                SDL_Keycode.SDLK_ESCAPE => EngineKeyCode.Escape,
                SDL_Keycode.SDLK_SPACE => EngineKeyCode.Space,
                SDL_Keycode.SDLK_DELETE => EngineKeyCode.Delete,
                SDL_Keycode.SDLK_LEFT => EngineKeyCode.Left,
                SDL_Keycode.SDLK_UP => EngineKeyCode.Up,
                SDL_Keycode.SDLK_RIGHT => EngineKeyCode.Right,
                SDL_Keycode.SDLK_DOWN => EngineKeyCode.Down,
                SDL_Keycode.SDLK_INSERT => EngineKeyCode.Insert,
                SDL_Keycode.SDLK_HOME => EngineKeyCode.Home,
                SDL_Keycode.SDLK_END => EngineKeyCode.End,
                SDL_Keycode.SDLK_PAGEUP => EngineKeyCode.Prior,
                SDL_Keycode.SDLK_PAGEDOWN => EngineKeyCode.Next,
                SDL_Keycode.SDLK_LSHIFT => EngineKeyCode.LShift,
                SDL_Keycode.SDLK_RSHIFT => EngineKeyCode.RShift,
                SDL_Keycode.SDLK_LCTRL => EngineKeyCode.Control,
                SDL_Keycode.SDLK_RCTRL => EngineKeyCode.Control,
                SDL_Keycode.SDLK_LALT => EngineKeyCode.Menu,
                SDL_Keycode.SDLK_RALT => EngineKeyCode.Menu,
                SDL_Keycode.SDLK_LGUI => EngineKeyCode.Lwin,
                SDL_Keycode.SDLK_RGUI => EngineKeyCode.Rwin,
                SDL_Keycode.SDLK_PAUSE => EngineKeyCode.Pause,
                SDL_Keycode.SDLK_CAPSLOCK => EngineKeyCode.Capital,
                SDL_Keycode.SDLK_NUMLOCKCLEAR => EngineKeyCode.Numlock,
                SDL_Keycode.SDLK_SCROLLLOCK => EngineKeyCode.Scroll,
                SDL_Keycode.SDLK_KP_0 => EngineKeyCode.Numpad0,
                SDL_Keycode.SDLK_KP_1 => EngineKeyCode.Numpad1,
                SDL_Keycode.SDLK_KP_2 => EngineKeyCode.Numpad2,
                SDL_Keycode.SDLK_KP_3 => EngineKeyCode.Numpad3,
                SDL_Keycode.SDLK_KP_4 => EngineKeyCode.Numpad4,
                SDL_Keycode.SDLK_KP_5 => EngineKeyCode.Numpad5,
                SDL_Keycode.SDLK_KP_6 => EngineKeyCode.Numpad6,
                SDL_Keycode.SDLK_KP_7 => EngineKeyCode.Numpad7,
                SDL_Keycode.SDLK_KP_8 => EngineKeyCode.Numpad8,
                SDL_Keycode.SDLK_KP_9 => EngineKeyCode.Numpad9,
                SDL_Keycode.SDLK_KP_MULTIPLY => EngineKeyCode.Multiply,
                SDL_Keycode.SDLK_KP_PLUS => EngineKeyCode.Add,
                SDL_Keycode.SDLK_KP_MINUS => EngineKeyCode.Subtract,
                SDL_Keycode.SDLK_KP_PERIOD => EngineKeyCode.Decimal,
                SDL_Keycode.SDLK_KP_DIVIDE => EngineKeyCode.Divide,
                SDL_Keycode.SDLK_KP_ENTER => EngineKeyCode.Return,
                SDL_Keycode.SDLK_F1 => EngineKeyCode.F1,
                SDL_Keycode.SDLK_F2 => EngineKeyCode.F2,
                SDL_Keycode.SDLK_F3 => EngineKeyCode.F3,
                SDL_Keycode.SDLK_F4 => EngineKeyCode.F4,
                SDL_Keycode.SDLK_F5 => EngineKeyCode.F5,
                SDL_Keycode.SDLK_F6 => EngineKeyCode.F6,
                SDL_Keycode.SDLK_F7 => EngineKeyCode.F7,
                SDL_Keycode.SDLK_F8 => EngineKeyCode.F8,
                SDL_Keycode.SDLK_F9 => EngineKeyCode.F9,
                SDL_Keycode.SDLK_F10 => EngineKeyCode.F10,
                SDL_Keycode.SDLK_F11 => EngineKeyCode.F11,
                SDL_Keycode.SDLK_F12 => EngineKeyCode.F12,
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
