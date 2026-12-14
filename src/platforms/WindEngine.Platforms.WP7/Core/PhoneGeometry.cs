using WindEngine.Graphics.Geometry;

namespace WindEngine.Graphics.Rendering;

// Index the inline array while compiling the modern input. Its storage is
// expanded to three ordinary fields by the phone backport.
internal static class PhoneGeometry
{
    public static TriVertex Vertex(ref TriangleVertices triangle, int index) => triangle[index];
}
