using System;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace WindEngine
{
    internal sealed partial class SoftwareImage
    {
        private FRect LogicalBounds => new(0, 0, this.Width, this.Height);

        public override void FillRect(Rect rect, Color color, int drawMode)
        {
            DrawLogicalRectangle(rect, color, drawMode, true);
        }

        public override void ClearRect(Rect rect)
        {
            DrawLogicalRectangle(rect, Color.Transparent, (int)DrawMode.Normal, false);
        }

        private void DrawLogicalRectangle(Rect rect, Color color, int drawMode, bool blend)
        {
            if (rect.IsEmpty())
            {
                return;
            }

            Span<TriVertex> quad = stackalloc TriVertex[4];
            quad[0] = new TriVertex(rect.X, rect.Y);
            quad[1] = new TriVertex(rect.X + rect.Width, rect.Y);
            quad[2] = new TriVertex(rect.X, rect.Y + rect.Height);
            quad[3] = new TriVertex(rect.X + rect.Width, rect.Y + rect.Height);
            DrawLogicalQuad(null, quad, LogicalBounds, color, drawMode, blend);
        }

        public override void DrawLine(double startX, double startY, double endX, double endY, Color color, int drawMode)
        {
            DrawMappedLine(ToPixelPoint((float)startX, (float)startY), ToPixelPoint((float)endX, (float)endY), color, drawMode, false);
        }

        public override void DrawLineAA(double startX, double startY, double endX, double endY, Color color, int drawMode)
        {
            DrawMappedLine(ToPixelPoint((float)startX, (float)startY), ToPixelPoint((float)endX, (float)endY), color, drawMode, true);
        }

        public override void FillScanLines(ReadOnlySpan<ImageSpan> spans, int count, Color color, int drawMode)
        {
            for (int i = 0; i < Math.Min(count, spans.Length); i++)
            {
                FillRect(new Rect(spans[i].X, spans[i].Y, spans[i].Width, 1), color, drawMode);
            }
        }

        public override void FillScanLinesWithCoverage(ReadOnlySpan<ImageSpan> spans, int count, Color color, int drawMode, ReadOnlySpan<byte> coverage, int coverX, int coverY, int coverWidth, int coverHeight)
        {
            for (int i = 0; i < Math.Min(count, spans.Length); i++)
            {
                ImageSpan span = spans[i];
                int y = span.Y - coverY;
                if (y < 0 || y >= coverHeight)
                {
                    continue;
                }

                for (int x = Math.Max(span.X, coverX); x < Math.Min(span.X + span.Width, coverX + coverWidth); x++)
                {
                    int index = y * coverWidth + x - coverX;
                    if ((uint)index >= (uint)coverage.Length)
                    {
                        continue;
                    }

                    Color covered = color;
                    covered.Alpha = (color.Alpha * coverage[index] + 127) / 255;
                    FillRect(new Rect(x, span.Y, 1, 1), covered, drawMode);
                }
            }
        }

        public override void Blt(Image image, int x, int y, Rect source, Color color, int drawMode)
        {
            BltF(image, x, y, source, new Rect(0, 0, this.Width, this.Height), color, drawMode);
        }

        public override void BltF(Image image, float x, float y, Rect source, Rect clip, Color color, int drawMode)
        {
            DrawImageRectangle(image, new FRect(x, y, source.Width, source.Height), source, clip, color, drawMode, false);
        }

        public override void BltMirror(Image image, int x, int y, Rect source, Color color, int drawMode)
        {
            DrawImageRectangle(image, new FRect(x, y, source.Width, source.Height), source, LogicalBounds, color, drawMode, true);
        }

        public override void StretchBlt(Image image, Rect destination, Rect source, Rect clip, Color color, int drawMode, bool fastStretch)
        {
            DrawImageRectangle(image, destination, source, clip, color, drawMode, false);
        }

        public override void StretchBltMirror(Image image, Rect destination, Rect source, Rect clip, Color color, int drawMode, bool fastStretch)
        {
            DrawImageRectangle(image, destination, source, clip, color, drawMode, true);
        }

        private void DrawImageRectangle(Image image, FRect destination, Rect source, FRect clip, Color color, int drawMode, bool mirror)
        {
            if (image == null || source.IsEmpty() || destination.Width == 0 || destination.Height == 0)
            {
                return;
            }

            Span<TriVertex> quad = stackalloc TriVertex[4];
            CreateQuad(image, destination, source, mirror, quad);
            DrawLogicalQuad(image, quad, clip.Intersection(LogicalBounds), color, drawMode, true);
        }

        public override void BltRotated(Image image, float x, float y, Rect source, Rect clip, Color color, int drawMode, double rotation, float centerX, float centerY)
        {
            Transform2D transform = Transform2D.Identity;
            transform.RotateRad((float)rotation);
            transform.Translate(x, y);
            DrawImageMatrix(image, ref transform, source, clip, color, drawMode, centerX, centerY);
        }

        public override void BltMatrix(Image image, float x, float y, ref Transform2D matrix, Rect clip, Color color, int drawMode, Rect source, bool blend)
        {
            Transform2D transform = matrix;
            transform.Translate(x, y);
            DrawImageMatrix(image, ref transform, source, clip, color, drawMode, source.Width * 0.5f, source.Height * 0.5f);
        }

        private void DrawImageMatrix(Image image, ref Transform2D transform, Rect source, FRect clip, Color color, int drawMode, float centerX, float centerY)
        {
            if (image == null || source.IsEmpty())
            {
                return;
            }

            Span<TriVertex> quad = stackalloc TriVertex[4];
            CreateQuad(image, new FRect(0, 0, source.Width, source.Height), source, false, quad);
            for (int i = 0; i < 4; i++)
            {
                WindEngine.Vector2 position = transform.Transform(new WindEngine.Vector2(quad[i].X - centerX, quad[i].Y - centerY));
                quad[i].X = position.X;
                quad[i].Y = position.Y;
            }

            DrawLogicalQuad(image, quad, clip.Intersection(LogicalBounds), color, drawMode, true);
        }

        public override void BltTrianglesTex(Image texture, Span<InlineArray3<TriVertex>> vertices, int count, Rect clip, Color color, int drawMode, float tx, float ty, bool blend)
        {
            FRect bounds = ((FRect)clip).Intersection(LogicalBounds);
            if (bounds.IsEmpty())
            {
                return;
            }

            Span<TriVertex> triangle = stackalloc TriVertex[3];
            Span<TriVertex> polygon = stackalloc TriVertex[GeometryClipper.MaxTriangleVertices];
            Span<RasterVertex> mapped = stackalloc RasterVertex[15];
            for (int i = 0; i < Math.Min(count, vertices.Length); i++)
            {
                for (int j = 0; j < 3; j++)
                {
                    triangle[j] = vertices[i][j];
                    triangle[j].X += tx;
                    triangle[j].Y += ty;
                }

                int points = GeometryClipper.ClipTriangle(triangle, bounds, polygon);
                int written = MapPolygon(texture, polygon[..points], color, mapped);
                DrawMappedTriangles(texture, mapped[..written], drawMode, true);
            }
        }

        private void DrawLogicalQuad(Image texture, ReadOnlySpan<TriVertex> quad, FRect clip, Color color, int drawMode, bool blend)
        {
            if (clip.IsEmpty())
            {
                return;
            }

            int combined = 0;
            int common = 15;
            for (int i = 0; i < 4; i++)
            {
                int code = GeometryClipper.GetOutcode(quad[i].X, quad[i].Y, clip);
                combined |= code;
                common &= code;
            }

            if (common != 0)
            {
                return;
            }

            if (combined == 0)
            {
                DrawMappedQuad(texture, MapVertex(quad[0], texture, color), MapVertex(quad[1], texture, color), MapVertex(quad[2], texture, color), MapVertex(quad[3], texture, color), drawMode, blend);
                return;
            }

            Span<TriVertex> triangle = stackalloc TriVertex[3];
            Span<TriVertex> polygon = stackalloc TriVertex[GeometryClipper.MaxTriangleVertices];
            Span<RasterVertex> mapped = stackalloc RasterVertex[30];
            int written = 0;
            for (int i = 0; i < 2; i++)
            {
                triangle[0] = quad[i];
                triangle[1] = quad[i == 0 ? 1 : 3];
                triangle[2] = quad[2];
                int count = GeometryClipper.ClipTriangle(triangle, clip, polygon);
                written += MapPolygon(texture, polygon[..count], color, mapped[written..]);
            }

            DrawMappedTriangles(texture, mapped[..written], drawMode, blend);
        }

        private int MapPolygon(Image texture, ReadOnlySpan<TriVertex> polygon, Color color, Span<RasterVertex> mapped)
        {
            int written = 0;
            for (int i = 1; i + 1 < polygon.Length; i++)
            {
                mapped[written++] = MapVertex(polygon[0], texture, color);
                mapped[written++] = MapVertex(polygon[i], texture, color);
                mapped[written++] = MapVertex(polygon[i + 1], texture, color);
            }

            return written;
        }

        private RasterVertex MapVertex(TriVertex vertex, Image texture, Color tint)
        {
            System.Numerics.Vector2 uv = texture == null ? System.Numerics.Vector2.Zero : new System.Numerics.Vector2(vertex.U * texture.Width * texture.InvScale + texture.S, vertex.V * texture.Height * texture.InvScale + texture.T);
            Color color = vertex.Color == 0 ? tint : new Color((int)((vertex.Color >> 16) & 255), (int)((vertex.Color >> 8) & 255), (int)(vertex.Color & 255), (int)(vertex.Color >> 24));
            return new RasterVertex(ToPixelPoint(vertex.X, vertex.Y), uv, ToColor(color));
        }

        private System.Numerics.Vector2 ToPixelPoint(float x, float y)
        {
            float scale = this.InvScale > 0 ? this.InvScale : 1;
            return new System.Numerics.Vector2(x * scale + this.S, y * scale + this.T);
        }

        private static void CreateQuad(Image image, FRect destination, Rect source, bool mirror, Span<TriVertex> quad)
        {
            float left = (source.X + (mirror ? source.Width : 0)) / (float)image.Width;
            float right = (source.X + (mirror ? 0 : source.Width)) / (float)image.Width;
            float top = source.Y / (float)image.Height;
            float bottom = (source.Y + source.Height) / (float)image.Height;
            quad[0] = new TriVertex((float)destination.X, (float)destination.Y, left, top);
            quad[1] = new TriVertex((float)(destination.X + destination.Width), (float)destination.Y, right, top);
            quad[2] = new TriVertex((float)destination.X, (float)(destination.Y + destination.Height), left, bottom);
            quad[3] = new TriVertex((float)(destination.X + destination.Width), (float)(destination.Y + destination.Height), right, bottom);
        }
    }
}
