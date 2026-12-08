namespace WindEngine.UI;

public partial class UiTextInputNode
{
    private readonly record struct EditState(string Text, TextCaret Anchor, TextCaret Caret);
    private readonly List<EditState> undo = [], redo = [];
    private TextLayout multilineLayout;
    private ((Font Font, string Text, float Width, int Metrics, DictionaryLineBreaks Breaks) Key, TextLayout Layout) placeholderBlock;
    private string cachedText;
    private Font cachedFont;
    private DictionaryLineBreaks cachedDictionaryBreaks;
    private float cachedWidth, scrollY;
    private int cachedMetrics;
    private sealed class EmptyFont : Font { }
    private static readonly Font emptyFont = new EmptyFont();
    private readonly TextRunCache singleLine = new();
    private float? preferredX;
    private bool multiline, enterKeyHeld;

    public bool Multiline
    {
        get => multiline;
        set
        {
            if (multiline == value) return;
            multiline = value;
            ClearComposition(false);
            SetText(Text, true);
            undo.Clear();
            redo.Clear();
            scrollY = 0;
            preferredX = null;
            InvalidateMeasure();
            SyncNativeTextInputState();
        }
    }

    private string NormalizeInput(string value)
    {
        value ??= string.Empty;
        if (Multiline) return value.Replace("\r\n", "\n").Replace('\r', '\n');
        int length = TextInputState.GetSingleLineLength(value);
        return length == value.Length ? value : value[..length];
    }

    private int MapInputOffset(string value, int offset, int acceptedLength)
    {
        if (!Multiline) return Math.Clamp(offset, 0, acceptedLength);
        int length = Math.Clamp(offset, 0, value.Length);
        var prefix = value.AsSpan(0, length);
        int pair;
        while ((pair = prefix.IndexOf("\r\n", StringComparison.Ordinal)) >= 0)
        {
            length--;
            prefix = prefix[(pair + 2)..];
        }
        return Math.Min(length, acceptedLength);
    }

    private float LineHeight => Math.Max(1, Font?.LayoutHeight ?? 18);
    private DictionaryLineBreaks DictionaryBreaks => Font?.DictionaryBreaks ?? Services?.Render.DictionaryBreaks ?? DictionaryLineBreaks.Standalone;
    private int CompositionStart => compositionReplacementRange?.Start ?? Math.Min(CursorIndex, selectionStart);
    private int CompositionEnd => compositionReplacementRange?.End ?? Math.Max(CursorIndex, selectionStart);
    private TextAffinity DisplayAffinity => IsComposing ? TextAffinity.Downstream : caret.Affinity;
    private int DisplayCaret => IsComposing ? compositionDisplayCaret : CursorIndex;

    private void RememberEdit()
    {
        characterInput.Reset();
        pendingCut = null;
        if (PasswordChar == '\0')
        {
            if (undo.Count == 100) undo.RemoveAt(0);
            undo.Add(new(Text, anchor, caret));
            redo.Clear();
        }
        preferredX = null;
    }

    public bool Undo() => RestoreEdit(undo, redo);
    public bool Redo() => RestoreEdit(redo, undo);
    private bool RestoreEdit(List<EditState> source, List<EditState> destination)
    {
        if (IsComposing || source.Count == 0 || PasswordChar != '\0') return false;
        characterInput.Reset();
        pendingCut = null;
        var saved = source[^1];
        source.RemoveAt(source.Count - 1);
        destination.Add(new(Text, anchor, caret));
        text = saved.Text;
        anchor = saved.Anchor;
        caret = saved.Caret;
        preferredX = null;
        InvalidateVisual();
        SyncNativeTextInputState();
        NotifyAccessibilityChanged();
        TextChanged?.Invoke(this, Text);
        return true;
    }

    private TextLayout GetMultilineLayout()
    {
        string display = GetDisplayText();
        float width = Math.Max(1, Bounds.Width - Padding.Horizontal);
        int metrics = Font?.MetricsVersion ?? 0;
        var dictionaryBreaks = DictionaryBreaks;
        if (cachedText == display && cachedFont == Font && cachedWidth == width && cachedMetrics == metrics &&
            cachedDictionaryBreaks == dictionaryBreaks) return multilineLayout;
        preferredX = null;
        cachedMetrics = metrics;
        cachedWidth = width;
        cachedFont = Font;
        cachedText = display;
        cachedDictionaryBreaks = dictionaryBreaks;
        return multilineLayout = LayoutMultiline(display, width, dictionaryBreaks);
    }

    private TextLayout LayoutMultiline(string display, float width, DictionaryLineBreaks dictionaryBreaks) =>
        TextLineBreaker.Layout(Font ?? emptyFont, display, width, true, int.MaxValue,
            TextAlignment.Left, TextTrimming.None, LineHeight, editable: true, dictionaryBreaks: dictionaryBreaks);

    private void MoveVisually(int direction)
    {
        bool extendSelection = IsShiftDown();
        if (Font == null || MaskGraphemesJoin())
        {
            int index = direction < 0 ? GetPreviousTextElementIndex(Text, CursorIndex) : GetNextTextElementIndex(Text, CursorIndex);
            MoveCursor(index, extendSelection);
            return;
        }
        var layout = Multiline ? GetMultilineLayout() : null;
        var singleMap = layout == null ? singleLine.Get(Font, GetDisplayText()).HitMap : null;
        var displayCaret = caret with { Offset = DisplayOffset(caret.Offset) };
        int row = layout?.GetLineIndex(displayCaret) ?? 0;
        var line = layout?.Lines[row];
        var map = line?.HitMap ?? singleMap;
        int start = line?.Start ?? 0;
        // Horizontal movement traverses visual stops in each row. Row order must
        // stay consistent across a paragraph boundary, including on the return trip.
        bool rowsRightToLeft = layout?.Lines[0].RightToLeft == true;
        var local = displayCaret with { Offset = displayCaret.Offset - start };
        TextCaret next;
        if (!extendSelection && HasSelection)
        {
            var displayAnchor = anchor with { Offset = DisplayOffset(anchor.Offset) };
            int anchorRow = layout?.GetLineIndex(displayAnchor) ?? row;
            bool anchorFirst = anchorRow == row
                ? map.CompareVisualCarets(displayAnchor with { Offset = displayAnchor.Offset - start }, local) < 0
                : rowsRightToLeft ? anchorRow > row : anchorRow < row;
            bool useAnchor = direction < 0 ? anchorFirst : !anchorFirst;
            next = useAnchor ? displayAnchor : displayCaret;
        }
        else
        {
            next = map.MoveCaret(local, direction);
            next = next with { Offset = next.Offset + start };
            if (line != null && next == displayCaret)
            {
                int adjacent = row + (rowsRightToLeft ? -direction : direction);
                if ((uint)adjacent < layout.Lines.Count)
                    next = layout.HitTestCaret(direction < 0 ? float.PositiveInfinity : float.NegativeInfinity, layout.Lines[adjacent].Top);
            }
        }
        next = SourceCaret(next);
        SetSelection(extendSelection ? anchor : next, next);
    }

    private bool MaskGraphemesJoin()
    {
        if (PasswordChar == '\0') return false;
        // Repeated combining marks can form one display grapheme with no interior visual stops.
        Span<char> pair = stackalloc char[] { PasswordChar, PasswordChar };
        return UnicodeBreaks.GraphemeLength(pair) == pair.Length;
    }

    private float ViewHeight => Math.Max(1, Bounds.Height - Padding.Vertical);
    private float MaxScrollY(TextLayout layout) => Math.Max(0, layout.Lines[^1].Top + LineHeight - ViewHeight);
    private (TextCaret Caret, float Y, float Height)? lastVisibleCaret;
    private int scrolledRow;
    private float rowOffset;
    private float RowOffset(TextLayout layout, int row) => row == scrolledRow ? rowOffset : Math.Min(0, layout.Lines[row].HitMap.VisualLeft);
    private UiPoint GetMultilineCaret(TextLayout layout)
    {
        var caret = new TextCaret(DisplayOffset(DisplayCaret), DisplayAffinity);
        var position = layout.GetCaretPosition(caret);
        scrolledRow = layout.GetLineIndex(caret);
        float first = Math.Min(0, layout.Lines[scrolledRow].HitMap.VisualLeft);
        rowOffset = Math.Max(first, position.X - Math.Max(0, InnerRect.Width - 1));
        float height = ViewHeight;
        var location = (caret, position.Y, height);
        if (lastVisibleCaret != location)
        {
            scrollY = Math.Clamp(scrollY, Math.Max(0, position.Y + LineHeight - height),
                Math.Max(position.Y, position.Y + LineHeight - height));
            lastVisibleCaret = location;
        }
        scrollY = Math.Clamp(scrollY, 0, MaxScrollY(layout));
        return new(Padding.Left + position.X - rowOffset, Padding.Top + position.Y - scrollY);
    }

    private TextCaret GetPointerCaret(UiPoint point, bool preferContainingCell = false)
    {
        var hit = Multiline ? GetMultilinePointerCaret(point, preferContainingCell) : GetCaretAt(point.X, preferContainingCell);
        int preeditStart = CompositionStart;
        if (!IsComposing || hit.Offset <= preeditStart) return hit;

        // The hit is on the preview. Map it back to the committed text before cancelling it.
        int afterPreedit = hit.Offset - (preeditStart + compositionText.Length);
        if (afterPreedit < 0) return new(preeditStart);
        return hit with { Offset = CompositionEnd + afterPreedit };
    }

    private TextCaret GetMultilinePointerCaret(UiPoint point, bool preferContainingCell)
    {
        var layout = GetMultilineLayout();
        GetMultilineCaret(layout);
        var inner = InnerRect;
        int row = layout.GetLineAtY(point.Y - inner.Y + scrollY);
        var line = layout.Lines[row];
        float left = inner.X - RowOffset(layout, row);
        if (IsFocused && HasSelection && !IsComposing && inner.Contains(point) && line.HitMap.LineBreak is { } marker)
        {
            var (start, end) = MultilineSelectionOffsets(line, Math.Min(selectionStart, CursorIndex), Math.Max(selectionStart, CursorIndex));
            if (line.HitMap.SelectsLineBreak(start, end))
            {
                var span = VisibleBreakInterval(inner, left, marker);
                var band = new UiRect(left + span.Left, inner.Y + line.Top - scrollY, span.Right - span.Left, LineHeight);
                if (band.Contains(point)) return SourceCaret(new(line.Start + marker.Start, TextAffinity.Upstream));
            }
        }

        var hit = line.HitMap.HitTestCaret(point.X - left, preferContainingCell);
        return SourceCaret(hit with { Offset = line.Start + hit.Offset });
    }

    private UiRect GetMultilineCaretRect(TextLayout layout)
    {
        var point = GetMultilineCaret(layout);
        return new(point.X, point.Y, 1, LineHeight);
    }

    private bool HandleMultilineKey(KeyCode key)
    {
        if (key == KeyCode.Return)
        {
            enterKeyHeld = true;
            InsertText("\n");
            return true;
        }
        if (key is not (KeyCode.Up or KeyCode.Down or KeyCode.Home or KeyCode.End)) return false;
        var layout = GetMultilineLayout();
        var displayCaret = caret with { Offset = DisplayOffset(caret.Offset) };
        int row = layout.GetLineIndex(displayCaret);
        GetMultilineCaret(layout);
        float column = preferredX ?? layout.GetCaretPosition(displayCaret).X - RowOffset(layout, row);
        TextCaret next;
        bool vertical = key is KeyCode.Up or KeyCode.Down;
        if (vertical)
        {
            int targetRow = row + (key == KeyCode.Up ? -1 : 1);
            next = (uint)targetRow < layout.Lines.Count
                ? layout.HitTestCaret(column + RowOffset(layout, targetRow), layout.Lines[targetRow].Top)
                : displayCaret;
        }
        else
        {
            if (IsControlDown()) row = key == KeyCode.Home ? 0 : layout.Lines.Count - 1;
            var line = layout.Lines[row];
            next = key == KeyCode.Home ? new(line.Start) : new(line.Start + line.Length, TextAffinity.Upstream);
        }
        next = SourceCaret(next);
        SetSelection(IsShiftDown() ? anchor : next, next);
        preferredX = vertical ? column : null;
        return true;
    }

    protected internal override bool OnKeyUp(UiInputRouter router, KeyCode key)
    {
        if (key == KeyCode.Return) enterKeyHeld = false;
        return base.OnKeyUp(router, key);
    }

    private (int Start, int End) MultilineSelectionOffsets(TextLayoutLine line, int from, int to) =>
        (DisplayOffset(from, forward: false) - line.Start, DisplayOffset(to) - line.Start);

    private IEnumerable<TextInterval> MultilineSelectionSpans(TextLayoutLine line, int from, int to, TextInterval? breakPlacement)
    {
        if (to <= from) return [];
        var (start, end) = MultilineSelectionOffsets(line, from, to);
        if (start >= (line.HitMap.LineBreak?.End ?? line.Length) || end <= 0) return [];
        return line.HitMap.Selection(start, end, breakPlacement);
    }

    private static TextInterval VisibleBreakInterval(UiRect inner, float left, TextCell marker)
    {
        float width = Math.Min(marker.Right - marker.Left, inner.Width);
        float start = inner.Left - left + Math.Clamp(left - inner.Left + marker.Left, 0, inner.Width - width);
        return new(start, start + width);
    }

    private void DrawMultiline(Graphics graphics)
    {
        var layout = GetMultilineLayout();
        var inner = InnerRect;
        var caret = GetMultilineCaretRect(layout);
        var glyphColor = TextColor;
        if (cachedText.Length == 0 && Placeholder.Length > 0)
        {
            var key = (Font, Placeholder, cachedWidth, cachedMetrics, cachedDictionaryBreaks);
            if (placeholderBlock.Key != key)
                placeholderBlock = (key, LayoutMultiline(Placeholder, cachedWidth, cachedDictionaryBreaks));
            layout = placeholderBlock.Layout;
            glyphColor = PlaceholderColor;
        }
        var g = Graphics.GetNew(graphics);
        try
        {
            g.ClipRect(LocalToAbsolute(inner).ToFRect());
            int first = Math.Clamp((int)(scrollY / LineHeight), 0, layout.Lines.Count - 1);
            for (int i = first; i < layout.Lines.Count; i++)
            {
                var line = layout.Lines[i];
                float left = inner.X - RowOffset(layout, i);
                float y = inner.Y + line.Top - scrollY;
                if (y >= inner.Bottom) break;
                TextInterval? marker = line.HitMap.LineBreak is { } separator ? VisibleBreakInterval(inner, left, separator) : null;
                if (IsFocused && HasSelection && !IsComposing)
                    Mark(Math.Min(selectionStart, CursorIndex), Math.Max(selectionStart, CursorIndex), y, LineHeight,
                        new(FocusColor.Red, FocusColor.Green, FocusColor.Blue, 96));
                foreach (var fragment in line.Fragments)
                    DrawText(g, fragment.Prepared, glyphColor, new(left + fragment.X, inner.Y + line.Baseline - scrollY));
                if (IsComposing)
                {
                    Mark(CompositionStart, CompositionStart + compositionText.Length, y + LineHeight - 1, 1, CursorColor);
                    int selected = CompositionStart + compositionSelectionStart;
                    if (compositionSelectionLength > 0)
                        Mark(selected, selected + compositionSelectionLength, y + LineHeight - 4, 3, CursorColor);
                }

                void Mark(int from, int to, float top, float height, Color color)
                {
                    foreach (var span in MultilineSelectionSpans(line, from, to, marker))
                    {
                        var band = new UiRect(left + span.Left, top, span.Right - span.Left, height);
                        UiImageDrawing.FillRectMatrix(g, LocalToAbsolute(band), color);
                    }
                }
            }
            if (IsFocused && !(IsComposing && compositionSelectionLength > 0))
                UiImageDrawing.FillRectMatrix(g, LocalToAbsolute(caret), CursorColor);
        }
        finally { g.PrepareForReuse(); }
    }
}
