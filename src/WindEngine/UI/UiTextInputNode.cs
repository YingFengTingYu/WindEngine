using System;
using System.Globalization;

namespace WindEngine.UI
{
    public partial class UiTextInputNode : HoverableUiNode
    {
        protected override MouseCursorType HoverCursorType => MouseCursorType.Text;

        private Color borderColor = new(26, 34, 44, 255);
        private Color cursorColor = Color.White;
        private Color disabledColor = new(38, 42, 48, 190);
        private Color fillColor = new(30, 42, 54, 230);
        private Font font;
        private Color focusColor = new(255, 236, 120, 255);
        private int maxLength = int.MaxValue;
        private UiThickness padding = new(8f, 6f);
        private string placeholder = string.Empty;
        private Color placeholderColor = new(190, 198, 206, 190);
        private char passwordChar = '\0';
        private int selectionStart;
        private string text = string.Empty;
        private Color textColor = Color.White;
        private float textOffsetX;
        private int lastBackspaceCharUpdate = -1;
        private int lastBackspaceKeyUpdate = -1;
        private int draggingPointerId = int.MinValue;
        private ITextInputHandler activeTextInput;
        private UiRect lastInputBounds;
        private string compositionText = string.Empty;
        private int compositionSelectionStart;
        private int compositionSelectionLength;
        public UiTextInputNode()
        {
            Focusable = true;
            HitTestMode = UiHitTestMode.Self;
        }

        public string Text { get => this.text; set => SetText(value, true); }

        public string Placeholder
        {
            get => this.placeholder;
            set
            {
                string newValue = value ?? string.Empty;
                if (this.placeholder == newValue)
                {
                    return;
                }

                this.placeholder = newValue;
                InvalidateVisual();
            }
        }

        public Font Font
        {
            get => this.font;
            set
            {
                if (this.font == value)
                {
                    return;
                }

                this.font = value;
                InvalidateMeasure();
            }
        }

        public Color TextColor
        {
            get => this.textColor;
            set
            {
                if (this.textColor == value)
                {
                    return;
                }

                this.textColor = value;
                InvalidateVisual();
            }
        }

        public Color PlaceholderColor
        {
            get => this.placeholderColor;
            set
            {
                if (this.placeholderColor == value)
                {
                    return;
                }

                this.placeholderColor = value;
                InvalidateVisual();
            }
        }

        public Color FillColor
        {
            get => this.fillColor;
            set
            {
                this.fillColor = value;
                InvalidateVisual();
            }
        }

        public Color DisabledColor
        {
            get => this.disabledColor;
            set
            {
                this.disabledColor = value;
                InvalidateVisual();
            }
        }

        public Color BorderColor
        {
            get => this.borderColor;
            set
            {
                this.borderColor = value;
                InvalidateVisual();
            }
        }

        public Color FocusColor
        {
            get => this.focusColor;
            set
            {
                this.focusColor = value;
                InvalidateVisual();
            }
        }

        public Color CursorColor
        {
            get => this.cursorColor;
            set
            {
                this.cursorColor = value;
                InvalidateVisual();
            }
        }

        public UiThickness Padding
        {
            get => this.padding;
            set
            {
                if (this.padding == value)
                {
                    return;
                }

                this.padding = value;
                InvalidateMeasure();
            }
        }

        public int CursorIndex { get; private set; }

        public override AccessibilityInfo GetAccessibilityInfo()
        {
            // 密码只暴露字段身份；不向输出后端、日志或重复朗读缓存传递密码。
            return AccessibilityInfoProvider?.Invoke() ?? new AccessibilityInfo(string.IsNullOrEmpty(AccessibleName) ? Placeholder : AccessibleName, AccessibilityRole.TextInput, PasswordChar == '\0' ? Text : null, AccessibleDescription, Password: PasswordChar != '\0');
        }

        public int SelectionStart => this.selectionStart;

        public int MaxLength
        {
            get => this.maxLength;
            set
            {
                int newValue = Math.Max(0, value);
                if (this.maxLength == newValue)
                {
                    return;
                }

                this.maxLength = newValue;
                undo.Clear();
                redo.Clear();
                if (Text.Length > this.maxLength)
                {
                    SetText(TextInputState.TruncateUtf16(Text, this.maxLength), true);
                }
            }
        }

        public char PasswordChar
        {
            get => this.passwordChar;
            set
            {
                if (this.passwordChar == value)
                {
                    return;
                }

                this.passwordChar = value;
                undo.Clear();
                redo.Clear();
                InvalidateVisual();
            }
        }

        public event Action<UiTextInputNode, string> TextChanged;
        public event Action<UiTextInputNode, string> Submitted;
        internal bool IsComposing => !string.IsNullOrEmpty(this.compositionText);

        public void SetText(string value, bool notify)
        {
            string newValue = Multiline ? NormalizeInput(value) : value ?? string.Empty;
            if (newValue.Length > MaxLength)
            {
                newValue = TextInputState.TruncateUtf16(newValue, MaxLength);
            }

            if (this.text == newValue)
            {
                CursorIndex = ClampCursor(CursorIndex);
                this.selectionStart = ClampCursor(this.selectionStart);
                return;
            }

            undo.Clear();
            redo.Clear();
            this.text = newValue;
            ClearComposition(false);
            CursorIndex = ClampCursor(CursorIndex);
            this.selectionStart = ClampCursor(this.selectionStart);
            InvalidateVisual();
            if (notify)
            {
                if (PasswordChar == '\0') NotifyAccessibilityChanged();
                TextChanged?.Invoke(this, this.text);
            }

            SyncNativeTextInputState();
        }

        public void SetCursorIndex(int cursorIndex)
        {
            preferredX = null;
            preferredLine = -1;
            int normalizedIndex = ClampCursor(cursorIndex);
            if (CursorIndex == normalizedIndex && this.selectionStart == normalizedIndex)
            {
                return;
            }

            CursorIndex = normalizedIndex;
            this.selectionStart = normalizedIndex;
            ClearComposition(false);
            InvalidateVisual();
            SyncNativeTextInputState();
        }

        public void SetSelection(int start, int end)
        {
            preferredX = null;
            preferredLine = -1;
            int normalizedStart = ClampCursor(start);
            int normalizedEnd = ClampCursor(end);
            if (this.selectionStart == normalizedStart && CursorIndex == normalizedEnd)
            {
                return;
            }

            this.selectionStart = normalizedStart;
            CursorIndex = normalizedEnd;
            ClearComposition(false);
            InvalidateVisual();
            SyncNativeTextInputState();
        }

        internal TextInputState GetTextInputState()
        {
            UiRect bounds = GetAbsoluteBounds();
            UiRect innerRect = new(Padding.Left, Padding.Top, Math.Max(0f, Bounds.Width - Padding.Horizontal), Math.Max(0f, Bounds.Height - Padding.Vertical));
            UiPoint localCaret = Multiline ? GetMultilineCaret() : new(innerRect.X + GetTextWidthBeforeCursor() - textOffsetX, innerRect.Y);
            UiPoint caretTop = LocalToAbsolute(localCaret);
            Rect scaledControl = ScaleRectangle(bounds);
            Rect scaledCaret = ScaleRectangle(new UiRect(caretTop.X, caretTop.Y, 1f, Multiline ? LineHeight : Math.Max(1f, innerRect.Height)));
            return new TextInputState(Text, this.selectionStart, CursorIndex, MaxLength, ToTextInputRectangle(scaledControl), ToTextInputRectangle(scaledCaret), Multiline);
        }

        internal TextInputState ApplyTextInputEdit(TextInputEdit edit)
        {
            if (edit.Kind == TextInputEditKind.SetSelection)
            {
                SetSelection(edit.SelectionAnchor, edit.SelectionCaret);
                return GetTextInputState();
            }

            int replacementStart = TextInputState.NormalizeUtf16Index(Text, Math.Min(edit.ReplacementStart, edit.ReplacementEnd));
            int replacementEnd = TextInputState.NormalizeUtf16Index(Text, Math.Max(edit.ReplacementStart, edit.ReplacementEnd));
            replacementEnd = Math.Max(replacementStart, replacementEnd);
            string requestedText = NormalizeInput(edit.Text);
            int allowedLength = Math.Max(0, MaxLength - (Text.Length - (replacementEnd - replacementStart)));
            string replacementText = TextInputState.TruncateUtf16(requestedText, allowedLength);
            string newText = Text.Remove(replacementStart, replacementEnd - replacementStart).Insert(replacementStart, replacementText);
            bool changed = newText != Text;
            if (changed) RememberEdit();
            this.text = newText;
            ClearComposition(false);
            int MapSelection(int index)
            {
                int offset = index - replacementStart;
                if (Multiline && offset > 0 && offset < edit.Text.Length && edit.Text.Contains('\r'))
                    return ClampCursor(replacementStart + Math.Min(replacementText.Length, NormalizeInput(edit.Text[..offset]).Length));
                return ClampCursor(TextInputState.RemapReplacementIndex(index, replacementStart, edit.Text.Length, replacementText.Length));
            }
            this.selectionStart = MapSelection(edit.SelectionAnchor);
            CursorIndex = MapSelection(edit.SelectionCaret);
            InvalidateVisual();
            if (changed)
            {
                if (PasswordChar == '\0') NotifyAccessibilityChanged();
                TextChanged?.Invoke(this, Text);
            }

            SyncNativeTextInputState();
            return GetTextInputState();
        }

        internal void ApplyTextComposition(TextCompositionEventArgs composition)
        {
            if (composition == null)
            {
                return;
            }

            this.compositionText = NormalizeInput(composition.Text);
            this.compositionSelectionStart = Math.Clamp(composition.SelectionStart, 0, this.compositionText.Length);
            this.compositionSelectionLength = Math.Clamp(composition.SelectionLength, 0, this.compositionText.Length - this.compositionSelectionStart);
            InvalidateVisual();
        }

        internal void CommitTextInput(string value)
        {
            if (!Multiline && value is "\r" or "\n")
            {
                if (!IsComposing && !enterKeyHeld) Submitted?.Invoke(this, Text);
                return;
            }
            ClearComposition(false);
            InsertText(NormalizeInput(value));
        }

        public void ApplyStyle(UiStyle style)
        {
            if (style == null)
            {
                throw new ArgumentNullException(nameof(style));
            }

            Font = style.Font ?? Font;
            TextColor = style.TextColor;
            FillColor = style.NormalColor;
            FocusColor = style.FocusColor;
            BorderColor = style.BorderColor.Alpha > 0 ? style.BorderColor : BorderColor;
            if (style.Padding != UiThickness.Zero)
            {
                Padding = style.Padding;
            }
        }

        protected internal override bool OnPointerEvent(UiInputRouter inputRouter, UiPointerEvent e)
        {
            switch (e.Phase)
            {
                case UiPointerPhase.Wheel when Multiline:
                    GetMultilineCaret();
                    float before = scrollY;
                    scrollY = Math.Clamp(scrollY - e.WheelSteps * LineHeight * 3, 0,
                        Math.Max(0, lines.Count * LineHeight - Math.Max(1, Bounds.Height - Padding.Vertical)));
                    InvalidateVisual();
                    return scrollY != before;
                case UiPointerPhase.Down:
                    ClearComposition(false);
                    this.draggingPointerId = e.PointerId;
                    UiPoint downPoint = AbsoluteToLocal(e.Position);
                    int cursorIndex = GetPointerIndex(downPoint);
                    if (e.ClickCount >= 3)
                    {
                        SetSelection(0, Text.Length);
                    }
                    else if (e.ClickCount == 2)
                    {
                        SelectWordAt(cursorIndex);
                    }
                    else
                    {
                        SetCursorIndex(cursorIndex);
                    }

                    ITextInputHandler inputHandler = Services?.TextInput;
                    if (IsFocused && inputHandler is { Enabled: false })
                    {
                        inputHandler.StartTextInput(GetTextInputState());
                    }

                    return true;
                case UiPointerPhase.Move:
                    if (this.draggingPointerId == e.PointerId)
                    {
                        UiPoint movePoint = AbsoluteToLocal(e.Position);
                        SetSelection(this.selectionStart, GetPointerIndex(movePoint));
                    }

                    return true;
                case UiPointerPhase.Up:
                case UiPointerPhase.Cancel:
                    if (this.draggingPointerId == e.PointerId)
                    {
                        this.draggingPointerId = int.MinValue;
                    }

                    return true;
                default:
                    return base.OnPointerEvent(inputRouter, e);
            }
        }

        protected override void OnFocusChanged(bool focused)
        {
            base.OnFocusChanged(focused);
            enterKeyHeld = false;
            if (focused)
            {
                Services?.BeginTextInputCapture();
                activeTextInput = Services?.TextInput;
                lastInputBounds = GetAbsoluteBounds();
                activeTextInput?.StartTextInput(GetTextInputState());
            }
            else
            {
                ClearComposition(false);
                // A popup may already have been detached from its services when focus is restored.
                var handler = activeTextInput;
                activeTextInput = null;
                handler?.StopTextInput();
            }

            InvalidateVisual();
        }

        public override void OnUnreachable()
        {
            SetFocused(false);
            base.OnUnreachable();
        }

        protected internal override bool OnKeyDown(UiInputRouter inputRouter, KeyCode key)
        {
            if (IsComposing && key is KeyCode.Return or KeyCode.Up or KeyCode.Down)
            {
                if (key == KeyCode.Return) enterKeyHeld = true;
                return true;
            }
            if (Multiline && HandleMultilineKey(key)) return true;
            if (IsControlDown())
            {
                if (key == (KeyCode)'A')
                {
                    SetSelection(0, Text.Length);
                    return true;
                }

                if (Services?.TextInput is IClipboardHandler clipboard)
                {
                    if (key == (KeyCode)'C' && HasSelection)
                    {
                        clipboard.SetClipboardText(GetSelectedText());
                        return true;
                    }

                    if (key == (KeyCode)'X' && HasSelection)
                    {
                        clipboard.SetClipboardText(GetSelectedText());
                        DeleteSelection();
                        return true;
                    }

                    if (key == (KeyCode)'V')
                    {
                        InsertText(NormalizeInput(clipboard.GetClipboardText()));
                        return true;
                    }
                }
            }

            switch (key)
            {
                case KeyCode.Left:
                    MoveCursor(GetPreviousTextElementIndex(Text, CursorIndex), IsShiftDown());
                    return true;
                case KeyCode.Right:
                    MoveCursor(GetNextTextElementIndex(Text, CursorIndex), IsShiftDown());
                    return true;
                case KeyCode.Home:
                    MoveCursor(0, IsShiftDown());
                    return true;
                case KeyCode.End:
                    MoveCursor(Text.Length, IsShiftDown());
                    return true;
                case KeyCode.Back:
                    int keyUpdateCount = GetWidgetUpdateCount();
                    if (keyUpdateCount >= 0 && this.lastBackspaceCharUpdate == keyUpdateCount)
                    {
                        return true;
                    }

                    DeleteBack();
                    if (keyUpdateCount >= 0)
                    {
                        this.lastBackspaceKeyUpdate = keyUpdateCount;
                    }

                    return true;
                case KeyCode.Delete:
                    DeleteForward();
                    return true;
                case KeyCode.Return:
                    enterKeyHeld = true;
                    Submitted?.Invoke(this, Text);
                    return true;
                case KeyCode.Space:
                    return true;
                default:
                    return false;
            }
        }

        protected internal override bool OnTextInput(UiInputRouter inputRouter, TextCharacter character)
        {
            char value = character;
            if (value == '\b')
            {
                int charUpdateCount = GetWidgetUpdateCount();
                if (charUpdateCount >= 0 && this.lastBackspaceKeyUpdate == charUpdateCount)
                {
                    return true;
                }

                DeleteBack();
                if (charUpdateCount >= 0)
                {
                    this.lastBackspaceCharUpdate = charUpdateCount;
                }

                return true;
            }

            if (value == '\r' || value == '\n')
            {
                if (!IsComposing && !enterKeyHeld)
                {
                    if (Multiline) InsertText("\n");
                    else Submitted?.Invoke(this, Text);
                }
                return true;
            }

            if (value == '\u007f')
            {
                DeleteForward();
                return true;
            }

            if (value == '\t' || char.IsControl(value))
            {
                return false;
            }

            InsertText(value.ToString());
            return true;
        }

        protected internal override bool OnCommand(UiInputRouter inputRouter, UiCommand command)
        {
            if (command == UiCommand.Activate)
            {
                Submitted?.Invoke(this, Text);
                return true;
            }

            return base.OnCommand(inputRouter, command);
        }

        protected override UiSize MeasureSelf(UiSize availableSize)
        {
            UiSize naturalSize = GetNaturalSize();
            bool stretchX = Layout.AnchorMin.X != Layout.AnchorMax.X || Layout.HorizontalAlignment == UiHorizontalAlignment.Stretch;
            bool stretchY = Layout.AnchorMin.Y != Layout.AnchorMax.Y || Layout.VerticalAlignment == UiVerticalAlignment.Stretch;
            float width = Layout.Width ?? (stretchX ? availableSize.Width : naturalSize.Width);
            float height = Layout.Height ?? (stretchY ? availableSize.Height : naturalSize.Height);
            return new UiSize(ClampSize(width, Layout.MinWidth, Layout.MaxWidth), ClampSize(height, Layout.MinHeight, Layout.MaxHeight));
        }

        protected override void ArrangeChildren()
        {
            base.ArrangeChildren();
            if (activeTextInput == null) return;
            UiRect bounds = GetAbsoluteBounds();
            if (bounds == lastInputBounds) return;
            lastInputBounds = bounds;
            SyncNativeTextInputState();
        }

        protected override void DrawSelf(Graphics g)
        {
            UiRect bounds = GetAbsoluteBounds();
            g.SetColor(Enabled ? FillColor : DisabledColor);
            g.FillRect(bounds.ToRect());
            g.SetColor(IsFocused ? FocusColor : BorderColor);
            g.DrawRect(bounds.ToRect());
            if (Font == null)
            {
                return;
            }

            if (Multiline) { DrawMultiline(g); return; }
            UpdateTextOffset();
            UiRect innerRect = new UiRect(Padding.Left, Padding.Top, Math.Max(0f, Bounds.Width - Padding.Horizontal), Math.Max(0f, Bounds.Height - Padding.Vertical));
            Graphics clippedGraphics = Graphics.GetNew(g);
            clippedGraphics.ClipRect(LocalToAbsolute(innerRect).ToRect());
            DrawSelection(clippedGraphics, innerRect);
            DrawTextContent(clippedGraphics, innerRect);
            DrawComposition(clippedGraphics, innerRect);
            if (IsFocused)
            {
                DrawCursor(clippedGraphics, innerRect);
            }

            clippedGraphics.PrepareForReuse();
        }

        private void DrawTextContent(Graphics g, UiRect innerRect)
        {
            string displayText = GetDisplayText();
            bool drawPlaceholder = string.IsNullOrEmpty(displayText) && !string.IsNullOrEmpty(Placeholder);
            string textToDraw = drawPlaceholder ? Placeholder : displayText;
            if (string.IsNullOrEmpty(textToDraw))
            {
                return;
            }

            Color color = drawPlaceholder ? PlaceholderColor : TextColor;
            float baselineY = innerRect.Y + ((innerRect.Height + Font.GetAscent()) * 0.5f) - 2f;
            DrawText(g, Font, textToDraw, color, new UiPoint(innerRect.X - this.textOffsetX, baselineY));
        }

        private void DrawCursor(Graphics g, UiRect innerRect)
        {
            if (!string.IsNullOrEmpty(this.compositionText) && this.compositionSelectionLength > 0)
            {
                return;
            }

            float cursorX = innerRect.X + GetTextWidthBeforeCursor() - this.textOffsetX;
            UiPoint top = LocalToAbsolute(new UiPoint(cursorX, innerRect.Y + 3f));
            UiPoint bottom = LocalToAbsolute(new UiPoint(cursorX, innerRect.Bottom - 3f));
            g.SetColor(CursorColor);
            g.DrawLine((int)top.X, (int)top.Y, (int)bottom.X, (int)bottom.Y);
        }

        private void InsertText(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return;
            }

            int selectionLength = Math.Abs(CursorIndex - this.selectionStart);
            int allowedCount = Math.Min(value.Length, MaxLength - (Text.Length - selectionLength));
            if (allowedCount <= 0)
            {
                return;
            }

            string insertText = TextInputState.TruncateUtf16(value, allowedCount);
            if (insertText.Length == 0)
            {
                return;
            }

            RememberEdit();
            int insertIndex = Math.Min(CursorIndex, this.selectionStart);
            if (selectionLength > 0)
            {
                this.text = Text.Remove(insertIndex, selectionLength);
            }

            this.text = Text.Insert(insertIndex, insertText);
            CursorIndex = insertIndex + insertText.Length;
            this.selectionStart = CursorIndex;
            ClearComposition(false);
            InvalidateVisual();
            if (PasswordChar == '\0') NotifyAccessibilityChanged();
            TextChanged?.Invoke(this, Text);
            SyncNativeTextInputState();
        }

        private void DeleteBack()
        {
            if (DeleteSelection())
            {
                return;
            }

            if (CursorIndex <= 0 || Text.Length == 0)
            {
                return;
            }

            int previousIndex = GetPreviousTextElementIndex(Text, CursorIndex);
            RememberEdit();
            this.text = Text.Remove(previousIndex, CursorIndex - previousIndex);
            CursorIndex = previousIndex;
            this.selectionStart = CursorIndex;
            ClearComposition(false);
            InvalidateVisual();
            if (PasswordChar == '\0') NotifyAccessibilityChanged();
            TextChanged?.Invoke(this, Text);
            SyncNativeTextInputState();
        }

        private void DeleteForward()
        {
            if (DeleteSelection())
            {
                return;
            }

            if (CursorIndex >= Text.Length || Text.Length == 0)
            {
                return;
            }

            int nextIndex = GetNextTextElementIndex(Text, CursorIndex);
            RememberEdit();
            this.text = Text.Remove(CursorIndex, nextIndex - CursorIndex);
            ClearComposition(false);
            InvalidateVisual();
            if (PasswordChar == '\0') NotifyAccessibilityChanged();
            TextChanged?.Invoke(this, Text);
            SyncNativeTextInputState();
        }

        private bool DeleteSelection()
        {
            if (!HasSelection)
            {
                return false;
            }

            int start = Math.Min(CursorIndex, this.selectionStart);
            int length = Math.Abs(CursorIndex - this.selectionStart);
            RememberEdit();
            this.text = Text.Remove(start, length);
            CursorIndex = start;
            this.selectionStart = start;
            ClearComposition(false);
            InvalidateVisual();
            if (PasswordChar == '\0') NotifyAccessibilityChanged();
            TextChanged?.Invoke(this, Text);
            SyncNativeTextInputState();
            return true;
        }

        private bool HasSelection => CursorIndex != this.selectionStart;

        private string GetSelectedText()
        {
            int start = Math.Min(CursorIndex, this.selectionStart);
            return Text.Substring(start, Math.Abs(CursorIndex - this.selectionStart));
        }

        private void MoveCursor(int cursorIndex, bool extendSelection)
        {
            int normalizedIndex = ClampCursor(cursorIndex);
            if (!extendSelection && HasSelection)
            {
                normalizedIndex = cursorIndex < CursorIndex ? Math.Min(CursorIndex, this.selectionStart) : Math.Max(CursorIndex, this.selectionStart);
            }

            if (extendSelection)
            {
                SetSelection(this.selectionStart, normalizedIndex);
            }
            else
            {
                SetCursorIndex(normalizedIndex);
            }
        }

        private void DrawSelection(Graphics g, UiRect innerRect)
        {
            if (!IsFocused || !HasSelection || IsComposing || Font == null)
            {
                return;
            }

            int start = Math.Min(CursorIndex, this.selectionStart);
            int end = Math.Max(CursorIndex, this.selectionStart);
            string displayText = GetDisplayText();
            float startX = innerRect.X + MeasureTextWidth(displayText.Substring(0, start)) - this.textOffsetX;
            float endX = innerRect.X + MeasureTextWidth(displayText.Substring(0, end)) - this.textOffsetX;
            UiRect localSelection = new(startX, innerRect.Y + 2f, endX - startX, innerRect.Height - 4f);
            g.SetColor(new Color(FocusColor.Red, FocusColor.Green, FocusColor.Blue, 96));
            g.FillRect(LocalToAbsolute(localSelection).ToRect());
        }

        private int GetCursorIndexAt(float localX)
        {
            if (Font == null || Text.Length == 0)
            {
                return 0;
            }

            string displayText = GetDisplayText();
            float targetX = localX - Padding.Left + this.textOffsetX;
            float previousWidth = 0f;
            for (int i = 0; i < displayText.Length;)
            {
                WindEngine.Font.DecodeRune(displayText.AsSpan(i), out int consumed);
                float nextWidth = MeasureTextWidth(displayText.Substring(0, i + consumed));
                if (targetX < ((previousWidth + nextWidth) * 0.5f))
                {
                    return i;
                }

                previousWidth = nextWidth;
                i += consumed;
            }

            return Text.Length;
        }

        private void UpdateTextOffset()
        {
            if (Font == null)
            {
                this.textOffsetX = 0f;
                return;
            }

            float visibleWidth = Math.Max(0f, Bounds.Width - Padding.Horizontal);
            float totalWidth = MeasureTextWidth(GetDisplayText());
            float cursorX = GetTextWidthBeforeCursor();
            if (cursorX - this.textOffsetX > visibleWidth)
            {
                this.textOffsetX = cursorX - visibleWidth;
            }
            else if (cursorX - this.textOffsetX < 0f)
            {
                this.textOffsetX = cursorX;
            }

            this.textOffsetX = Clamp(this.textOffsetX, 0f, Math.Max(0f, totalWidth - visibleWidth));
        }

        private float GetTextWidthBeforeCursor()
        {
            if (Font == null)
            {
                return 0f;
            }

            string displayText = GetDisplayText();
            int displayCursor = DisplayCaret;

            if (displayCursor <= 0)
            {
                return 0f;
            }

            return MeasureTextWidth(displayText.Substring(0, Math.Min(displayCursor, displayText.Length)));
        }

        private string GetDisplayText()
        {
            string displayText = TextWithComposition();
            if (PasswordChar == '\0' || displayText.Length == 0)
            {
                return displayText;
            }

            return new string(PasswordChar, displayText.Length);
        }

        private void DrawComposition(Graphics g, UiRect innerRect)
        {
            if (Font == null || string.IsNullOrEmpty(this.compositionText))
            {
                return;
            }

            string displayText = GetDisplayText();
            int compositionStart = CompositionStart;
            int compositionEnd = Math.Min(displayText.Length, compositionStart + this.compositionText.Length);
            float startX = innerRect.X + MeasureTextWidth(displayText.Substring(0, compositionStart)) - this.textOffsetX;
            float endX = innerRect.X + MeasureTextWidth(displayText.Substring(0, compositionEnd)) - this.textOffsetX;
            UiPoint underlineStart = LocalToAbsolute(new UiPoint(startX, innerRect.Bottom - 2f));
            UiPoint underlineEnd = LocalToAbsolute(new UiPoint(endX, innerRect.Bottom - 2f));
            g.SetColor(CursorColor);
            g.DrawLine((int)underlineStart.X, (int)underlineStart.Y, (int)underlineEnd.X, (int)underlineEnd.Y);
            if (this.compositionSelectionLength <= 0)
            {
                return;
            }

            int selectedStart = Math.Min(compositionEnd, compositionStart + this.compositionSelectionStart);
            int selectedEnd = Math.Min(compositionEnd, selectedStart + this.compositionSelectionLength);
            float selectedStartX = innerRect.X + MeasureTextWidth(displayText.Substring(0, selectedStart)) - this.textOffsetX;
            float selectedEndX = innerRect.X + MeasureTextWidth(displayText.Substring(0, selectedEnd)) - this.textOffsetX;
            UiRect selection = new(selectedStartX, innerRect.Bottom - 4f, selectedEndX - selectedStartX, 3f);
            g.FillRect(LocalToAbsolute(selection).ToRect());
        }

        private void SelectWordAt(int index)
        {
            if (Text.Length == 0)
            {
                SetCursorIndex(0);
                return;
            }

            int characterIndex = index >= Text.Length ? GetPreviousTextElementIndex(Text, Text.Length) : ClampCursor(index);
            bool wordCharacter = IsWordCharacter(Text, characterIndex);
            int start = characterIndex;
            int end = GetNextTextElementIndex(Text, characterIndex);
            while (start > 0)
            {
                int previous = GetPreviousTextElementIndex(Text, start);
                if (IsWordCharacter(Text, previous) != wordCharacter)
                {
                    break;
                }

                start = previous;
            }

            while (end < Text.Length && IsWordCharacter(Text, end) == wordCharacter)
            {
                end = GetNextTextElementIndex(Text, end);
            }

            SetSelection(start, end);
        }

        private void ClearComposition(bool invalidate)
        {
            if (string.IsNullOrEmpty(this.compositionText) && this.compositionSelectionStart == 0 && this.compositionSelectionLength == 0)
            {
                return;
            }

            this.compositionText = string.Empty;
            this.compositionSelectionStart = 0;
            this.compositionSelectionLength = 0;
            if (invalidate)
            {
                InvalidateVisual();
            }
        }

        private void SyncNativeTextInputState()
        {
            ITextInputHandler handler = Services?.TextInput;
            if (IsFocused && handler is { Enabled: true })
            {
                handler.UpdateTextInputState(GetTextInputState());
            }
        }

        private Rect ScaleRectangle(UiRect rectangle)
        {
            Rect logicalRectangle = rectangle.ToRect();
            ScreenScales scales = Services?.ScreenScales;
            return scales == null ? logicalRectangle : scales.Scale(logicalRectangle);
        }

        private static TextInputRectangle ToTextInputRectangle(Rect rectangle)
        {
            return new TextInputRectangle(rectangle.X, rectangle.Y, rectangle.Width, rectangle.Height);
        }

        private static int GetPreviousTextElementIndex(string value, int index)
        {
            int normalizedIndex = Math.Clamp(index, 0, value.Length);
            if (normalizedIndex <= 0)
            {
                return 0;
            }

            int[] textElements = StringInfo.ParseCombiningCharacters(value);
            for (int i = textElements.Length - 1; i >= 0; i--)
            {
                if (textElements[i] < normalizedIndex)
                {
                    return textElements[i];
                }
            }

            return 0;
        }

        private static int GetNextTextElementIndex(string value, int index)
        {
            int normalizedIndex = Math.Clamp(index, 0, value.Length);
            int[] textElements = StringInfo.ParseCombiningCharacters(value);
            foreach (int textElement in textElements)
            {
                if (textElement > normalizedIndex)
                {
                    return textElement;
                }
            }

            return value.Length;
        }

        private static bool IsWordCharacter(string value, int index)
        {
            UnicodeCategory category = CharUnicodeInfo.GetUnicodeCategory(value, index);
            return category is UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter or UnicodeCategory.TitlecaseLetter or UnicodeCategory.ModifierLetter or UnicodeCategory.OtherLetter or UnicodeCategory.DecimalDigitNumber or UnicodeCategory.LetterNumber or UnicodeCategory.OtherNumber or UnicodeCategory.ConnectorPunctuation;
        }

        private UiSize GetNaturalSize()
        {
            float textHeight = Font?.GetHeight() ?? 18f;
            return new UiSize(220f, textHeight * (Multiline ? 4 : 1) + Padding.Vertical);
        }

        private int ClampCursor(int cursorIndex)
        {
            return TextInputState.NormalizeUtf16Index(Text, cursorIndex);
        }

        private static float Clamp(float value, float minimum, float maximum)
        {
            return Math.Min(maximum, Math.Max(minimum, value));
        }

        private static float ClampSize(float size, float? minimum, float? maximum)
        {
            float result = Math.Max(0f, size);
            if (minimum.HasValue)
            {
                result = Math.Max(result, minimum.Value);
            }

            if (maximum.HasValue)
            {
                result = Math.Min(result, maximum.Value);
            }

            return Math.Max(0f, result);
        }

        private int GetWidgetUpdateCount()
        {
            return Services?.UpdateCount ?? -1;
        }

        private bool IsControlDown()
        {
            bool[] keyDown = Services?.KeyDown;
            return keyDown != null && keyDown[(int)KeyCode.Control];
        }

        private bool IsShiftDown()
        {
            bool[] keyDown = Services?.KeyDown;
            return keyDown != null && keyDown[(int)KeyCode.Shift];
        }

        private static string GetSingleLineClipboardText(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            int length = TextInputState.GetSingleLineLength(value);
            return length == value.Length ? value : value.Substring(0, length);
        }

        private float MeasureTextWidth(string value)
        {
            if (Font == null || string.IsNullOrEmpty(value))
            {
                return 0f;
            }

            if (Font is not TrueTypeFont trueTypeFont)
            {
                return Font.StringWidth(value);
            }

            return trueTypeFont.MeasureTextWidth(value);
        }
    }
}
