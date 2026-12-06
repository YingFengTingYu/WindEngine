namespace WindEngine;

// A visual run in local coordinates. Tabs use the pen position of their containing line.
internal class PreparedTextRun(Font font, string text, bool? rightToLeft, float width, TextHitMap hitMap)
{
    internal Font Font { get; } = font;
    internal string Text { get; } = text;
    internal bool? RightToLeft { get; } = rightToLeft;
    internal float Width { get; } = width;
    internal TextHitMap HitMap { get; } = hitMap;

    internal virtual void Draw(Graphics g, float x, float baseline, Color color, float scaleX = 1, float scaleY = 1)
    {
        if (Text != "\t") Font.DrawRun(g, x, baseline, Text, color, g.ClippingRectangle, RightToLeft);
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
