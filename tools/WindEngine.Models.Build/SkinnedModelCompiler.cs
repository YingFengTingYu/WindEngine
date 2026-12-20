using System.Numerics;
using System.Text.Json;
using Vec3 = System.Numerics.Vector3;

namespace WindEngine.Build;

internal sealed class SkinnedModelCompiler : IResourceCompiler, IResourceBuildInputs
{
    public IEnumerable<string> GetAdditionalInputs(ResourceBuildInput input) => GltfModelImporter.GetBuffers(input.SourceFile);

    public string Type => SkinnedModelFormat.Type;
    public int FormatVersion => SkinnedModelFormat.Version;
    public string CSharpType => "global::WindEngine.SkinnedModel";

    public CompiledResource Compile(ResourceBuildInput input) => GltfModelImporter.CompileSkin(input, Type, FormatVersion);
}

internal sealed partial class GltfModelImporter
{
    private readonly record struct RigNode(int Source, int Parent);
    private readonly record struct Palette(int[] Nodes, VertexData InverseBind);
    private readonly record struct RigPrimitive(ModelSourcePrimitive Mesh, Palette Palette, VertexData Joints, VertexData Weights);
    private readonly record struct Track(int Node, byte Property, byte Interpolation, VertexData Times, VertexData Values);
    private readonly record struct Clip(string Name, float Duration, Track[] Tracks);

    internal static CompiledResource CompileSkin(ResourceBuildInput input, string type, int version) =>
        ReadDocument(input.SourceFile, input.Properties, importer => importer.CompileSkinScene(input, type, version));

    private CompiledResource CompileSkinScene(ResourceBuildInput input, string type, int version)
    {
        JsonElement nodes = root.GetProperty("nodes");
        var order = new List<RigNode>();
        var indices = new Dictionary<int, int>();
        var pending = new Stack<RigNode>();
        void Push(JsonElement children, int parent)
        {
            for (int i = children.GetArrayLength() - 1; i >= 0; --i)
                pending.Push(new(children[i].GetInt32(), parent));
        }
        Push(root.GetProperty("scenes")[Int(root, "scene")].GetProperty("nodes"), -1);
        while (pending.TryPop(out RigNode entry))
        {
            int index = order.Count;
            if ((uint)entry.Source >= (uint)nodes.GetArrayLength() || !indices.TryAdd(entry.Source, index))
                throw new InvalidDataException("Invalid or repeated glTF rig node.");
            order.Add(entry);
            if (nodes[entry.Source].TryGetProperty("children", out var children)) Push(children, index);
        }

        var palettes = new Dictionary<int, Palette>();
        var geometry = new List<RigPrimitive>();
        foreach (RigNode entry in order)
        {
            var node = nodes[entry.Source];
            if (!node.TryGetProperty("mesh", out var meshId)) continue;
            if (!node.TryGetProperty("skin", out var skinId))
                throw new NotSupportedException("wind.skinnedModel requires each mesh in the scene to have a skin.");
            int skin = skinId.GetInt32();
            if (!palettes.TryGetValue(skin, out var palette))
                palettes.Add(skin, palette = ReadPalette(skin, indices));
            int mesh = meshId.GetInt32();
            int[] parts = ReadMesh(mesh);
            var elements = root.GetProperty("meshes")[mesh].GetProperty("primitives");
            for (int i = 0; i < parts.Length; i++)
            {
                var part = primitives[parts[i]];
                var attrs = elements[i].GetProperty("attributes");
                if (attrs.TryGetProperty("JOINTS_1", out _) || attrs.TryGetProperty("WEIGHTS_1", out _))
                    throw new NotSupportedException("Skinned meshes support up to four influences per vertex.");
                var joints = Attribute(attrs, "JOINTS_0", "JOINTS", part.Vertices.Length);
                var weights = Attribute(attrs, "WEIGHTS_0", "VEC4", part.Vertices.Length);
                if (joints.Count == 0 || weights.Count == 0) throw new InvalidDataException("Missing skin vertex attributes.");
                geometry.Add(new(part, palette, joints, weights));
            }
        }
        if (geometry.Count == 0) throw new InvalidDataException("The scene contains no skinned meshes.");
        Clip[] clips = ReadClips(indices);
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, StaticModelFormat.Utf8, leaveOpen: true);
        writer.Write(SkinnedModelFormat.Magic);
        writer.Write(version);
        writer.Write(order.Count); writer.Write(compiledMaterials.Count); writer.Write(geometry.Count); writer.Write(clips.Length);
        foreach (RigNode entry in order) WriteRest(writer, nodes[entry.Source], entry);
        var dependencies = new HashSet<string>(StringComparer.Ordinal);
        foreach (var material in compiledMaterials) StaticModelCompiler.WriteMaterial(writer, material, dependencies);
        foreach (var part in geometry) WriteRigPrimitive(writer, part);
        foreach (var clip in clips)
        {
            StaticModelCompiler.WriteText(writer, clip.Name);
            writer.Write(clip.Duration); writer.Write(clip.Tracks.Length);
            foreach (var track in clip.Tracks)
            {
                writer.Write(track.Node); writer.Write(track.Property); writer.Write(track.Interpolation); writer.Write(track.Times.Count);
                for (int i = 0; i < track.Times.Count; i++)
                {
                    writer.Write(track.Times.Float(i, 0));
                    for (int c = 0; c < track.Values.Channels; c++) writer.Write(track.Values.Float(i, c));
                }
            }
        }
        return new(input.Id, input.Group, type, version, stream.ToArray(), input.Properties, dependencies.Order(StringComparer.Ordinal).ToArray());
    }

    private Palette ReadPalette(int skin, Dictionary<int, int> nodeIndices)
    {
        JsonElement def = root.GetProperty("skins")[skin];
        var joints = def.GetProperty("joints");
        int[] nodes = new int[joints.GetArrayLength()];
        if (nodes.Length is 0 or > 65536) throw new InvalidDataException("Invalid skin palette size.");
        var seen = new HashSet<int>();
        for (int i = 0; i < nodes.Length; i++)
            if (!nodeIndices.TryGetValue(joints[i].GetInt32(), out nodes[i]) || !seen.Add(nodes[i]))
                throw new InvalidDataException("Skin joint must name a unique node in the selected scene.");
        VertexData inverseBind = default;
        if (def.TryGetProperty("inverseBindMatrices", out var bind))
        {
            inverseBind = Accessor(bind.GetInt32(), "MAT4");
            if (inverseBind.Count != nodes.Length) throw new InvalidDataException("Inverse bind matrix count differs from joint count.");
        }
        return new(nodes, inverseBind);
    }

    private static void WriteRest(BinaryWriter writer, JsonElement node, RigNode entry)
    {
        Vec3 position, scale;
        Quaternion rotation;
        if (node.TryGetProperty("matrix", out _))
        {
            Matrix4x4 matrix = NodeTransform(node);
            if (!Matrix4x4.Decompose(matrix, out scale, out rotation, out position))
                throw new NotSupportedException("Skinned scene nodes require a decomposable TRS.");
        }
        else
        {
            static Vec3 Triple(JsonElement v) => new(v[0].GetSingle(), v[1].GetSingle(), v[2].GetSingle());
            position = node.TryGetProperty("translation", out var p) ? Triple(p) : Vec3.Zero;
            scale = node.TryGetProperty("scale", out var s) ? Triple(s) : Vec3.One;
            rotation = node.TryGetProperty("rotation", out var q)
                ? new(q[0].GetSingle(), q[1].GetSingle(), q[2].GetSingle(), q[3].GetSingle()) : Quaternion.Identity;
        }
        if (!StaticModelFormat.IsFinite(position) || !StaticModelFormat.IsFinite(scale) || !ValidRotation(rotation.LengthSquared()))
            throw new InvalidDataException("Invalid joint rest transform.");
        StaticModelCompiler.WriteText(writer, node.TryGetProperty("name", out var name) ? name.GetString() : $"Node{entry.Source}");
        writer.Write(entry.Parent);
        writer.Write(position.X); writer.Write(position.Y); writer.Write(position.Z);
        writer.Write(rotation.X); writer.Write(rotation.Y); writer.Write(rotation.Z); writer.Write(rotation.W);
        writer.Write(scale.X); writer.Write(scale.Y); writer.Write(scale.Z);
    }

    private static void WriteRigPrimitive(BinaryWriter writer, RigPrimitive part)
    {
        writer.Write(part.Mesh.Material);
        writer.Write(part.Palette.Nodes.Length);
        for (int i = 0; i < part.Palette.Nodes.Length; i++)
        {
            writer.Write(part.Palette.Nodes[i]);
            for (int c = 0; c < 16; c++)
            {
                // glTF column-major storage is System.Numerics row-major storage for the transposed transform.
                float v = part.Palette.InverseBind.Count == 0 ? (c % 5 == 0 ? 1f : 0f) : part.Palette.InverseBind.Float(i, c);
                if (!float.IsFinite(v)) throw new InvalidDataException("Nonfinite inverse bind matrix.");
                writer.Write(v);
            }
        }
        writer.Write(part.Mesh.Vertices.Length); writer.Write(part.Mesh.Indices.Length);
        for (int i = 0; i < part.Mesh.Vertices.Length; i++)
        {
            StaticModelCompiler.WriteVertex(writer, part.Mesh.Vertices[i]);
            float sum = 0;
            for (int c = 0; c < 4; c++)
            {
                uint joint = part.Joints.Index(i, c);
                float weight = part.Weights.Float(i, c);
                if (joint >= part.Palette.Nodes.Length || !float.IsFinite(weight) || weight < 0 || weight > 1)
                    throw new InvalidDataException("Invalid joint or skin weight.");
                writer.Write((ushort)joint);
                sum += weight;
            }
            if (MathF.Abs(1f - sum) > .005f) throw new InvalidDataException("Skin vertex weights must sum to one.");
            for (int c = 0; c < 4; c++) writer.Write(part.Weights.Float(i, c) / sum);
        }
        foreach (uint index in part.Mesh.Indices) writer.Write(index);
    }

    private Clip[] ReadClips(Dictionary<int, int> nodeIndices)
    {
        if (!root.TryGetProperty("animations", out var animations)) return [];
        var clips = new Clip[animations.GetArrayLength()];
        var names = new HashSet<string>(StringComparer.Ordinal);
        for (int a = 0; a < clips.Length; a++)
        {
            JsonElement anim = animations[a], samplers = anim.GetProperty("samplers"), channels = anim.GetProperty("channels");
            var tracks = new Track[channels.GetArrayLength()];
            string name = anim.TryGetProperty("name", out var n) ? n.GetString() : $"Animation{a}";
            if (string.IsNullOrWhiteSpace(name) || !names.Add(name)) throw new InvalidDataException("Expected unique animation clip names.");
            var targets = new HashSet<(int, byte)>();
            float duration = 0;
            for (int i = 0; i < tracks.Length; i++)
            {
                var channel = channels[i];
                var sampler = samplers[channel.GetProperty("sampler").GetInt32()];
                var target = channel.GetProperty("target");
                if (!nodeIndices.TryGetValue(target.GetProperty("node").GetInt32(), out int node))
                    throw new InvalidDataException("Animation targets a node outside the scene.");
                byte property = target.GetProperty("path").GetString() switch {
                    "translation" => 0, "rotation" => 1, "scale" => 2, _ => throw new NotSupportedException("Expected TRS animation target.")
                };
                if (!targets.Add((node, property))) throw new InvalidDataException("Duplicate animation channel.");
                byte interpolation = (sampler.TryGetProperty("interpolation", out var ip) ? ip.GetString() : "LINEAR") switch {
                    "LINEAR" => 0, "STEP" => 1, _ => throw new NotSupportedException("Resample curves as LINEAR or STEP before import.")
                };
                var times = Accessor(sampler.GetProperty("input").GetInt32(), "TIME");
                var values = Accessor(sampler.GetProperty("output").GetInt32(), property == 1 ? "VEC4" : "VEC3");
                if (times.Count != values.Count || values.Component != 5126) throw new InvalidDataException("Invalid animation key values.");
                float prev = -1;
                for (int k = 0; k < times.Count; k++)
                {
                    float t = times.Float(k, 0);
                    if (!float.IsFinite(t) || t < 0 || t <= prev) throw new InvalidDataException("Expected increasing, nonnegative animation key times.");
                    prev = t;
                    Vec3 v = values.Vec3(k);
                    if (!StaticModelFormat.IsFinite(v) || (property == 1 && !ValidRotation(v.LengthSquared() + MathF.Pow(values.Float(k, 3), 2))))
                        throw new InvalidDataException("Invalid animation key transform.");
                }
                duration = MathF.Max(duration, prev);
                tracks[i] = new(node, property, interpolation, times, values);
            }
            if (duration == 0) throw new InvalidDataException("Animation clips require positive duration.");
            clips[a] = new(name, duration, tracks);
        }
        return clips;
    }

    private static bool ValidRotation(float lengthSquared) => float.IsFinite(lengthSquared) && MathF.Abs(lengthSquared - 1) < .002f;
}
