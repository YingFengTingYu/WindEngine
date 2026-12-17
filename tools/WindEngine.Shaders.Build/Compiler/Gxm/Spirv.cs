using System.Runtime.InteropServices;
using System.Text;

namespace WindEngine.Build.Shaders;

// Lower the sprite subset of the SPIR-V returned by Slang. No filename,
// entry-point name or source-string matching is involved in code selection.
internal sealed partial class GxpCompiler
{
    private enum Op
    {
        Name=5, MemberName=6, ExtInstImport=11, ExtInst=12, EntryPoint=15,
        TypeBool=20, TypeInt=21, TypeFloat=22, TypeVector=23, TypeImage=25,
        TypeSampledImage=27, TypeStruct=30, TypePointer=32,
        ConstantTrue=41, ConstantFalse=42, Constant=43, ConstantComposite=44,
        Function=54, FunctionEnd=56, Variable=59, Load=61, Store=62, AccessChain=65,
        Decorate=71, VectorShuffle=79, CompositeConstruct=80, CompositeExtract=81, CompositeInsert=82,
        ImageSampleImplicitLod=87, ImageSampleExplicitLod=88, FNegate=127, FAdd=129,
        FSub=131, FMul=133, FDiv=136, VectorTimesScalar=142, Dot=148, Any=154, All=155,
        LogicalOr=166, LogicalAnd=167, LogicalNot=168, Select=169, FOrdEqual=180, FOrdNotEqual=182,
        FOrdLessThan=184, FOrdGreaterThan=186, FOrdLessThanEqual=188, FOrdGreaterThanEqual=190,
        Phi=245, LoopMerge=246, SelectionMerge=247, Label=248, Branch=249,
        BranchConditional=250, Switch=251, Return=253
    }

    private sealed record Instruction(Op Op, int[] Args);
    private readonly Dictionary<int, Lane[]> values = [];
    private readonly Dictionary<int, int> widths = [], indices = [], locations = [], builtins = [], samplers = [];
    private readonly Dictionary<(int, int), Lane[]> members = [];
    private readonly Dictionary<(int, int), List<(Reg Dst, int Value)>> edges = [];
    private readonly Dictionary<int, Reg> outputs = [];
    private readonly List<Instruction> body = [];
    private bool vertex;
    private int glsl;
    private static string Text(int[] a, int start) =>
        Encoding.UTF8.GetString(MemoryMarshal.AsBytes(a.AsSpan(start))).TrimEnd('\0');

    internal static byte[] Compile(byte[] spirv, WindFxShaderStage stage, IReadOnlyList<WindFxSourceParameter> parameters)
    {
        var compiler = new GxpCompiler { vertex = stage == WindFxShaderStage.Vertex };
        compiler.Read(spirv, parameters);
        compiler.Lower();
        return compiler.Serialize(spirv);
    }

    private void Read(byte[] spirv, IReadOnlyList<WindFxSourceParameter> declared)
    {
        var source = MemoryMarshal.Cast<byte, int>(spirv);
        if (source.Length < 5 || source[0] != 0x07230203 || spirv.Length % 4 != 0)
            throw new InvalidDataException("Expected a SPIR-V module from Slang");
        var types = new Dictionary<int, Instruction>();
        var names = new Dictionary<int, string>();
        var fields = new Dictionary<(int, int), string>();
        var units = new Dictionary<int, int>();
        var constants = new List<Instruction>();
        bool function = false;
        if (vertex)
        {
            parameters.Add(new("aPosition", Category.Attribute, 4, 0));
            parameters.Add(new("aTexcoord", Category.Attribute, 4, 4));
            parameters.Add(new("aColor", Category.Attribute, 4, 8));
            parameters.Add(new("wvp", Category.Uniform, 4, 0, 4));
            uniformCount = 16;
        }
        for (int i = 5; i < source.Length;)
        {
            int count = source[i] >>> 16;
            if (count < 1 || count > source.Length - i) throw new InvalidDataException("Truncated SPIR-V instruction");
            Op op = (Op)(source[i] & 65535);
            int[] a = source.Slice(i + 1, count - 1).ToArray();
            i += count;
            var inst = new Instruction(op, a);
            if (op == Op.FunctionEnd) { function = false; continue; }
            if (function) { body.Add(inst); continue; }
            switch (op)
            {
                case Op.EntryPoint:
                    if (a[0] != (vertex ? 0 : 4)) throw new InvalidDataException("Expected a sprite vertex or fragment stage");
                    break;
                case Op.Function:
                    if (body.Count != 0) throw new InvalidDataException("GXM requires inlined functions");
                    function = true;
                    break;
                case Op.ExtInstImport when Text(a, 1) == "GLSL.std.450": glsl = a[0]; break;
                case Op.Decorate when a[1] == 30: locations.Add(a[0], a[2]); break;
                case Op.Decorate when a[1] == 11: builtins.Add(a[0], a[2]); break;
                case Op.Decorate when a[1] == 33: units.Add(a[0], a[2]); break;
                case Op.Name: names[a[0]] = Text(a, 1); break;
                case Op.MemberName: fields[(a[0], a[1])] = Text(a, 2); break;
                case Op.TypeFloat when a[1] != 32: throw new InvalidDataException("GXM requires float32");
                case Op.TypeFloat or Op.TypeBool: widths.Add(a[0], 1); types.Add(a[0], inst); break;
                case Op.TypeVector: widths.Add(a[0], a[2]); types.Add(a[0], inst); break;
                case Op.TypeInt or Op.TypePointer or Op.TypeSampledImage or Op.TypeImage or Op.TypeStruct:
                    types.Add(a[0], inst); break;
                case Op.Constant or Op.ConstantTrue or Op.ConstantFalse or Op.ConstantComposite:
                    constants.Add(inst); break;
                case Op.Variable:
                    int id = a[1], type = types[a[0]].Args[2];
                    if (a[2] == 1 || a[2] == 3)
                    {
                        int location = builtins.TryGetValue(id, out int builtin) ? -1 - builtin : locations[id];
                        int width = widths[type];
                        if (a[2] == 3)
                        {
                            if ((vertex ? location switch { -1 => 4, 0 => 2, 1 => 4, _ => 0 } : location == 0 ? 4 : 0) != width)
                                throw new InvalidDataException($"Unsupported GXM output at location {location}");
                            outputs.Add(location, Temp());
                            values.Add(id, Vector(outputs[location], width));
                        }
                        else
                        {
                            if ((vertex ? location switch { 0 or 1 => 2, 2 => 4, _ => 0 } :
                                    location switch { 0 => 2, 1 => 4, _ => 0 }) != width)
                                throw new InvalidDataException($"Unsupported GXM input at location {location}");
                            values.Add(id, Vector(Pa(vertex ? location * 4 : location == 0 ? 4 : 0), width));
                        }
                    }
                    else if (a[2] == 2 && types[type].Op == Op.TypeStruct)
                    {
                        int[] list = types[type].Args;
                        for (int member = 0; member + 1 < list.Length; member++)
                        {
                            string name = fields[(type, member)];
                            int width = widths.GetValueOrDefault(list[member + 1]);
                            if (width is < 1 or > 4 || name == "wvp" ||
                                !declared.Any(p => p.Name == name && (p.Type switch
                                {
                                    WindFxParameterType.Float => 1, WindFxParameterType.Vector2 => 2,
                                    WindFxParameterType.Vector3 => 3, WindFxParameterType.Vector4 => 4, _ => 0
                                }) == width))
                                throw new InvalidDataException($"Declare matching float/vector parameter '{name}' in WindFX");
                            parameters.Add(new(name, Category.Uniform, width, uniformCount));
                            members.Add((id, member), Vector(Sa(uniformCount), width));
                            uniformCount += 4;
                        }
                    }
                    else if (a[2] == 0 && types[type].Op == Op.TypeSampledImage &&
                        types[types[type].Args[1]].Args is [_, _, 1, _, 0, 0, ..])
                    {
                        int unit = units[id];
                        if (vertex || (uint)unit >= 8 || samplers.ContainsValue(unit))
                            throw new InvalidDataException("GXM supports unique fragment sampler2D slots 0 through 7");
                        string name = names[id];
                        if (unit != 0 && !declared.Any(p => p.Name == name && p.Type == WindFxParameterType.Texture))
                            throw new InvalidDataException($"Declare the additional sampler '{name}' as a WindFX texture");
                        parameters.Add(new(name, Category.Sampler, 4, unit));
                        samplers.Add(id, unit);
                    }
                    else throw new InvalidDataException($"Unsupported GXM storage class {a[2]}");
                    break;
            }
        }
        literalStart = uniformCount;
        foreach (int unit in samplers.Values) { samplerBase[unit] = literalStart; literalStart += 4; }
        zero = Literal(0);
        one = Literal(0x3f800000);
        foreach (var (op, a) in constants)
        {
            if (op == Op.ConstantComposite) values.Add(a[1], a.Skip(2).SelectMany(x => values[x]).ToArray());
            else if (op == Op.Constant && types[a[0]].Op == Op.TypeInt) indices.Add(a[1], a[2]);
            else values.Add(a[1], [op == Op.Constant ? Literal(a[2]) : op == Op.ConstantTrue ? one : zero]);
        }
        int block = 0;
        foreach (var (op, a) in body)
        {
            if (op == Op.Label) block = a[0];
            if (op != Op.Phi) continue;
            var dst = Temp();
            values.Add(a[1], Vector(dst, widths[a[0]]));
            for (int i = 2; i < a.Length; i += 2)
            {
                var edge = (a[i + 1], block);
                if (!edges.TryGetValue(edge, out var moves)) edges[edge] = moves = [];
                moves.Add((dst, a[i]));
            }
        }
    }

    private void Test(Lane lhs, Lane rhs, Op compare)
    {
        var comparison = compare switch
        {
            Op.FOrdLessThan => Comparison.Less,
            Op.FOrdGreaterThan => Comparison.Greater,
            Op.FOrdLessThanEqual => Comparison.LessEqual,
            Op.FOrdGreaterThanEqual => Comparison.GreaterEqual,
            Op.FOrdEqual => Comparison.Equal,
            Op.FOrdNotEqual => Comparison.NotEqual,
            _ => throw new InvalidDataException("Unsupported float comparison")
        };
        Reg a = Materialize([lhs]), b = Materialize([rhs]);
        Emit(() => Usse.Test(Physical(a), Physical(b), comparison), a, b);
    }

    private Lane[] Compare(Op op, Lane[] a, Lane[] b)
    {
        var dst = Temp();
        Move(dst, Splat(zero, a.Length));
        for (int i = 0; i < a.Length; i++)
        {
            Test(a[i], b[i], op);
            Move(dst, [one], Predicate.P0, i);
        }
        return Vector(dst, a.Length);
    }

    private Lane[] Select(Lane[] condition, Lane[] yes, Lane[] no)
    {
        var dst = Temp();
        Move(dst, no);
        for (int i = 0; i < condition.Length; i++)
        {
            Test(condition[i], zero, Op.FOrdNotEqual);
            Move(dst, condition.Length == 1 ? yes : [yes[i]], Predicate.P0, i);
        }
        return Vector(dst, yes.Length);
    }

    private void Edge(int from, int to, int next)
    {
        if (edges.TryGetValue((from, to), out var moves))
        {
            // Parallel phi copies. Snapshot the sources before updating any
            // destination so loop-carried swaps cannot clobber one another.
            var snapshots = new List<(Reg, Lane[])>();
            foreach (var (dst, id) in moves)
            {
                Lane[] source = values[id];
                if (source.Any(v => moves.Any(m => m.Dst == v.Reg)))
                {
                    var tmp = Temp();
                    Move(tmp, source);
                    source = Vector(tmp, source.Length);
                }
                snapshots.Add((dst, source));
            }
            foreach (var (dst, source) in snapshots) Move(dst, source);
        }
        if (next != to) Jump(to);
    }

    private Lane[] Reduce(Alu op, Lane[] input) =>
        input.Skip(1).Aggregate(new[] { input[0] }, (acc, c) => Binary(op, acc, [c]));

    // GLSL.std.450 instruction numbers used by the Slang frontend.
    private enum GlslOp { FAbs = 4, Floor = 8, Fract = 10, FMin = 37, FMax = 40, FClamp = 43, FMix = 46, Fma = 50 }

    private Lane[] Intrinsic(int[] a)
    {
        if (a[2] != glsl) throw new InvalidDataException("Expected GLSL.std.450");
        var x = values[a[4]];
        return (GlslOp)a[3] switch
        {
            GlslOp.FAbs => Binary(Alu.Add, x, [zero], Modifier.Absolute),
            GlslOp.Floor => Sub(x, Binary(Alu.Frac, x, x)),
            GlslOp.Fract => Binary(Alu.Frac, x, x),
            GlslOp.FMin => Binary(Alu.Min, x, values[a[5]]),
            GlslOp.FMax => Binary(Alu.Max, x, values[a[5]]),
            GlslOp.FClamp => Binary(Alu.Min, Binary(Alu.Max, x, values[a[5]]), values[a[6]]),
            GlslOp.FMix => Binary(Alu.Add, x, Binary(Alu.Mul, Sub(values[a[5]], x), values[a[6]])),
            GlslOp.Fma => Binary(Alu.Add, Binary(Alu.Mul, x, values[a[5]]), values[a[6]]),
            _ => throw new InvalidDataException($"Unsupported GXM GLSL.std.450 operation {a[3]}")
        };
    }

    // Slang can put a loop exit between the condition and the loop body.
    // Keep each loop contiguous so the exit is a direct predicated break.
    private void PlaceLoopExits()
    {
        foreach (var loop in body.Where(i => i.Op == Op.LoopMerge).Reverse().ToArray())
        {
            int exit = body.FindIndex(i => i.Op == Op.Label && i.Args[0] == loop.Args[0]);
            int latch = body.FindIndex(i => i.Op == Op.Label && i.Args[0] == loop.Args[1]);
            if (exit >= latch) continue;
            int afterLatch = body.FindIndex(latch + 1, i => i.Op == Op.Label);
            if (afterLatch < 0) afterLatch = body.Count;
            int end = body.FindIndex(exit + 1, i => i.Op == Op.Label);
            var block = body.GetRange(exit, end - exit);
            body.InsertRange(afterLatch, block);
            body.RemoveRange(exit, block.Count);
        }
    }

    private void Lower()
    {
        PlaceLoopExits();
        Emit(() => Usse.Phase);
        if (vertex)
        {
            // WindFX sprite shaders receive clip-space XY. GXM streams use
            // target pixels and the same WVP as the built-in sprite program.
            foreach (var id in locations.Where(kv => kv.Value == 0 && values.TryGetValue(kv.Key, out var v)
                && v[0].Reg == Pa(0)).Select(kv => kv.Key))
            {
                var scaled = Binary(Alu.Mul, [new(Sa(0), 0), new(Sa(4), 1)], values[id]);
                values[id] = Binary(Alu.Add, scaled, Vector(Sa(12), 2));
            }
        }
        int block = 0;
        int finish = --synthetic;
        for (int pc = 0; pc < body.Count; pc++)
        {
            var (op, a) = body[pc];
            int next = pc + 1 < body.Count && body[pc + 1].Op == Op.Label ? body[pc + 1].Args[0] : 0;
            switch (op)
            {
                case Op.Label: Mark(block = a[0]); continue;
                case Op.SelectionMerge or Op.LoopMerge or Op.Phi: continue;
                case Op.Switch when a.Length == 2: Edge(block, a[1], next); continue;
                case Op.Branch: Edge(block, a[0], next); continue;
                case Op.BranchConditional:
                    Test(values[a[0]].Single(), zero, Op.FOrdNotEqual);
                    if (next == a[1] && !edges.ContainsKey((block, a[2])))
                    {
                        Jump(a[2], Predicate.NotP0);
                        Edge(block, a[1], next);
                        continue;
                    }
                    if (next == a[2] && !edges.ContainsKey((block, a[1])))
                    {
                        Jump(a[1], Predicate.P0);
                        Edge(block, a[2], next);
                        continue;
                    }
                    int alternate = --synthetic;
                    Jump(alternate, Predicate.NotP0);
                    Edge(block, a[1], 0);
                    Mark(alternate);
                    Edge(block, a[2], next);
                    continue;
                case Op.Return:
                    if (pc + 1 < body.Count) Jump(finish);
                    continue;
                case Op.Store:
                    Move(values[a[0]][0].Reg, values[a[1]]);
                    continue;
                case Op.Load when samplers.TryGetValue(a[2], out int slot):
                    samplers.Add(a[1], slot); continue;
                case Op.AccessChain when a.Length is 4 or 5:
                    var data = members[(a[2], indices[a[3]])];
                    values.Add(a[1], a.Length == 4 ? data : [data[indices[a[4]]]]);
                    continue;
                case Op.CompositeInsert when a.Length == 5:
                    var copy = values[a[3]].ToArray();
                    copy[a[4]] = values[a[2]].Single();
                    values.Add(a[1], copy); continue;
            }
            Lane[] Arg(int i) => values[a[i]];
            Lane[] result = op switch
            {
                Op.Load => Arg(2),
                Op.CompositeConstruct => a.Skip(2).SelectMany(x => values[x]).ToArray(),
                Op.CompositeExtract when a.Length == 4 => [Arg(2)[a[3]]],
                Op.VectorShuffle => a.Skip(4).Select(i => i < Arg(2).Length ? Arg(2)[i] : Arg(3)[i - Arg(2).Length]).ToArray(),
                Op.FAdd => Binary(Alu.Add, Arg(2), Arg(3)),
                Op.FSub => Sub(Arg(2), Arg(3)),
                Op.FNegate => Sub([zero], Arg(2)),
                Op.FMul or Op.VectorTimesScalar => Binary(Alu.Mul, Arg(2), Arg(3)),
                Op.FDiv => Binary(Alu.Mul, Arg(2), Reciprocal(Arg(3))),
                Op.Dot => Reduce(Alu.Add, Binary(Alu.Mul, Arg(2), Arg(3))),
                Op.ExtInst => Intrinsic(a),
                Op.ImageSampleImplicitLod when a.Length == 4 || a[4] == 0 => Sample(samplers[a[2]], Arg(3)),
                Op.ImageSampleExplicitLod when a.Length == 6 && a[4] == 2 && Arg(5).Single() == zero =>
                    Sample(samplers[a[2]], Arg(3)),
                Op.FOrdGreaterThan or Op.FOrdGreaterThanEqual or Op.FOrdLessThan or Op.FOrdLessThanEqual
                    or Op.FOrdEqual or Op.FOrdNotEqual => Compare(op, Arg(2), Arg(3)),
                Op.LogicalNot => Sub([one], Arg(2)),
                Op.LogicalAnd => Binary(Alu.Min, Arg(2), Arg(3)),
                Op.LogicalOr => Binary(Alu.Max, Arg(2), Arg(3)),
                Op.Any => Reduce(Alu.Max, Arg(2)),
                Op.All => Reduce(Alu.Min, Arg(2)),
                Op.Select => Select(Arg(2), Arg(3), Arg(4)),
                _ => throw new InvalidDataException($"Unsupported GXM SPIR-V Op{op} at instruction {pc}")
            };
            values.Add(a[1], result);
        }

        Mark(finish);
        if (vertex)
        {
            if (!outputs.ContainsKey(-1) || !outputs.ContainsKey(0) || !outputs.ContainsKey(1))
                throw new InvalidDataException("GXM sprite vertex output requires position, uv and color");
            Move(Output(0), Vector(outputs[-1]));
            Move(Output(4), Vector(outputs[1]));
            Move(Output(8), Vector(outputs[0], 2));
            Emit(() => Usse.EmitVertex);
        }
        else PackColor(Pa(0), Vector(outputs[0]));
    }
}
