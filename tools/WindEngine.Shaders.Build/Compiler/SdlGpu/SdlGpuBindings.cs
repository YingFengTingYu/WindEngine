using System.Runtime.InteropServices;
using System.Text;

namespace WindEngine.Build.Shaders;

// Slang's global reflection includes resources optimized out of an individual entry.
// Inspect only the live SPIR-V variables, and rewrite their bindings before generating
// DXIL and Metal so all three formats share the same SDL resource order.
internal sealed class SdlGpuBindings
{
    private sealed class Resource
    {
        internal int Set, Binding;
        internal uint Storage = uint.MaxValue, Type;
    }

    private readonly Dictionary<uint, Resource> resources = [];
    private readonly Dictionary<uint, uint> pointers = [];
    private readonly Dictionary<uint, WindFxParameterType> constantTypes = [];
    private readonly Dictionary<uint, uint[]> structs = [];
    private readonly HashSet<uint> images = [];
    private readonly HashSet<uint> sampledImages = [];
    private readonly HashSet<uint> blocks = [];
    private readonly Dictionary<(uint Block, uint Member), string> names = [];
    private readonly Dictionary<(uint Block, uint Member), int> offsets = [];

    internal static WindFxShader Remap(WindFxShader shader, IReadOnlyList<WindFxSourceParameter> declared)
    {
        byte[] bytes = shader.Data.ToArray();
        Span<uint> words = MemoryMarshal.Cast<byte, uint>(bytes.AsSpan());
        bool compute = shader.Stage == WindFxShaderStage.Compute;
        string entry = compute ? shader.EntryPoint : "main";
        SdlGpuBindings layout = new(bytes, shader.Stage, entry);
        IReadOnlyList<WindFxShaderParameter> parameters = compute ? layout.Compute(words, shader.Parameters)
            : layout.Graphics(words, shader, declared);
        return shader with { Data = bytes, Parameters = parameters, EntryPoint = entry };
    }

    internal static void ValidateSpirv(ReadOnlySpan<byte> code, WindFxShaderStage stage, string? entry = null) =>
        _ = new SdlGpuBindings(code, stage, entry);

    private SdlGpuBindings(ReadOnlySpan<byte> code, WindFxShaderStage stage, string? expectedEntry)
    {
        ReadOnlySpan<uint> words = MemoryMarshal.Cast<byte, uint>(code);
        if ((code.Length & 3) != 0 || words.Length < 5 || words[0] != 0x07230203 || words[1] != 0x00010000)
            throw new InvalidDataException("SDL GPU requires SPIR-V 1.0.");

        bool entry = false;
        for (int position = 5; position < words.Length;)
        {
            int length = (int)(words[position] >> 16);
            if (length == 0 || length > words.Length - position)
                throw new InvalidDataException("Truncated SDL GPU SPIR-V instruction.");
            ReadOnlySpan<uint> op = words.Slice(position, length);
            switch (op[0] & 65535)
            {
                case 6 when length >= 4: // OpMemberName
                    names[(op[1], op[2])] = Encoding.UTF8.GetString(MemoryMarshal.AsBytes(op[3..])).TrimEnd('\0');
                    break;
                case 15 when length >= 4: // OpEntryPoint
                    uint model = stage switch { WindFxShaderStage.Vertex => 0u, WindFxShaderStage.Fragment => 4u, _ => 5u };
                    if (entry || op[1] != model) throw new InvalidDataException($"Expected one SPIR-V {stage} entry point.");
                    ReadOnlySpan<byte> entryName = MemoryMarshal.AsBytes(op[3..]);
                    int end = entryName.IndexOf((byte)0);
                    if (end <= 0 || expectedEntry != null && Encoding.UTF8.GetString(entryName[..end]) != expectedEntry)
                        throw new InvalidDataException($"Invalid SDL GPU {stage} entry point, expected '{expectedEntry}'.");
                    entry = true;
                    break;
                case 21 when length == 4 && op[2] == 32 && op[3] == 1: // OpTypeInt
                    constantTypes[op[1]] = WindFxParameterType.Int;
                    break;
                case 22 when length == 3 && op[2] == 32: // OpTypeFloat
                    constantTypes[op[1]] = WindFxParameterType.Float;
                    break;
                case 23 when length == 4 && constantTypes.TryGetValue(op[2], out var scalar) && scalar == WindFxParameterType.Float:
                    constantTypes[op[1]] = op[3] switch
                    {
                        2 => WindFxParameterType.Vector2, 3 => WindFxParameterType.Vector3, 4 => WindFxParameterType.Vector4,
                        _ => throw new InvalidDataException("Invalid WindFX vector width.")
                    };
                    break;
                case 24 when length == 4 && op[3] == 4 && constantTypes.GetValueOrDefault(op[2]) == WindFxParameterType.Vector4:
                    constantTypes[op[1]] = WindFxParameterType.Matrix4x4;
                    break;
                case 25 when length >= 9 && op[3] == 1 && op[5] == 0 && op[6] == 0: // OpTypeImage 2D
                    images.Add(op[1]);
                    break;
                case 27 when length == 3 && images.Contains(op[2]): // OpTypeSampledImage
                    sampledImages.Add(op[1]);
                    break;
                case 30 when length >= 2: // OpTypeStruct
                    structs[op[1]] = op[2..].ToArray();
                    break;
                case 32 when length == 4: // OpTypePointer
                    pointers[op[1]] = op[3];
                    break;
                case 59 when length >= 4 && resources.TryGetValue(op[2], out var resource): // OpVariable
                    resource.Storage = op[3];
                    resource.Type = pointers.GetValueOrDefault(op[1]);
                    break;
                case 71 when length == 3 && op[2] == 2: // OpDecorate Block
                    blocks.Add(op[1]);
                    break;
                case 71 when length == 4 && op[2] is 33 or 34: // Binding / DescriptorSet
                    if (!resources.TryGetValue(op[1], out var binding))
                        resources[op[1]] = binding = new();
                    if (op[2] == 33) binding.Binding = position + 3;
                    else binding.Set = position + 3;
                    break;
                case 72 when length == 5 && op[3] == 35: // OpMemberDecorate Offset
                    offsets[(op[1], op[2])] = checked((int)op[4]);
                    break;
            }
            position += length;
        }

        if (!entry || resources.Values.Any(r => r.Set == 0 || r.Binding == 0 || r.Type == 0))
            throw new InvalidDataException("Incomplete SDL GPU SPIR-V entry point or binding.");
    }

    private List<WindFxShaderParameter> Graphics(Span<uint> words, WindFxShader shader, IReadOnlyList<WindFxSourceParameter> declared)
    {
        bool vertex = shader.Stage == WindFxShaderStage.Vertex;
        List<WindFxShaderParameter> result = [];
        HashSet<int> slots = [];
        uint block = 0;
        foreach (Resource resource in resources.Values)
        {
            ref uint set = ref words[resource.Set];
            ref uint binding = ref words[resource.Binding];
            if (set != 0) throw new NotSupportedException("WindFX graphics resources must use space zero.");
            if (resource.Storage == 2 && blocks.Contains(resource.Type))
            {
                if (block != 0) throw new NotSupportedException("WindFX uses one constant block per stage.");
                block = resource.Type;
                set = vertex ? 1u : 3u;
                binding = 0;
                result.Add(new() { Name = "$Constants", Type = WindFxParameterType.ConstantBuffer, Space = (int)set, Binding = 0 });
            }
            else if (resource.Storage == 0 && sampledImages.Contains(resource.Type) && !vertex && binding < 16)
            {
                int slot = (int)binding;
                if (!slots.Add(slot)) throw new InvalidDataException("Duplicate WindFX texture binding.");
                var texture = shader.Parameters.SingleOrDefault(p => p.Type == WindFxParameterType.Texture && p.Space == 0 && p.Binding == slot)
                    ?? throw new InvalidDataException($"Missing Slang sampler at slot {slot}.");
                if (slot != 0 && !declared.Any(p => p.Type == WindFxParameterType.Texture && p.Name == texture.Name))
                    throw new InvalidDataException($"Declare sampler '{texture.Name}' as a WindFX texture.");
                result.Add(texture);
                set = 2;
                binding = (uint)slots.Count - 1;
            }
            else throw new NotSupportedException("Expected a combined fragment sampler in slots 0-15 or a constant buffer.");
        }

        if (block != 0)
        {
            // Keep declaration order for the WindFX snapshot. Record the actual std140
            // destination of each member, including padding before vectors and matrices.
            if (!structs.TryGetValue(block, out var types)) throw new InvalidDataException("Missing SDL GPU constant block.");
            Dictionary<string, (int Offset, WindFxParameterType Type)> members = new(StringComparer.Ordinal);
            for (uint i = 0; i < types.Length; i++)
            {
                var key = (block, i);
                if (!names.TryGetValue(key, out string? name) || !offsets.TryGetValue(key, out int offset) ||
                    !constantTypes.TryGetValue(types[i], out var type) || !members.TryAdd(name, (offset, type)))
                    throw new InvalidDataException($"Unsupported SDL GPU constant member {i} in SPIR-V block {block}.");
            }
            foreach (var p in declared)
            {
                int size = RenderEffectParameterLayout.GetComponentCount(p.Type) * sizeof(float);
                if (size == 0) continue;
                int offset = -1;
                if (members.Remove(p.Name, out var member))
                {
                    if (member.Type != p.Type) throw new InvalidDataException($"Declare matching SDL GPU parameter '{p.Name}'.");
                    offset = member.Offset;
                }
                if (offset > RenderEffectParameterLayout.MaxFloatConstants * sizeof(float) - size)
                    throw new NotSupportedException($"SDL GPU constant '{p.Name}' exceeds the WindFX constant buffer.");
                result.Add(new() { Name = p.Name, Type = p.Type, Semantic = p.Semantic, Offset = offset, Size = size });
            }
            if (members.Count != 0)
                throw new InvalidDataException($"Missing WindFX constant declarations for {string.Join(", ", members.Keys)}.");
        }
        return result;
    }

    private WindFxShaderParameter[] Compute(Span<uint> words, IReadOnlyList<WindFxShaderParameter> parameters)
    {
        // Compute passes may share a source file. Allocate slots only for the
        // resources retained by the optimizer for this particular entry point.
        HashSet<(int Space, int Binding)> active = [];
        foreach (var r in resources.Values)
            active.Add(((int)words[r.Set], (int)words[r.Binding]));
        parameters = parameters.Where(p => active.Contains((p.Space, p.Binding))).ToArray();
        Dictionary<(int Space, int Binding), WindFxShaderParameter> layout = [];
        WindFxShaderParameter[] mapped = new WindFxShaderParameter[parameters.Count];
        int textures = parameters.Count(p => p.Type == WindFxParameterType.StorageImageRgba8);
        int reads = 0, writes = 0, images = 0, uniforms = 0;
        for (int i = 0; i < parameters.Count; i++)
        {
            var p = parameters[i];
            (int set, int binding) = p.Type switch
            {
                WindFxParameterType.StorageBuffer => (0, reads++),
                WindFxParameterType.StorageImageRgba8 => (1, images++),
                WindFxParameterType.ReadWriteStorageBuffer => (1, textures + writes++),
                WindFxParameterType.ConstantBuffer => (2, uniforms++),
                _ => throw new NotSupportedException($"Unsupported compute parameter '{p.Name}'.")
            };
            mapped[i] = p with { Space = set, Binding = binding };
            if (!layout.TryAdd((p.Space, p.Binding), mapped[i]))
                throw new InvalidDataException($"Duplicate compute binding for '{p.Name}'.");
        }
        if (reads > 8 || images > 8 || writes > 8 || uniforms > 4)
            throw new NotSupportedException("Too many SDL GPU compute bindings.");

        foreach (Resource resource in resources.Values)
        {
            ref uint set = ref words[resource.Set];
            ref uint binding = ref words[resource.Binding];
            if (!layout.Remove(((int)set, (int)binding), out var p))
                throw new InvalidDataException("Missing WindFX compute binding.");
            set = (uint)p.Space;
            binding = (uint)p.Binding;
        }
        if (layout.Count != 0)
            throw new InvalidDataException($"Unused compute resource '{layout.Values.First().Name}' in this entry point.");
        return mapped;
    }
}
