namespace WindEngine.Shaders.Compiler
{
    internal readonly record struct Variable(int Id, int Type, int Storage);

    internal sealed class BasicBlock(int label)
    {
        internal int Label { get; } = label;
        internal List<Instruction> Instructions { get; } = [];
        internal int[] Successors { get; set; } = [];
    }

    // Single-entry SSA, retaining the source IDs. Physical registers, semantics and
    // instruction selection belong to the backend, never to the reader.
    internal sealed class ShaderModule(ShaderStage stage)
    {
        internal ShaderStage Stage { get; } = stage;
        internal int Glsl { get; set; }
        // The lowering passes can share intermediate operations between IDs.
        // Preserve the strictest contraction requirement across the whole stage.
        internal bool HasNoContraction { get; set; }
        internal Dictionary<int, Instruction> Types { get; } = [];
        internal Dictionary<int, int> Widths { get; } = [];
        internal Dictionary<int, string> Names { get; } = [];
        internal Dictionary<(int Type, int Member), string> MemberNames { get; } = [];
        internal HashSet<(int Type, int Member)> RowMajor { get; } = [];
        internal Dictionary<int, int> Locations { get; } = [];
        internal Dictionary<int, int> Builtins { get; } = [];
        internal Dictionary<int, int> Bindings { get; } = [];
        internal Dictionary<int, int> Spaces { get; } = [];
        internal List<Variable> Variables { get; } = [];
        internal List<Instruction> Constants { get; } = [];
        internal Dictionary<int, int> FloatConstants { get; } = [];
        internal List<BasicBlock> Blocks { get; } = [];

        internal int Location(int id) =>
            Builtins.TryGetValue(id, out int builtin) ? -1 - builtin :
            Locations.TryGetValue(id, out int location) ? location :
            throw new InvalidDataException($"Missing SPIR-V location on %{id}.");

        internal int FloatWidth(int type)
        {
            if (!Types.TryGetValue(type, out var value))
            {
                return 0;
            }

            if (value.Op == Op.TypeFloat)
            {
                return 1;
            }

            return value.Op == Op.TypeVector && Types.TryGetValue(value.Args[1], out var component) &&
                            component.Op == Op.TypeFloat ? value.Args[2] : 0;
        }

        internal ShaderParameterType UniformType(int type)
        {
            if (!Types.TryGetValue(type, out var value))
            {
                return ShaderParameterType.Other;
            }

            return value.Op switch
            {
                Op.TypeMatrix when value.Args[2] == 4 && FloatWidth(value.Args[1]) == 4 => ShaderParameterType.Matrix4x4,
                Op.TypeInt when value.Args[1] == 32 && value.Args[2] == 1 => ShaderParameterType.Int,
                _ => FloatWidth(type) switch
                {
                    1 => ShaderParameterType.Float,
                    2 => ShaderParameterType.Vector2,
                    3 => ShaderParameterType.Vector3,
                    4 => ShaderParameterType.Vector4,
                    _ => ShaderParameterType.Other
                }
            };
        }

        internal bool IsSampler2D(int type) => Types[type].Op == Op.TypeSampledImage &&
            Types.TryGetValue(Types[type].Args[1], out var image) && image.Op == Op.TypeImage &&
            image.Args is [_, _, 1, _, 0, 0, ..];

        internal IEnumerable<Instruction> Instructions => Blocks.SelectMany(block => block.Instructions);
    }
}
