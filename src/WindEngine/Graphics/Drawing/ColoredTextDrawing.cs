using WindEngine.Fonts;
using WindEngine.Text;
using WindEngine.Text.Layout;

namespace WindEngine.Graphics.Drawing
{
    internal readonly struct ColoredTextDrawing(DrawingContext g)
    {
        public int WriteString(string @string, int x, int y, int width = -1, int justification = 0, bool drawString = true, int offset = 0, int length = -1, int oldColor = -1)
        {
            int end = length < 0 ? @string.Length : (int)Math.Min(@string.Length, (long)offset + length);
            string source = @string[offset..end];
            Color original = g.Color;
            Color reset = oldColor == -1 ? original : new Color(oldColor, original.Alpha);
            var tagged = ColoredText.Parse(source, -1, original, reset, g.WriteColoredString);
            Font font = g.Font;
            TextAlignment alignment = Alignment(justification);
            var layout = width < 0 ? font.LayoutText(tagged.Text, wrap: false)
                : font.LayoutText(tagged.Text, width, wrap: false, alignment: alignment);
            int measured = (int)Math.Ceiling(layout.Width);
            if (!drawString) return measured;
            if (width < 0)
                x += justification switch { 0 => (width - measured) / 2, 1 => width - measured, _ => 0 };
            try
            {
                new TextDrawing(g).DrawRetainedLayout(layout, x, y, original, baselineOrigin: true, colors: tagged.Colors);
            }
            catch
            {
                g.SetColor(original);
                throw;
            }
            g.SetColor(tagged.Colors[^1].Color);
            return measured;
        }

        private static TextAlignment Alignment(int justification) => justification switch
        {
            0 => TextAlignment.Center,
            1 => TextAlignment.Right,
            _ => TextAlignment.Left
        };

        internal readonly record struct BlockMetrics(int Height, int Width, int LastWidth, int LineBreaks);

        public BlockMetrics Wrap(Rect rect, string line, int lineSpacing, int justification, bool draw,
            int maxChars = -1, int indent = 0, bool baselineOrigin = false)
        {
            Font font = g.Font;
            Color original = g.Color;
            ColoredText tagged = ColoredText.Parse(line, maxChars, original, original, g.WriteColoredString);
            float spacing = lineSpacing == -1 ? font.LayoutLineSpacing : lineSpacing;
            TextLayout layout = font.LayoutBlock(tagged.Text, rect.Width, true, int.MaxValue, Alignment(justification),
                TextTrimming.None, spacing, indent, tagged.VisibleLimit);
            int rows = layout.Lines.Count;
            if (draw && rows > 0)
            {
                float top = rect.Y - (baselineOrigin ? layout.Lines[0].Baseline : font.GetAscentPadding());
                try
                {
                    new TextDrawing(g).DrawRetainedLayout(layout, rect.X, top, original, baselineOrigin: false, colors: tagged.Colors);
                }
                finally
                {
                    g.SetColor(original);
                }
            }
            int height = rows == 0 ? 0 : (int)Math.Ceiling(layout.Height - font.GetAscentPadding());
            int lastWidth = rows == 0 ? 0 : (int)Math.Ceiling(layout.Lines[^1].Width);
            return new(height, (int)Math.Ceiling(layout.Width), lastWidth, Math.Max(0, rows - 1));
        }
    }
}
