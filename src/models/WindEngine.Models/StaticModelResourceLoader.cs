using WindEngine.App;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Geometry;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using WindEngine.Resources;
using Vec2 = System.Numerics.Vector2;
using Vec3 = System.Numerics.Vector3;

namespace WindEngine;

public static class StaticModelModule
{
    public static void Register(Application app) => Register(app.Resources, app.Render);
    public static void Register(Application app, bool enableLighting = false, bool enablePicking = false) =>
        Register(app.Resources, app.Render, enableLighting, enablePicking);
    public static void Register(ResourceManager resources, RenderContext render) => Register(resources, render, false, false);
    public static void Register(ResourceManager resources, RenderContext render, bool enableLighting = false, bool enablePicking = false) =>
        resources.Register(new StaticModelResourceLoader(StaticMeshDevices.Get(render.GraphicsDriver), render.WhiteImage, enableLighting, enablePicking));
}

public sealed class StaticModelResourceLoader(IStaticMeshDevice device, Image whiteImage, bool enableLighting = false, bool enablePicking = false) : IResourceLoader<StaticModel>
{
    public StaticModelResourceLoader(IStaticMeshDevice device, Image whiteImage) : this(device, whiteImage, false, false) { }

    public string Type => StaticModelFormat.Type;
    public int FormatVersion => StaticModelFormat.Version;
    public ResourcePayloadUsage PayloadUsage => ResourcePayloadUsage.Transient;

    public StaticModel Load(ResourceLoadContext context, ResourcePayload payload)
    {
        Reader reader = new(payload.Bytes.Span);
        if (reader.UInt32() != StaticModelFormat.Magic || reader.Int32() != FormatVersion)
            throw new InvalidDataException("Invalid static model header.");
        int materialCount = reader.Population(), meshCount = reader.Population(), instanceCount = reader.Population();
        reader.Require(24L * materialCount + 12L * meshCount + 56L * instanceCount + 24);
        var materials = new StaticModel.Material[materialCount];
        var textures = new Dictionary<ResourceId, Image>();
        for (int i = 0; i < materials.Length; ++i)
        {
            string textureId = reader.Text();
            Vector4 tint = reader.Color();
            float cutoff = reader.Scalar();
            if (!StaticModelFormat.IsColor(tint) || !MeshMaterial3D.IsValidThreshold(cutoff))
                throw new InvalidDataException("Invalid static model material.");
            Image texture = whiteImage;
            if (textureId.Length != 0)
            {
                ResourceId id = StaticModelFormat.ResolveTexture(context.Descriptor.Id.Package, textureId);
                if (!textures.TryGetValue(id, out texture))
                {
                    texture = context.Require<Image>(id);
                    textures.Add(id, texture);
                }
            }
            materials[i] = new(texture, tint, cutoff);
        }

        var geometry = new StaticModel.Geometry[meshCount];
        try
        {
            // Uploads borrow their spans synchronously. Size one pair of staging buffers for the
            // largest primitive, irrespective of how many materials the exporter split the model into.
            Reader scan = reader;
            int maxVertices = 0, maxIndices = 0;
            for (int i = 0; i < meshCount; ++i)
            {
                MeshBlock block = scan.Mesh(materialCount);
                maxVertices = Math.Max(maxVertices, block.VertexCount);
                maxIndices = Math.Max(maxIndices, block.IndexCount);
            }
            var vertexBuffer = PortableLibraryCompat.AllocateUninitializedArray<MeshVertex3D>(maxVertices);
            var indexBuffer = PortableLibraryCompat.AllocateUninitializedArray<uint>(maxIndices);
            for (int i = 0; i < geometry.Length; i++)
            {
                MeshBlock block = reader.Mesh(materialCount);
                Span<MeshVertex3D> vertices = vertexBuffer.AsSpan(0, block.VertexCount);
                Span<uint> indices = indexBuffer.AsSpan(0, block.IndexCount);
                BoundingBox3D bounds = block.Decode(vertices, indices);
                var picking = enablePicking ? new StaticModel.PickingMesh(vertices, indices) : null;
                IStaticMesh mesh = enableLighting
                    ? new LitMesh3D(device as IDynamicMeshDevice ?? throw new NotSupportedException("Lit models require a dynamic mesh device."), vertices, indices)
                    : device.CreateMesh(vertices, indices);
                geometry[i] = new(mesh, block.Material, bounds, picking);
            }

            var instances = new StaticModel.Instance[instanceCount];
            for (int i = 0; i < instances.Length; i++)
            {
                string name = reader.Text();
                int primitive = reader.Index(meshCount);
                Matrix4x4 world = new(
                    reader.Scalar(), reader.Scalar(), reader.Scalar(), 0,
                    reader.Scalar(), reader.Scalar(), reader.Scalar(), 0,
                    reader.Scalar(), reader.Scalar(), reader.Scalar(), 0,
                    reader.Scalar(), reader.Scalar(), reader.Scalar(), 1);
                instances[i] = new(name, primitive, world, geometry[primitive].Bounds.Transform(world));
            }
            Vec3 minimum = reader.Vector(), maximum = reader.Vector();
            if (Vec3.Min(minimum, maximum) != minimum || !reader.AtEnd)
                throw new InvalidDataException("Invalid static model bounds or trailing data.");
            return new(device, materials, geometry, instances, minimum, maximum);
        }
        catch (Exception error)
        {
            throw DisposalBatch.Preserve(error, () => StaticModel.ReleaseGeometry(geometry));
        }
    }

    private readonly ref struct MeshBlock(int material, int vertexCount, int indexCount,
        ReadOnlySpan<byte> packedVertices, ReadOnlySpan<byte> packedIndices)
    {
        internal readonly int Material = material, VertexCount = vertexCount, IndexCount = indexCount;
        private readonly ReadOnlySpan<byte> vertexBytes = packedVertices, indexBytes = packedIndices;

        internal BoundingBox3D Decode(Span<MeshVertex3D> vertices, Span<uint> indices)
        {
            Vec3 min = new(float.PositiveInfinity), max = new(float.NegativeInfinity);
            for (int i = 0; i < vertices.Length; i++)
            {
                var data = vertexBytes.Slice(i * StaticModelFormat.VertexBytes, StaticModelFormat.VertexBytes);
                Vec3 position = ReadVector(data), normal = ReadVector(data[12..]);
                Vec2 uv = BitConverter.IsLittleEndian ? MemoryMarshal.Read<Vec2>(data[24..]) :
                    new(PortableLibraryCompat.ReadSingleLittleEndian(data[24..]), PortableLibraryCompat.ReadSingleLittleEndian(data[28..]));
                if (!StaticModelFormat.IsFinite(position) || !StaticModelFormat.IsFinite(normal) || !StaticModelFormat.IsFinite(uv))
                    throw new InvalidDataException("Non-finite static model vertex.");
                vertices[i] = new(position, normal, uv, new Vector4(PortableLibraryCompat.ReadAt(data, 32), PortableLibraryCompat.ReadAt(data, 33), PortableLibraryCompat.ReadAt(data, 34), PortableLibraryCompat.ReadAt(data, 35)) / 255f);
                min = Vec3.Min(min, position);
                max = Vec3.Max(max, position);
            }
            if (VertexCount <= 65536)
                for (int i = 0; i < indices.Length; ++i)
                    indices[i] = BinaryPrimitives.ReadUInt16LittleEndian(indexBytes[(i * 2)..]);
            else if (BitConverter.IsLittleEndian)
                MemoryMarshal.Cast<byte, uint>(indexBytes).CopyTo(indices);
            else
                for (int i = 0; i < indices.Length; ++i)
                    indices[i] = BinaryPrimitives.ReadUInt32LittleEndian(indexBytes[(i * 4)..]);
            foreach (uint index in indices)
                if (index >= (uint)VertexCount) throw new InvalidDataException("Static model vertex index out of range.");
            return new(min * 0.5f + max * 0.5f, max * 0.5f - min * 0.5f);
        }

        private static Vec3 ReadVector(ReadOnlySpan<byte> bytes) => BitConverter.IsLittleEndian
            ? MemoryMarshal.Read<Vec3>(bytes)
            : new(PortableLibraryCompat.ReadSingleLittleEndian(bytes), PortableLibraryCompat.ReadSingleLittleEndian(bytes[4..]),
                PortableLibraryCompat.ReadSingleLittleEndian(bytes[8..]));
    }

    private ref struct Reader(ReadOnlySpan<byte> bytes)
    {
        private ReadOnlySpan<byte> remaining = bytes;
        public readonly bool AtEnd => remaining.IsEmpty;
        public readonly void Require(long length)
        {
            if (length < 0 || length > remaining.Length) throw new InvalidDataException("Truncated static model data.");
        }
        public ReadOnlySpan<byte> Take(int length)
        {
            Require(length);
            var data = remaining[..length];
            remaining = remaining[length..];
            return data;
        }
        public int Int32() => BinaryPrimitives.ReadInt32LittleEndian(Take(4));
        public uint UInt32() => BinaryPrimitives.ReadUInt32LittleEndian(Take(4));
        public MeshBlock Mesh(int materialCount)
        {
            int material = Index(materialCount), vertices = Population(), indices = Population();
            if (indices % 3 != 0) throw new InvalidDataException("Expected triangle indices.");
            int indexSize = vertices <= 65536 ? 2 : 4;
            Require((long)vertices * StaticModelFormat.VertexBytes + (long)indices * indexSize);
            return new(material, vertices, indices, Take(vertices * StaticModelFormat.VertexBytes), Take(indices * indexSize));
        }
        public int Population()
        {
            int count = Int32();
            return count > 0 ? count : throw new InvalidDataException("Expected a positive static model record count.");
        }
        public int Index(int count)
        {
            int index = Int32();
            return (uint)index < (uint)count ? index : throw new InvalidDataException("Static model reference out of range.");
        }
        public float Scalar()
        {
            float value = PortableLibraryCompat.ReadSingleLittleEndian(Take(4));
            return float.IsFinite(value) ? value : throw new InvalidDataException("Non-finite static model value.");
        }
        public string Text() => StaticModelFormat.Utf8.GetString(Take(Int32()));
        public Vec3 Vector() => new(Scalar(), Scalar(), Scalar());
        public Vector4 Color() => new(Scalar(), Scalar(), Scalar(), Scalar());
    }
}
