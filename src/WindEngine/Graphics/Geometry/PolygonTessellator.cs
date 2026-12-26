using System.Buffers;

namespace WindEngine.Graphics.Geometry;

internal static class PolygonTessellator
{
    internal delegate void EmitTriangles<T>(T state, Span<TriangleVertices> triangles);

    private readonly record struct Edge(double X, double Slope)
    {
        public double At(double dy) => X + Slope * dy;
    }

    internal static void Tessellate<T>(ReadOnlySpan<Point> polygon, bool convex, T state,
        EmitTriangles<T> emit)
    {
        int count = polygon.Length;
        if (count < 3) return;
        if (convex)
        {
            Span<TriangleVertices> triangle = stackalloc TriangleVertices[1];
            for (int i = 1; i < count - 1; i++)
            {
                triangle[0][0] = new(BclCompat.ReadAt(polygon,0).X, BclCompat.ReadAt(polygon,0).Y);
                triangle[0][1] = new(BclCompat.ReadAt(polygon,i).X, BclCompat.ReadAt(polygon,i).Y);
                triangle[0][2] = new(BclCompat.ReadAt(polygon,i + 1).X, BclCompat.ReadAt(polygon,i + 1).Y);
                emit(state, triangle);
            }
            return;
        }

        TessellateBands(polygon, static p => new FPoint(p.X, p.Y), state, emit);
    }

    internal static void TessellateBands<TPoint, T>(ReadOnlySpan<TPoint> polygon, Func<TPoint, FPoint> project,
        T state, EmitTriangles<T> emit)
    {
        int count = polygon.Length;
        if (count < 3) return;
        Edge[] rented = count > 64 ? ArrayPool<Edge>.Shared.Rent(count) : null;
        try
        {
            Span<Edge> edges = rented == null ? stackalloc Edge[count] : rented.AsSpan(0, count);
            Sweep(polygon, project, edges, state, emit);
        }
        finally
        {
            if (rented != null) ArrayPool<Edge>.Shared.Return(rented);
        }
    }

    // Between consecutive vertices or intersections the edge order is fixed. Pair boundaries
    // by parity and split each trapezoid into two triangles, independent of framebuffer size.
    private static void Sweep<TPoint, T>(ReadOnlySpan<TPoint> points, Func<TPoint, FPoint> project, Span<Edge> edges, T state,
        EmitTriangles<T> emit)
    {
        double top = project(BclCompat.ReadAt(points,0)).Y;
        foreach (var p in BclCompat.ReadOnlyItems(points)) top = Math.Min(top, project(p).Y);
        Span<TriangleVertices> pair = stackalloc TriangleVertices[2];
        while (true)
        {
            double bottom = double.PositiveInfinity;
            int count = 0;
            FPoint previous = project(BclCompat.ReadAt(points,^1));
            foreach (TPoint input in BclCompat.ReadOnlyItems(points))
            {
                FPoint point = project(input);
                if (point.Y > top) bottom = Math.Min(bottom, point.Y);
                FPoint a = previous, b = point;
                previous = point;
                if (a.Y > b.Y) (a, b) = (b, a);
                if (top < a.Y || top >= b.Y) continue;
                double slope = ((double)b.X - a.X) / ((double)b.Y - a.Y);
                edges[count++] = new(a.X + (top - a.Y) * slope, slope);
            }
            if (double.IsInfinity(bottom)) return;
            // Split at crossings too, including bow-ties. Ignore numerical repeats of this event.
            for (int i = 1; i < count; i++)
            for (int j = 0; j < i; j++)
            {
                double delta = edges[i].Slope - edges[j].Slope;
                if (delta == 0) continue;
                double dy = (edges[j].X - edges[i].X) / delta;
                if (dy > 1e-8 && top + dy > top) bottom = Math.Min(bottom, top + dy);
            }
            double height = bottom - top;
            // A midpoint disambiguates coincident endpoints without rounding to pixel centers.
            for (int i = 1; i < count; i++)
            {
                var e = edges[i];
                int j = i;
                while (j > 0 && edges[j - 1].At(height * .5) > e.At(height * .5))
                {
                    edges[j] = edges[j - 1];
                    j--;
                }
                edges[j] = e;
            }
            float y0 = (float)top, y1 = (float)bottom;
            for (int i = 0; i + 1 < count; i += 2)
            {
                var left = edges[i];
                var right = edges[i + 1];
                pair[0][0] = new((float)left.X, y0);
                pair[0][1] = pair[1][0] = new((float)right.X, y0);
                pair[0][2] = pair[1][2] = new((float)left.At(height), y1);
                pair[1][1] = new((float)right.At(height), y1);
                emit(state, pair);
            }
            top = bottom;
        }
    }
}
