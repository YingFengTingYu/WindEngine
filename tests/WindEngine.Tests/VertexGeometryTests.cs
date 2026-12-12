using WindEngine.Graphics.Geometry;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using System.Numerics;
using WindEngine;

internal static class VertexGeometryTests
{
    private sealed class Mesh : IStaticMesh { public void Dispose() { } }
    private sealed class Device : IDynamicMeshDevice
    {
        internal MeshVertex3D[] Vertices = [];
        internal uint[] Indices = [];
        public IStaticMesh CreateMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices)
        {
            MeshVertex3D.Validate(vertices, indices);
            Vertices = vertices.ToArray();
            Indices = indices.ToArray();
            return new Mesh();
        }
        public IStaticMesh CreateDynamicMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices) => CreateMesh(vertices, indices);
        public void UpdateMeshVertices(IStaticMesh mesh, ReadOnlySpan<MeshVertex3D> vertices) => vertices.CopyTo(Vertices);
        public void ClearDepth(float depth) => throw new NotSupportedException();
        public void DrawMesh(IStaticMesh mesh, in Matrix4x4 transform, Image texture, Vector4 tint, float alphaCutoff) => throw new NotSupportedException();
    }

    internal static void Run()
    {
        var gpu = new Device();
        var positions = new byte[40];
        var colors = new byte[32];
        VertexStream[] streams = [new(positions, 10), new(colors, 8)];
        VertexAttribute[] attributes = [new(MeshAttribute.Position, VertexFormat3D.Half4, 0, 2), new(MeshAttribute.Color, VertexFormat3D.Half4, 1, 0)];
        void Set(int vertex, float x, float red)
        {
            System.Buffers.Binary.BinaryPrimitives.WriteHalfLittleEndian(positions.AsSpan(10 * vertex + 2), (Half)x);
            System.Buffers.Binary.BinaryPrimitives.WriteHalfLittleEndian(colors.AsSpan(8 * vertex), (Half)red);
        }
        Set(3, .5f, .25f);
        using var strip = VertexGeometry.Upload16(gpu, 4, streams, attributes, [0,1,2,3], MeshTopology3D.TriangleStrip);
        if (!gpu.Indices.AsSpan().SequenceEqual<uint>([0u,1,2,2,1,3]) || gpu.Vertices[3].Position.X != .5f || gpu.Vertices[3].Color.X != .25f)
            throw new Exception("Wrong strip winding, stream offset or half-float decoding.");
        using var fan = VertexGeometry.UploadDynamic(gpu, 4, streams, attributes, [0,1,2,3], MeshTopology3D.TriangleFan);
        Set(3, -.75f, 1f);
        VertexGeometry.Update(gpu, fan, 4, streams, attributes);
        if (!gpu.Indices.AsSpan().SequenceEqual<uint>([0u,1,2,0,2,3]) || gpu.Vertices[3].Position.X != -.75f || gpu.Vertices[3].Color.X != 1f)
            throw new Exception("Dynamic fan update changed topology or lost vertex data.");
        try { VertexGeometry.Upload(gpu, 5, streams, attributes, [0,1,2]); }
        catch (ArgumentException) { return; }
        throw new Exception("Truncated stream accepted.");
    }
}
