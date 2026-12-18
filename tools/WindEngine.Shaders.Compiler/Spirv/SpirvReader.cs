using System.Runtime.InteropServices;
using System.Text;

namespace WindEngine.Shaders.Compiler.Spirv
{
    internal static class SpirvReader
    {
        private static string Text(int[] args, int start)
        {
            ReadOnlySpan<byte> bytes = MemoryMarshal.AsBytes(args.AsSpan(start));
            int end = bytes.IndexOf((byte)0);
            if (end < 0)
            {
                throw new InvalidDataException("Unterminated SPIR-V string.");
            }

            return Encoding.UTF8.GetString(bytes[..end]);
        }

        internal static ShaderModule Read(ReadOnlySpan<byte> spirv, ShaderStage stage)
        {
            if (stage is not (ShaderStage.Vertex or ShaderStage.Fragment))
            {
                throw new ArgumentOutOfRangeException(nameof(stage));
            }

            ReadOnlySpan<int> source = MemoryMarshal.Cast<byte, int>(spirv);
            if (source.Length < 5 || source[0] != 0x07230203 || spirv.Length % 4 != 0 || source[3] <= 0)
            {
                throw new InvalidDataException("Expected a SPIR-V module from Slang.");
            }

            ShaderModule module = new(stage);
            bool inFunction = false;
            int entry = 0, function = 0;
            BasicBlock? block = null;
            for (int i = 5; i < source.Length;)
            {
                int count = source[i] >>> 16;
                Op op = (Op)(source[i] & 65535);
                if (count < 1 || count > source.Length - i || count - 1 < MinOperands(op))
                {
                    throw new InvalidDataException($"Truncated SPIR-V instruction Op{op} at word {i}.");
                }

                if (op is Op.Undef or Op.ConstantNull && count != 3)
                {
                    throw new InvalidDataException($"Invalid SPIR-V Op{op} at word {i}.");
                }

                int[] a = source.Slice(i + 1, count - 1).ToArray();
                i += count;
                var inst = new Instruction(op, a);
                if (op == Op.FunctionEnd)
                {
                    if (!inFunction || block != null)
                    {
                        throw new InvalidDataException("Incomplete SPIR-V function.");
                    }

                    inFunction = false;
                    continue;
                }
                if (inFunction)
                {
                    if (op == Op.Label)
                    {
                        if (block != null || a[0] <= 0)
                        {
                            throw new InvalidDataException("Invalid SPIR-V block label.");
                        }

                        module.Blocks.Add(block = new BasicBlock(a[0]));
                    }
                    if (block == null)
                    {
                        throw new InvalidDataException($"Expected a label before Op{op}.");
                    }

                    if (op == Op.Undef)
                    {
                        module.Constants.Add(inst);
                        continue;
                    }
                    block.Instructions.Add(inst);
                    if (op is Op.Branch or Op.BranchConditional or Op.Switch or Op.Return)
                    {
                        block.Successors = op switch
                        {
                            Op.Branch => [a[0]],
                            Op.BranchConditional => [a[1], a[2]],
                            Op.Switch when a.Length == 2 => [a[1]],
                            Op.Switch => throw new InvalidDataException("Unsupported SPIR-V switch cases."),
                            _ => []
                        };
                        block = null;
                    }
                    continue;
                }

                switch (op)
                {
                    case Op.EntryPoint:
                        if (entry != 0 || a[0] != (stage == ShaderStage.Vertex ? 0 : 4))
                        {
                            throw new InvalidDataException($"Expected one SPIR-V {stage} entry point.");
                        }

                        entry = a[1];
                        break;
                    case Op.Function:
                        if (function != 0)
                        {
                            throw new InvalidDataException("Expected inlined SPIR-V functions.");
                        }

                        function = a[1];
                        inFunction = true;
                        break;
                    case Op.ExtInstImport when Text(a, 1) == "GLSL.std.450": module.Glsl = a[0]; break;
                    case Op.Decorate when a[1] == 42: module.HasNoContraction = true; break;
                    case Op.Decorate when a[1] is 11 or 30 or 33 or 34:
                        if (a.Length < 3)
                        {
                            throw new InvalidDataException("Missing SPIR-V decoration operand.");
                        }

                        var map = a[1] switch { 11 => module.Builtins, 30 => module.Locations, 33 => module.Bindings, _ => module.Spaces };
                        if (!map.TryAdd(a[0], a[2]))
                        {
                            throw new InvalidDataException("Duplicate SPIR-V decoration.");
                        }

                        break;
                    case Op.MemberDecorate when a[2] == 4: module.RowMajor.Add((a[0], a[1])); break;
                    case Op.MemberDecorate when a[2] == 7 && (a.Length != 4 || a[3] != 16):
                        throw new InvalidDataException("Expected 16-byte SPIR-V matrix stride.");
                    case Op.Name: module.Names[a[0]] = Text(a, 1); break;
                    case Op.MemberName: module.MemberNames[(a[0], a[1])] = Text(a, 2); break;
                    case Op.TypeFloat when a[1] != 32: throw new InvalidDataException("Expected SPIR-V float32.");
                    case Op.TypeVector or Op.TypeMatrix when a[2] is < 2 or > 4: throw new InvalidDataException("Unsupported SPIR-V vector size.");
                    case Op.TypeInt when a[1] != 32: throw new InvalidDataException("Expected SPIR-V int32 or uint32.");
                    case Op.TypeFloat or Op.TypeBool or Op.TypeInt or Op.TypeVector:
                        module.Widths.Add(a[0], op == Op.TypeVector ? a[2] : 1);
                        goto case Op.TypeMatrix;
                    case Op.TypeMatrix:
                    case Op.TypePointer or Op.TypeSampledImage or Op.TypeImage or Op.TypeStruct:
                        if (!module.Types.TryAdd(a[0], inst))
                        {
                            throw new InvalidDataException("Duplicate SPIR-V type.");
                        }

                        break;
                    case Op.Constant or Op.ConstantTrue or Op.ConstantFalse or Op.ConstantComposite or Op.ConstantNull or Op.Undef:
                        if (op == Op.Constant && module.FloatWidth(a[0]) == 1 &&
                            !module.FloatConstants.TryAdd(a[1], a[2]))
                        {
                            throw new InvalidDataException($"Duplicate SPIR-V constant %{a[1]}.");
                        }

                        module.Constants.Add(inst);
                        break;
                    case Op.Variable:
                        if (!module.Types.TryGetValue(a[0], out var pointer) || pointer.Op != Op.TypePointer ||
                            !module.Types.ContainsKey(pointer.Args[2]) || pointer.Args[1] != a[2])
                        {
                            throw new InvalidDataException($"Invalid SPIR-V variable %{a[1]}.");
                        }

                        module.Variables.Add(new(a[1], pointer.Args[2], a[2]));
                        break;
                }
            }
            if (entry <= 0 || function != entry || inFunction || module.Blocks.Count == 0)
            {
                throw new InvalidDataException("Missing or incomplete SPIR-V entry function.");
            }

            ControlFlow.Prepare(module);
            VectorExpressions.GroupOperations(module);

            return module;
        }

        private static int MinOperands(Op op) => op switch
        {
            Op.Label or Op.Branch or Op.TypeStruct or Op.TypeBool => 1,
            Op.Undef or Op.ConstantNull or Op.TypeFloat or Op.TypeSampledImage or Op.ConstantTrue or Op.ConstantFalse or Op.Name or Op.Decorate or
            Op.ExtInstImport or Op.Store or Op.Switch or Op.SelectionMerge => 2,
            Op.MemberName or Op.MemberDecorate or Op.EntryPoint or Op.TypeInt or Op.TypeVector or Op.TypeMatrix or
            Op.Transpose or Op.SNegate or Op.ConvertFToS or Op.ConvertFToU or Op.ConvertSToF or Op.ConvertUToF or
            Op.TypePointer or Op.Constant or
            Op.ConstantComposite or Op.Variable or Op.Load or Op.CopyObject or Op.FNegate or Op.LogicalNot or
            Op.Any or Op.All or Op.CompositeConstruct or Op.BranchConditional or Op.LoopMerge => 3,
            Op.TypeImage => 8,
            Op.ExtInst or Op.CompositeInsert or Op.VectorShuffle or Op.Select => 5,
            Op.Function or Op.AccessChain or Op.Phi or Op.CompositeExtract or Op.ImageSampleImplicitLod or Op.ImageSampleExplicitLod or
            Op.MatrixTimesScalar or Op.VectorTimesMatrix or Op.MatrixTimesVector or Op.MatrixTimesMatrix or
            Op.IAdd or Op.ISub or Op.IMul or Op.IEqual or Op.INotEqual or Op.LogicalEqual or Op.LogicalNotEqual or
            Op.SLessThan or Op.ULessThan or Op.SGreaterThan or Op.UGreaterThan or Op.SLessThanEqual or Op.ULessThanEqual or
            Op.SGreaterThanEqual or Op.UGreaterThanEqual or Op.FAdd or Op.FSub or Op.FMul or Op.FDiv or Op.FRem or Op.FMod or Op.VectorTimesScalar or Op.Dot or Op.LogicalAnd or Op.LogicalOr or
            Op.FOrdEqual or Op.FOrdNotEqual or Op.FOrdGreaterThan or Op.FOrdLessThan or Op.FOrdLessThanEqual or Op.FOrdGreaterThanEqual => 4,
            _ => 0
        };
    }
}
