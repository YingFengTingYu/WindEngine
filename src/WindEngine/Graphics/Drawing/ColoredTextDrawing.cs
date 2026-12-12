using System.Text;
using WindEngine.Fonts;
using WindEngine.Text;
using WindEngine.Text.Layout;
using WindEngine.Text.Unicode;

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
            var tagged = ReadColoredText(source, -1, reset);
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
                DrawColoredLayout(tagged, layout, x, y, baselineOrigin: true);
            }
            catch
            {
                g.SetColor(original);
                throw;
            }
            g.SetColor(tagged.Colors[^1].Color);
            return measured;
        }

        private readonly record struct ColoredText(string Text, TextColorChange[] Colors, int VisibleLimit);

        private ColoredText ReadColoredText(string source, int maxChars, Color reset)
        {
            Color original = g.Color;
            var plain = new StringBuilder(source.Length);
            var colors = new List<TextColorChange> { new(0, original) };
            int limit = 0;
            for (int i = 0; i < source.Length;)
            {
                if (g.WriteColoredString && source[i] == '^')
                {
                    if (i + 1 < source.Length && source[i + 1] == '^') i++;
                    else if (i <= source.Length - 8 && source[i + 7] == '^')
                    {
                        var tag = source.AsSpan(i + 1, 6);
                        bool restore = tag.SequenceEqual("oldclr");
                        int rgb = 0;
                        if (restore || int.TryParse(tag, System.Globalization.NumberStyles.AllowHexSpecifier,
                            System.Globalization.CultureInfo.InvariantCulture, out rgb))
                        {
                            var change = new TextColorChange(plain.Length, restore ? reset : new Color(rgb, original.Alpha));
                            if (colors[^1].Start == change.Start) colors[^1] = change;
                            else colors.Add(change);
                            i += 8;
                            continue;
                        }
                    }
                }
                plain.Append(source[i++]);
                if (maxChars < 0 || i <= maxChars) limit = plain.Length;
            }
            string text = plain.ToString();
            if (limit < text.Length)
            {
                int[] stops = UnicodeBreaks.Starts(text);
                int at = Array.BinarySearch(stops, limit);
                if (at < 0) limit = stops[~at - 1];
            }
            return new(text, colors.ToArray(), limit);
        }

        private void DrawColoredLayout(ColoredText tagged, TextLayout layout, float x, float y, bool baselineOrigin)
        {
            List<TextColorChange> changes = null;
            int layers = layout.PaintLayerCount;
            for (int layer = 0; layer < layers; layer++)
            foreach (var row in layout.Lines)
            foreach (var fragment in row.Fragments)
            {
                if (fragment.Text.Length == 0) continue;
                int from = fragment.SourceOffset, to = from + fragment.Text.Length;
                float left = x + fragment.X;
                float baseline = y + (baselineOrigin ? row.Top : row.Baseline);
                int colorIndex = TextColorChange.Find(tagged.Colors, from);
                g.SetColor(tagged.Colors[colorIndex].Color);
                Color first = g.EffectiveColorMult;
                changes?.Clear();
                Color previous = first;
                for (int i = colorIndex + 1; i < tagged.Colors.Length && tagged.Colors[i].Start < to; i++)
                {
                    g.SetColor(tagged.Colors[i].Color);
                    Color tint = g.EffectiveColorMult;
                    if (tint == previous) continue;
                    changes ??= [];
                    if (changes.Count == 0) changes.Add(new(0, first));
                    changes.Add(new(tagged.Colors[i].Start - from, tint));
                    previous = tint;
                }
                if (changes is not { Count: > 0 }) fragment.Prepared.DrawLayer(g, left, baseline, first, layer);
                else fragment.Prepared.DrawColoredLayer(g, left, baseline, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(changes), layer);
            }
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
            ColoredText tagged = ReadColoredText(line, maxChars, original);
            float spacing = lineSpacing == -1 ? font.LayoutLineSpacing : lineSpacing;
            TextLayout layout = font.LayoutBlock(tagged.Text, rect.Width, true, int.MaxValue, Alignment(justification),
                TextTrimming.None, spacing, indent, tagged.VisibleLimit, g.Context.DictionaryBreaks);
            int rows = layout.Lines.Count;
            if (draw && rows > 0)
            {
                float top = rect.Y - (baselineOrigin ? layout.Lines[0].Baseline : font.GetAscentPadding());
                try
                {
                    DrawColoredLayout(tagged, layout, rect.X, top, baselineOrigin: false);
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
