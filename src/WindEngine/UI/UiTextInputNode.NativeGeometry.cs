namespace WindEngine.UI;

public partial class UiTextInputNode
{
    private readonly record struct NativeTextLine(TextHitMap Map, int Start, int End, float Left, float Top, float Height);

    int ITextInputGeometry.CharacterIndexAt(double x, double y)
    {
        if (!IsFocused || Font == null) return -1;
        var scales = Services?.ScreenScales;
        UiPoint origin = WidgetDrawingOrigin;
        UiPoint point = AbsoluteToLocal(new(
            (float)((x - (scales?.TranslationX ?? 0)) / (scales?.ScaleRatioX ?? 1)) - origin.X,
            (float)((y - (scales?.TranslationY ?? 0)) / (scales?.ScaleRatioY ?? 1)) - origin.Y));
        UiRect inner = InnerRect;
        if (!inner.Contains(point)) return -1;

        var layout = Multiline ? GetMultilineLayout() : null;
        if (layout != null) GetMultilineCaret(layout);
        int row = layout?.GetLineAtY(point.Y - inner.Y + scrollY) ?? 0;
        var line = GetNativeTextLine(inner, layout, row);
        if (point.Y < line.Top || point.Y >= line.Top + line.Height) return -1;

        float column = point.X - line.Left;
        foreach (var cell in line.Map.Cells)
        {
            if (column < cell.Left) break;
            if (column < cell.Right) return SourceCaret(new(line.Start + cell.Start)).Offset;
        }
        if (line.Map.LineBreak is { } marker)
        {
            var span = VisibleBreakInterval(inner, line.Left, marker);
            if (column >= span.Left && column < span.Right) return SourceCaret(new(line.Start + marker.Start)).Offset;
        }
        return -1;
    }

    (TextInputRectangle Rectangle, int End)? ITextInputGeometry.FirstRectangle(int start, int end)
    {
        if (!IsFocused || Font == null) return null;
        var inner = InnerRect;
        var layout = Multiline ? GetMultilineLayout() : null;
        if (layout != null) GetMultilineCaret(layout);
        var position = new TextCaret(DisplayOffset(start, forward: false),
            start == end && start == DisplayCaret ? DisplayAffinity : TextAffinity.Downstream);
        int row = layout?.GetLineIndex(position) ?? 0;
        var line = GetNativeTextLine(inner, layout, row);
        var local = position with { Offset = position.Offset - line.Start };
        float left = line.Map.CaretX(local);
        float right = left;
        if (end > start)
        {
            int displayEnd = Math.Min(DisplayOffset(end), line.End);
            end = SourceCaret(new(displayEnd)).Offset;
            TextInterval? marker = line.Map.LineBreak is { } separator ? VisibleBreakInterval(inner, line.Left, separator) : null;
            bool first = true;
            foreach (var span in line.Map.Selection(local.Offset, displayEnd - line.Start, marker))
            {
                left = first ? span.Left : Math.Min(left, span.Left);
                right = first ? span.Right : Math.Max(right, span.Right);
                first = false;
            }
        }

        var localRect = new UiRect(line.Left + left, line.Top, right - left, line.Height);
        var origin = WidgetDrawingOrigin;
        var pixels = ScaleRectangle(LocalToAbsolute(localRect).Offset(origin.X, origin.Y));
        return (ToTextInputRectangle(pixels), end);
    }

    private NativeTextLine GetNativeTextLine(UiRect inner, TextLayout layout, int row)
    {
        if (layout == null)
        {
            var caretRect = GetSingleLineCaretRect(inner);
            string text = GetDisplayText();
            return new(singleLine.Get(Font, text).HitMap, 0, text.Length, inner.X - textOffsetX, caretRect.Y, caretRect.Height);
        }

        var line = layout.Lines[row];
        int end = row + 1 < layout.Lines.Count ? layout.Lines[row + 1].Start : GetDisplayText().Length;
        return new(line.HitMap, line.Start, end, inner.X - RowOffset(layout, row), inner.Y + line.Top - scrollY, LineHeight);
    }
}
