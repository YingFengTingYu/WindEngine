using System;

namespace WindEngine.UI
{
    public partial class UiTextInputNode : HoverableUiNode, ITextInputGeometry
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
        private Utf16TextInput characterInput;
        private ITextInputHandler activeTextInput;
        private TextInputState lastInputState;
        private WeakReference<ITextInputGeometry> nativeGeometry;
        private (Task<bool> Write, EditState Selection, IAsyncClipboardHandler Clipboard)? pendingCut;
        private string compositionText = string.Empty;
        private string compositionDisplayText;
        private int compositionDisplayCaret;
        private (int Start, int End)? compositionReplacementRange;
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

                bool secureChanged = (this.passwordChar == '\0') != (value == '\0');
                this.passwordChar = value;
                if (secureChanged) ClearComposition(false);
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
            characterInput.Reset();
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
            characterInput.Reset();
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
            return new TextInputState(Text, this.selectionStart, CursorIndex, MaxLength, ToTextInputRectangle(scaledControl), ToTextInputRectangle(scaledCaret), Multiline)
            {
                IsSecure = PasswordChar != '\0',
                IsComposing = this.IsComposing,
                GeometryReference = nativeGeometry ??= new(this)
            };
        }

        internal TextInputState ApplyTextInputEdit(TextInputEdit edit)
        {
            characterInput.Reset();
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
            string replacementText = GetAcceptedReplacement(edit.Text, replacementStart, replacementEnd);
            if (edit.Text.Length > 0 && replacementText.Length == 0)
            {
                ClearComposition(true);
                SyncNativeTextInputState();
                return GetTextInputState();
            }

            string newText = ReplaceTextRange(replacementStart, replacementEnd, replacementText);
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

            characterInput.Reset();
            this.compositionText = NormalizeInput(composition.Text);
            this.compositionSelectionStart = MapInputOffset(composition.Text, composition.SelectionStart, this.compositionText.Length);
            int selectionEnd = MapInputOffset(composition.Text, composition.SelectionStart + composition.SelectionLength, this.compositionText.Length);
            this.compositionSelectionLength = selectionEnd - this.compositionSelectionStart;
            compositionDisplayText = null;
            compositionDisplayCaret = 0;
            compositionReplacementRange = composition.ReplacementRange is { } range
                ? (TextInputState.NormalizeUtf16Index(Text, range.Start), TextInputState.NormalizeUtf16Index(Text, range.End))
                : null;
            if (IsComposing)
            {
                pendingCut = null;
                pendingPaste = null;
                int start = CompositionStart, end = CompositionEnd;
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
            characterInput.Reset();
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
            var pointer = (e.Kind, e.PointerId);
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
                case UiPointerPhase.Down when e.Button != UiPointerButton.Primary:
                    if (draggingPointer == pointer) EndPointerSelection();
                    return base.OnPointerEvent(inputRouter, e);
                case UiPointerPhase.Down:
                    EndPointerSelection();
                    draggingPointer = pointer;
                    UiPoint downPoint = AbsoluteToLocal(e.Position);
                    var pointerCaret = GetPointerCaret(downPoint, preferContainingCell: e.ClickCount == 2);
                    bool clearedComposition = ClearComposition(true);
                    if (e.ClickCount >= 3)
                    {
                        SetSelection(0, Text.Length);
                    }
                    else if (e.ClickCount == 2)
                    {
                        BeginWordSelection(pointerCaret);
                    }
                    else
                    {
                        SetSelection(IsShiftDown() ? anchor : pointerCaret, pointerCaret);
                    }

                    ITextInputHandler inputHandler = Services?.TextInput;
                    if (IsFocused && inputHandler is { Enabled: false })
                    {
                        inputHandler.StartTextInput(GetTextInputState());
                    }
                    else
                    {
                        if (clearedComposition) SyncNativeTextInputState();
                        if (IsFocused && inputHandler is ISoftwareKeyboardHandler { RequestOnTouchRelease: false } keyboard)
                        {
                            keyboard.RequestSoftwareKeyboard(e.Kind);
                        }
                    }

                    return true;
                case UiPointerPhase.Move when draggingPointer == pointer:
                    dragPosition = e.Position;
                    UiPoint movePoint = ClampDragHit(AbsoluteToLocal(e.Position));
                    var dragCaret = GetPointerCaret(movePoint, preferContainingCell: IsWordDrag);
                    bool cancelledPreedit = ClearComposition(true);
                    ExtendPointerSelection(dragCaret);
                    if (cancelledPreedit) SyncNativeTextInputState();
                    return true;
                case UiPointerPhase.Up when draggingPointer == pointer:
                    bool showTouchMenu = e.Kind == UiPointerKind.Touch && dragPosition.HasValue && HasSelection;
                    EndPointerSelection();
                    if (showTouchMenu) inputRouter.ShowTouchSelectionMenu(this);
                    else if (e.Kind == UiPointerKind.Touch && IsFocused && ContainsPoint(e.Position) &&
                        activeTextInput is ISoftwareKeyboardHandler { RequestOnTouchRelease: true } releaseKeyboard)
                    {
                        releaseKeyboard.RequestSoftwareKeyboard(e.Kind);
                    }
                    return true;
                case UiPointerPhase.Cancel when draggingPointer == pointer:
                    EndPointerSelection();
                    return true;
                default:
                    return base.OnPointerEvent(inputRouter, e);
            }
        }

        protected override void OnFocusChanged(bool focused)
        {
            base.OnFocusChanged(focused);
            characterInput.Reset();
            enterKeyHeld = false;
            if (focused)
            {
                Services?.BeginTextInputCapture();
                activeTextInput = Services?.TextInput;
                activeTextInput?.StartTextInput(lastInputState = GetTextInputState());
            }
            else
            {
                EndPointerSelection();
                ClearComposition(false);
                pendingCut = null;
                pendingPaste = null;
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
            bool control = IsControlDown();
            if (control)
            {
                if (key == (KeyCode)'Z') { if (IsShiftDown()) Redo(); else Undo(); return true; }
                if (key == (KeyCode)'Y') { Redo(); return true; }
                if (key == (KeyCode)'A') return ExecuteEditCommand(EditCommand.SelectAll);
                if (key == (KeyCode)'C') return ExecuteEditCommand(EditCommand.Copy);
                if (key == (KeyCode)'X') return ExecuteEditCommand(EditCommand.Cut);
                if (key == (KeyCode)'V') return ExecuteEditCommand(EditCommand.Paste);
            }

            switch (key)
            {
                case KeyCode.Left:
                    if (control) MoveWord(-1); else MoveVisually(-1);
                    return true;
                case KeyCode.Right:
                    if (control) MoveWord(1); else MoveVisually(1);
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
                        this.lastBackspaceCharUpdate = -1;
                        return true;
                    }

                    DeleteInDirection(-1, control);
                    if (keyUpdateCount >= 0)
                    {
                        this.lastBackspaceKeyUpdate = keyUpdateCount;
                    }

                    return true;
                case KeyCode.Delete:
                    DeleteInDirection(1, control);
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
            if (char.IsSurrogate(value))
            {
                if (characterInput.Append(value) is { } text) InsertText(text);
                return true;
            }

            characterInput.Reset();
            if (value == '\b')
            {
                int charUpdateCount = GetWidgetUpdateCount();
                if (charUpdateCount >= 0 && this.lastBackspaceKeyUpdate == charUpdateCount)
                {
                    this.lastBackspaceKeyUpdate = -1;
                    return true;
                }

                DeleteInDirection(-1, IsControlDown());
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
                DeleteInDirection(1);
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
            g.DrawRectInside(bounds.ToRect());
            if (Font == null)
            {
                return;
            }

            if (Multiline) { DrawMultiline(g); return; }
            UiRect innerRect = InnerRect;
            UiRect caretRect = GetSingleLineCaretRect(innerRect);
            Graphics clippedGraphics = Graphics.GetNew(g);
            clippedGraphics.ClipRect(LocalToAbsolute(innerRect).ToFRect());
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
            characterInput.Reset();
            int start = Math.Min(CursorIndex, selectionStart);
            int end = Math.Max(CursorIndex, selectionStart);
            string insertText = GetAcceptedReplacement(value, start, end);
            if (insertText.Length == 0)
            {
                return;
            }

            RememberEdit();
            this.text = ReplaceTextRange(start, end, insertText);
            anchor = caret = new(ClampCursor(start + insertText.Length), TextAffinity.Upstream);
            ClearComposition(false);
            InvalidateVisual();
            if (PasswordChar == '\0') NotifyAccessibilityChanged();
            TextChanged?.Invoke(this, Text);
            SyncNativeTextInputState();
        }

        private string GetAcceptedReplacement(string value, int start, int end)
        {
            int available = Math.Max(0, MaxLength - (Text.Length - (end - start)));
            return TruncateInput(NormalizeInput(value), available);
        }

        private string ReplaceTextRange(int start, int end, string value) =>
            string.Concat(Text.AsSpan(0, start), value.AsSpan(), Text.AsSpan(end));

        private void DeleteInDirection(int direction, bool byWord = false)
        {
            if (DeleteSelection()) return;
            int other;
            if (byWord) other = FindWordStart(direction);
            else other = direction < 0
                ? GetPreviousTextElementIndex(Text, CursorIndex) : GetNextTextElementIndex(Text, CursorIndex);
            DeleteRange(Math.Min(CursorIndex, other), Math.Max(CursorIndex, other));
        }

        private bool DeleteSelection()
        {
            if (!HasSelection) return false;
            DeleteRange(Math.Min(CursorIndex, selectionStart), Math.Max(CursorIndex, selectionStart));
            return true;
        }

        private void DeleteRange(int start, int end)
        {
            if (start == end) return;
            RememberEdit();
            this.text = Text.Remove(start, end - start);
            this.selectionStart = CursorIndex = ClampCursor(start);
            ClearComposition(false);
            InvalidateVisual();
            if (PasswordChar == '\0') NotifyAccessibilityChanged();
            TextChanged?.Invoke(this, Text);
            SyncNativeTextInputState();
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
            var color = new Color(FocusColor.Red, FocusColor.Green, FocusColor.Blue, 96);
            foreach (var span in singleLine.Get(Font, displayText).HitMap.Selection(DisplayOffset(start), DisplayOffset(end)))
                UiImageDrawing.FillRectMatrix(g, LocalToAbsolute(new UiRect(innerRect.X + span.Left - textOffsetX, innerRect.Y + 2,
                    span.Right - span.Left, innerRect.Height - 4)), color);
        }

        private TextCaret GetCaretAt(float localX, bool preferContainingCell)
        {
            if (Font == null) return default;
            var inner = InnerRect;
            GetSingleLineCaretX(inner);
            return SourceCaret(singleLine.Get(Font, GetDisplayText()).HitMap.HitTestCaret(localX - inner.X + textOffsetX, preferContainingCell));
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
            float first = Math.Min(0f, layout.HitMap.VisualLeft);
            float last = Math.Max(layout.Width, layout.HitMap.RightmostCaretX);
            textOffsetX = Clamp(textOffsetX, cursorX - visibleWidth, cursorX);
            textOffsetX = Clamp(textOffsetX, first, Math.Max(first, last - visibleWidth));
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
            DrawIntervals(compositionStart, compositionEnd, 2, 1);
            int selectedStart = Math.Min(compositionEnd, compositionStart + compositionSelectionStart);
            DrawIntervals(selectedStart, Math.Min(compositionEnd, selectedStart + compositionSelectionLength), 4, 3);
            void DrawIntervals(int from, int to, float bottom, float height)
            {
                if (to <= from) return;
                foreach (var span in map.Selection(DisplayOffset(from, forward: false), DisplayOffset(to)))
                    UiImageDrawing.FillRectMatrix(g, LocalToAbsolute(new UiRect(innerRect.X + span.Left - textOffsetX, innerRect.Bottom - bottom,
                        span.Right - span.Left, height)), CursorColor);
            }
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
            compositionReplacementRange = null;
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
                prior.MaxLength == state.MaxLength && prior.IsSecure == state.IsSecure &&
                prior.IsComposing == state.IsComposing && prior.Text == state.Text) return;
            if (lastInputState is { } before && (before.Text != state.Text ||
                before.SelectionAnchor != state.SelectionAnchor || before.SelectionCaret != state.SelectionCaret))
                pendingPaste = null;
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
