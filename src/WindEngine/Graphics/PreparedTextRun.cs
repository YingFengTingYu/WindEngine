namespace WindEngine;

// A visual run in local coordinates. Tabs use the pen position of their containing line.
internal class PreparedTextRun(Font font, string text, bool? rightToLeft, float width, TextHitMap hitMap, Font snapshot = null)
{
    internal Font Font { get; } = font;
    internal string Text { get; } = text;
    internal bool? RightToLeft { get; } = rightToLeft;
    internal float Width { get; } = width;
    internal TextHitMap HitMap { get; } = hitMap;

    internal virtual void Draw(Graphics g, float x, float baseline, Color color, float scaleX = 1, float scaleY = 1)
    {
        if (snapshot == null) return;
        Font previous = g.Font;
        g.SetFont(snapshot);
        try
        {
            if (scaleX == 1 && scaleY == 1)
                snapshot.DrawRun(g, x, baseline, Text, color, g.ClippingRectangle, RightToLeft);
            else
                snapshot.DrawStringMatrix(g,
                    new(scaleX, 0, x + g.TransX, 0, scaleY, baseline + g.TransY, 0, 0, 1), Text, color);
        }
        finally
        {
            g.SetFont(previous);
        }
    }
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
            run = font.PrepareRun(text, null, 0);
            revision = font.MetricsVersion;
        }
        return run;
    }
}
