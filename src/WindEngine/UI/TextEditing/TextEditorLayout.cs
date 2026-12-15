using WindEngine.Fonts;
using WindEngine.Text;
using WindEngine.Text.HitTesting;
using WindEngine.Text.Layout;
using WindEngine.Text.Unicode;
using WindEngine.UI.Geometry;

namespace WindEngine.UI.TextEditing;

// Shared geometry for drawing, pointer hits, edit handles and native IME queries.
// Coordinates are local to the widget. Only the widget applies host transforms.
internal sealed class TextEditorLayout
{
    private sealed class EmptyFont : Font { }
    private static readonly Font emptyFont = new EmptyFont();
    private readonly TextRunCache singleLine = new();
    private readonly TextRunCache placeholderLine = new();
    private readonly record struct BlockKey(Font Font, string Text, float Width, int Metrics, DictionaryLineBreaks Breaks,
        TextAlignment Alignment, bool Wrap);
    private BlockKey key;
    private (BlockKey Key, TextLayout Layout) placeholder;
    private float offsetX;
    private TextAlignment alignment;
    private int scrolledRow;
    private float rowOffset;
    private (TextCaret Caret, float Y, float Height)? lastVisibleCaret;

    internal TextDisplay Display { get; } = new();
    internal UiRect Inner { get; private set; }
    internal UiRect CaretRect { get; private set; }
    internal float ScrollY { get; private set; }
    internal float? PreferredColumn { get; set; }
    internal float LineHeight { get; private set; }
    internal TextLayout Block { get; private set; }
    internal PreparedTextRun Single { get; private set; }
    internal float SingleLeft => Inner.X - offsetX + AlignmentOffset(Single);

    internal float AlignmentOffset(PreparedTextRun line)
    {
        if (alignment is not (TextAlignment.Center or TextAlignment.Right)) return 0;
        float width = line == null ? 0 : Math.Max(line.Width, line.HitMap.RightmostCaretX) - Math.Min(0, line.HitMap.VisualLeft);
        float space = Math.Max(0, Inner.Width - 1 - width);
        return alignment == TextAlignment.Center ? space / 2 : space;
    }
    private float ViewHeight => Math.Max(1, Inner.Height);
    private float MaxScrollY => Math.Max(0, Block.Lines[^1].Top + LineHeight - ViewHeight);

    internal void ResetScroll()
    {
        ScrollY = 0;
        lastVisibleCaret = null;
        PreferredColumn = null;
    }

    internal void Prepare(TextEditorState editor, Font font, UiRect inner, DictionaryLineBreaks dictionary,
        TextAlignment textAlignment, bool wrap)
    {
        alignment = textAlignment;
        Display.Update(editor);
        Inner = inner;
        LineHeight = Math.Max(1, font?.LayoutHeight ?? 18);
        if (!editor.Multiline)
        {
            key = default;
            Block = null;
            Single = font == null ? null : singleLine.Get(font, Display.Text);
            CaretRect = SingleCaretRect();
            return;
        }

        Single = null;
        PrepareBlock(font, inner.Width, dictionary, textAlignment, wrap);
        CaretRect = MultilineCaretRect();
    }

    internal int MeasureLines(TextEditorState editor, Font font, float width, DictionaryLineBreaks dictionary,
        TextAlignment textAlignment, bool wrap)
    {
        Display.Update(editor);
        LineHeight = Math.Max(1, font?.LayoutHeight ?? 18);
        PrepareBlock(font, width, dictionary, textAlignment, wrap);
        return Block.Lines.Count;
    }

    private void PrepareBlock(Font font, float width, DictionaryLineBreaks dictionary, TextAlignment textAlignment, bool wrap)
    {
        var next = new BlockKey(font, Display.Text, Math.Max(1, width), font?.MetricsVersion ?? 0, dictionary, textAlignment, wrap);
        if (Block == null || next != key)
        {
            PreferredColumn = null;
            Block = LayoutBlock(next);
            key = next;
        }
    }

    private TextLayout LayoutBlock(BlockKey spec) =>
        ParagraphComposer.Layout(spec.Font ?? emptyFont, spec.Text, spec.Width, spec.Wrap, int.MaxValue,
            spec.Alignment, TextTrimming.None, LineHeight, editable: true, dictionaryBreaks: spec.Breaks);

    internal PreparedTextRun PlaceholderLine(Font font, string text) => placeholderLine.Get(font, text);

    internal TextLayout PlaceholderBlock(string text)
    {
        var next = key with { Text = text };
        if (placeholder.Key != next) placeholder = (next, LayoutBlock(next));
        return placeholder.Layout;
    }

    private UiRect SingleCaretRect()
    {
        float inset = Math.Clamp((Inner.Height - 1) / 2, 0, 3);
        float x = 0;
        if (Single == null) offsetX = 0;
        else
        {
            x = Single.HitMap.CaretX(Display.Caret);
            float width = Math.Max(0, Inner.Width - 1);
            float first = Math.Min(0, Single.HitMap.VisualLeft);
            float last = Math.Max(Single.Width, Single.HitMap.RightmostCaretX);
            offsetX = Math.Clamp(offsetX, x - width, x);
            offsetX = Math.Clamp(offsetX, first, Math.Max(first, last - width));
        }
        return new(SingleLeft + x, Inner.Y + inset, 1, Math.Max(1, Inner.Height - 2 * inset));
    }

    private UiRect MultilineCaretRect()
    {
        var position = Block.GetCaretPosition(Display.Caret);
        scrolledRow = Block.GetLineIndex(Display.Caret);
        float first = Math.Min(0, Block.Lines[scrolledRow].HitMap.VisualLeft);
        rowOffset = Math.Max(first, position.X - Math.Max(0, Inner.Width - 1));
        float height = ViewHeight;
        var location = (Display.Caret, position.Y, height);
        // Preserve explicit wheel scroll until the caret or viewport moves.
        if (lastVisibleCaret != location)
        {
            ScrollY = Math.Clamp(ScrollY, Math.Max(0, position.Y + LineHeight - height),
                Math.Max(position.Y, position.Y + LineHeight - height));
            lastVisibleCaret = location;
        }
        ScrollY = Math.Clamp(ScrollY, 0, MaxScrollY);
        return new(Inner.X + position.X - rowOffset, Inner.Y + position.Y - ScrollY, 1, LineHeight);
    }

    internal bool Scroll(float steps)
    {
        float before = ScrollY;
        ScrollY = Math.Clamp(ScrollY - steps * LineHeight * 3, 0, MaxScrollY);
        return ScrollY != before;
    }

    internal float RowOffset(TextLayout layout, int row) =>
        layout == Block && row == scrolledRow ? rowOffset : Math.Min(0, layout.Lines[row].HitMap.VisualLeft);

    internal readonly record struct Line(TextHitMap Map, int Start, int End, float Left, float Top, float Height, TextInterval? Break);

    internal Line GetLine(int row)
    {
        if (Block == null)
            return new(Single.HitMap, 0, Display.Text.Length, SingleLeft, CaretRect.Y, CaretRect.Height, null);
        var line = Block.Lines[row];
        int end = row + 1 < Block.Lines.Count ? Block.Lines[row + 1].Start : Display.Text.Length;
        float left = Inner.X - RowOffset(Block, row);
        TextInterval? visibleBreak = line.HitMap.LineBreak is { } marker ? VisibleBreakInterval(Inner, left, marker) : null;
        return new(line.HitMap, line.Start, end, left, Inner.Y + line.Top - ScrollY, LineHeight, visibleBreak);
    }

    internal int RowAt(float y) => Block?.GetLineAtY(y - Inner.Y + ScrollY) ?? 0;

    internal TextCaret HitTest(UiPoint point, bool preferContainingCell, TextSelection? selection)
    {
        if (Single == null && Block == null) return default;
        var line = GetLine(RowAt(point.Y));
        if (selection is { } range && line.Break is { } span && Inner.Contains(point) &&
            line.Map.SelectsLineBreak(Display.Offset(range.Start, false) - line.Start, Display.Offset(range.End) - line.Start))
        {
            var band = new UiRect(line.Left + span.Left, line.Top, span.Right - span.Left, line.Height);
            if (band.Contains(point))
                return Display.ToSource(new(line.Start + line.Map.LineBreak.Value.Start, TextAffinity.Upstream));
        }
        var hit = line.Map.HitTestCaret(point.X - line.Left, preferContainingCell);
        return Display.ToSource(hit with { Offset = line.Start + hit.Offset });
    }

    internal UiRect EndpointBounds(TextCaret endpoint)
    {
        var display = Display.ToDisplay(endpoint);
        if (Block == null)
        {
            float x = SingleLeft + Single.HitMap.CaretX(display);
            return new(Math.Clamp(x, Inner.Left, Inner.Right), Inner.Top, 1, Inner.Height);
        }
        var pos = Block.GetCaretPosition(display);
        float left = Math.Clamp(Inner.X + pos.X - RowOffset(Block, Block.GetLineIndex(display)), Inner.Left, Inner.Right);
        float top = Inner.Y + pos.Y - ScrollY;
        if (top + LineHeight < Inner.Top || top >= Inner.Bottom) return UiRect.Empty;
        return new(left, Math.Max(Inner.Top, top), 1,
            Math.Min(Inner.Bottom, top + LineHeight) - Math.Max(Inner.Top, top));
    }

    private static TextInterval VisibleBreakInterval(UiRect inner, float left, TextCell marker)
    {
        float width = Math.Min(marker.Right - marker.Left, inner.Width);
        float start = inner.Left - left + Math.Clamp(left - inner.Left + marker.Left, 0, inner.Width - width);
        return new(start, start + width);
    }
}
