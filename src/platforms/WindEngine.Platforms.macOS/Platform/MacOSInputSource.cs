namespace WindEngine.Platforms.macOS
{
    using AppKit;
    using Foundation;
    using System;
    using WindEngine;
    using System.Collections.Generic;

    public sealed class MacOSInputSource : IInputSource
    {
        private readonly MacOSGamepad gamepad = new();
        // 普通滚轮每次只滚动三分之一格；精确滚动每点对应 2 个游戏滚轮单位。
        private const int MouseWheelDelta = InputMouseState.WheelDeltaPerStep / 3;
        private const float PreciseMouseWheelScale = 2f;
        private readonly HashSet<KeyCode> pressedKeys = [];
        private readonly Dictionary<NSObject, TrackedTouch> activeTouches = [];
        private readonly List<InputTouch> stationaryTouches = [];
        private int nextTouchId = 1;
        // 保留两次逻辑采样之间的按下/松开，避免快速点击和快捷键被最终状态覆盖。
        private readonly Queue<InputMouseState> pendingMouseStates = new();
        private InputKeyboardState keyboardState = InputKeyboardState.Empty;
        private bool keyboardStateDirty;
        private int mouseX;
        private int mouseY;
        private bool leftButtonPressed;
        private bool rightButtonPressed;
        private bool middleButtonPressed;
        private bool xButton1Pressed;
        private bool xButton2Pressed;
        private int horizontalWheelValue;
        private int wheelValue;
        private float preciseHorizontalWheelRemainder;
        private float preciseWheelRemainder;
        private readonly Queue<InputEvent> pendingEvents = [];
        public bool SupportsOrderedInput => true;

        public bool TryDequeueInputEvent(out InputEvent inputEvent)
        {
            pendingMouseStates.Clear();
            return pendingEvents.TryDequeue(out inputEvent);
        }

        public int? MaximumTouchCount => null;
        public bool SupportsGamepadVibration => true;

        public GamepadCapabilities GetGamepadCapabilities(InputGamePadState pad) => gamepad.GetCapabilities(pad.DeviceId);
        public bool SetGamepadVibration(int id, float low, float high, TimeSpan duration) =>
            gamepad.SetVibration(id, low, high, duration);

        public void SetGamepadVibration(int deviceId, TimeSpan duration)
        {
            gamepad.SetVibration(deviceId, duration);
        }

        public InputGamePadState GetGamePadState()
        {
            return gamepad.GetState();
        }

        public InputGamePadPair GetGamePadPair() => gamepad.GetPair();
        public InputGamePadFrame GetGamePads() => gamepad.GetGamePads();
        public InputKeyboardState GetKeyboardState()
        {
            if (keyboardStateDirty)
            {
                keyboardState = pressedKeys.Count == 0 ? InputKeyboardState.Empty : new InputKeyboardState(pressedKeys);
                keyboardStateDirty = false;
            }

            return keyboardState;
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
            stationaryTouches.Clear();
            foreach (TrackedTouch touch in activeTouches.Values)
            {
                stationaryTouches.Add(new InputTouch(touch.Id, touch.Position, touch.Position, true, InputTouchState.Moved));
            }

            return stationaryTouches;
        }

        public void OnTouchBegan(NSObject identity, InputPoint position)
        {
            if (activeTouches.ContainsKey(identity))
            {
                return;
            }

            // 核心在处理 Touch 时取消鼠标拖动；同步清除平台按压，忽略稍后到达的旧 MouseUp。
            if (GetMouseState().AnyButtonPressed) pendingEvents.Enqueue(new InputEvent { Kind = InputEventKind.CancelMouse });
            leftButtonPressed = false;
            middleButtonPressed = xButton1Pressed = xButton2Pressed = false;
            rightButtonPressed = false;
            pendingMouseStates.Clear();
            TrackedTouch touch = new(nextTouchId++, position);
            activeTouches.Add(identity, touch);
            pendingEvents.Enqueue(InputEvent.Touch(new InputTouch(touch.Id, position, position, false, InputTouchState.Pressed)));
        }

        public void OnTouchMoved(NSObject identity, InputPoint position)
        {
            // 被鼠标接管、系统取消或失焦的旧手指，必须重新落指后才能参与。
            if (!activeTouches.TryGetValue(identity, out TrackedTouch? touch))
            {
                return;
            }

            InputPoint previous = touch.Position;
            touch.Position = position;
            pendingEvents.Enqueue(InputEvent.Touch(new InputTouch(touch.Id, position, previous, true, InputTouchState.Moved)));
        }

        public void OnTouchEnded(NSObject identity, InputPoint position)
        {
            if (activeTouches.Remove(identity, out TrackedTouch? touch))
            {
                pendingEvents.Enqueue(InputEvent.Touch(new InputTouch(touch.Id, position, touch.Position, true, InputTouchState.Released)));
            }
        }

        public void OnTouchCancelled(NSObject identity)
        {
            if (activeTouches.Remove(identity, out TrackedTouch? touch))
            {
                pendingEvents.Enqueue(InputEvent.Touch(new InputTouch(touch.Id, touch.Position, touch.Position, true, InputTouchState.Invalid)));
            }
        }

        public void CancelTouches()
        {
            if (activeTouches.Count == 0)
            {
                return;
            }

            // TouchesCanceled 取消整个游戏手势，平台同时丢弃整组触点。
            activeTouches.Clear();
            stationaryTouches.Clear();
            pendingEvents.Enqueue(InputEvent.Touch(new InputTouch(0, default, default, false, InputTouchState.CanceledAll)));
        }

        internal static InputPoint MapTouchPosition(double x, double y, double viewWidth, double viewHeight, double drawableWidth, double drawableHeight)
        {
            double scaleX = viewWidth > 0 ? drawableWidth / viewWidth : 1;
            double scaleY = viewHeight > 0 ? drawableHeight / viewHeight : 1;
            return new InputPoint((float)Math.Clamp(x * scaleX, 0, Math.Max(0, drawableWidth - 1)), (float)Math.Clamp(y * scaleY, 0, Math.Max(0, drawableHeight - 1)));
        }

        public void SetTouchDisplaySize(int width, int height)
        {
        }

        public void OnWindowLeave()
        {
            pendingMouseStates.Clear();
            pendingEvents.Clear();
            activeTouches.Clear();
            stationaryTouches.Clear();
            leftButtonPressed = false;
            middleButtonPressed = xButton1Pressed = xButton2Pressed = false;
            rightButtonPressed = false;
            if (pressedKeys.Count > 0)
            {
                pressedKeys.Clear();
                keyboardStateDirty = true;
            }

            pendingEvents.Enqueue(new InputEvent { Kind = InputEventKind.Reset, MouseState = GetMouseState() });
        }

        public void OnKeyDown(ushort keyCode, string? charactersIgnoringModifiers)
        {
            KeyCode key = ToKeyCode(keyCode, charactersIgnoringModifiers);
            if (key != KeyCode.Unknown)
            {
                SetKey(key, true);
            }
        }

        public void OnKeyUp(ushort keyCode, string? charactersIgnoringModifiers)
        {
            KeyCode key = ToKeyCode(keyCode, charactersIgnoringModifiers);
            if (key != KeyCode.Unknown)
            {
                SetKey(key, false);
            }
        }

        public void OnFlagsChanged(ushort keyCode, NSEventModifierMask modifierFlags)
        {
            UpdateAggregateModifier(KeyCode.Shift, modifierFlags, NSEventModifierMask.ShiftKeyMask);
            UpdateAggregateModifier(KeyCode.Control, modifierFlags, NSEventModifierMask.ControlKeyMask | NSEventModifierMask.CommandKeyMask);
            UpdateAggregateModifier(KeyCode.Menu, modifierFlags, NSEventModifierMask.AlternateKeyMask);
            UpdateAggregateModifier(KeyCode.Capital, modifierFlags, NSEventModifierMask.AlphaShiftKeyMask);
            KeyCode key = ToModifierKeyCode(keyCode);
            if (key == KeyCode.Unknown)
            {
                return;
            }

            NSEventModifierMask mask = key switch
            {
                KeyCode.LShift or KeyCode.RShift => NSEventModifierMask.ShiftKeyMask,
                KeyCode.Control => NSEventModifierMask.ControlKeyMask,
                KeyCode.Menu => NSEventModifierMask.AlternateKeyMask,
                KeyCode.Lwin or KeyCode.Rwin => NSEventModifierMask.CommandKeyMask,
                KeyCode.Capital => NSEventModifierMask.AlphaShiftKeyMask,
                _ => 0
            };
            SetKey(key, (modifierFlags & mask) != 0);
        }

        public void OnMouseMove(int x, int y)
        {
            // 悬停不抢占手指；实体鼠标点击或滚动时再接管。
            if (activeTouches.Count != 0)
            {
                return;
            }

            mouseX = x;
            mouseY = y;
            pendingEvents.Enqueue(InputEvent.Mouse(GetMouseState()));
        }

        public void OnMouseButton(int x, int y, bool rightButton, bool pressed)
            => OnMouseButton(x, y, rightButton ? UI.Input.UiPointerButton.Secondary : UI.Input.UiPointerButton.Primary, pressed);

        internal void OnMouseButton(int x, int y, UI.Input.UiPointerButton button, bool pressed)
        {
            if (pressed)
            {
                CancelTouches();
            }

            mouseX = x;
            mouseY = y;
            InputMouseState previous = GetMouseState();
            switch (button)
            {
                case UI.Input.UiPointerButton.Primary: leftButtonPressed = pressed; break;
                case UI.Input.UiPointerButton.Secondary: rightButtonPressed = pressed; break;
                case UI.Input.UiPointerButton.XButton1: xButton1Pressed = pressed; break;
                case UI.Input.UiPointerButton.XButton2: xButton2Pressed = pressed; break;
                case UI.Input.UiPointerButton.Middle: middleButtonPressed = pressed; break;
            }

            if (GetMouseState() != previous)
            {
                pendingMouseStates.Enqueue(GetMouseState());
                pendingEvents.Enqueue(InputEvent.Mouse(GetMouseState()));
            }
        }

        public void OnMouseWheel(float deltaY, bool hasPreciseScrollingDeltas) => OnMouseWheel(deltaY, 0, hasPreciseScrollingDeltas);

        internal void OnMouseWheel(float deltaY, float deltaX, bool precise)
        {
            if (deltaX == 0 && deltaY == 0) return;
            CancelTouches();
            int vertical = WheelDelta(deltaY, ref preciseWheelRemainder);
            int horizontal = WheelDelta(deltaX, ref preciseHorizontalWheelRemainder);
            if (horizontal == 0 && vertical == 0) return;
            wheelValue += vertical;
            horizontalWheelValue += horizontal;
            pendingMouseStates.Enqueue(GetMouseState());
            pendingEvents.Enqueue(InputEvent.Mouse(GetMouseState()));

            int WheelDelta(float delta, ref float remainder)
            {
                if (!precise) return Math.Sign(delta) * MouseWheelDelta;
                remainder += delta * PreciseMouseWheelScale;
                int whole = (int)Math.Truncate(remainder);
                remainder -= whole;
                return whole;
            }
        }

        private void SetKey(KeyCode key, bool pressed)
        {
            bool changed = pressed ? pressedKeys.Add(key) : pressedKeys.Remove(key);
            keyboardStateDirty |= changed;
            if (changed)
            {
                pendingEvents.Enqueue(InputEvent.Keyboard(new InputKeyboardState(pressedKeys)));
            }
        }

        private void UpdateAggregateModifier(KeyCode key, NSEventModifierMask flags, NSEventModifierMask mask)
        {
            SetKey(key, (flags & mask) != 0);
        }

        private static KeyCode ToModifierKeyCode(ushort keyCode)
        {
            return keyCode switch
            {
                54 => KeyCode.Rwin,
                55 => KeyCode.Lwin,
                56 => KeyCode.LShift,
                57 => KeyCode.Capital,
                58 => KeyCode.Menu,
                59 => KeyCode.Control,
                60 => KeyCode.RShift,
                61 => KeyCode.Menu,
                62 => KeyCode.Control,
                _ => KeyCode.Unknown
            };
        }

        private static KeyCode ToKeyCode(ushort keyCode, string? charactersIgnoringModifiers)
        {
            if (!string.IsNullOrEmpty(charactersIgnoringModifiers))
            {
                char c = char.ToUpperInvariant(charactersIgnoringModifiers[0]);
                if (c is >= 'A' and <= 'Z')
                {
                    return (KeyCode)c;
                }

                if (c is >= '0' and <= '9')
                {
                    return (KeyCode)c;
                }
            }

            return keyCode switch
            {
                36 => KeyCode.Return,
                48 => KeyCode.Tab,
                49 => KeyCode.Space,
                51 => KeyCode.Back,
                53 => KeyCode.Escape,
                56 => KeyCode.LShift,
                60 => KeyCode.RShift,
                57 => KeyCode.Capital,
                58 => KeyCode.Menu,
                61 => KeyCode.Menu,
                59 => KeyCode.Control,
                62 => KeyCode.Control,
                71 => KeyCode.Clear,
                76 => KeyCode.Return,
                82 => KeyCode.Numpad0,
                83 => KeyCode.Numpad1,
                84 => KeyCode.Numpad2,
                85 => KeyCode.Numpad3,
                86 => KeyCode.Numpad4,
                87 => KeyCode.Numpad5,
                88 => KeyCode.Numpad6,
                89 => KeyCode.Numpad7,
                91 => KeyCode.Numpad8,
                92 => KeyCode.Numpad9,
                65 => KeyCode.Decimal,
                67 => KeyCode.Multiply,
                69 => KeyCode.Add,
                75 => KeyCode.Divide,
                78 => KeyCode.Subtract,
                114 => KeyCode.Insert,
                115 => KeyCode.Home,
                116 => KeyCode.Prior,
                117 => KeyCode.Delete,
                119 => KeyCode.End,
                121 => KeyCode.Next,
                123 => KeyCode.Left,
                124 => KeyCode.Right,
                125 => KeyCode.Down,
                126 => KeyCode.Up,
                122 => KeyCode.F1,
                120 => KeyCode.F2,
                99 => KeyCode.F3,
                118 => KeyCode.F4,
                96 => KeyCode.F5,
                97 => KeyCode.F6,
                98 => KeyCode.F7,
                100 => KeyCode.F8,
                101 => KeyCode.F9,
                109 => KeyCode.F10,
                103 => KeyCode.F11,
                111 => KeyCode.F12,
                _ => KeyCode.Unknown
            };
        }

        private sealed class TrackedTouch(int id, InputPoint position)
        {
            public int Id { get; } = id;
            public InputPoint Position { get; set; } = position;
        }
    }
}
