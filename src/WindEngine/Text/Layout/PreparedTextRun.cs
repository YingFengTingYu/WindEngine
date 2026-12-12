using WindEngine.Text.HitTesting;
using WindEngine.Fonts;

namespace WindEngine.Text.Layout;

// A visual run in local coordinates. Tabs use the pen position of their containing line.
internal class PreparedTextRun(Font font, string text, bool? rightToLeft, float width, TextHitMap hitMap, Font snapshot = null)
{
    internal Font Font { get; } = font;
    internal string Text { get; } = text;
    internal bool? RightToLeft { get; } = rightToLeft;
    internal float Width { get; } = width;
    internal TextHitMap HitMap { get; } = hitMap;
    internal virtual int PaintLayerCount => 1;

    internal Font Snapshot { get; } = snapshot;
    internal TextLayout Block { get; init; }
}

// Used by single-line widgets whose content is measured, painted and queried on different frames.
internal sealed class TextRunCache
{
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
                run = new(font, text, null, layout.Width, map) { Block = layout };
            }
            revision = font.MetricsVersion;
        }
        return run;
    }
}
