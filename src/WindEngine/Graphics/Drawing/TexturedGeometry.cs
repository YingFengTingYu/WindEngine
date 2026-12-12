using WindEngine.Graphics.Geometry;
using WindEngine.Graphics.Imaging;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace WindEngine.Graphics.Drawing
{
    internal readonly struct TexturedGeometry(DrawingContext g)
    {
        public void DrawTriangleTex(Image texture, TriVertex v1, TriVertex v2, TriVertex v3)
        {
            InlineArray1<InlineArray3<TriVertex>> tempTriangles = new();
            tempTriangles[0][0] = v1;
            tempTriangles[0][1] = v2;
            tempTriangles[0][2] = v3;
            DrawTrianglesTex(texture, tempTriangles, 1);
        }

        public void DrawTrianglesTex(Image texture, TriVertex[] vertices, int numTriangles)
        {
            Span<InlineArray3<TriVertex>> triangles = PrepareTriangles(vertices, numTriangles);
            if (triangles.Length == 0)
            {
                return;
            }

            DrawTrianglesTex(texture, triangles, triangles.Length);
        }

        public void DrawTrianglesTex(Image texture, TriVertex[] vertices, int numTriangles, Color color, DrawMode drawMode, float tx, float ty, bool blend, FRect clipRect)
        {
            Span<InlineArray3<TriVertex>> triangles = PrepareTriangles(vertices, numTriangles);
            if (triangles.Length == 0)
            {
                return;
            }

            DrawTrianglesTex(texture, triangles, triangles.Length, color, (int)drawMode, tx, ty, blend, clipRect);
        }

        public void DrawTrianglesTex(Image texture, Span<InlineArray3<TriVertex>> vertices, int numTriangles)
        {
            DrawTrianglesTex(texture, vertices, numTriangles, g.State.ImageColor, (int)g.DrawMode, g.TransX, g.TransY, g.LinearBlend, null);
        }

        public void DrawTrianglesTex(Image texture, Span<InlineArray3<TriVertex>> vertices, int numTriangles, Color color, int drawMode, float tx, float ty, bool blend, FRect? clipRectInput)
        {
            FRect clipRect = clipRectInput ?? g.ClippingRectangle;
            if (clipRect.IsEmpty())
            {
                return;
            }

            g.Target.Bind().BltTriangles(texture, vertices, numTriangles, clipRect, color, drawMode, tx, ty, blend);
        }

        public void DrawTexturedQuad(Image texture, Span<TriVertex> vertices, Color color, int drawMode, float tx, float ty, bool blend, FRect? clipRect)
        {
            FRect actualClipRect = clipRect ?? g.ClippingRectangle;
            if (actualClipRect.IsEmpty() || vertices.Length < 4)
            {
                return;
            }

            g.Target.Bind().BltTexturedQuad(texture, vertices, actualClipRect, color, drawMode, tx, ty, blend);
        }

        public void DrawTexturedQuad(Image texture, TriVertex[] vertices)
        {
            if (vertices == null || vertices.Length < 4)
            {
                return;
            }

            DrawTexturedQuad(texture, vertices.AsSpan(0, 4), g.State.ImageColor, (int)g.DrawMode, g.TransX, g.TransY, g.LinearBlend, null);
        }

        public void DrawTexturedQuad(Image texture, TriVertex[] vertices, Color color, DrawMode drawMode, float tx, float ty, bool blend, FRect clipRect)
        {
            if (vertices == null || vertices.Length < 4)
            {
                return;
            }

            DrawTexturedQuad(texture, vertices.AsSpan(0, 4), color, (int)drawMode, tx, ty, blend, clipRect);
        }

        private static Span<InlineArray3<TriVertex>> PrepareTriangles(TriVertex[] vertices, int triangleCount)
        {
            if (vertices == null || triangleCount <= 0) return [];
            int count = Math.Min(triangleCount, vertices.Length / 3);
            // InlineArray3 is three contiguous vertices. RenderDevice clips a copy of each triangle.
            return MemoryMarshal.Cast<TriVertex, InlineArray3<TriVertex>>(vertices.AsSpan(0, count * 3));
        }
    }
}
