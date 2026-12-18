namespace WindEngine.Shaders.Compiler
{

    // Track aliases at component granularity. Combining vectors or taking a swizzle
    // does not need a move until a target instruction requires contiguous lanes.
    internal sealed partial class ShaderValues<T> where T : struct
    {
        private readonly Dictionary<int, T[]> values = [];
        private readonly Dictionary<int, int> indices = [];
        internal readonly Dictionary<int, int> Samplers = [];
        internal readonly Dictionary<(int, int), T[]> Members = [];

        private Func<int, T>? literal;
        private readonly HashSet<int> unsigned = [];
        internal T[] this[int id]
        {
            get
            {
                if (values.TryGetValue(id, out var value))
                {
                    return value;
                }
                // Both legacy chips use float ALUs. Only materialize small integer
                // literals when used in arithmetic, never for structural indices.
                if (indices.TryGetValue(id, out int number) && literal != null)
                {
                    if (number is < -16777216 or > 16777216 || number < 0 && unsigned.Contains(id))
                    {
                        throw new InvalidDataException("Integer literal exceeds exact float32 precision.");
                    }

                    return values[id] = [literal(BitConverter.SingleToInt32Bits(number))];
                }
                throw new InvalidDataException($"Unknown SPIR-V value %{id}.");
            }
        }

        internal void Replace(int id, T[] value) => values[id] = value;
        internal void Add(int id, T[] value)
        {
            if (value.Length is < 1 or > 4 || !values.TryAdd(id, value))
            {
                throw new InvalidDataException($"Invalid SPIR-V vector or duplicate value %{id}.");
            }
        }

        internal void BindConstants(ShaderModule module, Func<int, T> literal)
        {
            this.literal = literal;
            foreach (var (id, type) in module.Types)
            {
                if (type.Op == Op.TypeMatrix)
                {
                    matrixTypes.Add(id);
                }
            }

            foreach (var (op, a) in module.Constants)
            {
                if (op == Op.ConstantComposite)
                {
                    Construct(a);
                }
                else if (op is Op.Constant or Op.ConstantNull && module.Types.TryGetValue(a[0], out var type) && type.Op == Op.TypeInt)
                {
                    indices.Add(a[1], op == Op.ConstantNull ? 0 : a[2]);
                    if (module.Types[a[0]].Args[2] == 0)
                    {
                        unsigned.Add(a[1]);
                    }
                }
                else if (op is Op.Undef or Op.ConstantNull)
                {
                    // Slang can leave dead lanes undefined, including inside a
                    // constant vector. Choose zero for numeric values only.
                    if (!module.Widths.TryGetValue(a[0], out int width) ||
                        width > 1 && module.Widths.GetValueOrDefault(module.Types[a[0]].Args[1]) != 1)
                    {
                        throw new InvalidDataException($"Unsupported SPIR-V Op{op} type.");
                    }

                    Add(a[1], Enumerable.Repeat(literal(0), width).ToArray());
                }
                else
                {
                    Add(a[1], [literal(op == Op.Constant ? a[2] : op == Op.ConstantTrue ? 0x3f800000 : 0)]);
                }
            }
        }

        private void Construct(int[] a)
        {
            if (matrixTypes.Contains(a[0]))
            {
                matrices.Add(a[1], a.Skip(2).Select(id => this[id]).ToArray());
            }
            else
            {
                Add(a[1], a.Skip(2).SelectMany(id => this[id]).ToArray());
            }
        }

        private int Index(int id) => indices.TryGetValue(id, out int index) ? index :
            throw new InvalidDataException("Expected a constant SPIR-V member index.");

        private static T Component(T[] value, int index) => (uint)index < value.Length ? value[index] :
            throw new InvalidDataException("SPIR-V vector component out of range.");

        internal bool TryAlias(Op op, int[] a)
        {
            switch (op)
            {
                case Op.Load or Op.CopyObject when Samplers.TryGetValue(a[2], out int slot):
                    Samplers.Add(a[1], slot);
                    break;
                case Op.Load or Op.CopyObject when matrices.TryGetValue(a[2], out var matrix):
                    matrices.Add(a[1], matrix);
                    break;
                case Op.Load or Op.CopyObject or Op.ConvertSToF or Op.ConvertUToF:
                    Add(a[1], this[a[2]]);
                    break;
                case Op.AccessChain when a.Length is >= 4 and <= 6 && matrixMembers.TryGetValue((a[2], Index(a[3])), out var columns):
                    if (a.Length == 4)
                    {
                        matrices.Add(a[1], columns);
                    }
                    else
                    {
                        ExtractColumn(a[1], columns, Index(a[4]), a.Length == 6 ? Index(a[5]) : null);
                    }

                    break;
                case Op.AccessChain when a.Length is 4 or 5:
                    if (!Members.TryGetValue((a[2], Index(a[3])), out var member))
                    {
                        throw new InvalidDataException("Unknown SPIR-V uniform member.");
                    }

                    Add(a[1], a.Length == 4 ? member : [Component(member, Index(a[4]))]);
                    break;
                case Op.CompositeConstruct:
                    Construct(a);
                    break;
                case Op.CompositeExtract when a.Length is 4 or 5 && matrices.TryGetValue(a[2], out var source):
                    ExtractColumn(a[1], source, a[3], a.Length == 5 ? a[4] : null);
                    break;
                case Op.Transpose:
                    matrices.Add(a[1], Transpose(matrices[a[2]]));
                    break;
                case Op.CompositeExtract when a.Length == 4:
                    Add(a[1], [Component(this[a[2]], a[3])]);
                    break;
                case Op.CompositeInsert when a.Length == 5:
                    var copy = this[a[3]].ToArray();
                    if ((uint)a[4] >= copy.Length || this[a[2]].Length != 1)
                    {
                        throw new InvalidDataException("Invalid SPIR-V component insertion.");
                    }

                    copy[a[4]] = this[a[2]][0];
                    Add(a[1], copy);
                    break;
                case Op.VectorShuffle:
                    var lanes = this[a[2]].Concat(this[a[3]]).ToArray();
                    // 0xffffffff denotes an undefined shuffle component.
                    Add(a[1], a.Skip(4).Select(i => i == -1 ? literal!(0) : Component(lanes, i)).ToArray());
                    break;
                default: return false;
            }
            return true;
        }
    }
}
