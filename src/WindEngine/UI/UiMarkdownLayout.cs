using Markdig.Extensions.Tables;
using System.Text;
using static WindEngine.UI.UiMarkdownDocument;

namespace WindEngine.UI;

internal sealed class UiMarkdownLayout
{
    internal sealed record Run(string Text, Font Font, float Scale, Face Face, int Link, Image Image, UiRect Bounds, int Start, int Length)
    {
        internal string ShapedText => Prepared?.Text;
        internal float ShapedOffset { get; init; }
        internal bool ClipLeft { get; init; }
        internal bool ClipRight { get; init; }
        internal PreparedTextRun Prepared { get; init; }
        internal TextHitMap ShapedMap { get; init; }
        internal TextHitMap HitMap => ShapedMap ?? Prepared?.HitMap ?? TextHitMap.Simple(null, Text);
        internal bool? RightToLeft { get; init; }
        internal bool ParagraphRightToLeft { get; init; }
        internal int FirstOnLine { get; init; } = -1;
        internal int LastOnLine { get; init; } = -1;
        internal UiRect? CellClip { get; init; }
        internal UiRect VisibleBounds => CellClip is { } cell ? Bounds with
        {
            Width = Math.Max(0, Math.Min(Bounds.Right, cell.Right) - Bounds.Left)
        } : Bounds;
    }
    internal readonly record struct Decoration(UiRect Bounds, bool Background);
    private readonly record struct Glyph(int Start, int End, int Span);
    private readonly record struct Format(Font Font, float Scale, Image Image, float ImageHeight, int TextOffset);

    internal readonly List<Run> Runs = [];
    internal readonly List<Decoration> Decorations = [];
    internal readonly Dictionary<string, float> Headings = new(StringComparer.Ordinal);
    internal UiSize Size { get; private set; }
    private readonly DictionaryLineBreaks dictionaryBreaks;

    internal UiMarkdownLayout(UiMarkdownDocument document, UiMarkdownStyle style, float width, Func<string, Image> resolve,
        DictionaryLineBreaks dictionaryBreaks = null)
    {
        if (style.Font == null) return;
        this.dictionaryBreaks = style.Font.DictionaryBreaks ?? dictionaryBreaks;
        float y = 0, widest = 0;
        foreach (var paragraph in document.Paragraphs)
        {
            if (y > 0) y += Math.Max(2, style.Font.LayoutHeight * 0.35f);
            float top = y;
            float indent = Math.Min(width * 0.65f, (paragraph.Indent + paragraph.Quotes) * style.Font.LayoutHeight);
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
                    var marker = style.Font.PrepareRun(paragraph.Marker, null, 0);
                    float markerWidth = marker.Width;
                    left = Math.Max(left, markerWidth + 3);
                    available = Math.Max(1, width - left - padding);
                    Runs.Add(new(paragraph.Marker, style.Font, 1, Face.Normal, -1, null,
                        new(left - markerWidth - 3, y, markerWidth, style.Font.LayoutHeight), paragraph.Start, paragraph.Marker.Length) { Prepared = marker });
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
            float bottom = y + style.Font.LayoutHeight + 2 * inset;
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
                glyphs.Add(new(text.Length, text.Length + 1, s));
                text.Append('\uFFFC');
                continue;
            }
            formats[s] = new(font, scale, null, 0, text.Length);
            int offset = text.Length;
            var value = Normalize(span.Text);
            text.Append(value);
            foreach (var element in UnicodeBreaks.Elements(value))
            {
                int start = offset + element.Start;
                glyphs.Add(new(start, start + element.Length, s));
            }
        }
        string content = text.ToString();
        float widest = 0;
        var bidi = new BidiText(content);
        var spans = glyphs.ToDictionary(g => g.Start, g => g.Span);
        var edges = formats.Where((f, i) => i > 0 && (f.Image != null || formats[i - 1].Image != null
            || f.Font is not TrueTypeFont || f.Font != formats[i - 1].Font || f.Scale != formats[i - 1].Scale))
            .Select(f => f.TextOffset).ToArray();
        float Measure(int from, int to, int hyphenAt)
        {
            float advance = 0;
            Font previous = null;
            foreach (var run in bidi.Line(from, to, edges, hyphenAt))
            {
                var f = formats[spans[run.Start]];
                if (previous != null && f.Font == previous) advance += f.Font.RunSpacing * f.Scale;
                advance += f.Image == null ? f.Font.MeasureVisualRun(TextLineBreaker.DisplaySlice(content, run.Start, run.End, hyphenAt), run.RightToLeft, advance / f.Scale) * f.Scale : Math.Min(f.Image.Width, width);
                previous = f.Image == null ? f.Font : null;
            }
            return advance;
        }

        int pos = 0;
        foreach (var line in TextLineBreaker.Lines(content, width, Measure, dictionaryBreaks, preserveSpaces: p.Code))
        {
            while (pos < glyphs.Count && glyphs[pos].Start < line.Start) pos++;
            int start = pos;
            while (pos < glyphs.Count && glyphs[pos].Start < line.End) pos++;
            int end = pos;
            float ascent = style.Font.LayoutAscent, descent = style.Font.LayoutHeight - ascent;
            for (int i = start; i < end; i++)
            {
                var f = formats[glyphs[i].Span];
                ascent = Math.Max(ascent, f.Image != null ? f.ImageHeight : f.Font.LayoutAscent * f.Scale);
                descent = Math.Max(descent, (f.Font.LayoutHeight - f.Font.LayoutAscent) * f.Scale);
            }
            int lineStart = Runs.Count;
            float x = left;
            foreach (var run in bidi.Line(line.Start, line.End, edges, line.HyphenAt))
            {
                int index = spans[run.Start];
                var f = formats[index];
                string value = TextLineBreaker.DisplaySlice(content, run.Start, run.End, line.HyphenAt);
                if (Runs.Count > lineStart && Runs[^1].Image == null && Runs[^1].Font == f.Font) x += f.Font.RunSpacing * f.Scale;
                var prepared = f.Image == null ? f.Font.PrepareRun(value, run.RightToLeft, (x - left) / f.Scale) : null;
                float w = prepared != null ? prepared.Width * f.Scale : Math.Min(f.Image.Width, width);
                float h = f.Image != null ? f.ImageHeight : f.Font.LayoutHeight * f.Scale;
                float baseline = f.Image != null ? h : f.Font.LayoutAscent * f.Scale;
                var parts = new List<(int Start, int Span)> { (run.Start, index) };
                foreach (int local in UnicodeBreaks.Starts(value))
                {
                    int at = run.Start + local;
                    if (spans[at] != parts[^1].Span) parts.Add((at, spans[at]));
                }
                var map = parts.Count > 1 ? prepared?.HitMap : null;
                for (int visual = 0; visual < parts.Count; visual++)
                {
                    int i = run.RightToLeft == true ? parts.Count - visual - 1 : visual;
                    var (at, styleIndex) = parts[i];
                    int stop = i + 1 < parts.Count ? parts[i + 1].Start : run.End;
                    int from = at - run.Start, to = stop - run.Start;
                    var span = p.Spans[styleIndex];
                    float partLeft = 0, partWidth = w;
                    TextHitMap partMap = null;
                    if (map != null)
                    {
                        float l = map.CaretX(from), r = map.CaretX(to);
                        float min = Math.Min(l, r);
                        partLeft = min * f.Scale;
                        partWidth = Math.Abs(r - l) * f.Scale;
                        partMap = new(map.Cells.Where(c => c.Start >= from && c.End <= to).Select(c =>
                            c with { Start = c.Start - from, End = c.End - from, Left = c.Left - min, Right = c.Right - min }));
                    }
                    Runs.Add(new(value[from..to], f.Font, f.Scale, span.Face | (p.Heading > 0 ? Face.Strong : 0), span.Link, f.Image,
                        new(x + partLeft, y + ascent - baseline, partWidth, h), span.Start + at - formats[styleIndex].TextOffset,
                        f.Image == null ? stop - at : Normalize(span.Text).Length)
                    {
                        RightToLeft = run.RightToLeft, Prepared = prepared, ShapedOffset = partLeft, ShapedMap = partMap,
                        ClipLeft = visual > 0, ClipRight = visual + 1 < parts.Count
                    });
                }
                x += w;
            }
            float room = Math.Max(0, width - (x - left));
            float shift = align switch { TableColumnAlign.Center => room / 2, TableColumnAlign.Right => room, _ => 0 };
            for (int n = lineStart; n < Runs.Count; n++)
            {
                var run = Runs[n];
                Runs[n] = run with { Bounds = run.Bounds with { X = run.Bounds.X + shift }, FirstOnLine = lineStart,
                    LastOnLine = Runs.Count - 1, ParagraphRightToLeft = bidi.IsRightToLeft(line.Start) };
            }
            widest = Math.Max(widest, x - left);
            y += Math.Max(1, ascent + descent);
        }
        return widest;
    }
}
