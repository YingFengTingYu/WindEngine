using WindEngine.App;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using System.Buffers.Binary;
using System.Numerics;
using WindEngine.Resources;
using Vec2 = System.Numerics.Vector2;
using Vec3 = System.Numerics.Vector3;

namespace WindEngine;

public static class SkinnedModelModule
{
    public static void Register(Application app) => Register(app.Resources, app.Render);
    public static void Register(Application app, bool enableLighting) => Register(app.Resources, app.Render, enableLighting);
    public static void Register(ResourceManager resources, RenderContext render) => Register(resources, render, false);
    public static void Register(ResourceManager resources, RenderContext render, bool enableLighting)
    {
        var device = StaticMeshDevices.Get(render.GraphicsDriver);
        if (device is not ISkinnedMeshDevice && device is not IDynamicMeshDevice)
            throw new NotSupportedException($"{device.GetType().Name} supports neither GPU skinning nor dynamic meshes.");
        resources.Register(new SkinnedModelResourceLoader(device, render.WhiteImage, enableLighting));
    }
}

public sealed class SkinnedModelResourceLoader(IStaticMeshDevice device, Image whiteImage, bool enableLighting) : IResourceLoader<SkinnedModel>
{
    public SkinnedModelResourceLoader(IStaticMeshDevice device, Image whiteImage) : this(device, whiteImage, false) { }
    public SkinnedModelResourceLoader(IDynamicMeshDevice device, Image whiteImage) : this((IStaticMeshDevice)device, whiteImage) { }
    public string Type => SkinnedModelFormat.Type;
    public int FormatVersion => SkinnedModelFormat.Version;
    public ResourcePayloadUsage PayloadUsage => ResourcePayloadUsage.Transient;

    public SkinnedModel Load(ResourceLoadContext context, ResourcePayload payload)
    {
        Reader reader = new(payload.Bytes.Span);
        if (reader.UInt32() != SkinnedModelFormat.Magic || reader.Int32() != FormatVersion)
            throw new InvalidDataException("Invalid skinned model header.");
        int nodes = reader.Count(48), materials = reader.Count(24), primitives = reader.Count(16), clips = reader.Count(12, true);
        reader.Require(48L * nodes + 24L * materials + 16L * primitives + 12L * clips);
        var skeleton = new SkinnedModel.Node[nodes];
        for (int i = 0; i < skeleton.Length; i++)
        {
            string name = reader.Text();
            int parent = reader.Int32();
            if (parent < -1 || parent >= i) throw new InvalidDataException("Skeleton nodes must follow their parents.");
            skeleton[i] = new(name, parent, new(reader.Vector(), reader.Rotation(), reader.Vector()));
        }
        var surfaces = new SkinnedModel.Material[materials];
        var textures = new Dictionary<ResourceId, Image>();
        for (int i = 0; i < surfaces.Length; i++)
        {
            string name = reader.Text();
            Vector4 tint = reader.Vector4();
            float cutoff = reader.Scalar();
            if (!StaticModelFormat.IsColor(tint) || !MeshMaterial3D.IsValidThreshold(cutoff)) throw new InvalidDataException("Invalid skinned material.");
            Image texture = whiteImage;
            if (name.Length != 0)
            {
                ResourceId id = StaticModelFormat.ResolveTexture(context.Descriptor.Id.Package, name);
                if (!textures.TryGetValue(id, out texture)) textures.Add(id, texture = context.Require<Image>(id));
            }
            surfaces[i] = new(texture, tint, cutoff);
        }
        var geometry = new SkinnedModel.Primitive[primitives];
        for (int i = 0; i < geometry.Length; i++) geometry[i] = ReadPrimitive(ref reader, nodes, materials);
        var animations = new SkinnedModel.Clip[clips];
        var names = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < animations.Length; i++)
        {
            animations[i] = ReadClip(ref reader, nodes);
            if (!names.Add(animations[i].Name)) throw new InvalidDataException("Duplicate animation clip name.");
        }
        if (!reader.AtEnd) throw new InvalidDataException("Trailing skinned model data.");
        return new(device, skeleton, surfaces, geometry, animations, enableLighting);
    }

    public void Unload(SkinnedModel model) => model.Dispose();

    private static SkinnedModel.Primitive ReadPrimitive(ref Reader reader, int nodes, int materials)
    {
        int material = reader.Index(materials);
        int count = reader.Count(68);
        if (count > ushort.MaxValue + 1) throw new InvalidDataException("Joint palette exceeds its vertex index width.");
        var joints = new SkinnedModel.Joint[count];
        for (int i = 0; i < joints.Length; i++)
        {
            int node = reader.Index(nodes);
            Matrix4x4 inverseBind = new(reader.Scalar(), reader.Scalar(), reader.Scalar(), reader.Scalar(),
                reader.Scalar(), reader.Scalar(), reader.Scalar(), reader.Scalar(), reader.Scalar(), reader.Scalar(), reader.Scalar(),
                reader.Scalar(), reader.Scalar(), reader.Scalar(), reader.Scalar(), reader.Scalar());
            if (inverseBind.M14 != 0 || inverseBind.M24 != 0 || inverseBind.M34 != 0 || inverseBind.M44 != 1)
                throw new InvalidDataException("Expected an affine row-vector inverse bind matrix.");
            joints[i] = new(node, inverseBind);
        }
        int vertexCount = reader.Count(SkinnedModelFormat.VertexBytes), indexCount = reader.Count(4);
        if (indexCount % 3 != 0) throw new InvalidDataException("Expected indexed skin triangles.");
        reader.Require((long)vertexCount * SkinnedModelFormat.VertexBytes + (long)indexCount * 4);
        var vertices = new MeshVertex3D[vertexCount];
        var weights = new MeshSkinWeights[vertexCount];
        for (int i = 0; i < vertices.Length; i++)
        {
            Vec3 position = reader.Vector(), normal = reader.Vector();
            float normalLength = normal.LengthSquared();
            if (normalLength > 0 && float.IsFinite(normalLength)) normal /= MathF.Sqrt(normalLength);
            Vec2 uv = new(reader.Scalar(), reader.Scalar());
            var rgba = reader.Take(4);
            vertices[i] = new(position, normal, uv, new Vector4(PortableLibraryCompat.ReadAt(rgba, 0), PortableLibraryCompat.ReadAt(rgba, 1), PortableLibraryCompat.ReadAt(rgba, 2), PortableLibraryCompat.ReadAt(rgba, 3)) / 255f);
            ushort a = reader.UInt16(), b = reader.UInt16(), c = reader.UInt16(), d = reader.UInt16();
            Vector4 w = reader.Vector4();
            float sum = w.X + w.Y + w.Z + w.W;
            if (a >= count || b >= count || c >= count || d >= count || Vector4.Min(w, Vector4.Zero) != Vector4.Zero ||
                !(MathF.Abs(sum - 1f) <= .01f)) throw new InvalidDataException("Invalid skin weights or joint index.");
            weights[i] = new(a, b, c, d, w / sum);
        }
        var indices = new uint[indexCount];
        for (int i = 0; i < indices.Length; i++)
        {
            indices[i] = reader.UInt32();
            if (indices[i] >= (uint)vertexCount) throw new InvalidDataException("Skinned vertex index out of range.");
        }
        return new(material, joints, vertices, weights, indices);
    }

    private static SkinnedModel.Clip ReadClip(ref Reader reader, int nodes)
    {
        string name = reader.Text();
        float duration = reader.Scalar();
        int trackCount = reader.Count(10, true);
        if (name.Length == 0 || duration <= 0 || trackCount > 3L * nodes) throw new InvalidDataException("Invalid animation clip.");
        var tracks = new SkinnedModel.Track[trackCount];
        var channels = new HashSet<(int, SkinnedModel.Property)>();
        for (int i = 0; i < tracks.Length; i++)
        {
            int node = reader.Index(nodes);
            var property = (SkinnedModel.Property)reader.Byte();
            byte interpolation = reader.Byte();
            if (property > SkinnedModel.Property.Scale || interpolation > 1 || !channels.Add((node, property)))
                throw new InvalidDataException("Invalid or repeated animation channel.");
            int keys = reader.Count(property == SkinnedModel.Property.Rotation ? 20 : 16);
            var times = new float[keys];
            var values = new Vector4[keys];
            for (int key = 0; key < keys; key++)
            {
                times[key] = reader.Scalar();
                if (times[key] < 0 || times[key] > duration || key > 0 && times[key - 1] >= times[key])
                    throw new InvalidDataException("Animation keys must increase within the clip interval.");
                if (property == SkinnedModel.Property.Rotation)
                {
                    Quaternion q = reader.Rotation();
                    values[key] = new(q.X, q.Y, q.Z, q.W);
                }
                else values[key] = new(reader.Vector(), 0);
            }
            tracks[i] = new(node, property, interpolation == 1, times, values);
        }
        return new(name, duration, tracks);
    }

    private ref struct Reader(ReadOnlySpan<byte> data)
    {
        private ReadOnlySpan<byte> remaining = data;
        public readonly bool AtEnd => remaining.IsEmpty;
        public readonly void Require(long length)
        {
            if (length < 0 || length > remaining.Length) throw new InvalidDataException("Truncated skinned model data.");
        }
        public ReadOnlySpan<byte> Take(int length)
        {
            Require(length);
            var slice = remaining[..length];
            remaining = remaining[length..];
            return slice;
        }
        public byte Byte() => PortableLibraryCompat.ReadAt(Take(1), 0);
        public ushort UInt16() => BinaryPrimitives.ReadUInt16LittleEndian(Take(2));
        public uint UInt32() => BinaryPrimitives.ReadUInt32LittleEndian(Take(4));
        public int Int32() => BinaryPrimitives.ReadInt32LittleEndian(Take(4));
        public float Scalar()
        {
            float value = PortableLibraryCompat.ReadSingleLittleEndian(Take(4));
            return float.IsFinite(value) ? value : throw new InvalidDataException("Non-finite skinned model value.");
        }
        public int Count(int elementBytes, bool allowZero = false)
        {
            int value = Int32();
            if (value < (allowZero ? 0 : 1)) throw new InvalidDataException("Invalid skinned model record count.");
            Require((long)value * elementBytes);
            return value;
        }
        public int Index(int limit)
        {
            int index = Int32();
            return (uint)index < (uint)limit ? index : throw new InvalidDataException("Skinned model reference out of range.");
        }
        public string Text() => StaticModelFormat.Utf8.GetString(Take(Int32()));
        public Vec3 Vector() => new(Scalar(), Scalar(), Scalar());
        public Vector4 Vector4() => new(Scalar(), Scalar(), Scalar(), Scalar());
        public Quaternion Rotation()
        {
            Quaternion q = new(Scalar(), Scalar(), Scalar(), Scalar());
            float length = q.LengthSquared();
            if (!(length > 0) || !float.IsFinite(length)) throw new InvalidDataException("Invalid orientation quaternion.");
            return Quaternion.Normalize(q);
        }
    }
}
