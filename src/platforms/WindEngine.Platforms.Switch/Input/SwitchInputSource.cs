using WindEngine.App;
using WindEngine;
using System.Text;

namespace WindEngine.Platforms.Switch
{
    internal sealed unsafe class SwitchInputSource : IInputSource
    {
        private readonly Dictionary<int, InputPoint> previousTouches = new();
        private readonly Dictionary<int, InputPoint> currentTouches = new();
        private readonly List<InputTouch> touches = new(32);
        private readonly HashSet<int> ignoredTouches = new();
        private readonly Queue<InputMouseState> pendingMouseStates = new();
        private readonly HashSet<KeyCode> pressedKeys = new();
        private readonly ulong[] previousKeys = new ulong[4];
        private readonly StringBuilder pendingText = new();
        private readonly List<KeyCode> pendingKeyRepeats = new();
        private readonly Func<int, int, float, float, bool> vibrate;
        private readonly TimeProvider timeProvider;
        private InputGamePadState gamepad;
        private InputGamePadFrame additional;
        private readonly bool[] suppressed = [true, true, true, true];
        private readonly uint[] styles = new uint[InputGamePadFrame.Capacity];
        private uint controllerStyle;
        private InputKeyboardState keyboard = InputKeyboardState.Empty;
        private InputMouseState mouse;
        private int previousWheel;
        private int previousHorizontalWheel;
        private int horizontalWheelValue;
        private int consumedHorizontalWheel;
        private int wheelValue;
        private bool wheelInitialized;
        private int repeatKey;
        private long nextRepeat;
        private readonly HashSet<int> vibratingDevices = new();
        private int width = 1280;
        private int height = 720;
        private bool suppressUntilReleased;
        private bool cancelTouches;
        private bool previousMouseConnected;
        private int previousMouseX;
        private int previousMouseY;
        private uint previousMouseButtons;
        private uint ignoredMouseButtons;
        private int consumedWheelValue;
        public SwitchInputSource() : this((id, ms, low, high) => SwitchNative.SetMotors(id, ms, low, high) == 0, TimeProvider.System)
        {
        }

        internal SwitchInputSource(Action<int, int> vibrate, TimeProvider timeProvider)
            : this((id, ms, low, high) => { vibrate(id, ms); return true; }, timeProvider) { }

        private SwitchInputSource(Func<int, int, float, float, bool> vibrate, TimeProvider timeProvider)
        {
            this.vibrate = vibrate;
            this.timeProvider = timeProvider;
        }

        public int? MaximumTouchCount => 16;
        private GravityFilter gravity;
        private ulong gravitySampleNumber;
        private bool gravityActive;

        public System.Numerics.Vector3? GetGravity() => gravity.Value;

        internal void UpdateGravity(bool active, double timestamp)
        {
            if (!active)
            {
                if (gravityActive) SwitchNative.StopDeviceGravity();
                gravityActive = false;
                gravity = default;
                return;
            }

            gravityActive = true;
            if (SwitchNative.ReadDeviceGravity(out float x, out float y, out float z, out ulong sampleNumber) == 0)
            {
                gravity = default;
            }
            else if (!gravity.Value.HasValue || sampleNumber != gravitySampleNumber)
            {
                gravitySampleNumber = sampleNumber;
                gravity.Update(new System.Numerics.Vector3(x, y, z) * InputDispatcher.StandardGravity, timestamp, fused: false);
            }
        }

        // 当前宿主仅提供跨设备采样快照，不能推断同次采样内键鼠/触摸事件的先后。
        public bool SupportsOrderedInput => false;
        public bool SupportsGamepadVibration => true;
        internal bool MouseConnected { get; private set; }
        internal bool MouseAvailable { get; private set; }

        internal event Action<bool> MouseModeChanged;
        internal bool HardwareKeyboardUsed { get; private set; }
        internal bool HasTouchContacts => currentTouches.Count > 0;
        internal bool IsInputSuppressed => suppressUntilReleased;

        internal event Action<string> HardwareTextInput;
        internal event Action<KeyCode> HardwareKeyRepeat;
        public InputGamePadState GetGamePadState() => gamepad;
        public InputGamePadPair GetGamePadPair() => new(gamepad, additional[1]);
        public InputGamePadFrame GetGamePads() { additional[0] = gamepad; return additional; }
        public InputKeyboardState GetKeyboardState() => keyboard;
        public InputMouseState GetMouseState()
        {
            consumedWheelValue = mouse.ScrollWheelValue;
            consumedHorizontalWheel = mouse.HorizontalScrollWheelValue;
            return mouse;
        }

        public bool TryDequeueMouseState(out InputMouseState state)
        {
            if (!pendingMouseStates.TryDequeue(out state))
            {
                return false;
            }

            consumedWheelValue = state.ScrollWheelValue;
            consumedHorizontalWheel = state.HorizontalScrollWheelValue;
            return true;
        }

        public IReadOnlyList<InputTouch> GetTouchState() => touches;
        public GamepadCapabilities GetGamepadCapabilities(InputGamePadState pad)
        {
            bool single = pad.Type is InputGamePadType.JoyConLeft or InputGamePadType.JoyConRight;
            return new(true, pad.Type.ToString(), single ? GamepadRumble.SingleChannel : GamepadRumble.DualMotor,
                single ? null : (InputGamePadButtons)0xf3ff, single ? GamepadAxes.LeftStick | GamepadAxes.LeftTrigger | GamepadAxes.RightTrigger : GamepadAxes.All);
        }

        public void SetGamepadVibration(int id, TimeSpan duration) => SetGamepadVibration(id, 0.3f, 0.3f, duration);
        public bool SetGamepadVibration(int id, float low, float high, TimeSpan duration)
        {
            int ms = (int)Math.Clamp(Math.Ceiling(duration.TotalMilliseconds), 0, 5000);
            if (ms == 0) vibratingDevices.Remove(id);
            if (!vibrate(id, ms, low, high)) return false;
            if (ms > 0) vibratingDevices.Add(id);
            return true;
        }

        // Call after Application.Tick so modifier state and the focused text field are current.
        internal void PumpHardwareText()
        {
            if (pendingText.Length > 0)
            {
                string text = pendingText.ToString();
                pendingText.Clear();
                HardwareTextInput?.Invoke(text);
            }

            if (pendingKeyRepeats.Count > 0)
            {
                KeyCode[] keys = pendingKeyRepeats.ToArray();
                pendingKeyRepeats.Clear();
                foreach (KeyCode key in keys)
                {
                    HardwareKeyRepeat?.Invoke(key);
                }
            }
        }

        public void SetTouchDisplaySize(int width, int height)
        {
            this.width = Math.Max(1, width);
            this.height = Math.Max(1, height);
        }

        internal void SuppressUntilReleased()
        {
            suppressUntilReleased = true;
            Array.Fill(suppressed, true);
            additional = default;
            cancelTouches |= previousTouches.Count > 0;
            ClearMouseInput();
            pendingText.Clear();
            pendingKeyRepeats.Clear();
            repeatKey = 0;
            foreach (int id in vibratingDevices) vibrate(id, 0, 0, 0);
            vibratingDevices.Clear();
        }

        internal void UpdateAdditional(int slot, SwitchNative.InputSnapshot snapshot, bool active)
        {
            if (!active || styles[slot] != snapshot.ControllerStyle)
            {
                suppressed[slot] = true;
            }

            styles[slot] = snapshot.ControllerStyle;
            if (active && suppressed[slot] && AllReleased(snapshot))
            {
                suppressed[slot] = false;
            }

            additional[slot] = active && !suppressed[slot] && snapshot.Connected != 0 ? ReadGamePad(snapshot) : default;
        }

        internal void Update(SwitchNative.InputSnapshot snapshot, bool active)
        {
            if (gamepad.IsConnected && snapshot.Connected != 0 && controllerStyle != snapshot.ControllerStyle)
            {
                SuppressUntilReleased();
            }

            controllerStyle = snapshot.ControllerStyle;
            MouseConnected = active && snapshot.MouseConnected != 0;
            int wheelDelta = wheelInitialized ? unchecked(snapshot.MouseWheelValue - previousWheel) : 0;
            int horizontalDelta = wheelInitialized ? unchecked(snapshot.HorizontalMouseWheelValue - previousHorizontalWheel) : 0;
            previousHorizontalWheel = snapshot.HorizontalMouseWheelValue;
            previousWheel = snapshot.MouseWheelValue;
            wheelInitialized = true;
            if (!MouseConnected || !previousMouseConnected)
            {
                horizontalDelta = wheelDelta = 0;
            }

            // 连接及采样序号变化本身不是鼠标操作；后台也更新基线，避免恢复时重放。
            bool mouseActivity = MouseConnected && ((previousMouseConnected && (snapshot.MouseX != previousMouseX || snapshot.MouseY != previousMouseY)) || ((snapshot.MouseButtons ^ previousMouseButtons) & ~ignoredMouseButtons & 31) != 0 || (previousMouseConnected && (wheelDelta != 0 || horizontalDelta != 0)));
            previousMouseConnected = snapshot.MouseConnected != 0;
            previousMouseX = snapshot.MouseX;
            previousMouseY = snapshot.MouseY;
            previousMouseButtons = snapshot.MouseConnected != 0 ? snapshot.MouseButtons : 0;
            ignoredMouseButtons &= snapshot.MouseConnected != 0 ? snapshot.MouseButtons : 0;
            if (!active)
            {
                SuppressUntilReleased();
                gamepad = default;
                keyboard = InputKeyboardState.Empty;
                Array.Clear(previousKeys);
                touches.Clear();
                return;
            }

            if (suppressUntilReleased && AllReleased(snapshot))
            {
                suppressUntilReleased = false;
                mouseActivity = false;
            }

            bool accept = active && !suppressUntilReleased;
            UpdateKeyboard(snapshot, accept);
            UpdatePointer(snapshot, accept, mouseActivity, wheelDelta, horizontalDelta);
            gamepad = accept && snapshot.Connected != 0 ? ReadGamePad(snapshot) : default;

        }

        private void UpdatePointer(SwitchNative.InputSnapshot snapshot, bool accept, bool mouseActivity, int wheelDelta, int horizontalDelta)
        {
            touches.Clear();
            currentTouches.Clear();
            for (int i = 0; i < Math.Clamp(snapshot.TouchCount, 0, 16); i++)
            {
                int id = snapshot.Touches[i * 3] + 1;
                currentTouches[id] = new InputPoint(Math.Clamp(snapshot.Touches[i * 3 + 1], 0, 1279) * width / 1280f, Math.Clamp(snapshot.Touches[i * 3 + 2], 0, 719) * height / 720f);
            }

            ignoredTouches.IntersectWith(currentTouches.Keys);
            if (cancelTouches)
            {
                touches.Add(new InputTouch(0, default, default, false, InputTouchState.CanceledAll));
                previousTouches.Clear();
                ignoredTouches.UnionWith(currentTouches.Keys);
                cancelTouches = false;
            }

            if (!accept || !MouseConnected)
            {
                ClearMouseInput();
            }

            if (!accept)
            {
                return;
            }

            bool touchActivity = false;
            foreach (KeyValuePair<int, InputPoint> touch in currentTouches)
            {
                if (!ignoredTouches.Contains(touch.Key) && (!previousTouches.TryGetValue(touch.Key, out InputPoint previous) || previous != touch.Value))
                {
                    touchActivity = true;
                    break;
                }
            }

            // HID 快照无法比较两种设备事件的先后；同帧都有新操作时优先手指。
            if (touchActivity)
            {
                ClearMouseInput();
                ignoredMouseButtons |= snapshot.MouseButtons;
            }
            else if (mouseActivity)
            {
                if (!MouseAvailable && previousTouches.Count > 0)
                {
                    touches.Add(new InputTouch(0, default, default, false, InputTouchState.CanceledAll));
                    previousTouches.Clear();
                    // 被取消的手指必须抬起后才能重新接管，防止静止触点把模式切回去。
                    ignoredTouches.UnionWith(currentTouches.Keys);
                }

                SetMouseMode(true);
            }

            if (MouseAvailable)
            {
                horizontalWheelValue = unchecked(horizontalWheelValue + horizontalDelta);
                wheelValue = unchecked(wheelValue + wheelDelta);
                uint buttons = snapshot.MouseButtons & ~ignoredMouseButtons;
                InputMouseState next = new(new InputPoint(Math.Clamp(snapshot.MouseX, 0, 1279) * width / 1280f, Math.Clamp(snapshot.MouseY, 0, 719) * height / 720f), (buttons & 1) != 0 ? InputButtonState.Pressed : InputButtonState.Released, (buttons & 2) != 0 ? InputButtonState.Pressed : InputButtonState.Released, wheelValue)
                {
                    MiddleButton = (buttons & 4) != 0 ? InputButtonState.Pressed : default,
                    XButton1 = (buttons & 8) != 0 ? InputButtonState.Pressed : default,
                    XButton2 = (buttons & 16) != 0 ? InputButtonState.Pressed : default,
                    HorizontalScrollWheelValue = horizontalWheelValue
                };
                if ((next with { Position = mouse.Position }) != mouse)
                {
                    // 取消触摸的这一帧核心暂不读取鼠标，保留边沿直到下一帧消费。
                    pendingMouseStates.Enqueue(next);
                }

                mouse = next;
                return;
            }

            foreach (KeyValuePair<int, InputPoint> touch in currentTouches)
            {
                if (ignoredTouches.Contains(touch.Key))
                {
                    continue;
                }

                bool existed = previousTouches.TryGetValue(touch.Key, out InputPoint previous);
                touches.Add(new InputTouch(touch.Key, touch.Value, previous, existed, existed ? InputTouchState.Moved : InputTouchState.Pressed));
            }

            foreach (KeyValuePair<int, InputPoint> previous in previousTouches)
            {
                if (!currentTouches.ContainsKey(previous.Key))
                {
                    touches.Add(new InputTouch(previous.Key, previous.Value, previous.Value, true, InputTouchState.Released));
                }
            }

            previousTouches.Clear();
            foreach (KeyValuePair<int, InputPoint> current in currentTouches)
            {
                if (!ignoredTouches.Contains(current.Key))
                {
                    previousTouches.Add(current.Key, current.Value);
                }
            }
        }

        private void ClearMouseInput()
        {
            pendingMouseStates.Clear();
            wheelValue = consumedWheelValue;
            horizontalWheelValue = consumedHorizontalWheel;
            mouse = new InputMouseState(new InputPoint(-1, -1), InputButtonState.Released, InputButtonState.Released, wheelValue) { HorizontalScrollWheelValue = horizontalWheelValue };
            SetMouseMode(false);
        }

        private void SetMouseMode(bool enabled)
        {
            if (MouseAvailable == enabled)
            {
                return;
            }

            MouseAvailable = enabled;
            MouseModeChanged?.Invoke(enabled);
        }

        private static float Normalize(int value) => Math.Clamp(value / 32767f, -1f, 1f);
        private static bool AllReleased(SwitchNative.InputSnapshot snapshot)
        {
            if (snapshot.Buttons != 0 || snapshot.TouchCount != 0 || (snapshot.MouseConnected != 0 && snapshot.MouseButtons != 0) || (snapshot.KeyboardModifiers & 0x1f) != 0)
            {
                return false;
            }

            for (int i = 0; i < 4; i++)
            {
                if (snapshot.KeyboardKeys[i] != 0)
                {
                    return false;
                }
            }

            return true;
        }

        private void UpdateKeyboard(SwitchNative.InputSnapshot snapshot, bool accept)
        {
            pressedKeys.Clear();
            long now = timeProvider.GetTimestamp();
            ulong modifiers = snapshot.KeyboardModifiers;
            if (IsHeld(snapshot, 224) || IsHeld(snapshot, 228))
            {
                modifiers |= 1;
            }

            if (IsHeld(snapshot, 225) || IsHeld(snapshot, 229))
            {
                modifiers |= 2;
            }

            if (IsHeld(snapshot, 226))
            {
                modifiers |= 4;
            }

            if (IsHeld(snapshot, 230))
            {
                modifiers |= 8;
            }

            if (IsHeld(snapshot, 227) || IsHeld(snapshot, 231))
            {
                modifiers |= 16;
            }

            if (!accept)
            {
                repeatKey = 0;
            }

            if (accept)
            {
                // Keep modifier presses ahead of shortcuts even when they arrive in one snapshot.
                if ((modifiers & 1) != 0)
                {
                    pressedKeys.Add(KeyCode.Control);
                }

                if ((modifiers & 2) != 0)
                {
                    pressedKeys.Add(KeyCode.Shift);
                }
            }

            for (int scan = 0; scan < 256; scan++)
            {
                bool held = (snapshot.KeyboardKeys[scan / 64] & (1UL << (scan & 63))) != 0;
                bool wasHeld = (previousKeys[scan / 64] & (1UL << (scan & 63))) != 0;
                if (held)
                {
                    HardwareKeyboardUsed = true;
                }

                if (!held || !accept)
                {
                    continue;
                }

                KeyCode key = MapKey(scan, modifiers);
                if (key != KeyCode.Unknown)
                {
                    pressedKeys.Add(key);
                }

                char character = TranslateCharacter(scan, modifiers);
                if (!wasHeld && (character != '\0' || IsRepeatableEditingKey(key)))
                {
                    if (character != '\0')
                    {
                        pendingText.Append(character);
                    }

                    repeatKey = scan;
                    nextRepeat = now + timeProvider.TimestampFrequency / 2;
                }
            }

            if (accept)
            {
                // HID reports these both as usages and aggregate modifier bits. Keep either representation usable.
                if ((modifiers & 1) != 0)
                {
                    pressedKeys.Add(KeyCode.Control);
                }

                if ((modifiers & 2) != 0 || pressedKeys.Contains(KeyCode.LShift) || pressedKeys.Contains(KeyCode.RShift))
                {
                    pressedKeys.Add(KeyCode.Shift);
                }

                if ((modifiers & 12) != 0)
                {
                    pressedKeys.Add(KeyCode.Menu);
                }

                if ((modifiers & 16) != 0 && !pressedKeys.Contains(KeyCode.Rwin))
                {
                    pressedKeys.Add(KeyCode.Lwin);
                }

                if (repeatKey != 0)
                {
                    if ((snapshot.KeyboardKeys[repeatKey / 64] & (1UL << (repeatKey & 63))) == 0)
                    {
                        repeatKey = 0;
                    }
                    else if (now >= nextRepeat)
                    {
                        char character = TranslateCharacter(repeatKey, modifiers);
                        if (character != '\0')
                        {
                            pendingText.Append(character);
                        }
                        else
                        {
                            KeyCode key = MapKey(repeatKey, modifiers);
                            if (IsRepeatableEditingKey(key))
                            {
                                pendingKeyRepeats.Add(key);
                            }
                        }

                        nextRepeat = now + timeProvider.TimestampFrequency / 20;
                    }
                }
            }

            for (int i = 0; i < 4; i++)
            {
                previousKeys[i] = snapshot.KeyboardKeys[i];
            }

            if (!pressedKeys.SetEquals(keyboard.PressedKeys))
            {
                keyboard = pressedKeys.Count > 0 ? new InputKeyboardState(pressedKeys) : InputKeyboardState.Empty;
            }
        }

        private static bool IsHeld(SwitchNative.InputSnapshot snapshot, int scan) => (snapshot.KeyboardKeys[scan / 64] & (1UL << (scan & 63))) != 0;
        private static bool IsRepeatableEditingKey(KeyCode key) => key is KeyCode.Back or KeyCode.Delete or KeyCode.Left or KeyCode.Right or KeyCode.Up or KeyCode.Down or KeyCode.Home or KeyCode.End;
        internal static KeyCode MapKey(int scan, ulong modifiers = 1UL << 10)
        {
            if (scan is >= 4 and <= 29)
            {
                return (KeyCode)('A' + scan - 4);
            }

            if (scan is >= 30 and <= 38)
            {
                return (KeyCode)('1' + scan - 30);
            }

            if (scan is >= 58 and <= 69)
            {
                return KeyCode.F1 + scan - 58;
            }

            if (scan is >= 89 and <= 99 && (modifiers & (1UL << 10)) == 0)
            {
                return scan switch
                {
                    89 => KeyCode.End,
                    90 => KeyCode.Down,
                    91 => KeyCode.Next,
                    92 => KeyCode.Left,
                    93 => KeyCode.Clear,
                    94 => KeyCode.Right,
                    95 => KeyCode.Home,
                    96 => KeyCode.Up,
                    97 => KeyCode.Prior,
                    98 => KeyCode.Insert,
                    99 => KeyCode.Delete,
                    _ => KeyCode.Unknown
                };
            }

            if (scan is >= 89 and <= 97)
            {
                return KeyCode.Numpad1 + scan - 89;
            }

            if (scan is >= 104 and <= 115)
            {
                return KeyCode.F13 + scan - 104;
            }

            return scan switch
            {
                39 => (KeyCode)'0',
                40 or 88 => KeyCode.Return,
                41 => KeyCode.Escape,
                42 => KeyCode.Back,
                43 => KeyCode.Tab,
                44 => KeyCode.Space,
                45 => (KeyCode)189,
                46 or 103 => (KeyCode)187,
                47 => (KeyCode)219,
                48 => (KeyCode)221,
                49 or 137 => (KeyCode)220,
                50 => (KeyCode)222,
                51 => (KeyCode)186,
                52 => (KeyCode)222,
                53 => (KeyCode)192,
                54 => (KeyCode)188,
                55 => (KeyCode)190,
                56 => (KeyCode)191,
                57 => KeyCode.Capital,
                70 => KeyCode.Snapshot,
                71 => KeyCode.Scroll,
                72 => KeyCode.Pause,
                73 => KeyCode.Insert,
                74 => KeyCode.Home,
                75 => KeyCode.Prior,
                76 => KeyCode.Delete,
                77 => KeyCode.End,
                78 => KeyCode.Next,
                79 => KeyCode.Right,
                80 => KeyCode.Left,
                81 => KeyCode.Down,
                82 => KeyCode.Up,
                83 => KeyCode.Numlock,
                84 => KeyCode.Divide,
                85 => KeyCode.Multiply,
                86 => KeyCode.Subtract,
                87 => KeyCode.Add,
                98 => KeyCode.Numpad0,
                99 => KeyCode.Decimal,
                100 or 135 => (KeyCode)226,
                101 => KeyCode.Apps,
                133 or 140 => KeyCode.Separator,
                136 or 144 or 146 or 147 => KeyCode.Kana,
                138 => KeyCode.Convert,
                139 => KeyCode.Nonconvert,
                145 => KeyCode.Hanja,
                148 => KeyCode.Modechange,
                224 or 228 => KeyCode.Control,
                225 => KeyCode.LShift,
                229 => KeyCode.RShift,
                226 or 230 => KeyCode.Menu,
                227 => KeyCode.Lwin,
                231 => KeyCode.Rwin,
                _ => KeyCode.Unknown
            };
        }

        // libnx exposes physical usages, not an IME/layout service. Non-US text uses swkbd.
        // Editing commands remain KeyDown events; emitting Backspace/Return here would apply them twice.
        internal static char TranslateCharacter(int scan, ulong modifiers)
        {
            if ((modifiers & 0x1d) != 0)
            {
                return '\0';
            } // Ctrl, Alt and GUI are shortcuts.

            bool shift = (modifiers & 2) != 0;
            if (scan is >= 4 and <= 29)
            {
                bool upper = shift ^ ((modifiers & (1UL << 8)) != 0);
                return (char)((upper ? 'A' : 'a') + scan - 4);
            }

            if (scan is >= 30 and <= 39)
            {
                return (shift ? "!@#$%^&*()" : "1234567890")[scan - 30];
            }

            if (scan is >= 89 and <= 99 && (modifiers & (1UL << 10)) != 0)
            {
                return "1234567890."[scan - 89];
            }

            return scan switch
            {
                44 => ' ',
                45 => shift ? '_' : '-',
                46 => shift ? '+' : '=',
                47 => shift ? '{' : '[',
                48 => shift ? '}' : ']',
                49 or 100 => shift ? '|' : '\\',
                50 => shift ? '~' : '#',
                51 => shift ? ':' : ';',
                52 => shift ? '"' : '\'',
                53 => shift ? '~' : '`',
                54 => shift ? '<' : ',',
                55 => shift ? '>' : '.',
                56 => shift ? '?' : '/',
                84 => '/',
                85 => '*',
                86 => '-',
                87 => '+',
                103 => '=',
                133 or 140 => ',',
                _ => '\0'
            };
        }

        private static InputGamePadState ReadGamePad(SwitchNative.InputSnapshot snapshot)
        {
            InputGamePadState state = new(snapshot.DeviceId, MapButtons(snapshot.Buttons), new InputPoint(Normalize(snapshot.LeftX), Normalize(snapshot.LeftY)), (snapshot.Buttons & (1UL << 8)) != 0 ? 1f : 0f, (snapshot.Buttons & (1UL << 9)) != 0 ? 1f : 0f, new InputPoint(Normalize(snapshot.RightX), Normalize(snapshot.RightY)));
            // libnx 返回未旋转的 JoyLeft/JoyRight；完整手柄保持实体 A/B，X/Y 按素材顺序。
            // HidNpadStyleTag: JoyLeft = BIT(3)，JoyRight = BIT(4)；BIT(5) 是 GameCube。
            if (snapshot.ControllerStyle is (1U << 3) or (1U << 4))
            {
                bool isLeft = snapshot.ControllerStyle == (1U << 3);
                int railOffset = isLeft ? 24 : 26;
                return GamepadButtonMapping.FromNintendoJoyCon(state, isLeft, (snapshot.Buttons & (1UL << railOffset)) != 0, (snapshot.Buttons & (1UL << (railOffset + 1))) != 0);
            }

            return state with
            {
                Buttons = GamepadButtonMapping.FromNintendoLabels(state.Buttons),
                Type = InputGamePadType.Switch
            };
        }

        private static InputGamePadButtons MapButtons(ulong buttons)
        {
            InputGamePadButtons mapped = InputGamePadButtons.None;
            if ((buttons & (1UL << 4)) != 0) mapped |= InputGamePadButtons.LeftStick;
            if ((buttons & (1UL << 5)) != 0) mapped |= InputGamePadButtons.RightStick;
            // 原始 Nintendo 字母；ReadGamePad 再按握持方式转换到素材顺序。
            if ((buttons & (1UL << 0)) != 0)
            {
                mapped |= InputGamePadButtons.A;
            }

            if ((buttons & (1UL << 1)) != 0)
            {
                mapped |= InputGamePadButtons.B;
            }

            if ((buttons & (1UL << 2)) != 0)
            {
                mapped |= InputGamePadButtons.X;
            }

            if ((buttons & (1UL << 3)) != 0)
            {
                mapped |= InputGamePadButtons.Y;
            }

            if ((buttons & (1UL << 6)) != 0)
            {
                mapped |= InputGamePadButtons.LeftShoulder;
            }

            if ((buttons & (1UL << 7)) != 0)
            {
                mapped |= InputGamePadButtons.RightShoulder;
            }

            if ((buttons & (1UL << 10)) != 0)
            {
                mapped |= InputGamePadButtons.Start;
            }

            if ((buttons & (1UL << 11)) != 0)
            {
                mapped |= InputGamePadButtons.Back;
            }

            if ((buttons & (1UL << 12)) != 0)
            {
                mapped |= InputGamePadButtons.DPadLeft;
            }

            if ((buttons & (1UL << 13)) != 0)
            {
                mapped |= InputGamePadButtons.DPadUp;
            }

            if ((buttons & (1UL << 14)) != 0)
            {
                mapped |= InputGamePadButtons.DPadRight;
            }

            if ((buttons & (1UL << 15)) != 0)
            {
                mapped |= InputGamePadButtons.DPadDown;
            }

            return mapped;
        }
    }
}
