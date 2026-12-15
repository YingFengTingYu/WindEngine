using WindEngine.Input;
using WindEngine.Text;
using WindEngine.Text.HitTesting;

namespace WindEngine.UI.TextEditing;

// Visual movement uses shaped caret stops, including both sides of a soft wrap.
internal static class VisualNavigation
{
    internal static TextSelection Horizontal(TextEditorLayout view, TextSelection selection, int direction, bool extend)
    {
        var layout = view.Block;
        var displayCaret = view.Display.Caret;
        int row = layout?.GetLineIndex(displayCaret) ?? 0;
        var line = layout?.Lines[row];
        var map = line?.HitMap ?? view.Single.HitMap;
        int start = line?.Start ?? 0;
        // Horizontal movement traverses visual stops in each row. Row order must
        // stay consistent across a paragraph boundary, including on the return trip.
        bool rowsRightToLeft = layout?.Lines[0].RightToLeft == true;
        var local = displayCaret with { Offset = displayCaret.Offset - start };
        TextCaret next;
        if (!extend && !selection.IsEmpty)
        {
            var displayAnchor = view.Display.ToDisplay(selection.Anchor);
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
        return selection.MoveTo(view.Display.ToSource(next), extend);
    }

    internal static (TextCaret Caret, float? Column) ByLine(TextEditorLayout view, KeyCode key, bool control)
    {
        var layout = view.Block;
        var displayCaret = view.Display.Caret;
        int row = layout.GetLineIndex(displayCaret);
        float column = view.PreferredColumn ?? layout.GetCaretPosition(displayCaret).X - view.RowOffset(layout, row);
        TextCaret next;
        bool page = key is KeyCode.Prior or KeyCode.Next;
        bool vertical = page || key is KeyCode.Up or KeyCode.Down;
        if (vertical)
        {
            int step = page ? Math.Max(1, (int)(view.Inner.Height / view.LineHeight)) : 1;
            int targetRow = row + (key is KeyCode.Up or KeyCode.Prior ? -step : step);
            if (page) targetRow = Math.Clamp(targetRow, 0, layout.Lines.Count - 1);
            next = (uint)targetRow < layout.Lines.Count
                ? layout.HitTestCaret(column + view.RowOffset(layout, targetRow), layout.Lines[targetRow].Top)
                : displayCaret;
        }
        else
        {
            if (control) row = key == KeyCode.Home ? 0 : layout.Lines.Count - 1;
            var line = layout.Lines[row];
            next = key == KeyCode.Home ? new(line.Start) : new(line.Start + line.Length, TextAffinity.Upstream);
        }
        return (view.Display.ToSource(next), vertical ? column : null);
    }
}
