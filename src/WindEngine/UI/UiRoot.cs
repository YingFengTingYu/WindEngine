using System;
using System.Collections.Generic;
using WindEngine.Fonts;
using WindEngine.Text.Unicode;
using WindEngine.UI.Input;

namespace WindEngine.UI
{
    public interface IUiRootHost
    {
        UiRoot UiRoot { get; }
    }

    public sealed class UiRoot
    {
        private readonly UiKeyboardRouter keyboard;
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

        public UiRoot(UiNode rootNode)
        {
            RootNode = rootNode ?? throw new ArgumentNullException(nameof(rootNode));
            InputRouter = new UiInputRouter(rootNode);
            this.keyboard = new UiKeyboardRouter(this);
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
            this.keyboard.Update(GetInputTimestampSeconds());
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
            using var scope = g.Borrow();
            Graphics uiGraphics = scope.Graphics;
            uiGraphics.Translate(this.viewport.WidgetOrigin.X, this.viewport.WidgetOrigin.Y + RootNode.RootKeyboardOffsetY);
            RootNode.DrawTree(uiGraphics);
            DrawGamepadHints?.Invoke(uiGraphics);
            if (DebugDrawEnabled)
            {
                UiDebugOverlay.Draw(uiGraphics, RootNode, this.viewport, InputRouter, DebugFont);
            }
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

        public void TouchBegan(Touch touch) => DispatchTouch(touch, UiPointerPhase.Down);
        public void TouchMoved(Touch touch) => DispatchTouch(touch, UiPointerPhase.Move);
        public void TouchEnded(Touch touch) => DispatchTouch(touch, UiPointerPhase.Up);
        internal void TouchCanceled(Touch touch) => DispatchTouch(touch, UiPointerPhase.Cancel);

        private void DispatchTouch(Touch touch, UiPointerPhase phase)
        {
            InputRouter.HandlePointer(new UiPointerEvent(UiPointerKind.Touch, (int)touch.IdEnt,
                ToScreenPoint(touch.Location), ToScreenPoint(touch.PreviousLocation), UiPointerButton.Primary,
                phase, 0, true) { TimestampSeconds = touch.Timestamp });
        }

        public void TouchesCanceled()
        {
            InputRouter.CancelAllPointers(UiPointerKind.Touch);
        }

        public bool KeyDown(KeyCode key) => this.keyboard.KeyDown(key);
        public void KeyUp(KeyCode key) => this.keyboard.KeyUp(key);
        public void KeyChar(TextCharacter character) => this.keyboard.KeyChar(character);
        internal void RaiseKeyDown(KeyCode key) => KeyDownReceived?.Invoke(key);
        internal void RaiseKeyChar(TextCharacter character) => KeyCharReceived?.Invoke(character);
        internal void CancelKeyRepeat() => this.keyboard.Cancel();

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

        internal static double GetInputTimestampSeconds()
        {
            return System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency;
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
