using WindEngine.Graphics.Rendering;
using System.Numerics;
using Vec3 = System.Numerics.Vector3;

namespace WindEngine.Build;

public sealed class StaticModelBuildPlugin : IResourceBuildPlugin
{
    public void Register(IResourceCompilerRegistry registry)
    {
        registry.Register(new StaticModelCompiler());
        registry.Register(new SkinnedModelCompiler());
    }
}

internal sealed class StaticModelCompiler : IResourceCompiler, IResourceBuildInputs
{
    public IEnumerable<string> GetAdditionalInputs(ResourceBuildInput input) => GltfModelImporter.GetBuffers(input.SourceFile);

    public string Type => StaticModelFormat.Type;
    public int FormatVersion => StaticModelFormat.Version;
    public string CSharpType => "global::WindEngine.StaticModel";

    public CompiledResource Compile(ResourceBuildInput input)
    {
        StaticModelSource model = GltfModelImporter.Read(input.SourceFile, input.Properties);
        if (model.Materials.Length == 0 || model.Primitives.Length == 0 || model.Instances.Length == 0)
            throw new InvalidDataException("A static model must contain materials, geometry and instances.");

        using MemoryStream stream = new();
        using BinaryWriter writer = new(stream, StaticModelFormat.Utf8, leaveOpen: true);
        writer.Write(StaticModelFormat.Magic);
        writer.Write(FormatVersion);
        writer.Write(model.Materials.Length);
        writer.Write(model.Primitives.Length);
        writer.Write(model.Instances.Length);
        HashSet<string> dependencies = new(StringComparer.Ordinal);

        foreach (ModelSourceMaterial material in model.Materials)
        {
            WriteMaterial(writer, material, dependencies);
        }

        foreach (ModelSourcePrimitive primitive in model.Primitives)
        {
            MeshVertex3D.Validate(primitive.Vertices, primitive.Indices);
            if ((uint)primitive.Material >= (uint)model.Materials.Length)
                throw new InvalidDataException("A primitive refers to an unknown material.");
            writer.Write(primitive.Material);
            writer.Write(primitive.Vertices.Length);
            writer.Write(primitive.Indices.Length);
            foreach (MeshVertex3D vertex in primitive.Vertices)
            {
                WriteVertex(writer, vertex);
            }
            foreach (uint index in primitive.Indices)
            {
                if (primitive.Vertices.Length <= 65536) writer.Write((ushort)index);
                else writer.Write(index);
            }
        }

        Vec3 minimum = new(float.PositiveInfinity), maximum = new(float.NegativeInfinity);
        foreach (ModelSourceInstance instance in model.Instances)
        {
            if ((uint)instance.Primitive >= (uint)model.Primitives.Length)
                throw new InvalidDataException("A model instance refers to an unknown primitive.");
            WriteText(writer, instance.Name);
            writer.Write(instance.Primitive);
            Matrix4x4 m = instance.WorldTransform;
            if (m.M14 != 0 || m.M24 != 0 || m.M34 != 0 || m.M44 != 1)
                throw new InvalidDataException("A model instance requires an affine world transform.");
            WriteVector(writer, new(m.M11, m.M12, m.M13));
            WriteVector(writer, new(m.M21, m.M22, m.M23));
            WriteVector(writer, new(m.M31, m.M32, m.M33));
            WriteVector(writer, m.Translation);
            ModelSourcePrimitive primitive = model.Primitives[instance.Primitive];
            foreach (uint index in primitive.Indices)
            {
                Vec3 world = Vec3.Transform(primitive.Vertices[index].Position, m);
                if (!StaticModelFormat.IsFinite(world)) throw new InvalidDataException("Invalid transformed model bounds.");
                minimum = Vec3.Min(minimum, world);
                maximum = Vec3.Max(maximum, world);
            }
        }
        WriteVector(writer, minimum);
        WriteVector(writer, maximum);
        return new(input.Id, input.Group, Type, FormatVersion, stream.ToArray(), input.Properties, dependencies.Order(StringComparer.Ordinal).ToArray());
    }

    internal static void WriteMaterial(BinaryWriter writer, ModelSourceMaterial material, HashSet<string> dependencies)
    {
        if (!StaticModelFormat.IsColor(material.Tint) || !MeshMaterial3D.IsValidThreshold(material.AlphaCutoff))
            throw new InvalidDataException("Invalid static model material color or alpha cutoff.");
        if (material.TextureId != null)
        {
            _ = StaticModelFormat.ResolveTexture("model", material.TextureId);
            dependencies.Add(material.TextureId);
        }
        WriteText(writer, material.TextureId);
        writer.Write(material.Tint.X); writer.Write(material.Tint.Y); writer.Write(material.Tint.Z); writer.Write(material.Tint.W);
        writer.Write(material.AlphaCutoff);
    }

    internal static void WriteVertex(BinaryWriter writer, MeshVertex3D vertex)
    {
        if (!StaticModelFormat.IsFinite(vertex.Position) || !StaticModelFormat.IsFinite(vertex.Normal) ||
            !StaticModelFormat.IsFinite(vertex.TexCoord) || !StaticModelFormat.IsColor(vertex.Color))
            throw new InvalidDataException("Invalid static model vertex.");
        WriteVector(writer, vertex.Position);
        WriteVector(writer, vertex.Normal);
        writer.Write(vertex.TexCoord.X); writer.Write(vertex.TexCoord.Y);
        writer.Write(ToByte(vertex.Color.X)); writer.Write(ToByte(vertex.Color.Y));
        writer.Write(ToByte(vertex.Color.Z)); writer.Write(ToByte(vertex.Color.W));
    }

    internal static void WriteText(BinaryWriter writer, string text)
    {
        byte[] bytes = StaticModelFormat.Utf8.GetBytes(text ?? string.Empty);
        writer.Write(bytes.Length);
        writer.Write(bytes);
    }

    private static byte ToByte(float value) => (byte)MathF.Round(value * 255);

    private static void WriteVector(BinaryWriter writer, Vec3 value)
    {
        writer.Write(value.X); writer.Write(value.Y); writer.Write(value.Z);
    }
}
