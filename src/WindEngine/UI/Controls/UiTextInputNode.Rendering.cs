using WindEngine.Graphics.Drawing;
using WindEngine.Fonts;
using WindEngine.UI.Geometry;
using WindEngine.UI.TextEditing;

namespace WindEngine.UI.Controls;

public partial class UiTextInputNode
{
    protected override void DrawSelf(DrawingContext g)
    {
        var bounds = GetAbsoluteBounds().ToRect();
        g.SetColor(Enabled ? FillColor : DisabledColor);
        g.FillRect(bounds);
        g.SetColor(HasError ? ErrorColor : IsFocused ? FocusColor : BorderColor);
        g.DrawRectInside(bounds);
        DrawDecorations(g);
        if (Font == null) return;

        var layout = PrepareLayout();
        using (var scope = g.Borrow())
        {
            DrawingContext clipped = scope.Graphics;
            clipped.ClipRect(LocalToAbsolute(layout.Inner).ToFRect());
            bool placeholder = layout.Display.Text.Length == 0 && Placeholder.Length > 0;
            if (Multiline) DrawMultiline(clipped, layout, placeholder);
            else DrawSingleLine(clipped, layout, placeholder);
            if (dropCaret.HasValue)
                UiImageDrawing.FillRectMatrix(clipped, LocalToAbsolute(layout.EndpointBounds(dropCaret.Value)), CursorColor);
            else if (IsFocused && !IsReadOnly && !caretHidden && !editor.Composition.HasSelection)
                UiImageDrawing.FillRectMatrix(clipped, LocalToAbsolute(layout.CaretRect), CursorColor);
        }
    }

    private void DrawDecorations(DrawingContext g)
    {
        if (PrefixIcon == null && SuffixIcon == null && !ShowClear) return;
        using var scope = g.Borrow();
        var clipped = scope.Graphics;
        clipped.ClipRect(GetAbsoluteBounds().ToFRect());
        var right = ClearBounds;
        if (PrefixIcon != null)
            UiImageDrawing.DrawImage(clipped, PrefixIcon, null,
                LocalToAbsolute(new UiRect(Padding.Left, right.Y, IconSize, IconSize)), Color.White);
        if (SuffixIcon != null)
            UiImageDrawing.DrawImage(clipped, SuffixIcon, null,
                LocalToAbsolute(new UiRect(right.X - (ShowClear ? IconSize + 4 : 0), right.Y, IconSize, IconSize)), Color.White);
        if (!ShowClear) return;
        var box = LocalToAbsolute(right);
        int inset = (int)(IconSize * .25f);
        int x = (int)box.Left + inset, y = (int)box.Top + inset;
        int endX = (int)box.Right - inset, endY = (int)box.Bottom - inset;
        clipped.SetColor(TextColor);
        clipped.DrawLine(x, y, endX, endY);
        clipped.DrawLine(endX, y, x, endY);
    }

    private void DrawSingleLine(DrawingContext g, TextEditorLayout layout, bool placeholder)
    {
        var inner = layout.Inner;
        var line = layout.GetLine(0);
        DrawSelection(g, layout.Display, line, inner.Y + 2, inner.Height - 4);
        if (placeholder || layout.Display.Text.Length > 0)
        {
            var run = placeholder ? layout.PlaceholderLine(Font, Placeholder) : layout.Single;
            float baseline = inner.Y + ((inner.Height + Font.LayoutAscent) * 0.5f) - 2f;
            float left = placeholder ? inner.X + layout.AlignmentOffset(run) : line.Left;
            DrawText(g, run, placeholder ? PlaceholderColor : TextColor, new UiPoint(left, baseline));
        }
        DrawComposition(g, layout.Display, line, inner.Bottom - 1);
    }

    private void DrawMultiline(DrawingContext g, TextEditorLayout layout, bool placeholder)
    {
        var block = placeholder ? layout.PlaceholderBlock(Placeholder) : layout.Block;
        var inner = layout.Inner;
        int first = Math.Clamp((int)(layout.ScrollY / layout.LineHeight), 0, block.Lines.Count - 1);
        for (int row = first; row < block.Lines.Count; row++)
        {
            var text = block.Lines[row];
            if (inner.Y + text.Top - layout.ScrollY >= inner.Bottom) break;
            // Placeholder rows are visual only. The caret still belongs to the empty document.
            var line = placeholder ? default : layout.GetLine(row);
            float left = placeholder ? inner.X - layout.RowOffset(block, row) : line.Left;
            if (!placeholder) DrawSelection(g, layout.Display, line, line.Top, line.Height);
            foreach (var fragment in text.Fragments)
                DrawText(g, fragment.Prepared, placeholder ? PlaceholderColor : TextColor,
                    new(left + fragment.X, inner.Y + text.Baseline - layout.ScrollY));
            if (!placeholder) DrawComposition(g, layout.Display, line, line.Top + line.Height);
        }
    }

    private void DrawSelection(DrawingContext g, TextDisplay display, TextEditorLayout.Line line, float top, float height)
    {
        if (!IsFocused || !HasSelection || IsComposing) return;
        var range = editor.Selection;
        DrawInterval(g, display, line, range.Start, range.End, top, height, SelectionColor);
    }

    private void DrawComposition(DrawingContext g, TextDisplay display, TextEditorLayout.Line line, float bottom)
    {
        var preview = editor.Composition;
        if (!preview.Active) return;
        DrawInterval(g, display, line, preview.Start, preview.End, bottom - 1, 1, CursorColor);
        if (preview.HasSelection)
            DrawInterval(g, display, line, preview.SelectionStart, preview.SelectionEnd, bottom - 4, 3, CursorColor);
    }

    private void DrawInterval(DrawingContext g, TextDisplay display, TextEditorLayout.Line line, int from, int to,
        float top, float height, Color color)
    {
        int start = display.Offset(from, forward: false) - line.Start;
        int end = display.Offset(to) - line.Start;
        if (start >= line.End - line.Start || end <= 0) return;
        foreach (var span in line.Map.Selection(start, end, line.Break))
        {
            var bounds = new UiRect(line.Left + span.Left, top, span.Right - span.Left, height);
            UiImageDrawing.FillRectMatrix(g, LocalToAbsolute(bounds), color);
        }
    }
}
