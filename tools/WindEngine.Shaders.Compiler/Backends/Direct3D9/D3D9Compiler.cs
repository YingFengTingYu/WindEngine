using System.Buffers.Binary;
using WindEngine.Shaders.Compiler.Spirv;

namespace WindEngine.Shaders.Compiler.Direct3D9
{

    /// <summary>Compiles an inlined WindFX sprite shader to Direct3D 9 tokenized bytecode.</summary>
    public sealed partial class D3D9Compiler
    {
        private readonly bool vertex;
        private readonly int major;
        private readonly ShaderValues<Lane> values = new();
        private readonly Dictionary<int, (Reg Register, int Width)> outputs = [];
        private readonly LiteralPool literals = new();
        private readonly VectorExpressions<Lane> expressions = new();
        private readonly Dictionary<VectorKey<Lane>, Reg> materialized = [];
        private int uniformCount;

        private D3D9Compiler(ShaderStage stage, int shaderModel, HashSet<StructuredFlow.Selection> flatten)
        {
            this.flatten = flatten;
            math = new(this);
            vertex = stage == ShaderStage.Vertex;
            major = shaderModel is 2 or 3 ? shaderModel : throw new ArgumentOutOfRangeException(nameof(shaderModel));
        }

        public static byte[] Compile(ReadOnlySpan<byte> spirv, ShaderStage stage,
            IReadOnlyList<ShaderParameter> parameters, int shaderModel = 3)
        {
            ArgumentNullException.ThrowIfNull(parameters);
            var module = SpirvReader.Read(spirv, stage);
            var graph = module.Blocks.Count > 1 ? StructuredFlow.Build(module) : null;
            // Swizzling, aliasing and folding determine the final coordinate bank.
            // Retry if a conditional TEXLD on r# or a flatten hint requires a
            // branchless selection. Each retry marks at least one more branch.
            HashSet<StructuredFlow.Selection> flatten = [];
            D3D9Compiler compiler;
            int previous;
            do
            {
                previous = flatten.Count;
                compiler = new D3D9Compiler(stage, shaderModel, flatten);
                compiler.Bind(module, parameters);
                compiler.Lower(module, graph);
            } while (flatten.Count != previous);

            return compiler.Encode(!module.HasNoContraction);
        }

        public static void ValidateBinary(ReadOnlySpan<byte> code, ShaderStage stage, string file = "D3D9")
        {
            uint tag = stage switch
            {
                ShaderStage.Vertex => 0xfffe0000u,
                ShaderStage.Fragment => 0xffff0000u,
                _ => throw new ArgumentOutOfRangeException(nameof(stage))
            };
            if (code.Length < 12 || code.Length % 4 != 0 ||
                (BinaryPrimitives.ReadUInt32LittleEndian(code) ^ tag) is not (0x200 or 0x300))
            {
                throw new InvalidDataException($"Invalid D3D9 {stage} shader version in {file}.");
            }

            // Walk instruction boundaries, including FXC comment tokens and DEF literals.
            Stack<Opcode> nesting = new();
            int loops = 0;
            for (int offset = 4; offset < code.Length;)
            {
                uint token = BinaryPrimitives.ReadUInt32LittleEndian(code[offset..]);
                if (token == 0xffff && offset == code.Length - 4 && nesting.Count == 0)
                {
                    return;
                }

                Opcode opcode = (Opcode)(token & 0xffff);
                if (opcode == Opcode.End || (token & 0x80000000) != 0)
                {
                    break;
                }

                int count = opcode == Opcode.Comment ? (int)(token >> 16 & 0x7fff) : (int)(token >> 24 & 15);
                if (count >= (code.Length - offset) / 4)
                {
                    break;
                }

                // Relative addressing and predication can add source words to
                // legacy shaders. DEF, DEFI, DEFB and DCL have fixed lengths.
                int required = opcode switch
                {
                    Opcode.Def or Opcode.DefI => 5,
                    Opcode.If or Opcode.Rep => 1,
                    Opcode.IfC or Opcode.Loop or Opcode.BreakC or Opcode.Dcl or Opcode.DefB => 2,
                    Opcode.Mov or Opcode.Rcp or Opcode.Rsq or Opcode.Exp or Opcode.Log or Opcode.Frc or Opcode.Abs => 2,
                    Opcode.Add or Opcode.Mul or Opcode.Dp3 or Opcode.Dp4 or Opcode.Min or Opcode.Max or
                    Opcode.Slt or Opcode.Sge or Opcode.TexLd or Opcode.TexLdL => 3,
                    Opcode.Cmp or Opcode.Mad => 4,
                    _ => 0
                };
                bool fixedLength = opcode is Opcode.Dcl or Opcode.DefB or Opcode.DefI or Opcode.Def or
                    Opcode.Rep or Opcode.EndRep or Opcode.Else or Opcode.EndIf or Opcode.Break or Opcode.EndLoop;
                if (count < required || fixedLength && count != required)
                {
                    break;
                }

                if (opcode is not (Opcode.Comment or Opcode.DefB or Opcode.DefI or Opcode.Def))
                {
                    for (int i = 1; i <= count; i++)
                    {
                        if ((code[offset + 4 * i + 3] & 0x80) == 0)
                        {
                            throw new InvalidDataException($"Invalid D3D9 parameter token in {file}.");
                        }
                    }
                }
                switch (opcode)
                {
                    case Opcode.Rep or Opcode.Loop:
                        loops++;
                        nesting.Push(opcode);
                        break;
                    case Opcode.If or Opcode.IfC:
                        nesting.Push(opcode);
                        break;
                    case Opcode.EndRep or Opcode.EndLoop:
                        if (!nesting.TryPop(out var start) || start != (opcode == Opcode.EndRep ? Opcode.Rep : Opcode.Loop))
                        {
                            throw new InvalidDataException($"Unbalanced D3D9 loop in {file}.");
                        }

                        loops--;
                        break;
                    case Opcode.Else or Opcode.EndIf:
                        if (!nesting.TryPop(out var branch) || !(branch is Opcode.If or Opcode.IfC ||
                            branch == Opcode.Else && opcode == Opcode.EndIf))
                        {
                            throw new InvalidDataException($"Unbalanced D3D9 selection in {file}.");
                        }

                        if (opcode == Opcode.Else)
                        {
                            nesting.Push(Opcode.Else);
                        }

                        break;
                    case Opcode.Break or Opcode.BreakC when loops == 0:
                        throw new InvalidDataException($"D3D9 break outside loop in {file}.");
                }
                offset += (count + 1) * 4;
            }
            throw new InvalidDataException($"Missing D3D9 END or invalid instruction length in {file}.");
        }

        private Lane Literal(int bits)
        {
            int i = literals.Intern(bits);
            return expressions.Literal(new(new Reg(Bank.Const, uniformCount + i / 4), i % 4), bits);
        }

        private void Bind(ShaderModule module, IReadOnlyList<ShaderParameter> parameters)
        {
            // The driver uploads a full c# register for each numeric WindFX member,
            // even if Slang optimized away the member in this stage.
            Dictionary<string, (int Slot, ShaderParameter Parameter)> slots = new(StringComparer.Ordinal);
            foreach (var parameter in parameters)
            {
                if (parameter.Type == ShaderParameterType.Texture)
                {
                    continue;
                }

                if (parameter.Components == 0 || !slots.TryAdd(parameter.Name, (uniformCount, parameter)))
                {
                    throw new InvalidDataException($"Unsupported or duplicate D3D9 parameter '{parameter.Name}'.");
                }
                uniformCount += (parameter.Components + 3) / 4;
            }

            foreach (var (id, type, storage) in module.Variables)
            {
                int width = module.FloatWidth(type);
                if (storage is 1 or 3)
                {
                    BindStream(id, storage == 1, module.Location(id), width);
                }
                else if (storage == 2 && module.Types[type].Op == Op.TypeStruct)
                {
                    var types = module.Types[type].Args;
                    for (int i = 0; i < types.Length - 1; i++)
                    {
                        if (!module.MemberNames.TryGetValue((type, i), out string? name) ||
                            !slots.TryGetValue(name, out var member) || member.Parameter.Type != module.UniformType(types[i + 1]))
                        {
                            throw new InvalidDataException($"Declare matching D3D9 parameter '{name}'.");
                        }

                        if (member.Parameter.Type == ShaderParameterType.Matrix4x4)
                        {
                            values.BindMatrix(new(id, type, storage), i, module, j => Vector(new Reg(Bank.Const, member.Slot + j), 4));
                        }
                        else
                        {
                            values.Members.Add((id, i), Vector(new Reg(Bank.Const, member.Slot), member.Parameter.Components));
                        }
                    }
                }
                else if (!vertex && storage == 0 && module.IsSampler2D(type))
                {
                    if (!module.Bindings.TryGetValue(id, out int unit) || (uint)unit >= 16 ||
                        module.Spaces.GetValueOrDefault(id) != 0 || values.Samplers.ContainsValue(unit))
                    {
                        throw new InvalidDataException("D3D9 requires unique sampler2D bindings s0 through s15 in space 0.");
                    }

                    if (unit != 0 && !parameters.Any(p => p.Type == ShaderParameterType.Texture && p.Name == module.Names[id]))
                    {
                        throw new InvalidDataException($"Declare sampler '{module.Names[id]}' as a texture.");
                    }

                    values.Samplers.Add(id, unit);
                    Declare(0x90000000, new Reg(Bank.Sampler, unit), 4);
                }
                else
                {
                    throw new InvalidDataException($"Unsupported D3D9 storage class {storage} or resource type.");
                }
            }
            GroupLiterals(module);
            values.BindConstants(module, Literal);
        }

        // Keep the most constrained tuples together in a single DEF. Binding
        // unrelated scalars first can split a matrix operand across registers.
        private void GroupLiterals(ShaderModule module)
        {
            var constants = module.FloatConstants;
            if (constants.Count < 2)
            {
                return;
            }

            foreach (var inst in module.Constants)
            {
                if (inst.Op == Op.ConstantComposite && inst.Args.Length == 6 && inst.Args.Skip(2).All(constants.ContainsKey))
                {
                    foreach (int id in inst.Args.AsSpan(2))
                    {
                        literals.Intern(constants[id]);
                    }
                }
            }
            foreach (var inst in module.Instructions)
            {
                if (inst.Op == Op.FMul && inst.Paired is { } other)
                {
                    Pair(inst.Args[3], other.Args[3]);
                }
            }
            foreach (var inst in module.Constants)
            {
                if (inst.Op == Op.ConstantComposite && inst.Args.Length == 4)
                {
                    Pair(inst.Args[2], inst.Args[3]);
                }
            }

            void Pair(int first, int second)
            {
                if (!constants.TryGetValue(first, out int x) || !constants.TryGetValue(second, out int y))
                {
                    return;
                }
                // ps_2_0 can read xy or wz into the low pair. Reverse the
                // second float2 when only the upper half is free.
                if (!vertex && major == 2 && literals.Count % 4 == 2)
                {
                    (x, y) = (y, x);
                }

                literals.Intern(x);
                literals.Intern(y);
            }
        }

        private void BindStream(int id, bool input, int location, int width)
        {
            if (!vertex && !input)
            {
                if (location is < 0 or > 3 || width != 4)
                {
                    throw new InvalidDataException("D3D9 requires float4 outputs at SV_Target0 through SV_Target3.");
                }

                outputs.Add(id, (new Reg(Bank.ColorOut, location), width));
                return;
            }

            // Stream 0 is POSITION0, TEXCOORD0, COLOR0. Varyings start with
            // TEXCOORD0 since SPIR-V stores SV_Position as a separate builtin.
            int field = vertex && input ? location : location + 1;
            uint usage = field switch
            {
                0 when vertex && width == (input ? 2 : 4) => 0,
                1 when width == 2 => 5,
                2 when width == 4 => 10,
                _ => throw new InvalidDataException($"Unsupported D3D9 sprite location {location} with width {width}.")
            };
            if (input)
            {
                Reg reg = vertex || major == 3 ? new Reg(Bank.Input, location) :
                    new Reg(field == 1 ? Bank.Texture : Bank.Input, 0);
                Declare(!vertex && major == 2 ? 0 : usage, reg, vertex ? 4 : width);
                values.Add(id, Vector(reg, width));
            }
            else
            {
                Reg reg = major == 3 ? new Reg(Bank.Output, field) :
                    new Reg(field switch { 0 => Bank.Position, 1 => Bank.Output, _ => Bank.Attribute }, 0);
                if (major == 3)
                {
                    Declare(usage, reg, width);
                }

                outputs.Add(id, (reg, width));
            }
        }
    }
}
