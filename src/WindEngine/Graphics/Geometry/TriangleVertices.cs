using System.Runtime.CompilerServices;

namespace WindEngine.Graphics.Geometry
{
    /// <summary>Three contiguous vertices in draw order, stored inline for batched rendering.</summary>
    [InlineArray(3)]
    public struct TriangleVertices
    {
        private TriVertex first;
    }
}
