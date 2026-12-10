using System;
using System.Collections.Generic;

namespace WindEngine.UI
{
    public interface IUiRootHost
    {
        UiRoot UiRoot { get; }
    }

    public sealed class UiRoot
    {
        private const int KeyRepeatInitialDelayUpdates = 24;
        private const int KeyRepeatIntervalUpdates = 3;
        private static readonly Func<FPoint> defaultGetAbsPos = () => new FPoint(0f, 0f);
        private static readonly Func<bool> defaultIsVisible = () => true;
        private static readonly Func<bool> defaultIsDisabled = () => false;
        private static readonly Func<bool> defaultIsMouseVisible = () => true;
        private readonly Dictionary<Font, int> layoutFontVersions = new(ReferenceEqualityComparer.Instance);
        private DictionaryLineBreaks layoutBreaks = DictionaryLineBreaks.Standalone;
        private readonly Action<Font> trackLayoutFont;
        private Func<FPoint> getAbsPos = defaultGetAbsPos;
        private Func<bool> isVisible = defaultIsVisible;
        private Func<bool> isDisabled = defaultIsDisabled;
        private Func<bool> isMouseVisible = defaultIsMouseVisible;
        private UiViewport viewport = UiViewport.Empty;
        private UiPoint previousMousePosition = UiPoint.Zero;
        private (UiTransform Editor, UiPoint Origin, UiTransform Screen) nativeTextGeometry;
        private KeyCode repeatingKey = KeyCode.Unknown;
        private UiTextInputNode repeatingTextInput;
        private int keyRepeatUpdateCount;
        private KeyCode navigationRepeatKey = KeyCode.Unknown;
        private UiNode navigationRepeatNode;
        private double nextNavigationRepeatTime;
        public UiRoot(UiNode rootNode)
        {
            RootNode = rootNode ?? throw new ArgumentNullException(nameof(rootNode));
            InputRouter = new UiInputRouter(rootNode);
            this.trackLayoutFont = TrackLayoutFont;
        }

        public event Action Updating;
        public event Action<KeyCode> KeyDownReceived;
        public event Action<TextCharacter> KeyCharReceived;
        public UiNode RootNode { get; }
        public UiServices Services => RootNode.Services;
        public UiInputRouter InputRouter { get; }
        public bool DebugDrawEnabled { get; set; }
        public Font DebugFont { get; set; }
        public bool AutoUpdateViewportFromScreen { get; set; } = true;
        public bool BlocksPointerInput { get; set; }
        public bool DrawWithManager { get; set; }
        public bool UpdateWithManager { get; set; }
        internal Action<Graphics> DrawGamepadHints { get; set; }
        public bool IsVisible => this.isVisible();
        public bool IsDisabled => this.isDisabled();
        public bool IsMouseVisible => this.isMouseVisible();
        public Rect WidgetBounds => this.viewport.WidgetBounds.ToRect();

        public void BindHost(Func<FPoint> getAbsPos, Func<bool> isVisible, Func<bool> isDisabled, Func<bool> isMouseVisible)
        {
            this.getAbsPos = getAbsPos ?? defaultGetAbsPos;
            this.isVisible = isVisible ?? defaultIsVisible;
            this.isDisabled = isDisabled ?? defaultIsDisabled;
            this.isMouseVisible = isMouseVisible ?? defaultIsMouseVisible;
        }

        public FPoint GetAbsPos()
        {
            return this.getAbsPos();
        }

        public void UpdateViewport(int width, int height)
        {
            UpdateViewport(0, 0, width, height);
        }

        public void UpdateViewport(int x, int y, int width, int height)
        {
            width = Math.Max(0, width);
            height = Math.Max(0, height);
            UpdateViewport(new(new UiPoint(x, y), new UiSize(width, height)));
        }

        private void UpdateViewport(UiViewport nextViewport)
        {
            bool viewportChanged = nextViewport != this.viewport;
            this.viewport = nextViewport;
            if (viewportChanged)
            {
                RootNode.InvalidateMeasure();
            }

            UpdateLayoutIfNeeded();
        }

        public void Update()
        {
            Updating?.Invoke();
            UpdateKeyRepeat();
            UpdateNavigationRepeat(GetInputTimestampSeconds());
            InputRouter.Update();
            if (AutoUpdateViewportFromScreen) UpdateViewportFromScreen();
            else UpdateLayoutIfNeeded();
            UpdateKeyboardAvoidance();
        }

        internal void UpdateViewportFromScreen()
        {
            if (!AutoUpdateViewportFromScreen || Services?.ScreenScales is not { } screenScales) return;

            if (screenScales.UsesExplicitMode)
            {
                UiRect bounds = UiViewport.GetContentBounds(screenScales);
                UpdateViewport(new(new UiPoint(bounds.X, bounds.Y), new UiSize(bounds.Width, bounds.Height)));
                return;
            }

            int x = (int)Math.Floor(screenScales.InvMapTouchX(0f)), y = (int)Math.Floor(screenScales.InvMapTouchY(0f));
            UpdateViewport(x, y, (int)Math.Ceiling(screenScales.InvMapTouchX(screenScales.Width)) - x,
                (int)Math.Ceiling(screenScales.InvMapTouchY(screenScales.Height)) - y);
        }

        public bool IsPointVisible(int x, int y) => IsPointVisible((float)x, y);

        internal bool IsPointVisible(float x, float y)
        {
            return InputRouter.HitTestVisibleAt(ToScreenPoint(x, y));
        }

        public void Draw(Graphics g)
        {
            UpdateLayoutIfNeeded();
            Graphics uiGraphics = Graphics.GetNew(g);
            uiGraphics.Translate(this.viewport.WidgetOrigin.X, this.viewport.WidgetOrigin.Y + RootNode.RootKeyboardOffsetY);
            RootNode.DrawTree(uiGraphics);
            DrawGamepadHints?.Invoke(uiGraphics);
            if (DebugDrawEnabled)
            {
                UiDebugOverlay.Draw(uiGraphics, RootNode, this.viewport, InputRouter, DebugFont);
            }

            uiGraphics.PrepareForReuse();
        }

        public void MouseMove(int x, int y) => MouseMove((float)x, y);

        internal void MouseMove(float x, float y)
        {
            UiPoint position = ToScreenPoint(x, y);
            InputRouter.HandlePointer(new UiPointerEvent(UiPointerKind.Mouse, 0, position, this.previousMousePosition, UiPointerButton.None, UiPointerPhase.Move, 0, true) { TimestampSeconds = GetInputTimestampSeconds() });
            this.previousMousePosition = position;
        }

        public void MouseDown(int x, int y, int buttonNumber, int clickCount) => MouseDown((float)x, y, buttonNumber, clickCount);

        internal void MouseDown(float x, float y, int buttonNumber, int clickCount)
        {
            UiPoint position = ToScreenPoint(x, y);
            InputRouter.HandlePointer(new UiPointerEvent(UiPointerKind.Mouse, 0, position, this.previousMousePosition, ToPointerButton(buttonNumber), UiPointerPhase.Down, 0, true) { ClickCount = clickCount, TimestampSeconds = GetInputTimestampSeconds() });
            this.previousMousePosition = position;
        }

        public void MouseUp(int x, int y, int buttonNumber, int clickCount) => MouseUp((float)x, y, buttonNumber, clickCount);

        internal void MouseUp(float x, float y, int buttonNumber, int clickCount)
        {
            UiPoint position = ToScreenPoint(x, y);
            InputRouter.HandlePointer(new UiPointerEvent(UiPointerKind.Mouse, 0, position, this.previousMousePosition, ToPointerButton(buttonNumber), UiPointerPhase.Up, 0, true) { ClickCount = clickCount, TimestampSeconds = GetInputTimestampSeconds() });
            this.previousMousePosition = position;
        }

        public void MouseDrag(int x, int y)
        {
            MouseMove(x, y);
        }

        public void MouseLeave()
        {
            InputRouter.PointerExited(UiPointerKind.Mouse);
        }

        public void MouseWheel(int delta) => MouseWheel(delta, 0);

        public void MouseWheel(int delta, int horizontalDelta) => MouseWheel(delta, horizontalDelta, this.previousMousePosition);

        internal void MouseWheelAt(int delta, int horizontalDelta, float x, float y) => MouseWheel(delta, horizontalDelta, ToScreenPoint(x, y));

        private void MouseWheel(int delta, int horizontalDelta, UiPoint position)
        {
            InputRouter.HandlePointer(new UiPointerEvent(UiPointerKind.Mouse, 0, position, this.previousMousePosition, UiPointerButton.None, UiPointerPhase.Wheel, delta, true) { HorizontalWheelDelta = horizontalDelta, TimestampSeconds = GetInputTimestampSeconds() });
        }

        public void TouchBegan(Touch touch)
        {
            UiPoint position = ToScreenPoint(touch.Location);
            UiPoint previousPosition = ToScreenPoint(touch.PreviousLocation);
            InputRouter.HandlePointer(new UiPointerEvent(UiPointerKind.Touch, (int)touch.IdEnt, position, previousPosition, UiPointerButton.Primary, UiPointerPhase.Down, 0, true) { TimestampSeconds = touch.Timestamp });
        }

        public void TouchMoved(Touch touch)
        {
            UiPoint position = ToScreenPoint(touch.Location);
            UiPoint previousPosition = ToScreenPoint(touch.PreviousLocation);
            InputRouter.HandlePointer(new UiPointerEvent(UiPointerKind.Touch, (int)touch.IdEnt, position, previousPosition, UiPointerButton.Primary, UiPointerPhase.Move, 0, true) { TimestampSeconds = touch.Timestamp });
        }

        public void TouchEnded(Touch touch)
        {
            UiPoint position = ToScreenPoint(touch.Location);
            UiPoint previousPosition = ToScreenPoint(touch.PreviousLocation);
            InputRouter.HandlePointer(new UiPointerEvent(UiPointerKind.Touch, (int)touch.IdEnt, position, previousPosition, UiPointerButton.Primary, UiPointerPhase.Up, 0, true) { TimestampSeconds = touch.Timestamp });
        }

        internal void TouchCanceled(Touch touch)
        {
            InputRouter.HandlePointer(new UiPointerEvent(UiPointerKind.Touch, (int)touch.IdEnt,
                ToScreenPoint(touch.Location), ToScreenPoint(touch.PreviousLocation), UiPointerButton.Primary,
                UiPointerPhase.Cancel, 0, true) { TimestampSeconds = touch.Timestamp });
        }

        public void TouchesCanceled()
        {
            InputRouter.CancelAllPointers(UiPointerKind.Touch);
        }

        public bool KeyDown(KeyCode key)
        {
            // 平台的重复 KeyDown 不能与共享层的定时连发叠加。
            if (this.navigationRepeatKey != KeyCode.Unknown && key == this.navigationRepeatKey)
            {
                return true;
            }

            if (key is not (KeyCode.Shift or KeyCode.Control or KeyCode.Menu))
            {
                StopNavigationRepeat();
            }

            UiCommand? command = ToCommand(key);
            if (InputRouter.GetValidFocus() is UiTextInputNode textInput)
            {
                bool textInputHandled = InputRouter.HandleKeyDown(key);
                UpdateHeldRepeatKey(key, textInputHandled);
                bool hasVerticalTarget = !textInput.IsComposing && (key == KeyCode.Up && textInput.Navigation.Up != null || key == KeyCode.Down && textInput.Navigation.Down != null);
                if (!textInputHandled && command.HasValue && (key is KeyCode.Tab or KeyCode.Escape || hasVerticalTarget))
                {
                    InputRouter.HandleCommand(command.Value);
                }

                return true;
            }

            KeyDownReceived?.Invoke(key);
            bool handled = InputRouter.HandleKeyDown(key);
            UpdateHeldRepeatKey(key, handled);
            if (!handled && command.HasValue)
            {
                handled = InputRouter.HandleCommand(command.Value);
                if (handled && IsNavigationRepeatKey(key) && InputRouter.FocusedNode is not UiTextInputNode)
                {
                    this.navigationRepeatKey = key;
                    this.navigationRepeatNode = InputRouter.FocusedNode;
                    this.nextNavigationRepeatTime = GetInputTimestampSeconds() + GamepadNavigationInput.RepeatDelaySeconds;
                }
            }

            return handled;
        }

        public void KeyUp(KeyCode key)
        {
            if (this.navigationRepeatKey == key)
            {
                StopNavigationRepeat();
            }

            if (this.repeatingKey == key)
            {
                StopKeyRepeat();
            }

            InputRouter.HandleKeyUp(key);
        }

        public void KeyChar(TextCharacter character)
        {
            if (character == '\b' && this.repeatingKey == KeyCode.Back)
            {
                this.keyRepeatUpdateCount = 0;
            }

            if (InputRouter.GetValidFocus() is UiTextInputNode)
            {
                InputRouter.HandleTextInput(character);
                return;
            }

            KeyCharReceived?.Invoke(character);
            InputRouter.HandleTextInput(character);
        }

        public bool BackButtonPress()
        {
            return InputRouter.HandleCommand(UiCommand.Back);
        }

        public void FocusDefault()
        {
            InputRouter.FocusDefault();
        }

        private static UiPointerButton ToPointerButton(int buttonNumber)
        {
            return buttonNumber switch
            {
                1 => UiPointerButton.Secondary,
                2 => UiPointerButton.Middle,
                _ => UiPointerButton.Primary
            };
        }

        private UiCommand? ToCommand(KeyCode key)
        {
            return key switch
            {
                KeyCode.Left => UiCommand.MoveLeft,
                KeyCode.Right => UiCommand.MoveRight,
                KeyCode.Up => UiCommand.MoveUp,
                KeyCode.Down => UiCommand.MoveDown,
                KeyCode.Tab => IsShiftDown() ? UiCommand.MovePrevious : UiCommand.MoveNext,
                KeyCode.Return => UiCommand.Activate,
                KeyCode.Space => UiCommand.Activate,
                KeyCode.Escape => UiCommand.Cancel,
                KeyCode.Prior => UiCommand.PageUp,
                KeyCode.Next => UiCommand.PageDown,
                _ => null
            };
        }

        private bool IsShiftDown()
        {
            bool[] keyDown = Services?.KeyDown;
            int shiftKey = (int)KeyCode.Shift;
            return keyDown != null && shiftKey >= 0 && shiftKey < keyDown.Length && keyDown[shiftKey];
        }

        private static double GetInputTimestampSeconds()
        {
            return System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency;
        }

        private void UpdateHeldRepeatKey(KeyCode key, bool handled)
        {
            if (!handled || !IsTextInputRepeatKey(key) || InputRouter.FocusedNode is not UiTextInputNode textInput)
            {
                if (this.repeatingKey == key)
                {
                    StopKeyRepeat();
                }

                return;
            }

            this.repeatingKey = key;
            this.repeatingTextInput = textInput;
            this.keyRepeatUpdateCount = 0;
        }

        private static bool IsNavigationRepeatKey(KeyCode key)
        {
            return key is KeyCode.Left or KeyCode.Right or KeyCode.Up or KeyCode.Down or KeyCode.Tab or KeyCode.Prior or KeyCode.Next;
        }

        internal void StopNavigationRepeat()
        {
            this.navigationRepeatKey = KeyCode.Unknown;
            this.navigationRepeatNode = null;
        }

        private void UpdateNavigationRepeat(double timeSeconds)
        {
            if (this.navigationRepeatKey == KeyCode.Unknown)
            {
                return;
            }

            // 只允许连发自身引起的焦点移动；鼠标、弹窗和页面切换后不延续旧按键。
            if (!IsVisible || IsDisabled || InputRouter.FocusedNode != this.navigationRepeatNode || !InputRouter.CanFocus(this.navigationRepeatNode))
            {
                StopNavigationRepeat();
                return;
            }

            if (timeSeconds < this.nextNavigationRepeatTime)
            {
                return;
            }

            // 与手柄一致：卡顿后每次更新最多执行一次，不补发积压命令。
            this.nextNavigationRepeatTime = timeSeconds + GamepadNavigationInput.RepeatIntervalSeconds;
            if (!InputRouter.HandleCommand(ToCommand(this.navigationRepeatKey).Value) || InputRouter.FocusedNode is UiTextInputNode)
            {
                StopNavigationRepeat();
                return;
            }

            this.navigationRepeatNode = InputRouter.FocusedNode;
        }

        private void UpdateKeyRepeat()
        {
            if (this.repeatingKey == KeyCode.Unknown)
            {
                return;
            }

            if (InputRouter.FocusedNode != this.repeatingTextInput)
            {
                StopKeyRepeat();
                return;
            }

            this.keyRepeatUpdateCount++;
            if (this.keyRepeatUpdateCount < KeyRepeatInitialDelayUpdates || (this.keyRepeatUpdateCount - KeyRepeatInitialDelayUpdates) % KeyRepeatIntervalUpdates != 0)
            {
                return;
            }

            if (!InputRouter.HandleKeyDown(this.repeatingKey))
            {
                StopKeyRepeat();
            }
        }

        private static bool IsTextInputRepeatKey(KeyCode key)
        {
            return key is KeyCode.Back or KeyCode.Delete;
        }

        private void StopKeyRepeat()
        {
            this.repeatingKey = KeyCode.Unknown;
            this.repeatingTextInput = null;
            this.keyRepeatUpdateCount = 0;
        }

        private UiPoint ToScreenPoint(float x, float y)
        {
            UpdateLayoutIfNeeded();
            return ApplyKeyboardAvoidanceToInput(this.viewport.WidgetToScreen(new UiPoint(x, y)));
        }

        private UiPoint ToScreenPoint(FPoint point)
        {
            UpdateLayoutIfNeeded();
            return ApplyKeyboardAvoidanceToInput(this.viewport.WidgetToScreen(new UiPoint((float)point.X, (float)point.Y)));
        }

        private UiPoint ApplyKeyboardAvoidanceToInput(UiPoint point)
        {
            return new UiPoint(point.X, point.Y - RootNode.RootKeyboardOffsetY);
        }

        private void UpdateKeyboardAvoidance()
        {
            var textInput = InputRouter.FocusedNode as UiTextInputNode;
            int nextOffset = 0;
            int keyboardHeight = textInput != null && Services?.TextInput is { Enabled: true } inputHandler
                ? inputHandler.VirtualKeyboardHeight : 0;
            if (keyboardHeight > 0 && Services?.ScreenScales is { } screenScales)
            {
                float origin = RootNode.RootOrigin.Y;
                float screenTop = screenScales.InvMapTouchY(0) - origin;
                float keyboardTop = screenScales.InvMapTouchY(Math.Max(0, screenScales.Height - keyboardHeight)) - origin;
                UiRect inputBounds = textInput.GetAbsoluteBounds();
                const float Margin = 16f;
                float target = Math.Max(keyboardTop - inputBounds.Bottom - Margin, screenTop + Margin - inputBounds.Top);
                nextOffset = (int)MathF.Floor(Math.Min(0f, target));
            }

            if (RootNode.RootKeyboardOffsetY == nextOffset)
            {
                return;
            }

            RootNode.RootKeyboardOffsetY = nextOffset;
            SyncNativeTextGeometry();
        }

        private void UpdateLayoutIfNeeded()
        {
            if (InputRouter.FocusedNode is UiTextInputNode editor)
            {
                editor.CompletePendingCut();
                editor.CompletePendingPaste();
            }
            FPoint hostOrigin = GetAbsPos();
            UiPoint origin = new(this.viewport.WidgetOrigin.X + (int)hostOrigin.X,
                this.viewport.WidgetOrigin.Y + (int)hostOrigin.Y);
            if (RootNode.RootOrigin != origin)
            {
                RootNode.RootOrigin = origin;
                RootNode.InvalidateArrange();
            }

            var dictionaryBreaks = Services?.Render.DictionaryBreaks ?? DictionaryLineBreaks.Standalone;
            if (RootNode.IsMeasureDirty || layoutBreaks != dictionaryBreaks || LayoutFontsChanged())
            {
                RootNode.Measure(this.viewport.Size);
                RootNode.Arrange(this.viewport.ScreenBounds);
                this.layoutFontVersions.Clear();
                CollectLayoutFonts(RootNode);
                layoutBreaks = dictionaryBreaks;
            }
            else if (RootNode.IsArrangeDirty)
            {
                RootNode.Arrange(this.viewport.ScreenBounds);
            }

            SyncNativeTextGeometry();
        }

        private void SyncNativeTextGeometry()
        {
            if (InputRouter.FocusedNode is not UiTextInputNode textInput)
            {
                return;
            }

            var scales = Services?.ScreenScales;
            UiTransform screen = scales == null ? UiTransform.Identity :
                new(scales.TranslationX, scales.TranslationY, scales.ScaleRatioX, scales.ScaleRatioY);
            var geometry = (textInput.GetAbsoluteTransform(), textInput.WidgetDrawingOrigin, screen);
            if (this.nativeTextGeometry != geometry)
            {
                this.nativeTextGeometry = geometry;
                textInput.SyncNativeTextInputState();
            }
        }

        private bool LayoutFontsChanged()
        {
            foreach (var (font, version) in this.layoutFontVersions)
            {
                if (font.MetricsVersion != version)
                {
                    return true;
                }
            }

            return false;
        }

        private void CollectLayoutFonts(UiNode node)
        {
            node.CollectLayoutFonts(this.trackLayoutFont);
            foreach (UiNode child in node.Children)
            {
                CollectLayoutFonts(child);
            }
        }

        private void TrackLayoutFont(Font font)
        {
            if (font != null && !this.layoutFontVersions.ContainsKey(font))
            {
                this.layoutFontVersions.Add(font, font.MetricsVersion);
            }
        }
    }
}
