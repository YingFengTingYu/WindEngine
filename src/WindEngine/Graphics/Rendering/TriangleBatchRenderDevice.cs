namespace WindEngine;

// Shape and sprite geometry shared by hosts which submit GPU triangle batches.
internal abstract class TriangleBatchRenderDevice : RenderDevice
{
    protected const int Replace = -1;
    public override void ClearRect(Rect rect) => Solid(rect, Color.Transparent, Replace);
    public override void FillRect(Rect rect, Color color, int mode) => Solid(rect, color, mode);
    private void Solid(Rect rect, Color color, int mode)
    {
        if (rect.Width <= 0 || rect.Height <= 0) return;
        FillQuad(rect.X, rect.Y, rect.X + rect.Width, rect.Y + rect.Height, color, mode);
    }
    protected void FillQuad(float x0, float y0, float x1, float y1, Color color, int mode)
    {
        Span<TriVertex> quad = stackalloc TriVertex[4] { new(x0, y0), new(x1, y0), new(x0, y1), new(x1, y1) };
        SubmitTexturedQuad(null, quad, color, mode, 0, 0, true);
    }
    public override void DrawRect(Rect r, Color c, int mode)
    {
        Solid(new Rect(r.X, r.Y, r.Width + 1, 1), c, mode);
        Solid(new Rect(r.X, r.Y + r.Height, r.Width + 1, 1), c, mode);
        Solid(new Rect(r.X, r.Y + 1, 1, r.Height - 1), c, mode);
        Solid(new Rect(r.X + r.Width, r.Y + 1, 1, r.Height - 1), c, mode);
    }
    public override void DrawLine(double x0, double y0, double x1, double y1, Color color, int mode, bool antiAlias)
    {
        float dx = (float)(x1 - x0), dy = (float)(y1 - y0), length = MathF.Sqrt(dx * dx + dy * dy);
        if (length == 0) { FillQuad((float)x0, (float)y0, (float)x0 + 1, (float)y0 + 1, color, mode); return; }
        float nx = -dy / (2 * length), ny = dx / (2 * length);
        Span<TriVertex> quad = stackalloc TriVertex[4] {
            new((float)x0+nx,(float)y0+ny), new((float)x1+nx,(float)y1+ny),
            new((float)x0-nx,(float)y0-ny), new((float)x1-nx,(float)y1-ny) };
        SubmitTexturedQuad(null, quad, color, mode, 0, 0, true);
    }
    public override void FillScanLines(ReadOnlySpan<ImageSpan> spans, int count, Color color, int mode)
    {
        foreach (var s in spans[..Math.Min(count, spans.Length)]) Solid(new Rect(s.X, s.Y, s.Width, 1), color, mode);
    }
    public override void FillScanLinesWithCoverage(ReadOnlySpan<ImageSpan> spans, int count, Color color, int mode,
        ReadOnlySpan<byte> coverage, int x, int y, int width, int height)
    {
        foreach (var s in spans[..Math.Min(count, spans.Length)])
        {
            if (s.Y < y || s.Y >= y + height) continue;
            for (int p = Math.Max(s.X, x); p < Math.Min(s.X + s.Width, x + width); p++)
            {
                var c = color;
                c.Alpha = c.Alpha * coverage[(s.Y - y) * width + p - x] / 255;
                Solid(new Rect(p, s.Y, 1, 1), c, mode);
            }
        }
    }
    public override void Blt(Image image, int x, int y, Rect src, Color color, int mode) => Blit(image, x, y, src, color, mode, false);
    public override void BltMirror(Image image, int x, int y, Rect src, Color color, int mode) => Blit(image, x, y, src, color, mode, true);
    private void Blit(Image image, int x, int y, Rect src, Color color, int mode, bool mirror)
    {
        var dest = new FRect(x, y, src.Width, src.Height);
        BltStretched(image, dest, src, dest, color, mode, false, mirror);
    }
}
