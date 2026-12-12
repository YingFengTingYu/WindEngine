using WindEngine.Text;

namespace WindEngine.UI;

public partial class UiTextInputNode
{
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

        var layout = PrepareLayout();
        var line = layout.GetLine(layout.RowAt(point.Y));
        if (point.Y < line.Top || point.Y >= line.Top + line.Height) return -1;

        float column = point.X - line.Left;
        foreach (var cell in line.Map.Cells)
        {
            if (column < cell.Left) break;
            if (column < cell.Right) return layout.Display.ToSource(new(line.Start + cell.Start)).Offset;
        }
        if (line.Break is { } span && line.Map.LineBreak is { } marker)
        {
            if (column >= span.Left && column < span.Right) return layout.Display.ToSource(new(line.Start + marker.Start)).Offset;
        }
        return -1;
    }

    (TextInputRectangle Rectangle, int End)? ITextInputGeometry.FirstRectangle(int start, int end)
    {
        if (!IsFocused || Font == null) return null;
        var layout = PrepareLayout();
        var display = layout.Display;
        int caret = IsComposing ? editor.Composition.Caret : CursorIndex;
        var position = new TextCaret(display.Offset(start, forward: false),
            start == end && start == caret ? display.Caret.Affinity : TextAffinity.Downstream);
        var line = layout.GetLine(layout.Block?.GetLineIndex(position) ?? 0);
        var local = position with { Offset = position.Offset - line.Start };
        float left = line.Map.CaretX(local);
        float right = left;
        if (end > start)
        {
            int displayEnd = Math.Min(display.Offset(end), line.End);
            end = layout.Display.ToSource(new(displayEnd)).Offset;
            bool first = true;
            foreach (var span in line.Map.Selection(local.Offset, displayEnd - line.Start, line.Break))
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
}
