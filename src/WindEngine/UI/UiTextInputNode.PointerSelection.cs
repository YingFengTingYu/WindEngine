namespace WindEngine.UI;

public partial class UiTextInputNode
{
    private const double SelectionScrollInterval = .06;
    private (UiPointerKind Kind, int Id)? draggingPointer;
    private (string Text, TextCaret Start, TextCaret End)? draggedWord;
    private UiPoint? dragPosition;
    private double nextSelectionScroll;
    private bool IsWordDrag => draggedWord is { } word && ReferenceEquals(word.Text, Text);

    private void EndPointerSelection()
    {
        draggingPointer = null;
        draggedWord = null;
        dragPosition = null;
        nextSelectionScroll = 0;
    }

    protected override void OnHiddenFromTree()
    {
        EndPointerSelection();
        base.OnHiddenFromTree();
    }

    internal override void UpdateTime(double now)
    {
        base.UpdateTime(now);
        if (!IsFocused || IsComposing || Font == null || dragPosition is not { } position) return;
        var inner = InnerRect;
        if (inner.Width <= 0 || inner.Height <= 0) return;
        var local = AbsoluteToLocal(position);
        int vertical = Multiline ? Outside(local.Y, inner.Top, inner.Bottom) : 0;
        int horizontal = Outside(local.X, inner.Left, inner.Right);
        if (vertical == 0 && horizontal == 0)
        {
            nextSelectionScroll = 0;
            return;
        }
        if (now < nextSelectionScroll) return;
        nextSelectionScroll = now + SelectionScrollInterval;
        var next = vertical != 0 ? DragToAdjacentRow(inner, local.X, vertical) : DragPastHorizontalEdge(inner, local, horizontal);
        ExtendPointerSelection(next);
    }

    private void BeginWordSelection(TextCaret hit)
    {
        var (start, end) = WordAt(hit);
        draggedWord = (Text, start, end);
        SetSelection(start, end);
    }

    private void ExtendPointerSelection(TextCaret hit)
    {
        if (draggedWord is not { } word || !ReferenceEquals(word.Text, Text))
        {
            SetSelection(anchor, hit);
            return;
        }

        var (start, end) = WordAt(hit);
        if (start.Offset < word.Start.Offset) SetSelection(word.End, start);
        else if (end.Offset > word.End.Offset) SetSelection(word.Start, end);
        else SetSelection(word.Start, word.End);
    }

    private static int Outside(float position, float start, float end) => position < start ? -1 : position >= end ? 1 : 0;

    private static float Inside(float position, float start, float end) =>
        Math.Clamp(position, start, Math.Max(start, MathF.BitDecrement(end)));

    private UiPoint ClampDragHit(UiPoint point)
    {
        var inner = InnerRect;
        return new(Inside(point.X, inner.Left, inner.Right), Inside(point.Y, inner.Top, inner.Bottom));
    }

    private TextCaret DragToAdjacentRow(UiRect inner, float x, int direction)
    {
        var layout = GetMultilineLayout();
        GetMultilineCaret(layout);
        float edge = direction < 0 ? scrollY : MathF.BitDecrement(scrollY + inner.Height);
        int row = Math.Clamp(layout.GetLineAtY(edge) + direction, 0, layout.Lines.Count - 1);
        var line = layout.Lines[row];
        var hit = line.HitMap.HitTestCaret(Inside(x, inner.Left, inner.Right) - inner.Left + RowOffset(layout, row), IsWordDrag);
        return SourceCaret(hit with { Offset = hit.Offset + line.Start });
    }

    private TextCaret DragPastHorizontalEdge(UiRect inner, UiPoint local, int direction)
    {
        float x = direction < 0 ? inner.Left - LineHeight : inner.Right + LineHeight;
        var hit = GetPointerCaret(new(x, local.Y), preferContainingCell: IsWordDrag);
        if (hit.Offset != caret.Offset) return hit;

        // Step from the visual caret when the probe still hits the same source offset.
        var display = new TextCaret(DisplayOffset(CursorIndex), caret.Affinity);
        if (!Multiline) return SourceCaret(singleLine.Get(Font, GetDisplayText()).HitMap.MoveCaret(display, direction));
        var layout = GetMultilineLayout();
        int row = layout.GetLineIndex(display);
        if (layout.GetLineIndex(display with { Affinity = hit.Affinity }) != row) return hit;
        var line = layout.Lines[row];
        var next = line.HitMap.MoveCaret(display with { Offset = display.Offset - line.Start }, direction);
        return SourceCaret(next with { Offset = next.Offset + line.Start });
    }
}
