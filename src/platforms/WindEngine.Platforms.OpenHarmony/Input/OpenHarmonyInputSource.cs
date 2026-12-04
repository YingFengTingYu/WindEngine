using System;
using System.Collections.Generic;
using System.Threading;

namespace WindEngine.Platforms.OpenHarmony
{
    internal sealed class OpenHarmonyInputSource : IInputSource
    {
        private const int MaxNativeTouchPoints = 10;
        private readonly Lock stateLock = new();
        private readonly OpenHarmonyGamepad gamepad = new();
        private readonly Dictionary<int, TrackedTouch> activeTouches = [];
        private readonly List<InputTouch> pendingTouches = [];
        private readonly List<InputTouch> stationaryTouches = [];
        private readonly HashSet<KeyCode> pressedKeys = [];
        private readonly Queue<InputMouseState> pendingMouseStates = [];
        private int mouseX;
        private int mouseY;
        private bool leftButtonPressed;
        private bool rightButtonPressed;
        private int wheelValue;
        private int horizontalWheelValue;
        private double horizontalRemainder;
        private OH_NativeXComponent_MouseEventButton extraButtons;
        private double wheelRemainder;
        private int touchDisplayWidth = 800;
        private int touchDisplayHeight = 600;
        private int? penTouchId;
        private bool penIsEraser;
        private readonly HashSet<int> ignoredTouches = [];
        private readonly Queue<InputEvent> pendingEvents = [];
        private bool orderedInputActive;
        public bool SupportsOrderedInput => true;

        public bool TryDequeueInputEvent(out InputEvent inputEvent)
        {
            lock (stateLock)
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

        public int? MaximumTouchCount => MaxNativeTouchPoints;
        private GravityFilter gravity;
        private int gravityRotation;

        public System.Numerics.Vector3? GetGravity()
        {
            lock (stateLock)
                return gravity.Value is System.Numerics.Vector3 value ? GravityFilter.Rotate(value, gravityRotation) : null;
        }

        internal void UpdateGravity(System.Numerics.Vector3 sample, double seconds, int turns, bool fused)
        {
            lock (stateLock)
            {
                if (turns < 0) gravity = default;
                else gravity.Update(sample, seconds, fused);
                gravityRotation = turns;
            }
        }

        public InputGamePadState GetGamePadState()
        {
            return gamepad.GetState();
        }

        public void DisposeGamepad() => gamepad.Dispose();
        public InputGamePadPair GetGamePadPair() => gamepad.GetPair();
        public GamepadCapabilities GetGamepadCapabilities(InputGamePadState pad) => gamepad.GetCapabilities(pad.DeviceId);
        public InputGamePadFrame GetGamePads() => gamepad.GetGamePads();
        public InputKeyboardState GetKeyboardState()
        {
            lock (stateLock)
            {
                return new InputKeyboardState(pressedKeys);
            }
        }

        public InputMouseState GetMouseState()
        {
            lock (stateLock)
            {
                return new InputMouseState(new InputPoint(mouseX, mouseY), leftButtonPressed ? InputButtonState.Pressed : InputButtonState.Released, rightButtonPressed ? InputButtonState.Pressed : InputButtonState.Released, wheelValue)
                {
                    MiddleButton = ((int)extraButtons & 4) != 0 ? InputButtonState.Pressed : default,
                    XButton1 = ((int)extraButtons & 8) != 0 ? InputButtonState.Pressed : default,
                    XButton2 = ((int)extraButtons & 16) != 0 ? InputButtonState.Pressed : default,
                    HorizontalScrollWheelValue = horizontalWheelValue
                };
            }
        }

        public bool TryDequeueMouseState(out InputMouseState state)
        {
            lock (stateLock)
            {
                return pendingMouseStates.TryDequeue(out state);
            }
        }

        public IReadOnlyList<InputTouch> GetTouchState()
        {
            lock (stateLock)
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

                stationaryTouches.Clear();
                foreach (TrackedTouch touch in activeTouches.Values)
                {
                    stationaryTouches.Add(new InputTouch(touch.InputTouchId, touch.Position, touch.PreviousPosition, touch.HasPreviousPosition, InputTouchState.Moved));
                }

                return stationaryTouches.ToArray();
            }
        }

        public void SetTouchDisplaySize(int width, int height)
        {
            lock (stateLock)
            {
                touchDisplayWidth = Math.Max(1, width);
                touchDisplayHeight = Math.Max(1, height);
            }
        }

        public bool OnTouchEvent(OH_NativeXComponent_TouchEvent touchEvent, ReadOnlySpan<OH_NativeXComponent_TouchPointToolType> tools)
        {
            lock (stateLock)
            {
                int pointCount = checked((int)Math.Min(touchEvent.numPoints, (uint)MaxNativeTouchPoints));
                for (int i = 0; i < pointCount; i++)
                {
                    OH_NativeXComponent_TouchPoint point = touchEvent.touchPoints[i];
                    OH_NativeXComponent_TouchPointToolType tool = i < tools.Length ? tools[i] : OH_NativeXComponent_TouchPointToolType.Unknown;
                    bool isPen = tool is OH_NativeXComponent_TouchPointToolType.Pen or OH_NativeXComponent_TouchPointToolType.Rubber or OH_NativeXComponent_TouchPointToolType.Brush or OH_NativeXComponent_TouchPointToolType.Pencil or OH_NativeXComponent_TouchPointToolType.Airbrush;
                    if (!isPen && point.id != penTouchId)
                    {
                        continue;
                    }

                    // 按索引读取工具类型，按 ID 保留结束/取消时可能缺失的笔类型。
                    if (isPen)
                    {
                        penIsEraser = tool == OH_NativeXComponent_TouchPointToolType.Rubber;
                    }

                    penTouchId = point.id;
                    CancelTouches();
                    UpdateMousePosition(ClampToInputPoint(point.x, point.y));
                    OH_NativeXComponent_TouchEventType type = touchEvent.type == OH_NativeXComponent_TouchEventType.OH_NATIVEXCOMPONENT_CANCEL ? touchEvent.type : ResolveTouchPointType(point, touchEvent);
                    UpdatePenContact(type, point.isPressed);
                    if (type != OH_NativeXComponent_TouchEventType.OH_NATIVEXCOMPONENT_CANCEL)
                    {
                        pendingEvents.Enqueue(InputEvent.Mouse(GetMouseState()));
                    }

                    return true;
                }

                if (penTouchId.HasValue && pointCount == 0)
                {
                    UpdateMousePosition(ClampToInputPoint(touchEvent.x, touchEvent.y));
                    UpdatePenContact(touchEvent.type, touchEvent.type == OH_NativeXComponent_TouchEventType.OH_NATIVEXCOMPONENT_MOVE);
                    if (touchEvent.type != OH_NativeXComponent_TouchEventType.OH_NATIVEXCOMPONENT_CANCEL)
                    {
                        pendingEvents.Enqueue(InputEvent.Mouse(GetMouseState()));
                    }

                    return true;
                }

                if (activeTouches.Count == 0 && touchEvent.type != OH_NativeXComponent_TouchEventType.OH_NATIVEXCOMPONENT_DOWN)
                {
                    if (touchEvent.type == OH_NativeXComponent_TouchEventType.OH_NATIVEXCOMPONENT_UP)
                    {
                        ignoredTouches.Remove(touchEvent.id);
                    }

                    return false;
                }

                penTouchId = null;
                pendingEvents.Enqueue(new InputEvent { Kind = InputEventKind.CancelMouse });
                pendingMouseStates.Clear();
                leftButtonPressed = false;
                rightButtonPressed = false;
            extraButtons = 0;
                if (pointCount == 0)
                {
                    InputPoint position = ClampToInputPoint(touchEvent.x, touchEvent.y);
                    UpdateMousePosition(position);
                    if (touchEvent.type == OH_NativeXComponent_TouchEventType.OH_NATIVEXCOMPONENT_CANCEL)
                    {
                        CancelTouches();
                        return false;
                    }

                    ProcessTouchPoint(touchEvent.id, position, touchEvent.type, false);
                    return false;
                }

                for (int i = 0; i < pointCount; i++)
                {
                    OH_NativeXComponent_TouchPoint point = touchEvent.touchPoints[i];
                    InputPoint position = ClampToInputPoint(point.x, point.y);
                    OH_NativeXComponent_TouchEventType type = ResolveTouchPointType(point, touchEvent);
                    if (point.id == touchEvent.id || i == 0)
                    {
                        UpdateMousePosition(position);
                    }

                    ProcessTouchPoint(point.id, position, type, point.isPressed);
                }

                return false;
            }
        }

        private void UpdatePenContact(OH_NativeXComponent_TouchEventType type, bool pressed)
        {
            if (type == OH_NativeXComponent_TouchEventType.OH_NATIVEXCOMPONENT_CANCEL)
            {
                penTouchId = null;
                CancelMouseButtons();
                return;
            }

            if (type == OH_NativeXComponent_TouchEventType.OH_NATIVEXCOMPONENT_UP)
            {
                penTouchId = null;
                pressed = false;
            }
            else if (type == OH_NativeXComponent_TouchEventType.OH_NATIVEXCOMPONENT_DOWN)
            {
                pressed = true;
            }

            SetLeftMouseButton(pressed && !penIsEraser);
        }

        private OH_NativeXComponent_TouchEventType ResolveTouchPointType(OH_NativeXComponent_TouchPoint point, OH_NativeXComponent_TouchEvent touchEvent)
        {
            if (point.type != OH_NativeXComponent_TouchEventType.OH_NATIVEXCOMPONENT_UNKNOWN)
            {
                return point.type;
            }

            if (point.id == touchEvent.id)
            {
                return touchEvent.type;
            }

            if (point.isPressed)
            {
                return activeTouches.ContainsKey(point.id) ? OH_NativeXComponent_TouchEventType.OH_NATIVEXCOMPONENT_MOVE : OH_NativeXComponent_TouchEventType.OH_NATIVEXCOMPONENT_DOWN;
            }

            return activeTouches.ContainsKey(point.id) ? OH_NativeXComponent_TouchEventType.OH_NATIVEXCOMPONENT_UP : OH_NativeXComponent_TouchEventType.OH_NATIVEXCOMPONENT_UNKNOWN;
        }

        public void OnMouseEvent(OH_NativeXComponent_MouseEvent mouseEvent)
        {
            lock (stateLock)
            {
                CancelTouches();
                UpdateMousePosition(ClampToInputPoint(mouseEvent.x, mouseEvent.y));
                if (mouseEvent.action != OH_NativeXComponent_MouseEventAction.OH_NATIVEXCOMPONENT_MOUSE_CANCEL)
                {
                    pendingEvents.Enqueue(InputEvent.Mouse(GetMouseState()));
                }

                switch (mouseEvent.action)
                {
                    case OH_NativeXComponent_MouseEventAction.OH_NATIVEXCOMPONENT_MOUSE_PRESS:
                        SetMouseButton(mouseEvent.button, true);
                        break;
                    case OH_NativeXComponent_MouseEventAction.OH_NATIVEXCOMPONENT_MOUSE_RELEASE:
                        SetMouseButton(mouseEvent.button, false);
                        break;
                    case OH_NativeXComponent_MouseEventAction.OH_NATIVEXCOMPONENT_MOUSE_CANCEL:
                        CancelMouseButtons();
                        break;
                }
            }
        }

        public void OnMouseWheel(double delta, double horizontal)
        {
            // ArkTS 已按输入设备换算为共享滚轮单位，每格 120，正值向上。
            if (!double.IsFinite(horizontal) || Math.Abs(horizontal) > int.MaxValue - 1.0 || !double.IsFinite(delta) || Math.Abs(delta) > int.MaxValue - 1.0)
            {
                return;
            }

            lock (stateLock)
            {
                CancelTouches();
                // 保留连续滚动和高精度滚轮的小数增量，不截断正常的单次滚动距离。
                wheelRemainder += delta;
                int wheelDelta = (int)Math.Truncate(wheelRemainder);
                horizontalRemainder += horizontal;
                int dx = (int)Math.Truncate(horizontalRemainder);
                if (wheelDelta == 0 && dx == 0)
                {
                    return;
                }

                horizontalWheelValue += dx;
                horizontalRemainder -= dx;
                wheelValue += wheelDelta;
                wheelRemainder -= wheelDelta;
                EnqueueMouseState();
            }
        }

        public void OnHoverEvent(bool isHover)
        {
            if (isHover)
            {
                return;
            }

            lock (stateLock)
            {
                CancelMouseButtons();
            }
        }

        public void OnKeyEvent(int platformKeyCode, bool pressed)
        {
            KeyCode keyCode = ToKeyCode(platformKeyCode);
            if (keyCode == KeyCode.Unknown)
            {
                return;
            }

            lock (stateLock)
            {
                bool changed;
                if (pressed)
                {
                    changed = pressedKeys.Add(keyCode);
                }
                else
                {
                    changed = pressedKeys.Remove(keyCode);
                }

                if (changed)
                {
                    EnqueueKeyboardState();
                }
            }
        }

        public void CancelInput()
        {
            gamepad.Reset();
            lock (stateLock)
            {
                penTouchId = null;
                pressedKeys.Clear();
                EnqueueKeyboardState();
                pendingMouseStates.Clear();
                CancelMouseButtons();
                pendingTouches.Clear();
                CancelTouches();
                horizontalRemainder = wheelRemainder = 0.0;
                pendingEvents.Clear();
                pendingEvents.Enqueue(new InputEvent { Kind = InputEventKind.Reset, MouseState = GetMouseState() });
            }
        }

        public void ClearKeys()
        {
            gamepad.Reset();
            lock (stateLock)
            {
                if (pressedKeys.Count == 0)
                {
                    return;
                }

                pressedKeys.Clear();
                EnqueueKeyboardState();
            }
        }

        private void ProcessTouchPoint(int nativeTouchId, InputPoint position, OH_NativeXComponent_TouchEventType type, bool isPressed)
        {
            switch (type)
            {
                case OH_NativeXComponent_TouchEventType.OH_NATIVEXCOMPONENT_DOWN:
                    BeginTouch(nativeTouchId, position);
                    break;
                case OH_NativeXComponent_TouchEventType.OH_NATIVEXCOMPONENT_MOVE:
                    if (isPressed || activeTouches.ContainsKey(nativeTouchId))
                    {
                        MoveTouch(nativeTouchId, position);
                    }

                    break;
                case OH_NativeXComponent_TouchEventType.OH_NATIVEXCOMPONENT_UP:
                    EndTouch(nativeTouchId, position, InputTouchState.Released);
                    break;
                case OH_NativeXComponent_TouchEventType.OH_NATIVEXCOMPONENT_CANCEL:
                case OH_NativeXComponent_TouchEventType.OH_NATIVEXCOMPONENT_UNKNOWN:
                    EndTouch(nativeTouchId, position, InputTouchState.Invalid);
                    break;
            }
        }

        private void BeginTouch(int nativeTouchId, InputPoint position)
        {
            ignoredTouches.Remove(nativeTouchId);
            TrackedTouch touch = new(nativeTouchId, position);
            activeTouches[nativeTouchId] = touch;
            QueueTouch(new InputTouch(touch.InputTouchId, position, position, false, InputTouchState.Pressed));
        }

        private void MoveTouch(int nativeTouchId, InputPoint position)
        {
            if (ignoredTouches.Contains(nativeTouchId))
            {
                return;
            }

            if (!activeTouches.TryGetValue(nativeTouchId, out TrackedTouch touch))
            {
                BeginTouch(nativeTouchId, position);
                return;
            }

            InputPoint previousPosition = touch.Position;
            touch.PreviousPosition = previousPosition;
            touch.Position = position;
            touch.HasPreviousPosition = true;
            QueueTouch(new InputTouch(touch.InputTouchId, position, previousPosition, true, InputTouchState.Moved));
        }

        private void EndTouch(int nativeTouchId, InputPoint position, InputTouchState state)
        {
            if (ignoredTouches.Remove(nativeTouchId))
            {
                return;
            }

            if (!activeTouches.Remove(nativeTouchId, out TrackedTouch touch))
            {
                QueueTouch(new InputTouch(ToInputTouchId(nativeTouchId), position, position, false, state));
                return;
            }

            QueueTouch(new InputTouch(touch.InputTouchId, position, touch.Position, true, state));
        }

        private void CancelTouches()
        {
            ignoredTouches.UnionWith(activeTouches.Keys);
            foreach (TrackedTouch touch in activeTouches.Values)
            {
                QueueTouch(new InputTouch(touch.InputTouchId, touch.Position, touch.PreviousPosition, touch.HasPreviousPosition, InputTouchState.Invalid));
            }

            activeTouches.Clear();
        }

        private void SetMouseButton(OH_NativeXComponent_MouseEventButton button, bool pressed)
        {
            var extra = button & (OH_NativeXComponent_MouseEventButton)0x1c;
            if (extra != 0)
            {
                extraButtons = pressed ? extraButtons | extra : extraButtons & ~extra;
                EnqueueMouseState();
            }
            if ((button & OH_NativeXComponent_MouseEventButton.OH_NATIVEXCOMPONENT_LEFT_BUTTON) != 0)
            {
                SetLeftMouseButton(pressed);
            }

            if ((button & OH_NativeXComponent_MouseEventButton.OH_NATIVEXCOMPONENT_RIGHT_BUTTON) != 0)
            {
                SetRightMouseButton(pressed);
            }
        }

        private void SetLeftMouseButton(bool pressed)
        {
            if (leftButtonPressed == pressed)
            {
                return;
            }

            leftButtonPressed = pressed;
            EnqueueMouseState();
        }

        private void SetRightMouseButton(bool pressed)
        {
            if (rightButtonPressed == pressed)
            {
                return;
            }

            rightButtonPressed = pressed;
            EnqueueMouseState();
        }

        private void ClearMouseButtons()
        {
            SetLeftMouseButton(false);
            SetRightMouseButton(false);
        }

        private void CancelMouseButtons()
        {
            pendingEvents.Enqueue(new InputEvent { Kind = InputEventKind.CancelMouse });
            if (!GetMouseState().AnyButtonPressed)
            {
                return;
            }

            MoveMouseOutsideWindow();
            pendingMouseStates.Enqueue(GetMouseState());
            leftButtonPressed = false;
            rightButtonPressed = false;
            extraButtons = 0;
            pendingMouseStates.Enqueue(GetMouseState());
        }

        private void EnqueueMouseState()
        {
            pendingMouseStates.Enqueue(GetMouseState());
            pendingEvents.Enqueue(InputEvent.Mouse(GetMouseState()));
        }

        private void EnqueueKeyboardState()
        {
            pendingEvents.Enqueue(InputEvent.Keyboard(new InputKeyboardState(pressedKeys)));
        }

        private void UpdateMousePosition(InputPoint position)
        {
            mouseX = (int)position.X;
            mouseY = (int)position.Y;
        }

        private void MoveMouseOutsideWindow()
        {
            mouseX = -1;
            mouseY = -1;
        }

        private InputPoint ClampToInputPoint(float x, float y)
        {
            return new InputPoint(ClampToInt(x, touchDisplayWidth), ClampToInt(y, touchDisplayHeight));
        }

        private static int ClampToInt(float value, int upperBound)
        {
            if (value <= 0)
            {
                return 0;
            }

            if (value >= upperBound)
            {
                return upperBound;
            }

            return (int)value;
        }

        private static int ToInputTouchId(int nativeTouchId)
        {
            return nativeTouchId >= 0 ? nativeTouchId + 1 : nativeTouchId - 1;
        }

        private static KeyCode ToKeyCode(int platformKeyCode)
        {
            if (platformKeyCode >= 2000 && platformKeyCode <= 2009)
            {
                return (KeyCode)('0' + platformKeyCode - 2000);
            }

            if (platformKeyCode >= 2017 && platformKeyCode <= 2042)
            {
                return (KeyCode)('A' + platformKeyCode - 2017);
            }

            if (platformKeyCode >= 2090 && platformKeyCode <= 2101)
            {
                return (KeyCode)((int)KeyCode.F1 + platformKeyCode - 2090);
            }

            if (platformKeyCode >= 2103 && platformKeyCode <= 2112)
            {
                return (KeyCode)((int)KeyCode.Numpad0 + platformKeyCode - 2103);
            }

            if (platformKeyCode >= 2816 && platformKeyCode <= 2827)
            {
                return (KeyCode)((int)KeyCode.F13 + platformKeyCode - 2816);
            }

            return platformKeyCode switch
            {
                2 => KeyCode.Escape,
                2012 => KeyCode.Up,
                2013 => KeyCode.Down,
                2014 => KeyCode.Left,
                2015 => KeyCode.Right,
                2016 => KeyCode.Return,
                2045 => KeyCode.Menu,
                2046 => KeyCode.Menu,
                2047 => KeyCode.LShift,
                2048 => KeyCode.RShift,
                2049 => KeyCode.Tab,
                2050 => KeyCode.Space,
                2054 => KeyCode.Return,
                2055 => KeyCode.Back,
                2067 => KeyCode.Apps,
                2068 => KeyCode.Prior,
                2069 => KeyCode.Next,
                2070 => KeyCode.Escape,
                2071 => KeyCode.Delete,
                2072 => KeyCode.Control,
                2073 => KeyCode.Control,
                2074 => KeyCode.Capital,
                2075 => KeyCode.Scroll,
                2076 => KeyCode.Lwin,
                2077 => KeyCode.Rwin,
                2079 => KeyCode.Snapshot,
                2080 => KeyCode.Pause,
                2081 => KeyCode.Home,
                2082 => KeyCode.End,
                2083 => KeyCode.Insert,
                2102 => KeyCode.Numlock,
                2113 => KeyCode.Divide,
                2114 => KeyCode.Multiply,
                2115 => KeyCode.Subtract,
                2116 => KeyCode.Add,
                2117 => KeyCode.Decimal,
                2119 => KeyCode.Return,
                2625 => KeyCode.Help,
                _ => KeyCode.Unknown
            };
        }

        private sealed class TrackedTouch
        {
            public TrackedTouch(int nativeTouchId, InputPoint position)
            {
                InputTouchId = ToInputTouchId(nativeTouchId);
                Position = position;
                PreviousPosition = position;
            }

            public int InputTouchId { get; }
            public InputPoint Position { get; set; }
            public InputPoint PreviousPosition { get; set; }
            public bool HasPreviousPosition { get; set; }
        }
    }
}
