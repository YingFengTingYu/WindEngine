using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Geometry;
using WindEngine.Graphics.Imaging;

namespace WindEngine.Graphics.Rendering
{
    // Use the ordinary blit, quad and rectangle clipping paths. Only the final triangles are
    // intercepted, before a backend can rewrite atlas UVs or apply its global transform.
    internal sealed class MaskRenderDevice(RenderDevice owner, DrawingState state) : TriangleBatchRenderDevice
    {
        internal override RenderDevice SampleOwner => owner;
        public override void Clear(Color color) => throw new NotSupportedException();

        protected override void SubmitTriangles(Image texture, Span<TriangleVertices> vertices, int numTriangles,
            Color color, int drawMode, float tx, float ty, bool blend)
        {
            Span<TriangleVertices> buffer = stackalloc TriangleVertices[64];
            MaskBatch batch = new(owner, texture, color, drawMode, blend, buffer);
            Span<TriVertex> triangle = stackalloc TriVertex[3];
            uint fallback = color.ToInt();
            for (int i = 0; i < numTriangles; i++)
            {
                for (int j = 0; j < 3; j++)
                {
                    TriVertex v = vertices[i][j];
                    v.X += tx;
                    v.Y += ty;
                    if (v.Color == 0) v.Color = fallback == 0 ? 1 : fallback;
                    triangle[j] = v;
                }
                batch.Submit(triangle, state.Mask, 255);
            }
            batch.Flush();
        }

        private ref struct MaskBatch(RenderDevice device, Image texture, Color tint, int mode, bool blend,
            Span<TriangleVertices> buffer)
        {
            private readonly Span<TriangleVertices> output = buffer;
            private int count;

            internal void Flush()
            {
                if (count == 0) return;
                device.SubmitBatch(texture, output[..count], tint, mode, blend);
                count = 0;
            }

            internal void Submit(scoped Span<TriVertex> polygon, MaskLayer? layer, int alpha)
            {
                if (layer == null)
                {
                    for (int i = 1; i + 1 < polygon.Length; i++)
                    {
                        if (count == output.Length) Flush();
                        output[count][0] = Tint(polygon[0], alpha);
                        output[count][1] = Tint(polygon[i], alpha);
                        output[count][2] = Tint(polygon[i + 1], alpha);
                        count++;
                    }
                    return;
                }

                if (layer.ScaleX == 0 || layer.ScaleY == 0) return;
                float x0 = polygon[0].X, x1 = x0, y0 = polygon[0].Y, y1 = y0;
                foreach (TriVertex v in polygon)
                {
                    x0 = Math.Min(x0, v.X);
                    x1 = Math.Max(x1, v.X);
                    y0 = Math.Min(y0, v.Y);
                    y1 = Math.Max(y1, v.Y);
                }
                if (!(x0 < x1 && y0 < y1)) return;
                Mask mask = layer.Shape;
                if (mask.Pixels is { } pixels)
                {
                    Raster(polygon, layer, pixels, x0, y0, x1, y1, alpha);
                    return;
                }
                int first = mask.FirstBand((y0 - layer.Y) / layer.ScaleY);
                for (int i = first; i < mask.Bands.Length; i++)
                {
                    MaskBand b = mask.Bands[i];
                    float top = layer.Y + b.Top * layer.ScaleY;
                    if (top >= y1) break;
                    float bottom = layer.Y + b.Bottom * layer.ScaleY;
                    if (top >= bottom || bottom <= y0) continue;
                    float left = layer.X + b.Left * layer.ScaleX, endLeft = layer.X + b.EndLeft * layer.ScaleX;
                    float right = layer.X + b.Right * layer.ScaleX, endRight = layer.X + b.EndRight * layer.ScaleX;
                    if (Math.Max(right, endRight) <= x0 || Math.Min(left, endLeft) >= x1) continue;
                    Clip(polygon, layer.Parent, new(top, bottom, left, right, endLeft, endRight), alpha);
                }
            }

            private static TriVertex Tint(TriVertex v, int alpha)
            {
                if (alpha == 255) return v;
                uint a = ((v.Color >> 24) * (uint)alpha + 127) / 255;
                v.Color = (v.Color & 0xffffff) | (a << 24);
                if (v.Color == 0) v.Color = 1;
                return v;
            }

            // Scan only covered texels and coalesce horizontal runs. The four exterior boxes
            // of an inverted bitmap do not overlap one another or the texel grid.
            private void Raster(scoped Span<TriVertex> polygon, MaskLayer layer, Mask.Bitmap pixels,
                float x0, float y0, float x1, float y1, int alpha)
            {
                FRect r = pixels.Bounds;
                double x = layer.X + r.X * layer.ScaleX, y = layer.Y + r.Y * layer.ScaleY;
                double w = r.Width * layer.ScaleX / pixels.Width, h = r.Height * layer.ScaleY / pixels.Height;
                float right = (float)(x + w * pixels.Width), bottom = (float)(y + h * pixels.Height);
                bool inverse = layer.Shape.Inverse;
                if (inverse)
                {
                    if (y0 < y) Clip(polygon, layer.Parent, MaskBand.Box(x0, y0, x1, (float)y), alpha);
                    if (y1 > bottom) Clip(polygon, layer.Parent, MaskBand.Box(x0, bottom, x1, y1), alpha);
                    if (x0 < x) Clip(polygon, layer.Parent, MaskBand.Box(x0, (float)y, (float)x, bottom), alpha);
                    if (x1 > right) Clip(polygon, layer.Parent, MaskBand.Box(right, (float)y, x1, bottom), alpha);
                }
                int left = (int)Math.Clamp(Math.Floor((x0 - x) / w), 0, pixels.Width);
                int end = (int)Math.Clamp(Math.Ceiling((x1 - x) / w), 0, pixels.Width);
                int row = (int)Math.Clamp(Math.Floor((y0 - y) / h), 0, pixels.Height);
                int last = (int)Math.Clamp(Math.Ceiling((y1 - y) / h), 0, pixels.Height);
                for (; row < last; row = pixels.NextRow[row])
                {
                    int offset = row * pixels.Width;
                    int column = left;
                    while (column < end)
                    {
                        int start = column;
                        byte value = pixels.Alpha[offset + column++];
                        while (column < end && pixels.Alpha[offset + column] == value) column++;
                        int opacity = (alpha * (inverse ? 255 - value : value) + 127) / 255;
                        if (opacity == 0) continue;
                        Clip(polygon, layer.Parent, MaskBand.Box((float)(x + start * w), (float)(y + row * h),
                            (float)(x + column * w), (float)(y + pixels.NextRow[row] * h)), opacity);
                    }
                }
            }

            // A convex polygon gains at most one vertex per clipping plane. Keep it convex
            // through the entire mask stack and triangulate once at the final submission.
            private void Clip(scoped Span<TriVertex> polygon, MaskLayer? parent, MaskBand band, int alpha)
            {
                Span<TriVertex> a = stackalloc TriVertex[polygon.Length + 4];
                Span<TriVertex> b = stackalloc TriVertex[polygon.Length + 4];
                int n = Cut(polygon, a, band, 0);
                if (n < 3) return;
                n = Cut(a[..n], b, band, 1);
                if (n < 3) return;
                n = Cut(b[..n], a, band, 2);
                if (n < 3) return;
                n = Cut(a[..n], b, band, 3);
                if (n >= 3) Submit(b[..n], parent, alpha);
            }

            private static double Distance(TriVertex v, MaskBand band, int edge) => edge switch
            {
                0 => (double)v.Y - band.Top,
                1 => (double)band.Bottom - v.Y,
                2 => v.X - band.X(v.Y, false),
                _ => band.X(v.Y, true) - v.X
            };

            private static int Cut(Span<TriVertex> input, Span<TriVertex> result, MaskBand band, int edge)
            {
                int n = 0;
                TriVertex prev = input[^1];
                double before = Distance(prev, band, edge);
                foreach (TriVertex v in input)
                {
                    double d = Distance(v, band, edge);
                    if ((d > 0 && before < 0) || (d < 0 && before > 0))
                    {
                        TriVertex hit = GeometryClipper.Interpolate(prev, v, before / (before - d));
                        if (edge < 2) hit.Y = edge == 0 ? band.Top : band.Bottom;
                        else hit.X = (float)band.X(hit.Y, edge == 3);
                        result[n++] = hit;
                    }
                    if (d >= 0) result[n++] = v;
                    prev = v;
                    before = d;
                }
                return n;
            }
        }
    }
}
