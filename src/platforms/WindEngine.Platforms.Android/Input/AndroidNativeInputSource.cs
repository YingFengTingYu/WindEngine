using global::Android.Views;
using System;
using System.Collections.Generic;

namespace WindEngine.Platforms.Android
{
    internal sealed class AndroidNativeInputSource : IInputSource
    {
        private readonly Lock sync = new();
        private readonly AndroidGamepad gamepad = new();
        private readonly Dictionary<int, TrackedTouch> activeTouches = [];
        private readonly HashSet<KeyCode> pressedKeys = [];
        private readonly List<InputTouch> pendingTouches = [];
        private readonly Queue<InputMouseState> pendingMouseStates = [];
        private InputPoint lastPointerPosition;
        private InputButtonState leftMouseButton;
        private InputButtonState rightMouseButton;
        private int mouseScrollWheelValue;
        private int horizontalWheelValue;
        private MotionEventButtonState extraMouseButtons;
        private int touchDisplayWidth = 800;
        private int touchDisplayHeight = 600;
        private bool leftControlPressed;
        private bool rightControlPressed;
        private bool leftMenuPressed;
        private bool rightMenuPressed;
        private bool penContact;
        private readonly HashSet<int> ignoredTouches = [];
        private readonly Queue<InputEvent> pendingEvents = [];
        private bool orderedInputActive;
        public bool SupportsOrderedInput => true;

        public bool TryDequeueInputEvent(out InputEvent inputEvent)
        {
            lock (sync)
            {
                pendingMouseStates.Clear();
                orderedInputActive = true;
                pendingTouches.Clear();
                return pendingEvents.TryDequeue(out inputEvent);
            }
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
        internal AndroidGravityInput GravityInput { get; set; }
        public System.Numerics.Vector3? GetGravity() => GravityInput?.Read();
        public bool SupportsGamepadVibration => true;

        public GamepadCapabilities GetGamepadCapabilities(InputGamePadState pad) => AndroidGamepad.Describe(pad);
        public bool SetGamepadVibration(int id, float low, float high, TimeSpan duration) => gamepad.SetVibration(id, low, high, duration);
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
            lock (sync)
            {
                return new InputKeyboardState(pressedKeys);
            }
        }

        private InputButtonState Button(MotionEventButtonState button) =>
            (extraMouseButtons & button) != 0 ? InputButtonState.Pressed : InputButtonState.Released;

        public InputMouseState GetMouseState()
        {
            lock (sync)
            {
                return new InputMouseState(lastPointerPosition, leftMouseButton, rightMouseButton, mouseScrollWheelValue)
                {
                    MiddleButton = Button(MotionEventButtonState.Tertiary),
                    XButton1 = Button(MotionEventButtonState.Back),
                    XButton2 = Button(MotionEventButtonState.Forward),
                    HorizontalScrollWheelValue = horizontalWheelValue
                };
            }
        }

        public bool TryDequeueMouseState(out InputMouseState state)
        {
            lock (sync)
            {
                return pendingMouseStates.TryDequeue(out state);
            }
        }

        public void ClearMouseState()
        {
            lock (sync)
            {
                pendingEvents.Enqueue(new InputEvent { Kind = InputEventKind.CancelMouse });
                pendingMouseStates.Clear();
                leftMouseButton = InputButtonState.Released;
                rightMouseButton = InputButtonState.Released;
                extraMouseButtons = 0;
                penContact = false;
            }
        }

        public IReadOnlyList<InputTouch> GetTouchState()
        {
            lock (sync)
            {
                // 分发结束后新到达的事件留给下一轮，快照不能抢在它们前面移动触点。
                if (orderedInputActive && pendingEvents.Count > 0)
                {
                    return Array.Empty<InputTouch>();
                }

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

                InputTouch[] stationarySnapshot = new InputTouch[activeTouches.Count];
                int index = 0;
                foreach (TrackedTouch touch in activeTouches.Values)
                {
                    stationarySnapshot[index++] = new InputTouch(touch.InputTouchId, touch.Position, touch.Position, true, InputTouchState.Moved);
                }

                return stationarySnapshot;
            }
        }

        public void SetTouchDisplaySize(int width, int height)
        {
            lock (sync)
            {
                touchDisplayWidth = width;
                touchDisplayHeight = height;
            }
        }

        public void OnTouchEvent(MotionEvent e)
        {
            lock (sync)
            {
                int mousePointerIndex = GetMousePointerIndex(e);
                if (mousePointerIndex >= 0)
                {
                    CancelTouches();
                    UpdateMouseState(e, mousePointerIndex);
                    return;
                }

                if (activeTouches.Count == 0 && e.ActionMasked is not (MotionEventActions.Down or MotionEventActions.PointerDown))
                {
                    if (e.ActionMasked is MotionEventActions.Up or MotionEventActions.PointerUp && e.PointerCount > 0)
                    {
                        ignoredTouches.Remove(e.GetPointerId(Math.Clamp(e.ActionIndex, 0, e.PointerCount - 1)));
                    }

                    return;
                }

                ClearMouseState();
                if (e.PointerCount <= 0)
                {
                    return;
                }

                int actionIndex = Math.Clamp(e.ActionIndex, 0, e.PointerCount - 1);
                switch (e.ActionMasked)
                {
                    case MotionEventActions.Down:
                    case MotionEventActions.PointerDown:
                        QueueMovedPointers(e, actionIndex);
                        BeginTouch(e.GetPointerId(actionIndex), GetPointerPosition(e, actionIndex));
                        break;
                    case MotionEventActions.Move:
                        QueueMovedPointers(e, -1);
                        break;
                    case MotionEventActions.Up:
                    case MotionEventActions.PointerUp:
                        QueueMovedPointers(e, actionIndex);
                        EndTouch(e.GetPointerId(actionIndex), GetPointerPosition(e, actionIndex), InputTouchState.Released);
                        break;
                    case MotionEventActions.Cancel:
                        CancelTouches();
                        break;
                }
            }
        }

        public bool OnGenericMotionEvent(MotionEvent e)
        {
            if (gamepad.HandleMotion(e))
            {
                return true;
            }

            lock (sync)
            {
                int mousePointerIndex = GetMousePointerIndex(e);
                if (mousePointerIndex >= 0)
                {
                    CancelTouches();
                    UpdateMouseState(e, mousePointerIndex);
                    return true;
                }

                return false;
            }
        }

        public bool OnGamepadKeyEvent(KeyEvent e, bool pressed)
        {
            return gamepad.HandleKey(e, pressed);
        }

        public KeyCode OnKeyEvent(Keycode keycode, bool pressed)
        {
            lock (sync)
            {
                KeyCode key = ToKeyCode(keycode);
                if (key == KeyCode.Unknown)
                {
                    return KeyCode.Unknown;
                }

                if (UpdateAggregateModifier(keycode, pressed))
                {
                    pendingEvents.Enqueue(InputEvent.Keyboard(new InputKeyboardState(pressedKeys)));
                    return key;
                }

                if (pressed)
                {
                    pressedKeys.Add(key);
                    AddAggregateModifier(key);
                }
                else
                {
                    pressedKeys.Remove(key);
                    RemoveAggregateModifier(key);
                }

                pendingEvents.Enqueue(InputEvent.Keyboard(new InputKeyboardState(pressedKeys)));
                return key;
            }
        }

        public void ClearKeys()
        {
            gamepad.Clear();
            lock (sync)
            {
                leftControlPressed = false;
                rightControlPressed = false;
                leftMenuPressed = false;
                rightMenuPressed = false;
                pressedKeys.Clear();
                pendingEvents.Enqueue(InputEvent.Keyboard(InputKeyboardState.Empty));
            }
        }

        public void ResetInput()
        {
            lock (sync)
            {
                ClearKeys();
                ClearMouseState();
                CancelTouches();
                pendingEvents.Clear();
                pendingEvents.Enqueue(new InputEvent { Kind = InputEventKind.Reset, MouseState = GetMouseState() });
            }
        }

        private void QueueMovedPointers(MotionEvent e, int excludedPointerIndex)
        {
            for (int i = 0; i < e.PointerCount; i++)
            {
                if (i == excludedPointerIndex)
                {
                    continue;
                }

                MoveTouch(e.GetPointerId(i), GetPointerPosition(e, i));
            }
        }

        private void BeginTouch(int pointerId, InputPoint position)
        {
            ignoredTouches.Remove(pointerId);
            lastPointerPosition = position;
            TrackedTouch touch = new(pointerId, position);
            activeTouches[pointerId] = touch;
            QueueTouch(new InputTouch(touch.InputTouchId, position, position, false, InputTouchState.Pressed));
        }

        private void MoveTouch(int pointerId, InputPoint position)
        {
            if (ignoredTouches.Contains(pointerId))
            {
                return;
            }

            lastPointerPosition = position;
            if (!activeTouches.TryGetValue(pointerId, out TrackedTouch touch))
            {
                BeginTouch(pointerId, position);
                return;
            }

            InputPoint previousPosition = touch.Position;
            touch.Position = position;
            QueueTouch(new InputTouch(touch.InputTouchId, position, previousPosition, true, InputTouchState.Moved));
        }

        private void EndTouch(int pointerId, InputPoint position, InputTouchState state)
        {
            if (ignoredTouches.Remove(pointerId))
            {
                return;
            }

            lastPointerPosition = position;
            if (!activeTouches.Remove(pointerId, out TrackedTouch touch))
            {
                QueueTouch(new InputTouch(ToInputTouchId(pointerId), position, position, false, state));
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

        private InputPoint GetPointerPosition(MotionEvent e, int pointerIndex)
        {
            return new InputPoint(Clamp(e.GetX(pointerIndex), touchDisplayWidth), Clamp(e.GetY(pointerIndex), touchDisplayHeight));
        }

        internal static bool IsMouseInput(MotionEvent e)
        {
            return e.IsFromSource(InputSourceType.Mouse) || GetMousePointerIndex(e) >= 0;
        }

        private static int GetMousePointerIndex(MotionEvent e)
        {
            // 混合事件中笔不一定在索引 0；笔活动时优先使用笔，避免手掌驱动鼠标。
            for (int i = 0; i < e.PointerCount; i++)
            {
                if (e.GetToolType(i) is MotionEventToolType.Stylus or MotionEventToolType.Eraser)
                {
                    return i;
                }
            }

            return e.PointerCount > 0 && e.IsFromSource(InputSourceType.Mouse) ? 0 : -1;
        }

        private void UpdateMouseState(MotionEvent e, int pointerIndex)
        {
            InputMouseState previous = GetMouseState();
            if (e.ActionMasked == MotionEventActions.Cancel)
            {
                pendingMouseStates.Clear();
                lastPointerPosition = new InputPoint(-1, -1);
                if (GetMouseState().AnyButtonPressed)
                {
                    pendingMouseStates.Enqueue(GetMouseState());
                    leftMouseButton = InputButtonState.Released;
                    rightMouseButton = InputButtonState.Released;
                extraMouseButtons = 0;
                    pendingMouseStates.Enqueue(GetMouseState());
                }

                penContact = false;
                pendingEvents.Enqueue(new InputEvent { Kind = InputEventKind.CancelMouse });
                return;
            }

            lastPointerPosition = GetPointerPosition(e, pointerIndex);
            MotionEventToolType toolType = e.GetToolType(pointerIndex);
            bool pen = toolType is MotionEventToolType.Stylus or MotionEventToolType.Eraser;
            if (pen)
            {
                switch (e.ActionMasked)
                {
                    case MotionEventActions.Down:
                    case MotionEventActions.PointerDown:
                        if (e.ActionIndex == pointerIndex)
                        {
                            penContact = true;
                        }

                        break;
                    case MotionEventActions.Move:
                        penContact = true;
                        break;
                    case MotionEventActions.Up:
                    case MotionEventActions.PointerUp:
                        if (e.ActionIndex == pointerIndex)
                        {
                            penContact = false;
                        }

                        break;
                    case MotionEventActions.HoverEnter:
                    case MotionEventActions.HoverMove:
                    case MotionEventActions.HoverExit:
                        penContact = false;
                        break;
                }
            }

            // 笔尖接触不设置 BUTTON_PRIMARY，需要从接触阶段合成左键；橡皮擦不点击。
            extraMouseButtons = pen || e.ActionMasked == MotionEventActions.HoverExit ? 0 : e.ButtonState;
            leftMouseButton = (pen ? penContact && toolType != MotionEventToolType.Eraser : (e.ButtonState & MotionEventButtonState.Primary) != 0) ? InputButtonState.Pressed : InputButtonState.Released;
            rightMouseButton = (e.ButtonState & (MotionEventButtonState.Secondary | (pen ? MotionEventButtonState.StylusPrimary : 0))) != 0 && e.ActionMasked != MotionEventActions.HoverExit ? InputButtonState.Pressed : InputButtonState.Released;
            if (e.ActionMasked == MotionEventActions.Scroll)
            {
                horizontalWheelValue += (int)Math.Round(e.GetAxisValue(Axis.Hscroll) * InputMouseState.WheelDeltaPerStep);
                mouseScrollWheelValue += Math.Sign(e.GetAxisValue(Axis.Vscroll)) * InputMouseState.WheelDeltaPerStep;
            }

            if (GetMouseState() != previous)
            {
                pendingMouseStates.Enqueue(GetMouseState());
            }

            pendingEvents.Enqueue(InputEvent.Mouse(GetMouseState()));
        }

        private static float Clamp(float value, int upperBound)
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

        private static int ToInputTouchId(int pointerId)
        {
            return pointerId >= 0 ? pointerId + 1 : pointerId - 1;
        }

        private void AddAggregateModifier(KeyCode key)
        {
            if (key == KeyCode.LShift || key == KeyCode.RShift)
            {
                pressedKeys.Add(KeyCode.Shift);
            }
        }

        private void RemoveAggregateModifier(KeyCode key)
        {
            if (key != KeyCode.LShift && key != KeyCode.RShift)
            {
                return;
            }

            if (!pressedKeys.Contains(KeyCode.LShift) && !pressedKeys.Contains(KeyCode.RShift))
            {
                pressedKeys.Remove(KeyCode.Shift);
            }
        }

        private bool UpdateAggregateModifier(Keycode keycode, bool pressed)
        {
            switch (keycode)
            {
                case Keycode.CtrlLeft:
                    leftControlPressed = pressed;
                    SetKeyState(KeyCode.Control, leftControlPressed || rightControlPressed);
                    return true;
                case Keycode.CtrlRight:
                    rightControlPressed = pressed;
                    SetKeyState(KeyCode.Control, leftControlPressed || rightControlPressed);
                    return true;
                case Keycode.AltLeft:
                    leftMenuPressed = pressed;
                    SetKeyState(KeyCode.Menu, leftMenuPressed || rightMenuPressed);
                    return true;
                case Keycode.AltRight:
                    rightMenuPressed = pressed;
                    SetKeyState(KeyCode.Menu, leftMenuPressed || rightMenuPressed);
                    return true;
                default:
                    return false;
            }
        }

        private void SetKeyState(KeyCode key, bool pressed)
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

        private static KeyCode ToKeyCode(Keycode keycode)
        {
            if (keycode >= Keycode.A && keycode <= Keycode.Z)
            {
                return (KeyCode)('A' + (keycode - Keycode.A));
            }

            if (keycode >= Keycode.Num0 && keycode <= Keycode.Num9)
            {
                return (KeyCode)('0' + (keycode - Keycode.Num0));
            }

            if (keycode >= Keycode.Numpad0 && keycode <= Keycode.Numpad9)
            {
                return (KeyCode)((int)KeyCode.Numpad0 + (keycode - Keycode.Numpad0));
            }

            if (keycode >= Keycode.F1 && keycode <= Keycode.F12)
            {
                return (KeyCode)((int)KeyCode.F1 + (keycode - Keycode.F1));
            }

            return keycode switch
            {
                Keycode.Del => KeyCode.Back,
                Keycode.Tab => KeyCode.Tab,
                Keycode.Enter => KeyCode.Return,
                Keycode.Escape => KeyCode.Escape,
                Keycode.Space => KeyCode.Space,
                Keycode.ForwardDel => KeyCode.Delete,
                Keycode.DpadLeft => KeyCode.Left,
                Keycode.DpadUp => KeyCode.Up,
                Keycode.DpadRight => KeyCode.Right,
                Keycode.DpadDown => KeyCode.Down,
                Keycode.Insert => KeyCode.Insert,
                Keycode.MoveHome => KeyCode.Home,
                Keycode.MoveEnd => KeyCode.End,
                Keycode.PageUp => KeyCode.Prior,
                Keycode.PageDown => KeyCode.Next,
                Keycode.ShiftLeft => KeyCode.LShift,
                Keycode.ShiftRight => KeyCode.RShift,
                Keycode.CtrlLeft => KeyCode.Control,
                Keycode.CtrlRight => KeyCode.Control,
                Keycode.AltLeft => KeyCode.Menu,
                Keycode.AltRight => KeyCode.Menu,
                Keycode.Break => KeyCode.Pause,
                Keycode.CapsLock => KeyCode.Capital,
                Keycode.NumLock => KeyCode.Numlock,
                Keycode.ScrollLock => KeyCode.Scroll,
                Keycode.NumpadMultiply => KeyCode.Multiply,
                Keycode.NumpadAdd => KeyCode.Add,
                Keycode.NumpadSubtract => KeyCode.Subtract,
                Keycode.NumpadDot => KeyCode.Decimal,
                Keycode.NumpadDivide => KeyCode.Divide,
                Keycode.NumpadEnter => KeyCode.Return,
                _ => KeyCode.Unknown
            };
        }

        private sealed class TrackedTouch
        {
            public TrackedTouch(int pointerId, InputPoint position)
            {
                PointerId = pointerId;
                InputTouchId = ToInputTouchId(pointerId);
                Position = position;
            }

            public int PointerId { get; }
            public int InputTouchId { get; }
            public InputPoint Position { get; set; }
        }
    }
}
