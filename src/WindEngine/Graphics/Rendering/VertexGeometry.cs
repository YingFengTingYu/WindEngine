using System.Buffers;
using System.Buffers.Binary;
using System.Numerics;
using Vec2 = System.Numerics.Vector2;
using Vec3 = System.Numerics.Vector3;

namespace WindEngine.Graphics.Rendering
{
    public enum MeshAttribute { Position, Normal, TextureCoordinate, Color }
    public enum VertexFormat3D { Float2, Float3, Float4, Rgba8Normalized, Half2, Half4 }
    public enum MeshTopology3D { TriangleList, TriangleStrip, TriangleFan }
    public readonly record struct VertexAttribute(MeshAttribute Usage, VertexFormat3D Format, int Stream, int Offset);
    public readonly record struct VertexStream(ReadOnlyMemory<byte> Data, int Stride);

    /// <summary>Imports interleaved or separate little-endian vertex streams into a device-owned mesh.</summary>
    public static class VertexGeometry
    {
        public static IStaticMesh Upload(IStaticMeshDevice device, int vertexCount, ReadOnlySpan<VertexStream> streams,
            ReadOnlySpan<VertexAttribute> attributes, ReadOnlySpan<uint> indices, MeshTopology3D topology = MeshTopology3D.TriangleList)
            => UploadCore(device, vertexCount, streams, attributes, indices, topology, false);

        public static IStaticMesh Upload16(IStaticMeshDevice device, int vertexCount, ReadOnlySpan<VertexStream> streams,
            ReadOnlySpan<VertexAttribute> attributes, ReadOnlySpan<ushort> indices, MeshTopology3D topology = MeshTopology3D.TriangleList)
        {
            uint[] converted = ArrayPool<uint>.Shared.Rent(indices.Length);
            try
            {
                for (int i = 0; i < indices.Length; i++) converted[i] = BclCompat.ReadAt(indices,i);
                return Upload(device, vertexCount, streams, attributes, converted.AsSpan(0, indices.Length), topology);
            }
            finally { ArrayPool<uint>.Shared.Return(converted); }
        }

        public static IStaticMesh UploadDynamic(IDynamicMeshDevice device, int vertexCount, ReadOnlySpan<VertexStream> streams,
            ReadOnlySpan<VertexAttribute> attributes, ReadOnlySpan<uint> indices, MeshTopology3D topology = MeshTopology3D.TriangleList)
            => UploadCore(device, vertexCount, streams, attributes, indices, topology, true);

        public static void Update(IDynamicMeshDevice device, IStaticMesh mesh, int vertexCount, ReadOnlySpan<VertexStream> streams,
            ReadOnlySpan<VertexAttribute> attributes)
        {
            BclCompat.ThrowIfNull(device);
            BclCompat.ThrowIfNegativeOrZero(vertexCount);
            var rented = ArrayPool<MeshVertex3D>.Shared.Rent(vertexCount);
            try
            {
                var vertices = rented.AsSpan(0, vertexCount);
                Decode(vertices, streams, attributes);
                device.UpdateMeshVertices(mesh, vertices);
            }
            finally { ArrayPool<MeshVertex3D>.Shared.Return(rented); }
        }

        private static IStaticMesh UploadCore(IStaticMeshDevice device, int vertexCount, ReadOnlySpan<VertexStream> streams,
            ReadOnlySpan<VertexAttribute> attributes, ReadOnlySpan<uint> indices, MeshTopology3D topology, bool dynamic)
        {
            BclCompat.ThrowIfNull(device);
            BclCompat.ThrowIfNegativeOrZero(vertexCount);
            if (indices.Length < 3) throw new ArgumentException("At least three indices are required.", nameof(indices));
            if (topology is not (MeshTopology3D.TriangleList or MeshTopology3D.TriangleStrip or MeshTopology3D.TriangleFan))
                throw new ArgumentOutOfRangeException(nameof(topology));
            var rented = ArrayPool<MeshVertex3D>.Shared.Rent(vertexCount);
            uint[] triangles = null;
            try
            {
                var vertices = rented.AsSpan(0, vertexCount);
                Decode(vertices, streams, attributes);
                if (topology != MeshTopology3D.TriangleList)
                {
                    int length = checked((indices.Length - 2) * 3);
                    triangles = ArrayPool<uint>.Shared.Rent(length);
                    for (int i = 0; i < indices.Length - 2; i++)
                    {
                        bool swap = topology == MeshTopology3D.TriangleStrip && (i & 1) != 0;
                        triangles[3*i] = topology == MeshTopology3D.TriangleFan ? BclCompat.ReadAt(indices,0) : BclCompat.ReadAt(indices,swap ? i + 1 : i);
                        triangles[3*i+1] = BclCompat.ReadAt(indices,swap ? i : i + 1);
                        triangles[3*i+2] = BclCompat.ReadAt(indices,i + 2);
                    }
                    indices = triangles.AsSpan(0, length);
                }
                return dynamic ? ((IDynamicMeshDevice)device).CreateDynamicMesh(vertices, indices) : device.CreateMesh(vertices, indices);
            }
            finally
            {
                ArrayPool<MeshVertex3D>.Shared.Return(rented);
                if (triangles != null) ArrayPool<uint>.Shared.Return(triangles);
            }
        }

        private static void Decode(Span<MeshVertex3D> vertices, ReadOnlySpan<VertexStream> streams, ReadOnlySpan<VertexAttribute> attributes)
        {
            int vertexCount = vertices.Length;
            int used = 0;
            foreach (var attribute in BclCompat.ReadOnlyItems(attributes))
            {
                int bytes = (attribute.Usage, attribute.Format) switch
                {
                    (MeshAttribute.Position or MeshAttribute.Normal, VertexFormat3D.Float3) => 12,
                    (MeshAttribute.Position or MeshAttribute.TextureCoordinate, VertexFormat3D.Float2) => 8,
                    (MeshAttribute.TextureCoordinate, VertexFormat3D.Half2) => 4,
                    (MeshAttribute.Position or MeshAttribute.Normal or MeshAttribute.Color, VertexFormat3D.Half4) => 8,
                    (MeshAttribute.Color, VertexFormat3D.Float4) => 16,
                    (MeshAttribute.Color, VertexFormat3D.Rgba8Normalized) => 4,
                    _ => throw new ArgumentException("Invalid attribute format for this mesh semantic.")
                };
                int bit = 1 << (int)attribute.Usage;
                if ((used & bit) != 0 || (uint)attribute.Stream >= (uint)streams.Length)
                    throw new ArgumentException("Duplicate attribute or missing stream.");
                used |= bit;
                var stream = BclCompat.ReadAt(streams,attribute.Stream);
                if (attribute.Offset < 0 || (long)attribute.Offset + bytes > stream.Stride ||
                    (vertexCount - 1L) * stream.Stride + attribute.Offset + bytes > stream.Data.Length)
                    throw new ArgumentException("Vertex declaration extends beyond its stream.");
            }
            if ((used & (1 << (int)MeshAttribute.Position)) == 0) throw new ArgumentException("Position is required.");
            for (int i = 0; i < vertices.Length; i++)
            {
                Vec3 position = default, normal = Vec3.UnitZ;
                Vec2 uv = default;
                Vector4 color = Vector4.One;
                foreach (var attribute in BclCompat.ReadOnlyItems(attributes))
                {
                    var stream = BclCompat.ReadAt(streams,attribute.Stream);
                    var data = stream.Data.Span[(i * stream.Stride + attribute.Offset)..];
                    switch (attribute.Usage)
                    {
                        case MeshAttribute.Position:
                            position = attribute.Format == VertexFormat3D.Float2 ? new(Read(data), Read(data[4..]), 0) : ReadVector(data, attribute.Format);
                            break;
                        case MeshAttribute.Normal: normal = ReadVector(data, attribute.Format); break;
                        case MeshAttribute.TextureCoordinate:
                            uv = attribute.Format == VertexFormat3D.Half2 ? new(HalfValue(data), HalfValue(data[2..])) : new(Read(data), Read(data[4..]));
                            break;
                        case MeshAttribute.Color:
                            color = attribute.Format == VertexFormat3D.Rgba8Normalized ? new Vector4(BclCompat.ReadAt(data,0), BclCompat.ReadAt(data,1), BclCompat.ReadAt(data,2), BclCompat.ReadAt(data,3)) / 255f :
                                attribute.Format == VertexFormat3D.Half4 ? new Vector4(ReadVector(data, attribute.Format), HalfValue(data[6..])) : new Vector4(Read3(data), Read(data[12..]));
                            break;
                    }
                }
                vertices[i] = new MeshVertex3D(position, normal, uv, color);
            }
        }
        private static float HalfValue(ReadOnlySpan<byte> bytes) => BclCompat.ReadHalfAsSingle(bytes);
        private static Vec3 ReadVector(ReadOnlySpan<byte> data, VertexFormat3D format) => format == VertexFormat3D.Half4 ? new(HalfValue(data), HalfValue(data[2..]), HalfValue(data[4..])) : Read3(data);
        private static float Read(ReadOnlySpan<byte> bytes) => BclCompat.ReadSingleLittleEndian(bytes);
        private static Vec3 Read3(ReadOnlySpan<byte> bytes) => new(Read(bytes), Read(bytes[4..]), Read(bytes[8..]));
    }
}
