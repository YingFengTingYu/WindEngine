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
        private TextCaret caret, anchor;
        private int selectionStart { get => anchor.Offset; set => anchor = new(value); }
        public TextCaret Caret => caret;
        public TextCaret SelectionAnchor => anchor;
        private string text = string.Empty;
        private string boundaryText;
        private int[] graphemeStarts;
        private Color textColor = Color.White;
        private float textOffsetX;
        private int lastBackspaceCharUpdate = -1;
        private int lastBackspaceKeyUpdate = -1;
        private int draggingPointerId = int.MinValue;
        private ITextInputHandler activeTextInput;
        private TextInputState lastInputState;
        private (Task<bool> Write, EditState Selection, IAsyncClipboardHandler Clipboard)? pendingCut;
        private string compositionText = string.Empty;
        private string compositionDisplayText;
        private int compositionDisplayCaret;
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
                SyncNativeTextInputState();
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
                SyncNativeTextInputState();
            }
        }

        public int CursorIndex { get => caret.Offset; private set => caret = new(value); }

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
                    SetText(Text, true);
                }
                else SyncNativeTextInputState();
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
                SyncNativeTextInputState();
            }
        }

        public event Action<UiTextInputNode, string> TextChanged;
        public event Action<UiTextInputNode, string> Submitted;
        internal bool IsComposing => !string.IsNullOrEmpty(this.compositionText);

        public void SetText(string value, bool notify)
        {
            string newValue = NormalizeInput(value);
            if (newValue.Length > MaxLength)
            {
                newValue = TruncateInput(newValue, MaxLength);
            }

            if (this.text == newValue)
            {
                return;
            }

            undo.Clear();
            redo.Clear();
            pendingCut = null;
            this.text = newValue;
            ClearComposition(false);
            (this.selectionStart, CursorIndex) = ClampSelection(selectionStart, CursorIndex);
            preferredX = null;
            InvalidateVisual();
            if (notify)
            {
                if (PasswordChar == '\0') NotifyAccessibilityChanged();
                TextChanged?.Invoke(this, this.text);
            }

            SyncNativeTextInputState();
        }

        public void SetCursorIndex(int cursorIndex) => SetSelection(cursorIndex, cursorIndex);

        public void SetSelection(int start, int end)
        {
            if (start == selectionStart && end == CursorIndex) return;
            SetSelection(new TextCaret(start), new TextCaret(end));
        }

        public void SetSelection(TextCaret start, TextCaret end)
        {
            var (from, to) = ClampSelection(start.Offset, end.Offset);
            start = start with { Offset = from };
            end = end with { Offset = to };
            preferredX = null;
            if (anchor == start && caret == end) return;
            pendingCut = null;
            anchor = start;
            caret = end;
            ClearComposition(false);
            InvalidateVisual();
            SyncNativeTextInputState();
        }

        private UiRect InnerRect => new(Padding.Left, Padding.Top,
            Math.Max(0f, Bounds.Width - Padding.Horizontal), Math.Max(0f, Bounds.Height - Padding.Vertical));

        internal TextInputState GetTextInputState()
        {
            UiTransform transform = GetAbsoluteTransform();
            UiRect bounds = transform.TransformRect(new UiRect(0f, 0f, Bounds.Width, Bounds.Height));
            UiRect innerRect = InnerRect;
            UiRect localCaret = Multiline ? GetMultilineCaretRect(GetMultilineLayout()) : GetSingleLineCaretRect(innerRect);
            UiPoint origin = WidgetDrawingOrigin;
            Rect scaledControl = ScaleRectangle(bounds.Offset(origin.X, origin.Y));
            Rect scaledCaret = ScaleRectangle(transform.TransformRect(localCaret).Offset(origin.X, origin.Y));
            return new TextInputState(Text, this.selectionStart, CursorIndex, MaxLength, ToTextInputRectangle(scaledControl), ToTextInputRectangle(scaledCaret), Multiline);
        }

        internal TextInputState ApplyTextInputEdit(TextInputEdit edit)
        {
            if (edit.Kind == TextInputEditKind.SetSelection)
            {
                var (from, to) = ClampSelection(edit.SelectionAnchor, edit.SelectionCaret);
                var (start, end) = GetNativeCarets(from, to, textChanged: false);
                if (start != anchor || end != caret) SetSelection(start, end);
                return GetTextInputState();
            }

            int replacementStart = TextInputState.NormalizeUtf16Index(Text, Math.Min(edit.ReplacementStart, edit.ReplacementEnd));
            int replacementEnd = TextInputState.NormalizeUtf16Index(Text, Math.Max(edit.ReplacementStart, edit.ReplacementEnd));
            replacementEnd = Math.Max(replacementStart, replacementEnd);
            int requestedStart = replacementStart, requestedEnd = replacementEnd;
            // Native editors send minimal UTF-16 diffs (including replacements of individual
            // marks). A plain deletion, like Backspace, removes whole committed graphemes.
            if (edit.Text.Length == 0 && replacementStart < replacementEnd)
                (replacementStart, replacementEnd) = ClampSelection(replacementStart, replacementEnd);
            string requestedText = NormalizeInput(edit.Text);
            int allowedLength = Math.Max(0, MaxLength - (Text.Length - (replacementEnd - replacementStart)));
            string replacementText = TruncateInput(requestedText, allowedLength);
            string newText = Text.Remove(replacementStart, replacementEnd - replacementStart).Insert(replacementStart, replacementText);
            bool changed = newText != Text;
            if (changed) RememberEdit();
            this.text = newText;
            ClearComposition(false);
            int MapSelection(int index)
            {
                if (requestedStart != replacementStart || requestedEnd != replacementEnd)
                {
                    int extra = requestedStart - replacementStart + replacementEnd - requestedEnd;
                    return index < replacementStart ? index : Math.Max(replacementStart, index - extra);
                }
                int offset = index - replacementStart;
                if (offset > 0 && offset < edit.Text.Length)
                    return replacementStart + MapInputOffset(edit.Text, offset, replacementText.Length);
                return TextInputState.RemapReplacementIndex(index, replacementStart, edit.Text.Length, replacementText.Length);
            }
            var (anchorOffset, caretOffset) = ClampSelection(MapSelection(edit.SelectionAnchor), MapSelection(edit.SelectionCaret));
            var (newAnchor, newCaret) = GetNativeCarets(anchorOffset, caretOffset, changed);
            if (newAnchor != anchor || newCaret != caret)
            {
                preferredX = null;
                pendingCut = null;
            }
            (anchor, caret) = (newAnchor, newCaret);
            InvalidateVisual();
            if (changed)
            {
                if (PasswordChar == '\0') NotifyAccessibilityChanged();
                TextChanged?.Invoke(this, Text);
            }

            SyncNativeTextInputState();
            return GetTextInputState();
        }

        // Native selection offsets carry no affinity. Keep the existing visual side of unmoved endpoints.
        private (TextCaret Anchor, TextCaret Caret) GetNativeCarets(int start, int end, bool textChanged) =>
            (textChanged || start != anchor.Offset ? new(start) : anchor, textChanged || end != caret.Offset ? new(end) : caret);

        internal void ApplyTextComposition(TextCompositionEventArgs composition)
        {
            if (composition == null)
            {
                return;
            }

            this.compositionText = NormalizeInput(composition.Text);
            this.compositionSelectionStart = MapInputOffset(composition.Text, composition.SelectionStart, this.compositionText.Length);
            int selectionEnd = MapInputOffset(composition.Text, composition.SelectionStart + composition.SelectionLength, this.compositionText.Length);
            this.compositionSelectionLength = selectionEnd - this.compositionSelectionStart;
            compositionDisplayText = null;
            compositionDisplayCaret = 0;
            if (IsComposing)
            {
                pendingCut = null;
                int start = CompositionStart, end = Math.Max(selectionStart, CursorIndex);
                compositionDisplayText = string.Concat(Text.AsSpan(0, start), compositionText.AsSpan(), Text.AsSpan(end));
                int requested = start + compositionSelectionStart;
                // The preedit can form a grapheme with text outside its replacement range.
                int edge = 0;
                while (edge < requested) edge += UnicodeBreaks.GraphemeLength(compositionDisplayText.AsSpan(edge));
                compositionDisplayCaret = edge;
            }
            InvalidateVisual();
            SyncNativeTextInputState();
        }

        internal void CommitTextInput(string value)
        {
            if (!Multiline && value is "\r" or "\n")
            {
                if (!IsComposing && !enterKeyHeld) Submitted?.Invoke(this, Text);
                return;
            }
            ClearComposition(true);
            InsertText(value);
            SyncNativeTextInputState();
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
                    var layout = GetMultilineLayout();
                    GetMultilineCaret(layout);
                    float before = scrollY;
                    scrollY = Math.Clamp(scrollY - e.WheelSteps * LineHeight * 3, 0, MaxScrollY(layout));
                    InvalidateVisual();
                    if (scrollY != before) SyncNativeTextInputState();
                    return scrollY != before;
                case UiPointerPhase.Down:
                    this.draggingPointerId = e.PointerId;
                    UiPoint downPoint = AbsoluteToLocal(e.Position);
                    var pointerCaret = GetPointerCaret(downPoint);
                    bool clearedComposition = ClearComposition(true);
                    if (e.ClickCount >= 3)
                    {
                        SetSelection(0, Text.Length);
                    }
                    else if (e.ClickCount == 2)
                    {
                        SelectWordAt(pointerCaret);
                    }
                    else
                    {
                        SetSelection(pointerCaret, pointerCaret);
                    }

                    ITextInputHandler inputHandler = Services?.TextInput;
                    if (IsFocused && inputHandler is { Enabled: false })
                    {
                        inputHandler.StartTextInput(GetTextInputState());
                    }
                    else if (clearedComposition) SyncNativeTextInputState();

                    return true;
                case UiPointerPhase.Move:
                    if (this.draggingPointerId == e.PointerId)
                    {
                        UiPoint movePoint = AbsoluteToLocal(e.Position);
                        var dragCaret = GetPointerCaret(movePoint);
                        bool cancelledPreedit = ClearComposition(true);
                        SetSelection(anchor, dragCaret);
                        if (cancelledPreedit) SyncNativeTextInputState();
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
                activeTextInput?.StartTextInput(lastInputState = GetTextInputState());
            }
            else
            {
                ClearComposition(false);
                pendingCut = null;
                // A popup may already have been detached from its services when focus is restored.
                var handler = activeTextInput;
                activeTextInput = null;
                lastInputState = null;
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
            // The IME owns navigation until it commits or cancels the preedit.
            if (IsComposing && key is KeyCode.Return or KeyCode.Up or KeyCode.Down or
                KeyCode.Left or KeyCode.Right or KeyCode.Home or KeyCode.End)
            {
                if (key == KeyCode.Return) enterKeyHeld = true;
                return true;
            }
            if (Multiline && HandleMultilineKey(key)) return true;
            if (IsControlDown())
            {
                if (key == (KeyCode)'Z') { if (IsShiftDown()) Redo(); else Undo(); return true; }
                if (key == (KeyCode)'Y') { Redo(); return true; }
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
                        CutSelection(clipboard);
                        return true;
                    }

                    if (key == (KeyCode)'V')
                    {
                        InsertText(clipboard.GetClipboardText());
                        return true;
                    }
                }
            }

            switch (key)
            {
                case KeyCode.Left:
                    MoveVisually(-1);
                    return true;
                case KeyCode.Right:
                    MoveVisually(1);
                    return true;
                case KeyCode.Home:
                case KeyCode.End:
                    var edge = key == KeyCode.Home ? new TextCaret(0) : new TextCaret(Text.Length, TextAffinity.Upstream);
                    SetSelection(IsShiftDown() ? anchor : edge, edge);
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

            if (TextLineBreaker.IsHardBreak(value))
            {
                if (!IsComposing && !enterKeyHeld)
                {
                    if (Multiline) InsertText(value.ToString());
                    else if (value is '\r' or '\n') Submitted?.Invoke(this, Text);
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

        protected internal override void CollectLayoutFonts(Action<Font> collect) => collect(Font);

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
            UiRect innerRect = InnerRect;
            UiRect caretRect = GetSingleLineCaretRect(innerRect);
            Graphics clippedGraphics = Graphics.GetNew(g);
            clippedGraphics.ClipRect(LocalToAbsolute(innerRect).ToRect());
            DrawSelection(clippedGraphics, innerRect);
            DrawTextContent(clippedGraphics, innerRect);
            DrawComposition(clippedGraphics, innerRect);
            if (IsFocused && !(IsComposing && compositionSelectionLength > 0))
            {
                UiImageDrawing.FillRectMatrix(clippedGraphics, LocalToAbsolute(caretRect), CursorColor);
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
            float baselineY = innerRect.Y + ((innerRect.Height + Font.LayoutAscent) * 0.5f) - 2f;
            DrawText(g, singleLine.Get(Font, textToDraw), color, new UiPoint(innerRect.X - this.textOffsetX, baselineY));
        }

        private UiRect GetSingleLineCaretRect(UiRect inner)
        {
            float inset = Math.Clamp((inner.Height - 1) / 2, 0, 3);
            return new(GetSingleLineCaretX(inner), inner.Y + inset, 1, Math.Max(1, inner.Height - 2 * inset));
        }

        internal void InsertText(string value)
        {
            value = NormalizeInput(value);
            if (value.Length == 0)
            {
                return;
            }

            int selectionLength = Math.Abs(CursorIndex - this.selectionStart);
            int allowedCount = Math.Min(value.Length, MaxLength - (Text.Length - selectionLength));
            if (allowedCount <= 0)
            {
                return;
            }

            string insertText = TruncateInput(value, allowedCount);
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
            anchor = caret = new(ClampCursor(insertIndex + insertText.Length), TextAffinity.Upstream);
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
            CursorIndex = ClampCursor(previousIndex);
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
            this.selectionStart = CursorIndex = ClampCursor(CursorIndex);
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
            this.selectionStart = CursorIndex = ClampCursor(start);
            ClearComposition(false);
            InvalidateVisual();
            if (PasswordChar == '\0') NotifyAccessibilityChanged();
            TextChanged?.Invoke(this, Text);
            SyncNativeTextInputState();
            return true;
        }

        private bool HasSelection => CursorIndex != this.selectionStart;

        private void CutSelection(IClipboardHandler clipboard)
        {
            string selected = GetSelectedText();
            if (clipboard is IAsyncClipboardHandler asyncClipboard)
            {
                var original = new EditState(Text, anchor, caret);
                pendingCut = (WriteClipboardAsync(asyncClipboard, selected), original, asyncClipboard);
                CompletePendingCut();
            }
            else
            {
                clipboard.SetClipboardText(selected);
                DeleteSelection();
            }
        }

        private static async Task<bool> WriteClipboardAsync(IAsyncClipboardHandler clipboard, string text)
        {
            try
            {
                return await clipboard.TrySetClipboardTextAsync(text).ConfigureAwait(false);
            }
            catch (Exception)
            {
                return false;
            }
        }

        internal void CompletePendingCut()
        {
            if (pendingCut is not { } cut || !cut.Write.IsCompletedSuccessfully) return;
            pendingCut = null;
            if (cut.Write.Result && IsFocused && !IsComposing && ReferenceEquals(activeTextInput, cut.Clipboard) &&
                ReferenceEquals(Text, cut.Selection.Text) && anchor == cut.Selection.Anchor && caret == cut.Selection.Caret)
            {
                DeleteSelection();
            }
        }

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
            g.SetColor(new Color(FocusColor.Red, FocusColor.Green, FocusColor.Blue, 96));
            foreach (var span in singleLine.Get(Font, displayText).HitMap.Selection(DisplayOffset(start), DisplayOffset(end)))
                g.FillRect(LocalToAbsolute(new UiRect(innerRect.X + span.Left - textOffsetX, innerRect.Y + 2,
                    span.Right - span.Left, innerRect.Height - 4)).ToRect());
        }

        private TextCaret GetCaretAt(float localX)
        {
            if (Font == null) return default;
            var inner = InnerRect;
            GetSingleLineCaretX(inner);
            return SourceCaret(singleLine.Get(Font, GetDisplayText()).HitMap.HitTestCaret(localX - inner.X + textOffsetX));
        }

        private float GetSingleLineCaretX(UiRect inner)
        {
            if (Font == null)
            {
                this.textOffsetX = 0f;
                return inner.X;
            }

            string displayText = GetDisplayText();
            var layout = singleLine.Get(Font, displayText);
            float cursorX = layout.HitMap.CaretX(new TextCaret(DisplayOffset(DisplayCaret), DisplayAffinity));
            float visibleWidth = Math.Max(0f, inner.Width - 1f);
            textOffsetX = Clamp(textOffsetX, cursorX - visibleWidth, cursorX);
            textOffsetX = Clamp(textOffsetX, 0f, Math.Max(0f, layout.Width - visibleWidth));
            return inner.X + cursorX - textOffsetX;
        }

        private string maskSource, maskedText;
        private char maskCharacter;
        private int[] maskBoundaries;

        private string GetDisplayText()
        {
            string source = compositionDisplayText ?? Text;
            if (PasswordChar == '\0')
            {
                maskSource = maskedText = null;
                maskBoundaries = null;
                return source;
            }
            if (source == maskSource && maskCharacter == PasswordChar) return maskedText;
            maskSource = source;
            maskCharacter = PasswordChar;
            maskBoundaries = [.. UnicodeBreaks.Starts(source), source.Length];
            return maskedText = string.Create(maskBoundaries.Length - 1, this, static (span, field) =>
            {
                for (int i = 0; i < span.Length; i++)
                {
                    char first = field.maskSource[field.maskBoundaries[i]];
                    span[i] = TextLineBreaker.IsHardBreak(first) ? first : field.maskCharacter;
                }
            });
        }

        private int DisplayOffset(int source, bool forward = true)
        {
            if (maskBoundaries == null) return source;
            int index = Array.BinarySearch(maskBoundaries, Math.Clamp(source, 0, maskSource.Length));
            return index >= 0 ? index : forward ? ~index : ~index - 1;
        }

        private TextCaret SourceCaret(TextCaret display) => maskBoundaries == null ? display :
            display with { Offset = maskBoundaries[display.Offset] };

        private void DrawComposition(Graphics g, UiRect innerRect)
        {
            if (Font == null || string.IsNullOrEmpty(this.compositionText))
            {
                return;
            }

            string displayText = GetDisplayText();
            int compositionStart = CompositionStart;
            int compositionEnd = compositionStart + this.compositionText.Length;
            var map = singleLine.Get(Font, displayText).HitMap;
            g.SetColor(CursorColor);
            DrawIntervals(compositionStart, compositionEnd, 2, 1);
            int selectedStart = Math.Min(compositionEnd, compositionStart + compositionSelectionStart);
            DrawIntervals(selectedStart, Math.Min(compositionEnd, selectedStart + compositionSelectionLength), 4, 3);
            void DrawIntervals(int from, int to, float bottom, float height)
            {
                if (to <= from) return;
                foreach (var span in map.Selection(DisplayOffset(from, forward: false), DisplayOffset(to)))
                    g.FillRect(LocalToAbsolute(new UiRect(innerRect.X + span.Left - textOffsetX, innerRect.Bottom - bottom,
                        span.Right - span.Left, height)).ToRect());
            }
        }

        private void SelectWordAt(TextCaret hit)
        {
            if (Text.Length == 0)
            {
                SetCursorIndex(0);
                return;
            }

            var starts = GetGraphemeStarts();
            int element = Array.BinarySearch(starts, hit.Offset);
            if (element < 0) element = ~element - 1;
            else if (hit.Affinity == TextAffinity.Upstream && element > 0) element--;
            int at = starts[element];
            var dictionaryBreaks = DictionaryBreaks;
            bool dictionary = dictionaryBreaks.UsesDictionary(Text[at]);
            bool word = IsWordCharacter(Text, at);
            var boundaries = dictionaryBreaks.WordBoundaries(Text);
            bool SameKind(int offset) => dictionary || IsWordCharacter(Text, offset) == word;
            int first = element, next = element + 1;
            while (first > 0 && !boundaries[starts[first]] && SameKind(starts[first - 1])) first--;
            while (next < starts.Length && !boundaries[starts[next]] && SameKind(starts[next])) next++;
            SetSelection(starts[first], next < starts.Length ? starts[next] : Text.Length);
        }

        private bool ClearComposition(bool invalidate)
        {
            if (string.IsNullOrEmpty(this.compositionText) && this.compositionSelectionStart == 0 && this.compositionSelectionLength == 0)
            {
                return false;
            }

            this.compositionText = string.Empty;
            compositionDisplayText = null;
            compositionDisplayCaret = 0;
            this.compositionSelectionStart = 0;
            this.compositionSelectionLength = 0;
            if (invalidate)
            {
                InvalidateVisual();
            }
            return true;
        }

        internal void SyncNativeTextInputState()
        {
            if (!IsFocused || activeTextInput is not { Enabled: true } handler) return;
            var state = GetTextInputState();
            if (lastInputState is { } prior && prior.CaretRectangle == state.CaretRectangle && prior.ControlRectangle == state.ControlRectangle &&
                prior.SelectionAnchor == state.SelectionAnchor && prior.SelectionCaret == state.SelectionCaret && prior.Multiline == state.Multiline &&
                prior.MaxLength == state.MaxLength && prior.Text == state.Text) return;
            lastInputState = state;
            handler.UpdateTextInputState(state);
        }

        private Rect ScaleRectangle(UiRect rectangle)
        {
            return ScreenScales.EnclosingPixels(rectangle.Left, rectangle.Top, rectangle.Right, rectangle.Bottom, Services?.ScreenScales);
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

            int[] textElements = UnicodeBreaks.Starts(value);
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
            int[] textElements = UnicodeBreaks.Starts(value);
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
            float textHeight = Font?.LayoutHeight ?? 18f;
            return new UiSize(220f, textHeight * (Multiline ? 4 : 1) + Padding.Vertical);
        }

        private (int Start, int End) ClampSelection(int start, int end) =>
            (ClampCursor(start, forward: start >= end), ClampCursor(end, forward: end >= start));

        private int ClampCursor(int cursorIndex, bool forward = true)
        {
            if (cursorIndex <= 0) return 0;
            if (cursorIndex >= Text.Length) return Text.Length;
            var starts = GetGraphemeStarts();
            int found = Array.BinarySearch(starts, cursorIndex);
            if (found >= 0) return cursorIndex;
            int next = ~found;
            return forward ? (next < starts.Length ? starts[next] : Text.Length) : starts[next - 1];
        }

        private int[] GetGraphemeStarts()
        {
            if (!ReferenceEquals(boundaryText, Text))
            {
                graphemeStarts = UnicodeBreaks.Starts(Text);
                boundaryText = Text;
            }
            return graphemeStarts;
        }

        private static string TruncateInput(string value, int limit)
        {
            if (value.Length <= limit) return value;
            foreach (var (start, length) in UnicodeBreaks.Elements(value))
                if (start + length > limit) return value[..start];
            return value;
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

    }
}
