using WindEngine.Graphics.Rendering;
using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json;
using Vec2 = System.Numerics.Vector2;
using Vec3 = System.Numerics.Vector3;

namespace WindEngine.Build;

// Build-time subset for rigid, indexed or unindexed triangle meshes. Images are wind.image dependencies.
internal sealed partial class GltfModelImporter
{
    private readonly JsonElement root;
    private readonly IReadOnlyDictionary<string, string> properties;
    private readonly ReadOnlyMemory<byte>[] buffers;
    private readonly Dictionary<int, int[]> meshes = [];
    private readonly Dictionary<int, int> materials = [];
    private readonly List<ModelSourceMaterial> compiledMaterials = [];
    private readonly List<ModelSourcePrimitive> primitives = [];
    private readonly List<ModelSourceInstance> instances = [];

    public static StaticModelSource Read(string sourceFile, IReadOnlyDictionary<string, string> properties)
        => ReadDocument(sourceFile, properties, importer => importer.ReadScene());

    private static TResult ReadDocument<TResult>(string sourceFile, IReadOnlyDictionary<string, string> properties,
        Func<GltfModelImporter, TResult> read)
    {
        var json = ReadJson(sourceFile, out var binary);
        using var document = JsonDocument.Parse(json);
        string directory = Path.GetDirectoryName(Path.GetFullPath(sourceFile));
        return read(new GltfModelImporter(document.RootElement, binary, properties, directory));
    }

    internal static IEnumerable<string> GetBuffers(string sourceFile)
    {
        using var document = JsonDocument.Parse(ReadJson(sourceFile, out _));
        foreach (var buffer in document.RootElement.GetProperty("buffers").EnumerateArray())
            if (buffer.TryGetProperty("uri", out var uri) && !uri.GetString().StartsWith("data:", StringComparison.Ordinal))
                yield return BufferPath(uri.GetString());
    }

    private static string BufferPath(string value)
    {
        string path = Uri.UnescapeDataString(value);
        if (path.Length == 0 || path.Contains(':') || Path.IsPathRooted(path) ||
            path.Split('/', '\\').Contains("..", StringComparer.Ordinal))
            throw new InvalidDataException("Expected a relative glTF buffer path inside the model directory.");
        return path;
    }

    private static ReadOnlyMemory<byte> ReadJson(string sourceFile, out ReadOnlyMemory<byte> binary)
    {
        ReadOnlyMemory<byte> input = File.ReadAllBytes(sourceFile);
        ReadOnlyMemory<byte> json = input;
        binary = default;
        if (input.Length >= 4 && input.Span[..4].SequenceEqual("glTF"u8))
        {
            if (input.Length < 20 || UInt(input, 4) != 2 || UInt(input, 8) != input.Length)
                throw new InvalidDataException("Invalid GLB 2 header.");
            int offset = 12;
            while (offset < input.Length)
            {
                if (input.Length - offset < 8) throw new InvalidDataException("Truncated GLB chunk.");
                int size = checked((int)UInt(input, offset));
                uint type = UInt(input, offset + 4);
                if ((size & 3) != 0 || size > input.Length - offset - 8)
                    throw new InvalidDataException("Invalid GLB chunk length.");
                var chunk = input.Slice(offset + 8, size);
                if (offset == 12)
                {
                    if (type != 0x4E4F534A) throw new InvalidDataException("GLB must begin with JSON.");
                    json = chunk;
                }
                else if (type == 0x004E4942)
                {
                    if (!binary.IsEmpty) throw new InvalidDataException("Duplicate GLB binary chunk.");
                    binary = chunk;
                }
                offset += size + 8;
            }
        }
        return json;
    }

    private GltfModelImporter(JsonElement root, ReadOnlyMemory<byte> binary, IReadOnlyDictionary<string, string> properties, string directory)
    {
        this.root = root;
        this.properties = properties;
        if (root.GetProperty("asset").GetProperty("version").GetString() != "2.0")
            throw new InvalidDataException("Expected a glTF 2.0 asset.");
        if (root.TryGetProperty("extensionsRequired", out var required))
            foreach (var extension in required.EnumerateArray())
                if (extension.GetString() != "KHR_materials_unlit")
                    throw new NotSupportedException($"Unsupported required glTF extension {extension}.");
        var sources = root.GetProperty("buffers");
        buffers = new ReadOnlyMemory<byte>[sources.GetArrayLength()];
        for (int i = 0; i < buffers.Length; i++)
        {
            var source = sources[i];
            ReadOnlyMemory<byte> bytes = binary;
            if (source.TryGetProperty("uri", out var uri))
            {
                string value = uri.GetString() ?? "";
                if (value.StartsWith("data:", StringComparison.Ordinal))
                {
                    int split = value.IndexOf(',');
                    if (split < 0 || !value.AsSpan(0, split).EndsWith(";base64", StringComparison.Ordinal))
                        throw new NotSupportedException("Embedded geometry buffers must use base64.");
                    bytes = Convert.FromBase64String(value[(split + 1)..]);
                }
                else
                {
                    bytes = File.ReadAllBytes(Path.Combine(directory, BufferPath(value)));
                }
            }
            else if (i != 0 || binary.IsEmpty) throw new InvalidDataException("Missing glTF buffer URI.");
            int size = source.GetProperty("byteLength").GetInt32();
            if (size <= 0 || size > bytes.Length) throw new InvalidDataException("Truncated glTF buffer.");
            buffers[i] = bytes[..size];
        }
    }

    private StaticModelSource ReadScene()
    {
        var nodes = root.GetProperty("nodes");
        var visited = new bool[nodes.GetArrayLength()];
        var scene = root.GetProperty("scenes")[Int(root, "scene")];
        var pending = new Stack<(int Node, Matrix4x4 Parent)>();
        void PushNodes(JsonElement array, Matrix4x4 parent)
        {
            for (int i = array.GetArrayLength() - 1; i >= 0; i--) pending.Push((array[i].GetInt32(), parent));
        }
        PushNodes(scene.GetProperty("nodes"), Matrix4x4.Identity);
        while (pending.TryPop(out var next))
        {
            if ((uint)next.Node >= (uint)visited.Length || visited[next.Node])
                throw new InvalidDataException("Invalid or repeated glTF scene node.");
            visited[next.Node] = true;
            var node = nodes[next.Node];
            var world = NodeTransform(node) * next.Parent;
            if (node.TryGetProperty("mesh", out var mesh))
            {
                if (node.TryGetProperty("skin", out _)) throw new NotSupportedException("wind.model expects rigid geometry.");
                string name = node.TryGetProperty("name", out var label) ? label.GetString() : $"Node{next.Node}";
                foreach (int primitive in ReadMesh(mesh.GetInt32()))
                    instances.Add(new ModelSourceInstance(name, primitive, world));
            }
            if (node.TryGetProperty("children", out var children)) PushNodes(children, world);
        }
        if (instances.Count == 0) throw new InvalidDataException("The default scene contains no mesh instances.");
        return new StaticModelSource(compiledMaterials.ToArray(), primitives.ToArray(), instances.ToArray());
    }

    private int[] ReadMesh(int index)
    {
        if (meshes.TryGetValue(index, out var cached)) return cached;
        var parts = root.GetProperty("meshes")[index].GetProperty("primitives");
        var ids = new int[parts.GetArrayLength()];
        for (int i = 0; i < ids.Length; i++)
        {
            var part = parts[i];
            if (Int(part, "mode", 4) != 4 || part.TryGetProperty("targets", out _))
                throw new NotSupportedException("wind.model supports static TRIANGLES primitives.");
            var attributes = part.GetProperty("attributes");
            var p = Accessor(attributes.GetProperty("POSITION").GetInt32(), "VEC3");
            if (p.Component != 5126) throw new InvalidDataException("Expected floating-point positions.");
            var n = Attribute(attributes, "NORMAL", "VEC3", p.Count);
            var uv = Attribute(attributes, "TEXCOORD_0", "VEC2", p.Count);
            var colors = Attribute(attributes, "COLOR_0", "COLOR", p.Count);
            var verts = new MeshVertex3D[p.Count];
            int material = ReadMaterial(Int(part, "material", -1));
            if (compiledMaterials[material].TextureId != null && uv.Count == 0)
                throw new InvalidDataException("Textured mesh requires TEXCOORD_0.");
            for (int v = 0; v < verts.Length; v++)
                verts[v] = new MeshVertex3D(p.Vec3(v), n.Count == 0 ? default : n.Vec3(v),
                    uv.Count == 0 ? default : new Vec2(uv.Float(v, 0), uv.Float(v, 1)),
                    colors.Count == 0 ? Vector4.One : new Vector4(colors.Vec3(v), colors.Channels == 4 ? colors.Float(v, 3) : 1));
            uint[] indices;
            if (part.TryGetProperty("indices", out var element))
            {
                var src = Accessor(element.GetInt32(), "SCALAR");
                indices = new uint[src.Count];
                for (int j = 0; j < indices.Length; j++) indices[j] = src.Index(j);
            }
            else
            {
                indices = new uint[verts.Length];
                for (int j = 0; j < indices.Length; j++) indices[j] = (uint)j;
            }
            MeshVertex3D.Validate(verts, indices);
            ids[i] = primitives.Count;
            primitives.Add(new ModelSourcePrimitive(verts, indices, material));
        }
        meshes.Add(index, ids);
        return ids;
    }

    private int ReadMaterial(int index)
    {
        if (materials.TryGetValue(index, out int result)) return result;
        Vector4 tint = Vector4.One;
        string texture = null;
        float cutoff = 0;
        if (index >= 0)
        {
            var mat = root.GetProperty("materials")[index];
            string mode = mat.TryGetProperty("alphaMode", out var alpha) ? alpha.GetString() : "OPAQUE";
            if (mode == "MASK") cutoff = mat.TryGetProperty("alphaCutoff", out var threshold) ? threshold.GetSingle() : 0.5f;
            else if (mode == "BLEND") cutoff = MeshMaterial3D.Blended;
            else if (mode != "OPAQUE") throw new NotSupportedException($"Unsupported static material alphaMode {mode}.");
            if (mat.TryGetProperty("pbrMetallicRoughness", out var pbr))
            {
                if (pbr.TryGetProperty("baseColorFactor", out var f)) tint = new Vector4(f[0].GetSingle(), f[1].GetSingle(), f[2].GetSingle(), f[3].GetSingle());
                if (pbr.TryGetProperty("baseColorTexture", out var info))
                {
                    if (Int(info, "texCoord") != 0 || info.TryGetProperty("extensions", out _))
                        throw new NotSupportedException("Base color textures require untransformed TEXCOORD_0.");
                    var source = root.GetProperty("textures")[info.GetProperty("index").GetInt32()];
                    if (source.TryGetProperty("sampler", out var samplerIndex))
                    {
                        var sampler = root.GetProperty("samplers")[samplerIndex.GetInt32()];
                        if (Int(sampler, "wrapS", 10497) != 10497 || Int(sampler, "wrapT", 10497) != 10497 ||
                            Int(sampler, "magFilter", 9729) != 9729 || Int(sampler, "minFilter", 9729) != 9729)
                            throw new NotSupportedException("Static model textures currently support linear filtering and repeat addressing.");
                    }
                    var imageIndex = source.GetProperty("source").GetInt32();
                    _ = root.GetProperty("images")[imageIndex];
                    if (properties == null || !properties.TryGetValue($"image.{imageIndex}", out texture) || string.IsNullOrWhiteSpace(texture))
                        throw new InvalidDataException($"Map image.{imageIndex} to a wind.image resource in the pack manifest.");
                }
            }
        }
        result = compiledMaterials.Count;
        materials.Add(index, result);
        compiledMaterials.Add(new ModelSourceMaterial(texture, tint, cutoff));
        return result;
    }

    private static int Int(JsonElement item, string field, int fallback = 0) =>
        item.TryGetProperty(field, out var element) ? element.GetInt32() : fallback;

    private static Matrix4x4 NodeTransform(JsonElement node)
    {
        if (node.TryGetProperty("matrix", out var m))
        {
            if (m.GetArrayLength() != 16) throw new InvalidDataException("Invalid glTF node matrix.");
            // glTF column-major storage maps directly onto the transposed System.Numerics row-vector matrix.
            return new Matrix4x4(m[0].GetSingle(), m[1].GetSingle(), m[2].GetSingle(), m[3].GetSingle(),
                m[4].GetSingle(), m[5].GetSingle(), m[6].GetSingle(), m[7].GetSingle(), m[8].GetSingle(),
                m[9].GetSingle(), m[10].GetSingle(), m[11].GetSingle(), m[12].GetSingle(), m[13].GetSingle(), m[14].GetSingle(), m[15].GetSingle());
        }
        static Vec3 Triple(JsonElement v) => new(v[0].GetSingle(), v[1].GetSingle(), v[2].GetSingle());
        Vec3 scale = node.TryGetProperty("scale", out var s) ? Triple(s) : Vec3.One;
        Vec3 translation = node.TryGetProperty("translation", out var t) ? Triple(t) : Vec3.Zero;
        var rotation = node.TryGetProperty("rotation", out var q)
            ? new Quaternion(q[0].GetSingle(), q[1].GetSingle(), q[2].GetSingle(), q[3].GetSingle())
            : Quaternion.Identity;
        return Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(translation);
    }

    private VertexData Attribute(JsonElement attributes, string key, string type, int count)
    {
        if (!attributes.TryGetProperty(key, out var item)) return default;
        var data = Accessor(item.GetInt32(), type);
        if (data.Count != count) throw new InvalidDataException($"Mismatched {key} count.");
        return data;
    }

    private VertexData Accessor(int index, string expected)
    {
        var a = root.GetProperty("accessors")[index];
        if (a.TryGetProperty("sparse", out _)) throw new NotSupportedException("Sparse accessors require expanding at export.");
        string type = a.GetProperty("type").GetString();
        string shape = expected switch { "TIME" => "SCALAR", "JOINTS" => "VEC4", _ => expected };
        if (!(type == shape || expected == "COLOR" && type is "VEC3" or "VEC4"))
            throw new InvalidDataException($"Expected {expected} accessor, found {type}.");
        var view = root.GetProperty("bufferViews")[a.GetProperty("bufferView").GetInt32()];
        var buffer = buffers[view.GetProperty("buffer").GetInt32()];
        int count = a.GetProperty("count").GetInt32();
        int component = a.GetProperty("componentType").GetInt32();
        int size = component switch { 5121 => 1, 5123 => 2, 5125 or 5126 => 4, _ => throw new NotSupportedException($"Unsupported component type {component}.") };
        int channels = type switch { "VEC2" => 2, "VEC3" => 3, "VEC4" => 4, "MAT4" => 16, _ => 1 };
        bool normalized = a.TryGetProperty("normalized", out var value) && value.GetBoolean();
        bool valid = expected switch
        {
            "SCALAR" => (component is 5121 or 5123 or 5125) && !normalized,
            "TIME" or "MAT4" => component == 5126 && !normalized,
            "JOINTS" => (component is 5121 or 5123) && !normalized,
            _ => component == 5126 ? !normalized : normalized && component is 5121 or 5123
        };
        if (!valid)
            throw new InvalidDataException("Invalid component encoding for index or vertex attribute.");
        int stride = Int(view, "byteStride", size * channels);
        int start = Int(view, "byteOffset"), length = view.GetProperty("byteLength").GetInt32(), offset = Int(a, "byteOffset");
        if (count <= 0 || offset < 0 || stride < size * channels || start < 0 || length < 0 || (long)start + length > buffer.Length ||
            (long)offset + (long)(count - 1) * stride + size * channels > length)
            throw new InvalidDataException("glTF accessor exceeds its buffer view.");
        return new VertexData(buffer.Slice(start + offset, length - offset), count, stride, size, channels, component);
    }

    private static uint UInt(ReadOnlyMemory<byte> bytes, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(bytes.Span[offset..]);

    private readonly record struct VertexData(ReadOnlyMemory<byte> Bytes, int Count, int Stride, int Size, int Channels, int Component)
    {
        public Vec3 Vec3(int i) => new(Float(i, 0), Float(i, 1), Float(i, 2));
        public float Float(int i, int channel)
        {
            var value = Bytes.Span[(i * Stride + channel * Size)..];
            return Component switch
            {
                5121 => value[0] / 255f,
                5123 => BinaryPrimitives.ReadUInt16LittleEndian(value) / 65535f,
                _ => BinaryPrimitives.ReadSingleLittleEndian(value)
            };
        }
        public uint Index(int i, int channel = 0)
        {
            var value = Bytes.Span[(i * Stride + channel * Size)..];
            return Component switch { 5121 => value[0], 5123 => BinaryPrimitives.ReadUInt16LittleEndian(value), _ => BinaryPrimitives.ReadUInt32LittleEndian(value) };
        }
    }
}
