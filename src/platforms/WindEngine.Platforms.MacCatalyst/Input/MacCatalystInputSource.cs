namespace WindEngine.Platforms.MacCatalyst
{
    using WindEngine;
    using UIKit;
    using WindEngine.Platforms.Apple;

    public sealed class MacCatalystInputSource : IInputSource
    {
        internal AppleGravityInput? GravityInput { get; set; }
        public System.Numerics.Vector3? GetGravity() => GravityInput?.Read();
        private readonly MacCatalystGamepad gamepad = new();
        private readonly Dictionary<IntPtr, TrackedTouch> activeTouches = [];
        private readonly HashSet<KeyCode> pressedKeys = [];
        private List<InputTouch> pendingTouches = [];
        private List<InputTouch> touchSnapshot = [];
        private readonly List<InputTouch> stationaryTouches = [];
        private InputKeyboardState keyboardState = InputKeyboardState.Empty;
        private bool keyboardStateDirty;
        private int touchDisplayWidth = 800;
        private int touchDisplayHeight = 600;
        private int nextTouchId = 1;
        private InputPoint lastPointerPosition;
        private bool leftShiftPressed;
        private bool rightShiftPressed;
        private readonly Queue<InputMouseState> pendingMouseStates = [];
        private IntPtr pencilTouch;
        private IntPtr mouseTouch;
        private bool emulatedMouseTouch;
        private UIView? mouseHoverView;
        private CoreGraphics.CGPoint mouseHoverPosition;
        private bool leftButtonPressed;
        private bool rightButtonPressed;
        private int wheelValue;
        private double wheelRemainder;
        private double horizontalRemainder;
        private int horizontalWheelValue;
        private UIEventButtonMask extraButtons;
        private UITouchType? hoveringPointerType;
        public bool MouseAvailable { get; private set; }

        public bool IsActivePointerTouch(UITouch touch)
        {
            return touch.Handle == pencilTouch || touch.Handle == mouseTouch;
        }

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
        public bool SupportsGamepadVibration => OperatingSystem.IsMacCatalystVersionAtLeast(14);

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
            return new InputMouseState(lastPointerPosition, leftButtonPressed ? InputButtonState.Pressed : InputButtonState.Released, rightButtonPressed ? InputButtonState.Pressed : InputButtonState.Released, wheelValue)
            {
                MiddleButton = ((ulong)extraButtons & 4) != 0 ? InputButtonState.Pressed : default,
                XButton1 = ((ulong)extraButtons & 8) != 0 ? InputButtonState.Pressed : default,
                XButton2 = ((ulong)extraButtons & 16) != 0 ? InputButtonState.Pressed : default,
                HorizontalScrollWheelValue = horizontalWheelValue
            };
        }

        public IReadOnlyList<InputTouch> GetTouchState()
        {
            if (!orderedInputActive && pendingTouches.Count > 0)
            {
                List<InputTouch> reusableTouches = touchSnapshot;
                touchSnapshot = pendingTouches;
                pendingTouches = reusableTouches;
                pendingTouches.Clear();
                return touchSnapshot;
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
            touchDisplayWidth = Math.Max(1, width);
            touchDisplayHeight = Math.Max(1, height);
        }

        public void OnTouchBegan(UITouch touch, UIView view, UIEvent? evt)
        {
            if (touch.Type == UITouchType.Stylus)
            {
                if (mouseTouch != IntPtr.Zero)
                {
                    CancelMouse();
                }

                CancelTouches();
                pencilTouch = touch.Handle;
                mouseHoverView = null;
                hoveringPointerType = null;
                MouseAvailable = true;
                UpdatePencil(touch, view, true);
                return;
            }

            if (pencilTouch != IntPtr.Zero)
            {
                return;
            }

            bool emulatedPointer = IsEmulatedPointerTouch(touch, view);
            if (touch.Type == UITouchType.IndirectPointer || emulatedPointer)
            {
                CancelTouches();
                MouseAvailable = true;
                mouseTouch = touch.Handle;
                emulatedMouseTouch = emulatedPointer;
                hoveringPointerType = null;
                UpdateMouse(touch, view, emulatedPointer ? UIEventButtonMask.Primary : evt?.ButtonMask ?? UIEventButtonMask.Primary);
                return;
            }

            if (MouseAvailable)
            {
                CancelMouse();
                MouseAvailable = false;
            }

            BeginTouch(touch.Handle, GetTouchPosition(touch, view));
        }

        public void OnTouchMoved(UITouch touch, UIView view, UIEvent? evt)
        {
            if (touch.Type == UITouchType.Stylus)
            {
                if (pencilTouch == touch.Handle)
                {
                    UpdatePencil(touch, view, true);
                }

                return;
            }

            if (mouseTouch != IntPtr.Zero && mouseTouch == touch.Handle)
            {
                UpdateMouse(touch, view, emulatedMouseTouch ? UIEventButtonMask.Primary : evt?.ButtonMask ?? UIEventButtonMask.Primary);
                return;
            }

            if (touch.Type == UITouchType.IndirectPointer)
            {
                return;
            }

            if (!activeTouches.ContainsKey(touch.Handle))
            {
                return;
            }

            MoveTouch(touch.Handle, GetTouchPosition(touch, view));
        }

        public void OnTouchEnded(UITouch touch, UIView view)
        {
            if (touch.Type == UITouchType.Stylus)
            {
                if (pencilTouch == touch.Handle)
                {
                    UpdatePencil(touch, view, false);
                    pencilTouch = IntPtr.Zero;
                }

                return;
            }

            if (mouseTouch != IntPtr.Zero && mouseTouch == touch.Handle)
            {
                UpdateMouse(touch, view, 0);
                mouseTouch = IntPtr.Zero;
                emulatedMouseTouch = false;
                return;
            }

            if (touch.Type == UITouchType.IndirectPointer)
            {
                return;
            }

            if (!activeTouches.ContainsKey(touch.Handle))
            {
                return;
            }

            EndTouch(touch.Handle, GetTouchPosition(touch, view), InputTouchState.Released);
        }

        public void OnTouchCancelled(UITouch touch, UIView view)
        {
            if (touch.Type == UITouchType.Stylus)
            {
                if (pencilTouch == touch.Handle)
                {
                    CancelMouse();
                }

                return;
            }

            if (mouseTouch != IntPtr.Zero && mouseTouch == touch.Handle)
            {
                CancelMouse();
                return;
            }

            if (touch.Type == UITouchType.IndirectPointer)
            {
                return;
            }

            if (activeTouches.ContainsKey(touch.Handle))
            {
                EndTouch(touch.Handle, GetTouchPosition(touch, view), InputTouchState.Invalid);
            }
        }

        public void OnWindowLeave()
        {
            CancelMouse();
            CancelTouches();
            if (pressedKeys.Count > 0)
            {
                pressedKeys.Clear();
                keyboardStateDirty = true;
            }

            leftShiftPressed = false;
            rightShiftPressed = false;
            pendingEvents.Clear();
            pendingEvents.Enqueue(new InputEvent { Kind = InputEventKind.Reset, MouseState = GetMouseState() });
        }

        public bool TryDequeueMouseState(out InputMouseState state) => pendingMouseStates.TryDequeue(out state);
        public bool OnPointerHover(CoreGraphics.CGPoint point, UIView view, UITouchType pointerType)
        {
            // 落笔会结束 hover；不能因此合成松开，也不让悬停打断进行中的手指操作。
            if (pencilTouch != IntPtr.Zero || mouseTouch != IntPtr.Zero || activeTouches.Count != 0)
            {
                return false;
            }

            MouseAvailable = true;
            hoveringPointerType = pointerType;
            mouseHoverView = pointerType == UITouchType.IndirectPointer ? view : null;
            mouseHoverPosition = point;
            lastPointerPosition = GetViewPosition(point, view, false);
            pendingEvents.Enqueue(InputEvent.Mouse(GetMouseState()));
            return true;
        }

        public bool OnPointerHoverEnded(CoreGraphics.CGPoint point, UIView view, UITouchType pointerType)
        {
            // 点击/落笔也可能结束 hover，按压期间由触点负责位置与释放。
            if (hoveringPointerType != pointerType || pencilTouch != IntPtr.Zero || mouseTouch != IntPtr.Zero)
            {
                return false;
            }

            // 鼠标点击也会中断 hover，且结束回调可能早于 TouchesBegan 或晚于 TouchesEnded。
            // 只有位置确实离开视图才隐藏鼠标；Pencil 离开悬停高度仍按原来的结束行为处理。
            if (pointerType == UITouchType.IndirectPointer && point.X >= 0 && point.Y >= 0 && point.X < view.Bounds.Width && point.Y < view.Bounds.Height)
            {
                return false;
            }

            hoveringPointerType = null;
            mouseHoverView = null;
            lastPointerPosition = new InputPoint(-1, -1);
            pendingEvents.Enqueue(InputEvent.Mouse(GetMouseState()));
            return true;
        }

        public void OnMouseScroll(CoreGraphics.CGPoint point, UIView view, double deltaY, double deltaX)
        {
            if (pencilTouch != IntPtr.Zero || (deltaY == 0 && deltaX == 0))
            {
                return;
            }

            CancelTouches();
            MouseAvailable = true;
            lastPointerPosition = GetViewPosition(point, view, false);
            // 与 macOS 精确滚动一致：每个 UIKit 点对应两个游戏滚轮单位，保留小数累积。
            wheelRemainder += deltaY * 2;
            int delta = (int)Math.Truncate(wheelRemainder);
            horizontalRemainder -= deltaX * 2;
            int horizontal = (int)Math.Truncate(horizontalRemainder);
            if (delta != 0 || horizontal != 0)
            {
                wheelRemainder -= delta;
                wheelValue += delta;
                horizontalWheelValue += horizontal;
                horizontalRemainder -= horizontal;
                pendingMouseStates.Enqueue(GetMouseState());
                pendingEvents.Enqueue(InputEvent.Mouse(GetMouseState()));
            }
        }

        private bool IsEmulatedPointerTouch(UITouch touch, UIView view)
        {
            // iPhone 辅助触控将鼠标点击合成为 Direct，ButtonMask 和 GCMouse 按键均为 0。
            // 辅助触控状态 API 在这种输入下也可能返回 false，只以实际悬停及同位置的首个触点匹配；
            // 不按鼠标连接状态接管所有手指。
            if (touch.Type != UITouchType.Direct || !MouseAvailable || activeTouches.Count != 0 || mouseTouch != IntPtr.Zero || !ReferenceEquals(mouseHoverView, view))
            {
                return false;
            }

            CoreGraphics.CGPoint point = touch.LocationInView(view);
            const double positionTolerance = 4.0; // UIKit 点；兼容系统合成点击的取整及末次位置合并。
            return Math.Abs(point.X - mouseHoverPosition.X) <= positionTolerance && Math.Abs(point.Y - mouseHoverPosition.Y) <= positionTolerance;
        }

        private void UpdateMouse(UITouch touch, UIView view, UIEventButtonMask buttons)
        {
            CoreGraphics.CGPoint point = touch.LocationInView(view);
            mouseHoverView = view;
            mouseHoverPosition = point;
            lastPointerPosition = GetViewPosition(point, view, false);
            SetMouseButtons((buttons & UIEventButtonMask.Primary) != 0, (buttons & UIEventButtonMask.Secondary) != 0, buttons & ~(UIEventButtonMask.Primary | UIEventButtonMask.Secondary));
        }

        private void UpdatePencil(UITouch touch, UIView view, bool pressed)
        {
            lastPointerPosition = GetTouchPosition(touch, view);
            SetMouseButtons(pressed, false);
        }

        private void SetMouseButtons(bool leftPressed, bool rightPressed, UIEventButtonMask extra = 0)
        {
            if (leftButtonPressed != leftPressed || rightButtonPressed != rightPressed || extraButtons != extra)
            {
                extraButtons = extra;
                leftButtonPressed = leftPressed;
                rightButtonPressed = rightPressed;
                pendingMouseStates.Enqueue(GetMouseState());
            }

            pendingEvents.Enqueue(InputEvent.Mouse(GetMouseState()));
        }

        private void CancelMouse()
        {
            pendingEvents.Enqueue(new InputEvent { Kind = InputEventKind.CancelMouse });
            pencilTouch = IntPtr.Zero;
            mouseTouch = IntPtr.Zero;
            emulatedMouseTouch = false;
            mouseHoverView = null;
            pendingMouseStates.Clear();
            horizontalRemainder = wheelRemainder = 0;
            hoveringPointerType = null;
            // 即使释放已排队但未消费，也必须保留窗口外的最终释放状态。
            lastPointerPosition = new InputPoint(-1, -1);
            if (GetMouseState().AnyButtonPressed)
            {
                pendingMouseStates.Enqueue(GetMouseState());
            }

            leftButtonPressed = false;
            rightButtonPressed = false;
            extraButtons = 0;
            pendingMouseStates.Enqueue(GetMouseState());
        }

        private void CancelTouches()
        {
            bool hadTouches = activeTouches.Count > 0 || pendingTouches.Count > 0;
            pendingTouches.Clear();
            activeTouches.Clear();
            if (hadTouches)
            {
                QueueTouch(new InputTouch(0, default, default, false, InputTouchState.CanceledAll));
            }
        }

        public void OnKey(UIKey key, bool pressed)
        {
            KeyCode keyCode = ToKeyCode(key);
            if (keyCode == KeyCode.Unknown)
            {
                return;
            }

            SetKey(keyCode, pressed);
            UpdateAggregateModifier(keyCode, pressed);
            pendingEvents.Enqueue(InputEvent.Keyboard(GetKeyboardState()));
        }

        private void BeginTouch(IntPtr nativeId, InputPoint position)
        {
            lastPointerPosition = position;
            TrackedTouch touch = new(nextTouchId++, position);
            activeTouches[nativeId] = touch;
            QueueTouch(new InputTouch(touch.InputTouchId, position, position, false, InputTouchState.Pressed));
        }

        private void MoveTouch(IntPtr nativeId, InputPoint position)
        {
            lastPointerPosition = position;
            if (!activeTouches.TryGetValue(nativeId, out TrackedTouch? touch))
            {
                BeginTouch(nativeId, position);
                return;
            }

            InputPoint previousPosition = touch.Position;
            touch.Position = position;
            QueueTouch(new InputTouch(touch.InputTouchId, position, previousPosition, true, InputTouchState.Moved));
        }

        private void EndTouch(IntPtr nativeId, InputPoint position, InputTouchState state)
        {
            lastPointerPosition = position;
            if (!activeTouches.Remove(nativeId, out TrackedTouch? touch))
            {
                QueueTouch(new InputTouch(nextTouchId++, position, position, false, state));
                return;
            }

            QueueTouch(new InputTouch(touch.InputTouchId, position, touch.Position, true, state));
        }

        private InputPoint GetTouchPosition(UITouch touch, UIView view)
        {
            return GetViewPosition(touch.LocationInView(view), view, touch.Type is not (UITouchType.Stylus or UITouchType.IndirectPointer));
        }

        private InputPoint GetViewPosition(CoreGraphics.CGPoint point, UIView view, bool clampToView)
        {
            double widthScale = view.Bounds.Width <= 0 ? 1.0 : touchDisplayWidth / view.Bounds.Width;
            double heightScale = view.Bounds.Height <= 0 ? 1.0 : touchDisplayHeight / view.Bounds.Height;
            float x = (float)(point.X * widthScale);
            float y = (float)(point.Y * heightScale);
            return clampToView ? new InputPoint(Clamp(x, touchDisplayWidth), Clamp(y, touchDisplayHeight)) : new InputPoint(x, y);
        }

        private void SetKey(KeyCode key, bool pressed)
        {
            bool changed = pressed ? pressedKeys.Add(key) : pressedKeys.Remove(key);
            keyboardStateDirty |= changed;
        }

        private void UpdateAggregateModifier(KeyCode key, bool pressed)
        {
            switch (key)
            {
                case KeyCode.LShift:
                    leftShiftPressed = pressed;
                    SetKey(KeyCode.Shift, leftShiftPressed || rightShiftPressed);
                    break;
                case KeyCode.RShift:
                    rightShiftPressed = pressed;
                    SetKey(KeyCode.Shift, leftShiftPressed || rightShiftPressed);
                    break;
            }
        }

        private static KeyCode ToKeyCode(UIKey key)
        {
            // 游戏快捷键按实体键位识别，避免中文输入法、Shift 和数字小键盘改变映射；
            // 文本与 IME 仍由 MacCatalystNativeTextInputHandler 处理。
            int hid = (int)key.KeyCode;
            if (hid is >= 0x04 and <= 0x1D)
            {
                return (KeyCode)('A' + hid - 0x04);
            }

            if (hid is >= 0x1E and <= 0x26)
            {
                return (KeyCode)('1' + hid - 0x1E);
            }

            return hid switch
            {
                0x27 => (KeyCode)'0',
                0x28 => KeyCode.Return,
                0x29 => KeyCode.Escape,
                0x2A => KeyCode.Back,
                0x2B => KeyCode.Tab,
                0x2C => KeyCode.Space,
                0x3A => KeyCode.F1,
                0x3B => KeyCode.F2,
                0x3C => KeyCode.F3,
                0x3D => KeyCode.F4,
                0x3E => KeyCode.F5,
                0x3F => KeyCode.F6,
                0x40 => KeyCode.F7,
                0x41 => KeyCode.F8,
                0x42 => KeyCode.F9,
                0x43 => KeyCode.F10,
                0x44 => KeyCode.F11,
                0x45 => KeyCode.F12,
                0x49 => KeyCode.Insert,
                0x4A => KeyCode.Home,
                0x4B => KeyCode.Prior,
                0x4C => KeyCode.Delete,
                0x4D => KeyCode.End,
                0x4E => KeyCode.Next,
                0x4F => KeyCode.Right,
                0x50 => KeyCode.Left,
                0x51 => KeyCode.Down,
                0x52 => KeyCode.Up,
                0x54 => KeyCode.Divide,
                0x55 => KeyCode.Multiply,
                0x56 => KeyCode.Subtract,
                0x57 => KeyCode.Add,
                0x58 => KeyCode.Return,
                0x59 => KeyCode.Numpad1,
                0x5A => KeyCode.Numpad2,
                0x5B => KeyCode.Numpad3,
                0x5C => KeyCode.Numpad4,
                0x5D => KeyCode.Numpad5,
                0x5E => KeyCode.Numpad6,
                0x5F => KeyCode.Numpad7,
                0x60 => KeyCode.Numpad8,
                0x61 => KeyCode.Numpad9,
                0x62 => KeyCode.Numpad0,
                0x63 => KeyCode.Decimal,
                0xE0 => KeyCode.Control,
                0xE1 => KeyCode.LShift,
                0xE2 => KeyCode.Menu,
                0xE3 => KeyCode.Lwin,
                0xE4 => KeyCode.Control,
                0xE5 => KeyCode.RShift,
                0xE6 => KeyCode.Menu,
                0xE7 => KeyCode.Rwin,
                _ => KeyCode.Unknown
            };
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
