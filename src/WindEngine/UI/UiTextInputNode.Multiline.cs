using System.Text;

namespace WindEngine.UI;

public partial class UiTextInputNode
{
    private readonly record struct EditState(string Text, TextCaret Anchor, TextCaret Caret, int Line);
    private readonly List<EditState> undo = [], redo = [];
    private readonly List<VisualLine> lines = [];
    private string cachedText;
    private Font cachedFont;
    private float cachedWidth, scrollY;
    private (int Version, float Scale, int Offset) cachedMetrics;
    private float? preferredX;
    private int preferredLine = -1;
    private bool multiline, enterKeyHeld;

    private sealed record VisualLine(int Start, int End, TextHitMap Map, TextFragment[] Fragments, bool RightToLeft)
    {
        internal TextCaret Hit(float x) => Absolute(Map.HitTestCaret(x));
        internal TextCaret Local(TextCaret c) => c with { Offset = c.Offset - Start };
        internal TextCaret Absolute(TextCaret c) => c with { Offset = c.Offset + Start };
        internal float X(TextCaret c) => Map.CaretX(Local(c));
    }

    public bool Multiline
    {
        get => multiline;
        set
        {
            if (multiline == value) return;
            multiline = value;
            ClearComposition(false);
            SetText(NormalizeInput(Text), true);
            undo.Clear();
            redo.Clear();
            scrollY = 0;
            preferredLine = -1;
            preferredX = null;
            InvalidateMeasure();
            SyncNativeTextInputState();
        }
    }

    private string NormalizeInput(string value) => Multiline
        ? (value ?? "").Replace("\r\n", "\n").Replace('\r', '\n')
        : GetSingleLineClipboardText(value);
    private float LineHeight => Math.Max(1, Font?.GetHeight() ?? 18);
    private int CompositionStart => Math.Min(CursorIndex, selectionStart);
    private TextAffinity DisplayAffinity => IsComposing ? TextAffinity.Downstream : caret.Affinity;
    private int DisplayCaret => IsComposing ? CompositionStart + compositionSelectionStart : CursorIndex;

    private void RememberEdit()
    {
        if (Multiline && PasswordChar == '\0')
        {
            if (undo.Count == 100) undo.RemoveAt(0);
            undo.Add(new(Text, anchor, caret, preferredLine));
            redo.Clear();
        }
        preferredX = null;
        preferredLine = -1;
    }

    public bool Undo() => RestoreEdit(undo, redo);
    public bool Redo() => RestoreEdit(redo, undo);
    private bool RestoreEdit(List<EditState> source, List<EditState> destination)
    {
        if (IsComposing || source.Count == 0 || PasswordChar != '\0') return false;
        var saved = source[^1];
        source.RemoveAt(source.Count - 1);
        destination.Add(new(Text, anchor, caret, preferredLine));
        text = saved.Text;
        anchor = saved.Anchor;
        caret = saved.Caret;
        preferredLine = saved.Line;
        preferredX = null;
        InvalidateVisual();
        SyncNativeTextInputState();
        NotifyAccessibilityChanged();
        TextChanged?.Invoke(this, Text);
        return true;
    }

    private string TextWithComposition() => IsComposing
        ? Text.Remove(CompositionStart, Math.Abs(selectionStart - CursorIndex)).Insert(CompositionStart, compositionText)
        : Text;

    private void LayoutLines()
    {
        string display = TextWithComposition();
        if (PasswordChar != '\0')
            display = string.Create(display.Length, (display, PasswordChar), static (span, state) =>
            {
                for (int i = 0; i < span.Length; i++) span[i] = state.display[i] == '\n' ? '\n' : state.PasswordChar;
            });
        float width = Math.Max(1, Bounds.Width - Padding.Horizontal);
        var metrics = Font is TrueTypeFont tt ? (tt.LayoutVersion, tt.ScaleX, tt.CharacterOffsetMagic) : default;
        if (cachedText == display && cachedFont == Font && cachedWidth == width && cachedMetrics == metrics) return;
        cachedMetrics = metrics;
        cachedWidth = width;
        cachedFont = Font;
        cachedText = display;
        lines.Clear();
        var paragraph = new BidiText(display);
        float Measure(int start, int end, int hyphenAt) => Font == null ? 0 : paragraph.Measure(Font, start, end, hyphenAt);
        foreach (var range in TextLineBreaker.Lines(display, width, Measure))
        {
            int end = range.Next;
            while (end > range.End && TextLineBreaker.IsHardBreak(display[end - 1])) end--;
            var fragments = new List<TextFragment>();
            var cells = new List<TextCell>();
            float x = 0;
            foreach (var run in paragraph.Line(range.Start, end, hyphenAt: range.HyphenAt))
            {
                string value = TextLineBreaker.DisplaySlice(display, run.Start, run.End, range.HyphenAt);
                if (fragments.Count > 0) x += Font?.RunSpacing ?? 0;
                float widthOfRun = Font?.MeasureVisualRun(value, run.RightToLeft, x) ?? 0;
                var map = value == "\t" ? new TextHitMap([new(0, 1, 0, widthOfRun, run.RightToLeft == true)])
                    : Font?.GetTextHitMap(value, run.RightToLeft) ?? TextHitMap.Simple(null, value);
                int offset = run.Start - range.Start;
                foreach (var c in map.Cells)
                    cells.Add(c with { Start = offset + c.Start, End = offset + c.End, Left = x + c.Left, Right = x + c.Right });
                fragments.Add(new(value, x) { RightToLeft = run.RightToLeft });
                x += widthOfRun;
            }
            lines.Add(new(range.Start, end, new(cells), fragments.ToArray(), paragraph.IsRightToLeft(range.Start)));
        }
    }

    private void MoveVisually(int direction)
    {
        if (Font == null || PasswordChar != '\0')
        {
            int index = direction < 0 ? GetPreviousTextElementIndex(Text, CursorIndex) : GetNextTextElementIndex(Text, CursorIndex);
            MoveCursor(index, IsShiftDown());
            return;
        }
        int row = -1;
        if (Multiline) { LayoutLines(); row = LineAt(CursorIndex); }
        var line = Multiline ? lines[row] : new VisualLine(0, Text.Length, Font.GetTextHitMap(GetDisplayText()), [], false);
        TextCaret next;
        if (!IsShiftDown() && HasSelection)
        {
            int anchorRow = Multiline ? LineAt(anchor.Offset) : row;
            bool anchorFirst = anchorRow == row ? line.X(anchor) < line.X(caret) : anchorRow < row;
            bool useAnchor = direction < 0 ? anchorFirst : !anchorFirst;
            next = useAnchor ? anchor : caret;
            if (useAnchor) row = anchorRow;
        }
        else
        {
            next = line.Absolute(line.Map.MoveCaret(line.Local(caret), direction));
            if (Multiline && next == caret)
            {
                int adjacent = row + (line.RightToLeft ? -direction : direction);
                if ((uint)adjacent < lines.Count)
                {
                    row = adjacent;
                    next = lines[row].Hit(direction < 0 ? float.PositiveInfinity : float.NegativeInfinity);
                }
            }
        }
        SetVisualSelection(IsShiftDown() ? anchor : next, next, row);
    }

    private int LineAt(int index)
    {
        if ((uint)preferredLine < lines.Count && lines[preferredLine].Start <= index && index <= lines[preferredLine].End)
            return preferredLine;
        int low = 0, high = lines.Count - 1;
        while (low < high)
        {
            int mid = low + (high - low + 1) / 2;
            if (lines[mid].Start <= index) low = mid;
            else high = mid - 1;
        }
        return low;
    }

    private (int Index, float X, float Height)? lastVisibleCaret;
    private UiPoint GetMultilineCaret()
    {
        LayoutLines();
        int i = LineAt(DisplayCaret);
        float y = i * LineHeight;
        float height = Math.Max(1, Bounds.Height - Padding.Vertical);
        var location = (DisplayCaret, y, height);
        if (lastVisibleCaret != location)
        {
            scrollY = Math.Clamp(scrollY, Math.Max(0, y + LineHeight - height), Math.Max(y, y + LineHeight - height));
            lastVisibleCaret = location;
        }
        scrollY = Math.Clamp(scrollY, 0, Math.Max(0, lines.Count * LineHeight - height));
        return new(Padding.Left + lines[i].X(new(DisplayCaret, DisplayAffinity)), Padding.Top + y - scrollY);
    }

    private TextCaret GetPointerCaret(UiPoint point, out int row)
    {
        row = -1;
        if (!Multiline) return GetCaretAt(point.X);
        GetMultilineCaret();
        row = Math.Clamp((int)Math.Floor((point.Y - Padding.Top + scrollY) / LineHeight), 0, lines.Count - 1);
        return lines[row].Hit(point.X - Padding.Left);
    }

    private bool HandleMultilineKey(KeyCode key)
    {
        if (IsControlDown() && key == (KeyCode)'Z') { if (IsShiftDown()) Redo(); else Undo(); return true; }
        if (IsControlDown() && key == (KeyCode)'Y') { Redo(); return true; }
        if (key == KeyCode.Return)
        {
            enterKeyHeld = true;
            InsertText("\n");
            return true;
        }
        if (key is not (KeyCode.Up or KeyCode.Down or KeyCode.Home or KeyCode.End)) return false;
        LayoutLines();
        int row = LineAt(CursorIndex);
        float column = preferredX ?? lines[row].X(caret);
        TextCaret next;
        bool vertical = key is KeyCode.Up or KeyCode.Down;
        if (vertical)
        {
            row = Math.Clamp(row + (key == KeyCode.Up ? -1 : 1), 0, lines.Count - 1);
            next = lines[row].Hit(column);
        }
        else
        {
            if (IsControlDown()) row = key == KeyCode.Home ? 0 : lines.Count - 1;
            next = key == KeyCode.Home ? new(lines[row].Start) : new(lines[row].End, TextAffinity.Upstream);
        }
        SetVisualSelection(IsShiftDown() ? anchor : next, next, row);
        preferredX = vertical ? column : null;
        SyncNativeTextInputState();
        return true;
    }

    protected internal override bool OnKeyUp(UiInputRouter router, KeyCode key)
    {
        if (key == KeyCode.Return) enterKeyHeld = false;
        return base.OnKeyUp(router, key);
    }

    private void DrawMultiline(Graphics graphics)
    {
        var caret = GetMultilineCaret();
        var inner = new UiRect(Padding.Left, Padding.Top, cachedWidth, Math.Max(0, Bounds.Height - Padding.Vertical));
        var g = Graphics.GetNew(graphics);
        try
        {
            g.ClipRect(LocalToAbsolute(inner).ToRect());
            if (cachedText.Length == 0) DrawText(g, Font, Placeholder, PlaceholderColor, new(inner.X, inner.Y + Font.GetAscent()));
            int first = Math.Clamp((int)(scrollY / LineHeight), 0, lines.Count - 1);
            for (int i = first; i < lines.Count; i++)
            {
                float y = inner.Y + i * LineHeight - scrollY;
                if (y >= inner.Bottom) break;
                var line = lines[i];
                if (IsFocused && HasSelection && !IsComposing)
                    Mark(Math.Min(selectionStart, CursorIndex), Math.Max(selectionStart, CursorIndex), y, LineHeight,
                        new(FocusColor.Red, FocusColor.Green, FocusColor.Blue, 96));
                foreach (var fragment in line.Fragments)
                    DrawText(g, Font, fragment.Text, TextColor, new(inner.X + fragment.X, y + Font.GetAscent()), 1, 1, fragment.RightToLeft);
                if (IsComposing)
                    Mark(CompositionStart, CompositionStart + compositionText.Length, y + LineHeight - 1, 1, CursorColor);

                void Mark(int from, int to, float top, float height, Color color)
                {
                    if (from > line.End || to <= line.Start) return;
                    foreach (var span in line.Map.Selection(from - line.Start, to - line.Start))
                        UiImageDrawing.FillRectMatrix(g, LocalToAbsolute(new UiRect(inner.X + span.Left, top, span.Right - span.Left, height)), color);
                }
            }
            if (IsFocused) UiImageDrawing.FillRectMatrix(g, LocalToAbsolute(new UiRect(
                Math.Min(caret.X, inner.Right - 1), caret.Y, 1, LineHeight)), CursorColor);
        }
        finally { g.PrepareForReuse(); }
    }
}
