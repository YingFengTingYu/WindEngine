using System.Buffers;

namespace WindEngine.Drawing
{
    internal static class PolygonRasterizer
    {
        private readonly record struct Vertex(int Index, int Y);

        private struct Edge
        {
            public double X, Step;
            public int Index;
        }

        public static void Fill(Graphics g, Point[] points, int count, bool convex)
        {
            if (g.ClippingRectangle.IsEmpty() || points == null) return;
            count = Math.Min(points.Length, count);
            if (count < 3) return;

            RenderDevice device = g.Target.Bind();
            Span<Point> polygon = points.AsSpan(0, count);
            if (convex && device.CanFillPoly() && device.FillPoly(polygon, count, g.ClippingRectangle,
                g.EffectiveColorMult, (int)g.DrawMode, g.TransX, g.TransY, true))
            {
                return;
            }

            const int stackLimit = 64;
            if (count <= stackLimit)
            {
                Rasterize(g, polygon, stackalloc Vertex[count], stackalloc Edge[count]);
                return;
            }

            Vertex[] sorted = ArrayPool<Vertex>.Shared.Rent(count);
            Edge[] edges = null;
            try
            {
                edges = ArrayPool<Edge>.Shared.Rent(count);
                Rasterize(g, polygon, sorted.AsSpan(0, count), edges.AsSpan(0, count));
            }
            finally
            {
                if (edges != null) ArrayPool<Edge>.Shared.Return(edges);
                ArrayPool<Vertex>.Shared.Return(sorted);
            }
        }

        private static void Rasterize(Graphics g, ReadOnlySpan<Point> points, Span<Vertex> sorted, Span<Edge> edges)
        {
            for (int i = 0; i < points.Length; i++) sorted[i] = new(i, points[i].Y);
            sorted.Sort(static (a, b) => a.Y.CompareTo(b.Y));

            FRect clip = g.ClippingRectangle;
            int left = (int)Math.Floor(clip.X);
            int right = (int)Math.Ceiling(clip.X + clip.Width) - 1;
            int top = Math.Max((int)Math.Floor(clip.Y), (int)Math.Ceiling(sorted[0].Y - 0.5 + g.TransY));
            int bottom = Math.Min((int)Math.Ceiling(clip.Y + clip.Height) - 1,
                (int)Math.Floor(sorted[^1].Y - 0.5 + g.TransY));

            ActiveEdges active = new(points, edges, g.TransX, g.TransY);
            int cursor = 0;
            for (int y = top; y <= bottom; y++)
            {
                while (cursor < sorted.Length && sorted[cursor].Y + g.TransY <= y + 0.5)
                {
                    int index = sorted[cursor++].Index;
                    int previous = index == 0 ? points.Length - 1 : index - 1;
                    int next = index + 1 == points.Length ? 0 : index + 1;
                    active.Update(previous, previous, y);
                    active.Update(index, next, y);
                }

                // Even-odd fill at pixel centers. Keep the fractional clip for the final device call.
                Span<Edge> row = edges[..active.Count];
                row.Sort(static (a, b) => a.X.CompareTo(b.X));
                for (int i = 0; i + 1 < row.Length; i += 2)
                {
                    int x1 = Math.Max(left, (int)Math.Ceiling(row[i].X - 0.5));
                    int x2 = Math.Min(right, (int)Math.Floor(row[i + 1].X - 0.5));
                    if (x1 <= x2)
                    {
                        FRect span = new FRect(x1, y, x2 - x1 + 1, 1).Intersection(clip);
                        g.RenderDevice.FillRect(span, g.EffectiveColorMult, (int)g.DrawMode);
                    }
                    row[i].X += row[i].Step;
                    row[i + 1].X += row[i + 1].Step;
                }
            }
        }

        private ref struct ActiveEdges(ReadOnlySpan<Point> vertices, Span<Edge> storage, float tx, float ty)
        {
            private readonly ReadOnlySpan<Point> points = vertices;
            private readonly Span<Edge> edges = storage;
            public int Count { get; private set; }

            public void Update(int edgeIndex, int neighbor, int y)
            {
                float otherY = points[neighbor].Y + ty;
                if (otherY <= y - 0.5)
                {
                    Remove(edgeIndex);
                    return;
                }
                if (otherY <= y + 0.5) return;

                Point low = points[edgeIndex];
                Point high = points[edgeIndex + 1 == points.Length ? 0 : edgeIndex + 1];
                if (low.Y > high.Y) (low, high) = (high, low);
                if (low.Y == high.Y) return;
                double step = (high.X - low.X) / (double)(high.Y - low.Y);
                edges[Count++] = new Edge
                {
                    Index = edgeIndex,
                    Step = step,
                    X = step * (y + 0.5 - low.Y - ty) + low.X + tx
                };
            }

            private void Remove(int index)
            {
                for (int i = 0; i < Count; i++)
                {
                    if (edges[i].Index != index) continue;
                    edges[(i + 1)..Count].CopyTo(edges[i..]);
                    Count--;
                    return;
                }
            }
        }
    }
}
