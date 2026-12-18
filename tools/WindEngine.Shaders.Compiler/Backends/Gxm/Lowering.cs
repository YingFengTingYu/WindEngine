namespace WindEngine.Shaders.Compiler.Gxm
{

    // WindEngine sprite inputs and GXM register layout. Keep this separate from
    // the SPIR-V reader so other targets can select their own conventions.
    public sealed partial class GxpCompiler
    {
        private sealed class MathOps(GxpCompiler shader) : ShaderMath<Lane>
        {
            protected override Lane Literal(int bits) => shader.Literal(bits);
            protected override Lane[] Scalar(ScalarOp op, Lane[] value) => shader.Complex(op, value);
            protected override Lane[] Compare(Op op, Lane[] x, Lane[] y) => shader.Compare(op, x, y);
            protected override Lane[] Select(Lane[] condition, Lane[] yes, Lane[] no) => shader.Select(condition, yes, no);
            protected override Lane[] SelectNegative(Lane[] test, Lane[] negative, Lane[] nonnegative) =>
                shader.Conditional(test, negative, nonnegative, Comparison.Less);
            protected override Lane[] Sub(Lane[] x, Lane[] y) => shader.Sub(x, y);
            protected override Lane[] Add(Lane[] x, Lane[] y) => shader.Binary(Alu.Add, x, y);
            protected override Lane[] Mul(Lane[] x, Lane[] y) => shader.Binary(Alu.Mul, x, y);
            protected override Lane[] Min(Lane[] x, Lane[] y) => shader.Binary(Alu.Min, x, y);
            protected override Lane[] Max(Lane[] x, Lane[] y) => shader.Binary(Alu.Max, x, y);
            protected override Lane[] Abs(Lane[] x) => shader.Binary(Alu.Add, x, [shader.zero], Modifier.Absolute);
            protected override Lane[] Frac(Lane[] x) => shader.Binary(Alu.Frac, x, x);
            protected override Lane[] Dot(Lane[] x, Lane[] y) => shader.Dot(x, y);
        }

        private readonly ShaderValues<Lane> values = new();
        private readonly PhiCopies<Reg, Lane> phis = new();
        private readonly Dictionary<int, int> outputs = [];
        private bool straightLine;
        private bool allowDot;
        private Dictionary<int, Instruction> directComparisons = [];
        private readonly List<Instruction> body = [];
        private bool vertex;
        private int glsl;
        private int? positionInput;

        private void Bind(ShaderModule module, IReadOnlyList<ShaderParameter> declared)
        {
            glsl = module.Glsl;
            body.AddRange(module.Instructions);
            straightLine = module.Blocks.Count == 1;
            allowDot = !module.HasNoContraction;
            directComparisons = ControlFlow.DirectComparisons(module, branches: true, selects: true);
            if (vertex)
            {
                parameters.Add(new("aPosition", Category.Attribute, 4, 0));
                parameters.Add(new("aTexcoord", Category.Attribute, 4, 4));
                parameters.Add(new("aColor", Category.Attribute, 4, 8));
                parameters.Add(new("wvp", Category.Uniform, 4, 0, 4));
                uniformCount = 16;
            }
            foreach (var (id, type, storage) in module.Variables)
            {
                if (storage == 1 || storage == 3)
                {
                    int location = module.Location(id);
                    int width = module.FloatWidth(type);
                    if (storage == 3)
                    {
                        if (width == 0 || (vertex ? location switch { -1 => 4, 0 => 2, 1 => 4, _ => 0 } : location == 0 ? 4 : 0) != width)
                        {
                            throw new InvalidDataException($"Unsupported GXM output at location {location}");
                        }

                        outputs.Add(location, id);
                        values.Add(id, Vector(Temp(), width));
                    }
                    else
                    {
                        if (width == 0 || (vertex ? location switch { 0 or 1 => 2, 2 => 4, _ => 0 } :
                                location switch { 0 => 2, 1 => 4, _ => 0 }) != width)
                        {
                            throw new InvalidDataException($"Unsupported GXM input at location {location}");
                        }

                        if (vertex && location == 0)
                        {
                            positionInput = id;
                        }

                        values.Add(id, Vector(Pa(vertex ? location * 4 : location == 0 ? 4 : 0), width));
                    }
                }
                else if (storage == 2 && module.Types[type].Op == Op.TypeStruct)
                {
                    int[] list = module.Types[type].Args;
                    for (int member = 0; member + 1 < list.Length; member++)
                    {
                        string name = module.MemberNames[(type, member)];
                        var kind = module.UniformType(list[member + 1]);
                        var parameter = declared.FirstOrDefault(p => p.Name == name);
                        if (name == "wvp" || kind == ShaderParameterType.Other || parameter.Type != kind)
                        {
                            throw new InvalidDataException($"Declare matching GXM parameter '{name}'.");
                        }

                        if (kind == ShaderParameterType.Matrix4x4)
                        {
                            parameters.Add(new(name, Category.Uniform, 4, uniformCount, 4));
                            values.BindMatrix(new(id, type, storage), member, module, j => Vector(Sa(uniformCount + 4 * j)));
                            uniformCount += 16;
                        }
                        else
                        {
                            parameters.Add(new(name, Category.Uniform, parameter.Components, uniformCount));
                            values.Members.Add((id, member), Vector(Sa(uniformCount), parameter.Components));
                            uniformCount += 4;
                        }
                    }
                }
                else if (storage == 0 && module.IsSampler2D(type))
                {
                    int unit = module.Bindings[id];
                    if (vertex || (uint)unit >= 8 || values.Samplers.ContainsValue(unit))
                    {
                        throw new InvalidDataException("GXM supports unique fragment sampler2D slots 0 through 7");
                    }

                    string name = module.Names[id];
                    if (unit != 0 && !declared.Any(p => p.Name == name && p.Type == ShaderParameterType.Texture))
                    {
                        throw new InvalidDataException($"Declare the additional sampler '{name}' as a texture");
                    }

                    parameters.Add(new(name, Category.Sampler, 4, unit));
                    values.Samplers.Add(id, unit);
                }
                else
                {
                    throw new InvalidDataException($"Unsupported GXM storage class {storage}");
                }
            }
            literalStart = uniformCount;
            foreach (int unit in values.Samplers.Values) { samplerBase[unit] = literalStart; literalStart += 4; }
            zero = Literal(0);
            one = Literal(0x3f800000);
            values.BindConstants(module, Literal);
            phis.Bind(module, values, Temp, Vector);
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
            if (op is Op.FOrdGreaterThan or Op.FOrdGreaterThanEqual)
            {
                (a, b) = (b, a);
            }

            var relation = op switch
            {
                Op.FOrdEqual => Comparison.Equal,
                Op.FOrdNotEqual => Comparison.NotEqual,
                Op.FOrdGreaterThan or Op.FOrdLessThan => Comparison.Less,
                Op.FOrdGreaterThanEqual or Op.FOrdLessThanEqual => Comparison.LessEqual,
                _ => throw new InvalidDataException("Unsupported GXM selection condition.")
            };
            return Conditional(Sub(a, b), Splat(one, a.Length), Splat(zero, a.Length), relation);
        }

        private Lane[] Select(Instruction test, Lane[] yes, Lane[] no)
        {
            var dst = Temp();
            Move(dst, no);
            Test(values[test.Args[2]].Single(), values[test.Args[3]].Single(), NumericOps.FloatEquivalent(test.Op));
            Move(dst, yes, Predicate.P0);
            return Vector(dst, yes.Length);
        }

        private Lane[] Select(Lane[] condition, Lane[] yes, Lane[] no) =>
            Conditional(condition, yes, no, Comparison.NotEqual);

        private void Edge(int from, int to, int next)
        {
            phis.Copy(from, to, values, lane => lane.Reg, source =>
            {
                var temp = Temp();
                Move(temp, source);
                return Vector(temp, source.Length);
            }, (dst, source) => Move(dst, source));
            if (next != to)
            {
                Jump(to);
            }
        }

        private Lane[] Dot(Lane[] a, Lane[] b) => allowDot && a.Length == 4 && b.Length == 4
            ? VectorTimesMatrix(a, [b])
            : Reduce(Alu.Add, Binary(Alu.Mul, a, b));

        private Lane[] VectorTimesMatrix(Lane[] vector, Lane[][] columns)
        {
            if (!allowDot || vector.Length != 4 || columns.Any(column => column.Length != 4))
            {
                return columns.Select(column => Reduce(Alu.Add, Binary(Alu.Mul, vector, column)).Single()).ToArray();
            }

            // V32NMAD's dot form reads all four components and writes one.
            // Pack the products directly into successive lanes of one register.
            Reg left = Materialize(vector);
            var dst = Result(vector, columns.SelectMany(column => column).ToArray());
            for (int i = 0; i < columns.Length; i++)
            {
                Arithmetic(dst, 1 << i, Alu.Dot, left, 0x688, Materialize(columns[i]), 4);
            }

            return Vector(dst, columns.Length);
        }

        private Lane[] Reduce(Alu op, Lane[] input) =>
            input.Skip(1).Aggregate(new[] { input[0] }, (acc, c) => Binary(op, acc, [c]));

        // Slang can put a loop exit between the condition and the loop body.
        // Keep each loop contiguous so the exit is a direct predicated break.
        private void PlaceLoopExits()
        {
            foreach (var loop in body.Where(i => i.Op == Op.LoopMerge).Reverse().ToArray())
            {
                int exit = body.FindIndex(i => i.Op == Op.Label && i.Args[0] == loop.Args[0]);
                int latch = body.FindIndex(i => i.Op == Op.Label && i.Args[0] == loop.Args[1]);
                if (exit >= latch)
                {
                    continue;
                }

                int afterLatch = body.FindIndex(latch + 1, i => i.Op == Op.Label);
                if (afterLatch < 0)
                {
                    afterLatch = body.Count;
                }

                int end = body.FindIndex(exit + 1, i => i.Op == Op.Label);
                var block = body.GetRange(exit, end - exit);
                body.InsertRange(afterLatch, block);
                body.RemoveRange(exit, block.Count);
            }
        }

        private void Lower()
        {
            var math = new MathOps(this);
            PlaceLoopExits();
            Emit(() => Usse.Phase);
            if (vertex)
            {
                // WindFX sprite shaders receive clip-space XY. GXM streams use
                // target pixels and the same WVP as the built-in sprite program.
                if (positionInput is int id)
                {
                    var scaled = Binary(Alu.Mul, [new(Sa(0), 0), new(Sa(4), 1)], values[id]);
                    values.Replace(id, Binary(Alu.Add, scaled, Vector(Sa(12), 2)));
                }
            }
            HashSet<int> written = [];
            int block = 0;
            int finish = --synthetic;
            for (int pc = 0; pc < body.Count; pc++)
            {
                var (instruction, a) = body[pc];
                var op = NumericOps.FloatEquivalent(instruction);
                int next = pc + 1 < body.Count && body[pc + 1].Op == Op.Label ? body[pc + 1].Args[0] : 0;
                switch (op)
                {
                    case Op.Label:
                        expressions.BeginBlock();
                        materialized.Clear();
                        Mark(block = a[0]);
                        continue;
                    case Op.SelectionMerge or Op.LoopMerge or Op.Phi: continue;
                    case Op.Switch when a.Length == 2: Edge(block, a[1], next); continue;
                    case Op.Branch: Edge(block, a[0], next); continue;
                    case Op.BranchConditional:
                        if (directComparisons.TryGetValue(a[0], out var comparison))
                        {
                            Test(values[comparison.Args[2]].Single(), values[comparison.Args[3]].Single(),
                                                        NumericOps.FloatEquivalent(comparison.Op));
                        }
                        else
                        {
                            Test(values[a[0]].Single(), zero, Op.FOrdNotEqual);
                        }

                        if (next == a[1] && !phis.Has(block, a[2]))
                        {
                            Jump(a[2], Predicate.NotP0);
                            Edge(block, a[1], next);
                            continue;
                        }
                        if (next == a[2] && !phis.Has(block, a[1]))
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
                        if (pc + 1 < body.Count)
                        {
                            Jump(finish);
                        }

                        continue;
                    case Op.Store:
                        if (!outputs.ContainsValue(a[0]) || values[a[0]].Length != values[a[1]].Length)
                        {
                            throw new InvalidDataException("Invalid GXM output type.");
                        }

                        written.Add(a[0]);
                        // In a single block a store can retain the original lanes.
                        // Control-flow joins need a stable destination on every path.
                        if (straightLine)
                        {
                            values.Replace(a[0], values[a[1]]);
                        }
                        else
                        {
                            Move(values[a[0]][0].Reg, values[a[1]]);
                        }

                        continue;
                }
                if (a.Length >= 2 && directComparisons.GetValueOrDefault(a[1]) == body[pc])
                {
                    continue;
                }

                if (values.TryAlias(op, a) || values.TryMatrix(op, a,
                                    (x, y) => Binary(Alu.Mul, x, y), (x, y) => Binary(Alu.Add, x, y),
                                    VectorTimesMatrix))
                {
                    continue;
                }

                Lane[] Arg(int i) => values[a[i]];
                Lane[] result = op switch
                {
                    Op.FAdd => Binary(Alu.Add, Arg(2), Arg(3)),
                    Op.FSub => Sub(Arg(2), Arg(3)),
                    Op.FNegate => Sub([zero], Arg(2)),
                    Op.ConvertFToS or Op.ConvertFToU => math.Truncate(Arg(2), op == Op.ConvertFToS),
                    Op.FMul or Op.VectorTimesScalar => Binary(Alu.Mul, Arg(2), Arg(3)),
                    Op.FRem or Op.FMod => math.Remainder(Arg(2), Arg(3), op == Op.FRem),
                    Op.FDiv => Binary(Alu.Mul, Arg(2), Complex(ScalarOp.Reciprocal, Arg(3))),
                    Op.Dot => Dot(Arg(2), Arg(3)),
                    Op.ExtInst when a[2] == glsl => math.Intrinsic(body[pc], values),
                    Op.ImageSampleImplicitLod when a.Length == 4 || a[4] == 0 => Sample(values.Samplers[a[2]], Arg(3)),
                    Op.ImageSampleExplicitLod when a.Length == 6 && a[4] == 2 && Arg(5).Single() == zero =>
                        Sample(values.Samplers[a[2]], Arg(3)),
                    Op.FOrdGreaterThan or Op.FOrdGreaterThanEqual or Op.FOrdLessThan or Op.FOrdLessThanEqual
                        or Op.FOrdEqual or Op.FOrdNotEqual => Compare(op, Arg(2), Arg(3)),
                    Op.LogicalNot => Sub([one], Arg(2)),
                    Op.LogicalAnd => Binary(Alu.Min, Arg(2), Arg(3)),
                    Op.LogicalOr => Binary(Alu.Max, Arg(2), Arg(3)),
                    Op.Any => Reduce(Alu.Max, Arg(2)),
                    Op.All => Reduce(Alu.Min, Arg(2)),
                    Op.Select when directComparisons.TryGetValue(a[2], out var test) => Select(test, Arg(3), Arg(4)),
                    Op.Select => Select(Arg(2), Arg(3), Arg(4)),
                    _ => throw new InvalidDataException($"Unsupported GXM SPIR-V Op{op} at instruction {pc}")
                };
                values.Add(a[1], result);
            }

            Mark(finish);
            if (outputs.Count == 0 || written.Count != outputs.Count)
            {
                throw new InvalidDataException("Missing GXM shader output.");
            }

            if (vertex)
            {
                if (!outputs.ContainsKey(-1) || !outputs.ContainsKey(0) || !outputs.ContainsKey(1))
                {
                    throw new InvalidDataException("GXM sprite vertex output requires position, uv and color");
                }

                Move(Output(0), values[outputs[-1]]);
                Move(Output(4), values[outputs[1]]);
                Move(Output(8), values[outputs[0]]);
                Emit(() => Usse.EmitVertex);
            }
            else
            {
                PackColor(Pa(0), values[outputs[0]]);
            }
        }
    }
}
