using WindEngine.Graphics.Imaging;
using Markdig.Extensions.Tables;
using System.Text;
using WindEngine.Fonts;
using WindEngine.Text;
using WindEngine.Text.HitTesting;
using WindEngine.Text.Bidi;
using WindEngine.Text.Layout;
using WindEngine.Text.Unicode;
using WindEngine.UI.Geometry;
using WindEngine.UI.Styling;
using static WindEngine.UI.Controls.UiMarkdownDocument;

namespace WindEngine.UI.Controls;

internal sealed class UiMarkdownLayout
{
    internal sealed record Run(string Text, Font Font, float Scale, Face Face, int Link, Image Image, UiRect Bounds, int Start, int Length)
    {
        internal string ShapedText => Prepared?.Text;
        internal float ShapedOffset { get; init; }
        internal int? ShapedStart { get; init; }
        internal int TextStart => ShapedStart ?? Start;
        internal int TextEnd => TextStart + (Prepared?.Text.Length ?? Length);
        internal bool ClipLeft { get; init; }
        internal bool ClipRight { get; init; }
        internal PreparedTextRun Prepared { get; init; }
        internal TextHitMap ShapedMap { get; init; }
        internal TextHitMap HitMap => ShapedMap ?? Prepared?.HitMap ?? TextHitMap.Simple(null, Text);
        internal int FirstInShape { get; init; } = -1;
        internal bool? RightToLeft { get; init; }
        internal int FirstOnLine { get; init; } = -1;
        internal int LastOnLine { get; init; } = -1;
        internal UiRect? CellClip { get; init; }
        internal UiRect VisibleBounds => CellClip is { } cell ? Bounds with
        {
            Width = Math.Max(0, Math.Min(Bounds.Right, cell.Right) - Bounds.Left)
        } : Bounds;
    }
    internal readonly record struct Decoration(UiRect Bounds, bool Background);
    private readonly record struct Format(Font Font, float Scale, Image Image, float ImageHeight, int TextOffset);

    internal readonly List<Run> Runs = [];
    private readonly Dictionary<int, TextHitMap> lineHitMaps = [];
    internal readonly List<Decoration> Decorations = [];
    internal readonly Dictionary<string, float> Headings = new(StringComparer.Ordinal);
    internal UiSize Size { get; private set; }
    private bool? rowsRightToLeft;
    internal bool RowsRightToLeft => rowsRightToLeft == true;
    private readonly DictionaryLineBreaks dictionaryBreaks;

    internal TextHitMap GetLineHitMap(int index)
    {
        var run = Runs[index];
        int first = run.FirstOnLine < 0 ? index : run.FirstOnLine;
        if (lineHitMaps.TryGetValue(first, out var cached)) return cached;
        int last = run.LastOnLine < 0 ? index : run.LastOnLine;
        var cells = new List<TextCell>();
        List<TextCell> invisible = null;
        for (int i = first; i <= last; i++)
        {
            var part = Runs[i];
            if (part.Image != null)
            {
                cells.Add(new(part.Start, part.Start + part.Length, part.Bounds.Left, part.Bounds.Right, part.RightToLeft == true));
                continue;
            }
            // Style spans can draw clipped portions of the same shape. Its full cells belong to the line once.
            if (part.FirstInShape >= 0 && part.FirstInShape != i) continue;
            var map = part.Prepared?.HitMap ?? part.HitMap;
            float x = part.Bounds.X - part.ShapedOffset;
            TextCell Place(TextCell cell) => cell with
            {
                Start = part.TextStart + cell.Start, End = part.TextStart + cell.End,
                Left = x + cell.Left * part.Scale, Right = x + cell.Right * part.Scale
            };
            foreach (var cell in map.Cells) cells.Add(Place(cell));
            var hidden = map.InvisibleCells;
            if (hidden == null && part.Font is not TrueTypeFont)
                hidden = TextHitMap.FindInvisibleCells((part.ShapedText ?? part.Text).AsSpan(), map.Cells, part.RightToLeft == true);
            if (hidden != null)
                foreach (var cell in hidden) (invisible ??= []).Add(Place(cell));
        }
        return lineHitMaps[first] = new(cells, controls: invisible);
    }

    internal UiMarkdownLayout(UiMarkdownDocument document, UiMarkdownStyle style, float width, Func<string, Image> resolve,
        DictionaryLineBreaks dictionaryBreaks = null)
    {
        if (style.Font == null) return;
        this.dictionaryBreaks = dictionaryBreaks ?? DictionaryLineBreaks.Resolve(style.Font);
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
                text.Append('\uFFFC');
                continue;
            }
            formats[s] = new(font, scale, null, 0, text.Length);
            text.Append(Normalize(span.Text));
        }
        string content = text.ToString();
        float widest = 0;
        var bidi = new BidiText(content, paragraphDirection: style.Font.ParagraphDirection);
        var boundaries = new List<int>();
        var spans = new Dictionary<int, int>();
        var edges = new List<int>();
        int format = 0, previousFormat = -1, boundary = 0;
        // Only resolved images interrupt graphemes. Ordinary Markdown span edges may be inside them.
        foreach (var image in formats.Where(f => f.Image != null).Select(f => f.TextOffset).Append(content.Length))
        {
            while (boundary <= image && boundary < content.Length)
            {
                while (format + 1 < formats.Length && formats[format + 1].TextOffset <= boundary) format++;
                var current = formats[format];
                if (previousFormat >= 0 && previousFormat != format)
                {
                    var previous = formats[previousFormat];
                    if (current.Image != null || previous.Image != null || current.Font is not TrueTypeFont ||
                        current.Font != previous.Font || current.Scale != previous.Scale) edges.Add(boundary);
                }
                previousFormat = format;
                boundaries.Add(boundary);
                spans.Add(boundary, format);
                boundary += boundary == image ? 1 : UnicodeBreaks.GraphemeLength(content.AsSpan(boundary, image - boundary));
            }
        }
        boundaries.Add(content.Length);
        int[] graphemes = boundaries.ToArray();
        BidiText.Run[] Line(int start, int end, int hyphenAt) => bidi.Line(start, end, edges, hyphenAt, graphemes);
        float Measure(int from, int to, int hyphenAt)
        {
            float advance = 0;
            Font previous = null;
            foreach (var run in Line(from, to, hyphenAt))
            {
                var f = formats[spans[run.Start]];
                if (previous != null && f.Font == previous) advance += f.Font.RunSpacing * f.Scale;
                advance += f.Image == null ? f.Font.MeasureVisualRun(TextLineBreaker.DisplaySlice(content, run.Start, run.End, hyphenAt), run.RightToLeft, advance / f.Scale) * f.Scale : Math.Min(f.Image.Width, width);
                previous = f.Image == null ? f.Font : null;
            }
            return advance;
        }

        int PendingContextStart(int from, int to)
        {
            foreach (var run in Line(from, to, -1))
                if (run.End == to)
                {
                    var f = formats[spans[run.Start]];
                    if (f.Image == null && f.Font is TrueTypeFont font)
                        return font.PendingContextStart(content, run.Start, to, run.RightToLeft);
                    break;
                }
            return int.MaxValue;
        }

        foreach (var line in TextLineBreaker.Lines(content, width, Measure, dictionaryBreaks, preserveSpaces: p.Code, graphemeBoundaries: graphemes,
            pendingContextStart: PendingContextStart))
        {
            var visualRuns = Line(line.Start, line.End, line.HyphenAt);
            float ascent = style.Font.LayoutAscent, descent = style.Font.LayoutHeight - ascent;
            foreach (var run in visualRuns)
            {
                var f = formats[spans[run.Start]];
                ascent = Math.Max(ascent, f.Image != null ? f.ImageHeight : f.Font.LayoutAscent * f.Scale);
                descent = Math.Max(descent, (f.Font.LayoutHeight - f.Font.LayoutAscent) * f.Scale);
            }
            int lineStart = Runs.Count;
            float x = left;
            foreach (var run in visualRuns)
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
                for (int s = index + 1; s < formats.Length && formats[s].TextOffset < run.End; s++)
                {
                    int at = formats[s].TextOffset;
                    if (at == parts[^1].Start) parts[^1] = (at, s);
                    else parts.Add((at, s));
                }
                var map = parts.Count > 1 ? prepared?.HitMap : null;
                int firstInShape = Runs.Count;
                int shapedStart = p.Spans[index].Start + run.Start - f.TextOffset;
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
                        float l = map.StyleEdgeX(from), r = map.StyleEdgeX(to);
                        float min = Math.Min(l, r);
                        float max = Math.Max(l, r);
                        partLeft = min * f.Scale;
                        partWidth = (max - min) * f.Scale;
                        partMap = new(map.Cells.Where(c => c.Start < to && c.End > from).Select(c =>
                            c with { Start = Math.Max(c.Start, from) - from, End = Math.Min(c.End, to) - from,
                                Left = Math.Clamp(c.Left, min, max) - min, Right = Math.Clamp(c.Right, min, max) - min }));
                    }
                    Runs.Add(new(value[from..to], f.Font, f.Scale, span.Face | (p.Heading > 0 ? Face.Strong : 0), span.Link, f.Image,
                        new(x + partLeft, y + ascent - baseline, partWidth, h), span.Start + at - formats[styleIndex].TextOffset,
                        f.Image == null ? stop - at : Normalize(span.Text).Length)
                    {
                        RightToLeft = run.RightToLeft, Prepared = prepared, ShapedStart = shapedStart, ShapedOffset = partLeft, ShapedMap = partMap,
                        FirstInShape = firstInShape,
                        ClipLeft = visual > 0, ClipRight = visual + 1 < parts.Count
                    });
                }
                x += w;
            }
            float room = Math.Max(0, width - (x - left));
            float shift = align switch { TableColumnAlign.Center => room / 2, TableColumnAlign.Right => room, _ => 0 };
            if (lineStart < Runs.Count) rowsRightToLeft ??= bidi.IsRightToLeft(line.Start);
            for (int n = lineStart; n < Runs.Count; n++)
            {
                var run = Runs[n];
                Runs[n] = run with { Bounds = run.Bounds with { X = run.Bounds.X + shift }, FirstOnLine = lineStart,
                    LastOnLine = Runs.Count - 1 };
            }
            widest = Math.Max(widest, x - left);
            y += Math.Max(1, ascent + descent);
        }
        return widest;
    }
}
