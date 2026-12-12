using WindEngine.Graphics.Drawing;
using WindEngine.Fonts;

namespace WindEngine.Text.Layout;

internal readonly record struct TextColorChange(int Start, Color Color)
{
    internal static int Find(ReadOnlySpan<TextColorChange> changes, int offset)
    {
        int lo = 0, hi = changes.Length;
        while (lo + 1 < hi)
        {
            int mid = lo + (hi - lo) / 2;
            if (changes[mid].Start <= offset) lo = mid;
            else hi = mid;
        }
        return lo;
    }

    internal static FRect Clip(FRect clip, float origin, float scale, bool rtl, TextHitMap map,
        int start, int end, int from, int to)
    {
        int left = rtl ? to : from, right = rtl ? from : to;
        double min = (rtl ? left < end : left > start) ? Math.Max(clip.X, origin + map.StyleEdgeX(left) * scale) : clip.X;
        double max = clip.X + clip.Width;
        if (rtl ? right > start : right < end) max = Math.Min(max, origin + map.StyleEdgeX(right) * scale);
        return new(min, clip.Y, Math.Max(0, max - min), clip.Height);
    }
}

// A visual run in local coordinates. Tabs use the pen position of their containing line.
internal class PreparedTextRun(Font font, string text, bool? rightToLeft, float width, TextHitMap hitMap, Font snapshot = null)
{
    internal Font Font { get; } = font;
    internal string Text { get; } = text;
    internal bool? RightToLeft { get; } = rightToLeft;
    internal float Width { get; } = width;
    internal TextHitMap HitMap { get; } = hitMap;
    internal virtual int PaintLayerCount => 1;

    internal virtual void Draw(DrawingContext g, float x, float baseline, Color color, float scaleX = 1, float scaleY = 1)
    {
        if (snapshot == null) return;
        Font previous = g.Font;
        g.SetFont(snapshot);
        try
        {
            if (scaleX == 1 && scaleY == 1)
                snapshot.DrawRun(g, x, baseline, Text, color, g.ClippingRectangle, RightToLeft);
            else
                snapshot.DrawRunMatrix(g,
                    new(scaleX, 0, x + g.TransX, 0, scaleY, baseline + g.TransY, 0, 0, 1), Text, color, RightToLeft);
        }
        finally
        {
            g.SetFont(previous);
        }
    }

    internal virtual void DrawLayer(DrawingContext g, float x, float baseline, Color color, int layer, float scaleX = 1, float scaleY = 1)
    {
        if (layer == 0) Draw(g, x, baseline, color, scaleX, scaleY);
    }

    internal virtual void DrawColored(DrawingContext g, float x, float baseline, ReadOnlySpan<TextColorChange> colors)
    {
        var clip = g.ClippingRectangle;
        bool rtl = HitMap.Cells.Count > 0 && HitMap.Cells[0].RightToLeft;
        try
        {
            for (int i = 0; i < colors.Length; i++)
            {
                int end = i + 1 < colors.Length ? colors[i + 1].Start : Text.Length;
                g.ClippingRectangle = TextColorChange.Clip(clip, x + g.TransX, 1, rtl,
                    HitMap, 0, Text.Length, colors[i].Start, end);
                if (!g.ClippingRectangle.IsEmpty()) Draw(g, x, baseline, colors[i].Color);
            }
        }
        finally { g.ClippingRectangle = clip; }
    }

    internal virtual void DrawColoredLayer(DrawingContext g, float x, float baseline, ReadOnlySpan<TextColorChange> colors, int layer)
    {
        if (layer == 0) DrawColored(g, x, baseline, colors);
    }
}

// Used by single-line widgets whose content is measured, painted and queried on different frames.
internal sealed class TextRunCache
{
    private sealed class BlockRun(Font font, string text, TextLayout layout, TextHitMap map)
        : PreparedTextRun(font, text, null, layout.Width, map)
    {
        internal override void Draw(DrawingContext g, float x, float baseline, Color color, float scaleX = 1, float scaleY = 1) =>
            g.DrawRetainedLayout(layout, x, baseline, color, baselineOrigin: true, scaleX, scaleY);
    }

    private PreparedTextRun run;
    private int revision;

    internal PreparedTextRun Get(Font font, string text)
    {
        if (run == null || run.Font != font || run.Text != text || revision != font.MetricsVersion)
        {
            var layout = font.LayoutText(text, wrap: false);
            var lines = layout.Lines;
            if (lines.Count == 1 && !lines[0].HitMap.HasControlStops && lines[0].Fragments.Count == 1 && lines[0].Fragments[0].Prepared is { } only)
                run = only;
            else
            {
                var map = lines.Count == 1 ? lines[0].HitMap : new TextHitMap(lines.SelectMany(line =>
                    line.HitMap.Cells.Select(cell => cell with { Start = line.Start + cell.Start, End = line.Start + cell.End })));
                run = new BlockRun(font, text, layout, map);
            }
            revision = font.MetricsVersion;
        }
        return run;
    }
}
