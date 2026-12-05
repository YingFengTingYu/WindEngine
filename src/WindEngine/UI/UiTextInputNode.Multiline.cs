using System.Globalization;
using System.Text;

namespace WindEngine.UI;

public partial class UiTextInputNode
{
    private readonly record struct EditState(string Text, int Anchor, int Caret, int Line);
    private readonly List<EditState> undo = [], redo = [];
    private readonly List<VisualLine> lines = [];
    private string cachedText;
    private Font cachedFont;
    private float cachedWidth, scrollY;
    private float? preferredX;
    private int preferredLine = -1;
    private bool multiline, enterKeyHeld;

    private sealed class VisualLine(int start)
    {
        internal readonly List<(int Offset, float X)> Stops = [(start, 0)];
        internal int Start => Stops[0].Offset;
        internal int End => Stops[^1].Offset;
        internal int Hit(float x)
        {
            for (int i = 1; i < Stops.Count; i++)
                if (x < (Stops[i - 1].X + Stops[i].X) / 2) return Stops[i - 1].Offset;
            return End;
        }
        internal float X(int offset)
        {
            int index = Stops.BinarySearch((offset, 0), OffsetComparer.Instance);
            return Stops[index < 0 ? Math.Max(0, ~index - 1) : index].X;
        }
    }

    private sealed class OffsetComparer : IComparer<(int Offset, float X)>
    {
        public static readonly OffsetComparer Instance = new();
        public int Compare((int Offset, float X) a, (int Offset, float X) b) => a.Offset.CompareTo(b.Offset);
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
    private int DisplayCaret => IsComposing ? CompositionStart + compositionSelectionStart : CursorIndex;

    private void RememberEdit()
    {
        if (Multiline && PasswordChar == '\0')
        {
            if (undo.Count == 100) undo.RemoveAt(0);
            undo.Add(new(Text, selectionStart, CursorIndex, preferredLine));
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
        destination.Add(new(Text, selectionStart, CursorIndex, preferredLine));
        text = saved.Text;
        selectionStart = saved.Anchor;
        CursorIndex = saved.Caret;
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
        if (cachedText == display && cachedFont == Font && cachedWidth == width) return;
        cachedWidth = width;
        cachedFont = Font;
        cachedText = display;
        lines.Clear();
        var line = new VisualLine(0);
        lines.Add(line);
        Rune? previous = null;
        var elements = StringInfo.GetTextElementEnumerator(display);
        while (elements.MoveNext())
        {
            int start = elements.ElementIndex;
            var element = elements.GetTextElement();
            if (element == "\n")
            {
                line = new VisualLine(start + 1);
                lines.Add(line);
                previous = null;
                continue;
            }
            Rune first = WindEngine.Font.DecodeRune(element, out int length);
            float Advance(Rune? predecessor) => length == element.Length
                ? Font?.RuneAdvance(first, predecessor) ?? 0 : MeasureTextWidth(element);
            float x = line.Stops[^1].X + Advance(previous);
            if (line.End > line.Start && x > width)
            {
                line = new VisualLine(start);
                lines.Add(line);
                x = Advance(null);
            }
            line.Stops.Add((start + element.Length, x));
            previous = first;
        }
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
        return new(Padding.Left + lines[i].X(DisplayCaret), Padding.Top + y - scrollY);
    }

    private int GetPointerIndex(UiPoint point)
    {
        if (!Multiline) return GetCursorIndexAt(point.X);
        GetMultilineCaret();
        int row = Math.Clamp((int)Math.Floor((point.Y - Padding.Top + scrollY) / LineHeight), 0, lines.Count - 1);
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
        float column = preferredX ?? lines[row].X(CursorIndex);
        int index;
        bool vertical = key is KeyCode.Up or KeyCode.Down;
        if (vertical)
        {
            row = Math.Clamp(row + (key == KeyCode.Up ? -1 : 1), 0, lines.Count - 1);
            index = lines[row].Hit(column);
        }
        else
        {
            if (IsControlDown()) row = key == KeyCode.Home ? 0 : lines.Count - 1;
            index = key == KeyCode.Home ? lines[row].Start : lines[row].End;
        }
        SetSelection(IsShiftDown() ? selectionStart : index, index);
        preferredLine = row;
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
                DrawText(g, Font, cachedText[line.Start..line.End], TextColor, new(inner.X, y + Font.GetAscent()));
                if (IsComposing)
                    Mark(CompositionStart, CompositionStart + compositionText.Length, y + LineHeight - 1, 1, CursorColor);

                void Mark(int from, int to, float top, float height, Color color)
                {
                    if (from > line.End || to <= line.Start) return;
                    float left = line.X(Math.Max(line.Start, from));
                    float right = to > line.End ? inner.Width : line.X(to);
                    if (right > left) UiImageDrawing.FillRectMatrix(g, LocalToAbsolute(new UiRect(inner.X + left, top, right - left, height)), color);
                }
            }
            if (IsFocused) UiImageDrawing.FillRectMatrix(g, LocalToAbsolute(new UiRect(
                Math.Min(caret.X, inner.Right - 1), caret.Y, 1, LineHeight)), CursorColor);
        }
        finally { g.PrepareForReuse(); }
    }
}
