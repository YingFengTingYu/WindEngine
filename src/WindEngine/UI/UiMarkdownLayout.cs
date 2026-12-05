using System.Globalization;
using Markdig.Extensions.Tables;
using System.Text;
using static WindEngine.UI.UiMarkdownDocument;

namespace WindEngine.UI;

internal sealed class UiMarkdownLayout
{
    internal sealed record Run(string Text, Font Font, float Scale, Face Face, int Link, Image Image, UiRect Bounds, int Start, int Length)
    {
        internal UiRect? CellClip { get; init; }
        internal UiRect VisibleBounds => CellClip is { } cell ? Bounds with
        {
            Width = Math.Max(0, Math.Min(Bounds.Right, cell.Right) - Bounds.Left)
        } : Bounds;
    }
    internal readonly record struct Decoration(UiRect Bounds, bool Background);
    private readonly record struct Glyph(int Start, int End, int Span, float Advance);
    private readonly record struct Format(Font Font, float Scale, Image Image, float ImageHeight, int TextOffset);

    internal readonly List<Run> Runs = [];
    internal readonly List<Decoration> Decorations = [];
    internal readonly Dictionary<string, float> Headings = new(StringComparer.Ordinal);
    internal UiSize Size { get; private set; }

    internal UiMarkdownLayout(UiMarkdownDocument document, UiMarkdownStyle style, float width, Func<string, Image> resolve)
    {
        if (style.Font == null) return;
        float y = 0, widest = 0;
        foreach (var paragraph in document.Paragraphs)
        {
            if (y > 0) y += Math.Max(2, style.Font.GetHeight() * 0.35f);
            float top = y;
            float indent = Math.Min(width * 0.65f, (paragraph.Indent + paragraph.Quotes) * style.Font.GetHeight());
            float padding = paragraph.Code ? 4 : 0;
            float left = indent + padding;
            float available = Math.Max(1, width - left - padding);
            if (paragraph.HeadingId != null) Headings[paragraph.HeadingId] = y;
            if (paragraph.Table is { } table)
            {
                AddTable(table, style, indent, Math.Max(0, width - indent), ref y, resolve);
                widest = width;
            }
            else if (paragraph.Rule)
            {
                Decorations.Add(new(new(indent, y + 3, Math.Max(0, width - indent), 1), false));
                y += 7;
                widest = width;
            }
            else
            {
                y += padding;
                if (paragraph.Marker != null)
                {
                    float markerWidth = style.Font.StringWidth(paragraph.Marker);
                    left = Math.Max(left, markerWidth + 3);
                    available = Math.Max(1, width - left - padding);
                    Runs.Add(new(paragraph.Marker, style.Font, 1, Face.Normal, -1, null,
                        new(left - markerWidth - 3, y, markerWidth, style.Font.GetHeight()), paragraph.Start, paragraph.Marker.Length));
                }
                float lineWidth = AddParagraph(paragraph, style, left, available, ref y, resolve);
                widest = Math.Max(widest, left + lineWidth + padding);
                y += padding;
                if (paragraph.Code) Decorations.Add(new(new(indent, top, Math.Max(0, width - indent), y - top), true));
            }
            if (paragraph.Quotes > 0)
                Decorations.Add(new(new(Math.Max(0, indent - 7), top, 2, y - top), false));
        }
        Size = new(Math.Min(width, widest), y);
    }

    private void AddTable(PipeTable table, UiMarkdownStyle style, float left, float width, ref float y, Func<string, Image> resolve)
    {
        int cols = Math.Max(table.Alignments.Length, table.Rows.Count == 0 ? 0 : table.Rows.Max(row => row.Length));
        if (cols == 0 || width <= 0) return;
        float cell = width / cols;
        float inset = Math.Min(4, cell / 4);
        float top = y;
        foreach (var row in table.Rows)
        {
            Decorations.Add(new(new(left, y, width, 1), false));
            float bottom = y + style.Font.GetHeight() + 2 * inset;
            for (int c = 0; c < row.Length; c++)
            {
                int firstRun = Runs.Count;
                float cellY = y + inset;
                AddParagraph(row[c], style, left + cell * c + inset, Math.Max(1, cell - 2 * inset), ref cellY, resolve,
                    c < table.Alignments.Length ? table.Alignments[c] : null);
                var clip = new UiRect(left + c * cell, y, cell, cellY - y + inset);
                for (int j = firstRun; j < Runs.Count; j++) Runs[j] = Runs[j] with { CellClip = clip };
                bottom = Math.Max(bottom, cellY + inset);
            }
            y = bottom;
        }
        Decorations.Add(new(new(left, y, width, 1), false));
        for (int c = 0; c <= cols; c++)
            Decorations.Add(new(new(left + Math.Min(Math.Max(0, width - 1), c * cell), top, Math.Min(1, width), y - top + 1), false));
        y++;
    }

    private float AddParagraph(Paragraph p, UiMarkdownStyle style, float left, float width, ref float y, Func<string, Image> resolve, TableColumnAlign? align = null)
    {
        var text = new StringBuilder();
        var glyphs = new List<Glyph>();
        var formats = new Format[p.Spans.Count];
        for (int s = 0; s < p.Spans.Count; s++)
        {
            var span = p.Spans[s];
            var font = style.SelectFont(span.Face, p.Heading);
            float scale = p.Heading > 0 && font is TrueTypeFont && style.HeadingFont == null ? 1 + (7 - p.Heading) * 0.12f : 1;
            var image = span.ImageSource != null ? resolve(span.ImageSource) : null;
            if (image is { Width: > 0, Height: > 0 })
            {
                float w = Math.Min(image.Width, width);
                formats[s] = new(font, 1, image, image.Height * (w / image.Width), text.Length);
                glyphs.Add(new(text.Length, text.Length + 1, s, w));
                text.Append('\uFFFC');
                continue;
            }
            formats[s] = new(font, scale, null, 0, text.Length);
            int offset = text.Length;
            var value = Normalize(span.Text, p.Code);
            text.Append(value);
            var elements = StringInfo.GetTextElementEnumerator(value);
            Rune? previous = null;
            while (elements.MoveNext())
            {
                var element = elements.GetTextElement();
                Rune rune = Font.DecodeRune(element, out int length);
                float advance = length == element.Length ? font.RuneAdvance(rune, previous) : font.StringWidth(element);
                int start = offset + elements.ElementIndex;
                glyphs.Add(new(start, start + element.Length, s, element == "\n" ? 0 : scale * advance));
                previous = element == "\n" ? null : rune;
            }
        }
        string content = text.ToString();
        float widest = 0;
        int pos = 0;
        do
        {
            int start = pos, lastBreak = -1;
            float used = 0;
            while (pos < glyphs.Count && content[glyphs[pos].Start] != '\n')
            {
                var glyph = glyphs[pos];
                if (pos > start && TextLineBreaker.CanBreakBefore(content, glyphs[pos - 1].Start, glyph.Start)) lastBreak = pos;
                if (pos > start && used + glyph.Advance > width)
                {
                    if (lastBreak > start) pos = lastBreak;
                    break;
                }
                used += glyph.Advance;
                pos++;
            }
            int end = pos;
            if (!p.Code)
                while (end > start && TextLineBreaker.IsBreakableSpace(content, glyphs[end - 1].Start)) end--;
            float ascent = style.Font.GetAscent(), descent = style.Font.GetHeight() - ascent;
            for (int i = start; i < end; i++)
            {
                var f = formats[glyphs[i].Span];
                ascent = Math.Max(ascent, f.Image != null ? f.ImageHeight : f.Font.GetAscent() * f.Scale);
                descent = Math.Max(descent, (f.Font.GetHeight() - f.Font.GetAscent()) * f.Scale);
            }
            int lineStart = Runs.Count;
            float x = left;
            for (int i = start; i < end;)
            {
                var first = glyphs[i];
                var span = p.Spans[first.Span];
                var f = formats[first.Span];
                int next = i + 1;
                while (next < end && glyphs[next].Span == first.Span) next++;
                string value = content[first.Start..glyphs[next - 1].End];
                float w = f.Image != null ? first.Advance : f.Font.StringWidth(value) * f.Scale;
                float h = f.Image != null ? f.ImageHeight : f.Font.GetHeight() * f.Scale;
                float baseline = f.Image != null ? h : f.Font.GetAscent() * f.Scale;
                Runs.Add(new(value, f.Font, f.Scale, span.Face | (p.Heading > 0 ? Face.Strong : 0), span.Link, f.Image,
                    new(x, y + ascent - baseline, w, h), span.Start + first.Start - f.TextOffset, f.Image == null ? value.Length : Normalize(span.Text, p.Code).Length));
                x += w;
                i = next;
            }
            float room = Math.Max(0, width - (x - left));
            float shift = align switch { TableColumnAlign.Center => room / 2, TableColumnAlign.Right => room, _ => 0 };
            if (shift > 0)
                for (int n = lineStart; n < Runs.Count; n++)
                {
                    var run = Runs[n];
                    Runs[n] = run with { Bounds = run.Bounds with { X = run.Bounds.X + shift } };
                }
            widest = Math.Max(widest, x - left);
            y += Math.Max(1, ascent + descent);
            if (!p.Code)
                while (pos < glyphs.Count && content[glyphs[pos].Start] != '\n' && TextLineBreaker.IsBreakableSpace(content, glyphs[pos].Start)) pos++;
            if (pos < glyphs.Count && content[glyphs[pos].Start] == '\n')
            {
                pos++;
                if (pos == glyphs.Count) y += style.Font.GetHeight();
            }
        } while (pos < glyphs.Count);
        return widest;
    }
}
