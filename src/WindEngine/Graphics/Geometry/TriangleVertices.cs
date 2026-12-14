using System.Runtime.CompilerServices;

namespace WindEngine.Graphics.Geometry
{
    /// <summary>Three contiguous vertices in draw order, stored inline for batched rendering.</summary>
#if NETSTANDARD2_1
    [global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
    public struct TriangleVertices
    {
        private TriVertex element0, element1, element2;

        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public global::System.Span<TriVertex> AsSpan() => global::System.Runtime.InteropServices.MemoryMarshal.CreateSpan(ref element0, 3);
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public readonly global::System.ReadOnlySpan<TriVertex> AsReadOnlySpan() => global::System.Runtime.InteropServices.MemoryMarshal.CreateReadOnlySpan(ref global::System.Runtime.CompilerServices.Unsafe.AsRef(in element0), 3);
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public ref TriVertex this[int index] => ref AsSpan()[index];
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public global::System.Span<TriVertex> this[global::System.Range range] => AsSpan()[range];
    }
#else
    [InlineArray(3)]
    public struct TriangleVertices
    {
        private TriVertex first;
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public Span<TriVertex> AsSpan() => this;
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public readonly ReadOnlySpan<TriVertex> AsReadOnlySpan() => this;
    }
#endif
}
