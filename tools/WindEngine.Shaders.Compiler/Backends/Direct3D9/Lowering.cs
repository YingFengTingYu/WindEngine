namespace WindEngine.Shaders.Compiler.Direct3D9
{
    public sealed partial class D3D9Compiler
    {
        private sealed class MathOps(D3D9Compiler shader) : ShaderMath<Lane>
        {
            // Preserve the packed operands of DP3 / DP4. Projecting these
            // vectors before the remaining ALU tends to introduce extra MOVs.
            protected override bool ProjectGeometry => false;
            protected override Lane Literal(int bits) => shader.Literal(bits);
            protected override Lane[] Scalar(ScalarOp op, Lane[] value) => shader.Complex(op, value);
            protected override Lane[] Compare(Op op, Lane[] x, Lane[] y) => shader.Compare(op, x, y);
            protected override Lane[] Select(Lane[] condition, Lane[] yes, Lane[] no) => shader.Select(condition, yes, no);
            protected override Lane[] SelectNegative(Lane[] test, Lane[] negative, Lane[] nonnegative) =>
                shader.vertex ? base.SelectNegative(test, negative, nonnegative) :
                    shader.Alu(Opcode.Cmp, test, nonnegative, negative);
            protected override Lane[] Sub(Lane[] x, Lane[] y) => shader.Sub(x, y);
            protected override Lane[] Add(Lane[] x, Lane[] y) => shader.Alu(Opcode.Add, x, y);
            protected override Lane[] Mul(Lane[] x, Lane[] y) => shader.Alu(Opcode.Mul, x, y);
            protected override Lane[] Min(Lane[] x, Lane[] y) => shader.Alu(Opcode.Min, x, y);
            protected override Lane[] Max(Lane[] x, Lane[] y) => shader.Alu(Opcode.Max, x, y);
            protected override Lane[] Abs(Lane[] x) => shader.major == 3
                ? x.Select(lane => lane with { Absolute = true, Negate = false }).ToArray()
                : shader.Alu(Opcode.Abs, x);
            protected override Lane[] Clamp(Lane[] x, Lane[] low, Lane[] high)
            {
                if (shader.vertex || !shader.expressions.Is(low, 0) || !shader.expressions.Is(high, 0x3f800000))
                {
                    return base.Clamp(x, low, high);
                }

                var result = shader.Temp();
                shader.operations.Add(new(Opcode.Mov, result, Mask(x.Length), [shader.Read(x)], Saturate: true));
                return Vector(result, x.Length);
            }
            protected override Lane[] Negate(Lane[] x) => D3D9Compiler.Negate(x);
            protected override Lane[] Frac(Lane[] x) => shader.Alu(Opcode.Frc, x);
            protected override Lane[] Dot(Lane[] x, Lane[] y) => shader.Dot(x, y);
            protected override Lane[] Mad(Lane[] x, Lane[] y, Lane[] z) => shader.Alu(Opcode.Mad, x, y, z);
        }

        private static Lane[] Vector(Reg reg, int width) =>
            Enumerable.Range(0, width).Select(i => new Lane(reg, i)).ToArray();

        private static Lane[] Negate(Lane[] x) =>
            x.Select(lane => lane with { Negate = !lane.Negate }).ToArray();

        private static Source Swizzle(Lane[] lanes, int mask)
        {
            int first = System.Numerics.BitOperations.TrailingZeroCount((uint)mask);
            Lane lane = lanes[first];
            int swizzle = 0xe4;
            bool scalar = true;
            for (int i = 0; i < lanes.Length; i++)
            {
                if ((mask & (1 << i)) == 0)
                {
                    continue;
                }

                scalar &= lanes[i] == lane;
                swizzle = (swizzle & ~(3 << (2 * i))) | lanes[i].Component << (2 * i);
            }
            return new Source(lane.Reg, scalar ? lane.Component * 0x55 : swizzle, lane.Negate, lane.Absolute);
        }

        // ps_2_0 permits broadcasts, identity, two RGB rotations and reversal.
        // Unwritten components of a component-wise instruction are don't-cares.
        internal static int PixelSwizzle2(int swizzle, int mask)
        {
            ReadOnlySpan<int> patterns = [0x00, 0x55, 0xaa, 0xff, 0xe4, 0xc9, 0xd2, 0x1b];
            if (patterns.Contains(swizzle))
            {
                return swizzle;
            }

            int bits = 0;
            for (int i = 0; i < 4; i++)
            {
                if ((mask & 1 << i) != 0)
                {
                    bits |= 3 << (2 * i);
                }
            }

            foreach (int pattern in patterns)
            {
                if (((swizzle ^ pattern) & bits) == 0)
                {
                    return pattern;
                }
            }

            return -1;
        }

        private bool TrySwizzle(ref Source source, int mask)
        {
            if (vertex || major != 2)
            {
                return true;
            }

            int pattern = PixelSwizzle2(source.Swizzle, mask);
            if (pattern < 0)
            {
                return false;
            }

            source = source with { Swizzle = pattern };
            return true;
        }

        private void Move(Reg dst, Lane[] lanes)
        {
            int remaining = Mask(lanes.Length);
            while (remaining != 0)
            {
                int bit = remaining & -remaining;
                int mask = bit;
                Lane first = lanes[System.Numerics.BitOperations.TrailingZeroCount((uint)bit)];
                for (int i = 0; i < lanes.Length; i++)
                {
                    if ((remaining & (1 << i)) != 0 && lanes[i].SameSource(first))
                    {
                        mask |= 1 << i;
                    }
                }

                var src = Swizzle(lanes, mask);
                if (!TrySwizzle(ref src, mask))
                {
                    // Keep as many lanes as this source can supply in one MOV.
                    int group = bit;
                    for (int part = (mask - 1) & mask; part != 0; part = (part - 1) & mask)
                    {
                        if ((part & bit) == 0 || System.Numerics.BitOperations.PopCount((uint)part) <=
                            System.Numerics.BitOperations.PopCount((uint)group))
                        {
                            continue;
                        }

                        if (PixelSwizzle2(src.Swizzle, part) >= 0)
                        {
                            group = part;
                        }
                    }
                    mask = group;
                    src = Swizzle(lanes, mask);
                    TrySwizzle(ref src, mask);
                }

                Emit(Opcode.Mov, dst, mask, src);
                remaining &= ~mask;
            }
        }

        private Source Materialize(Lane[] lanes)
        {
            var key = new VectorKey<Lane>(lanes);
            if (materialized.TryGetValue(key, out var prior))
            {
                return new Source(prior);
            }

            var dst = Temp();
            Move(dst, lanes);
            materialized.Add(key, dst);
            return new Source(dst);
        }

        // Staging a scalar once also supplies every later broadcast, even
        // when the original uses have different widths.
        private Source Stage(Lane[] lanes)
        {
            if (lanes.All(l => l == lanes[0]))
            {
                return new Source(Materialize([lanes[0]]).Reg, 0);
            }
            return Materialize(lanes);
        }

        private Source Read(Lane[] lanes)
        {
            if (lanes.Any(l => !l.SameSource(lanes[0])))
            {
                return Materialize(lanes);
            }

            Source source = Swizzle(lanes, Mask(lanes.Length));
            return TrySwizzle(ref source, Mask(lanes.Length)) ? source : Materialize(lanes);
        }

        private Lane[] Alu(Opcode op, params Lane[][] args) =>
            op is Opcode.Add or Opcode.Mul
                ? expressions.Binary(op == Opcode.Add ? Op.FAdd : Op.FMul, args[0], args[1], Literal,
                    () => Arithmetic(op, args, false))
                : Arithmetic(op, args, false);

        // SUB is unavailable in SM2/3 pixel shaders. Use ADD with a negated second source.
        private Lane[] Sub(Lane[] x, Lane[] y) =>
            expressions.Binary(Op.FSub, x, y, Literal, () => Arithmetic(Opcode.Add, [x, y], true));

        private Lane[] Arithmetic(Opcode op, Lane[][] args, bool subtract)
        {
            int width = op is Opcode.Dp3 or Opcode.Dp4 ? 1 : args.Max(a => a.Length);
            Source[] sources = new Source[args.Length];
            for (int i = 0; i < args.Length; i++)
            {
                Source source = Read(args[i]);
                // SM2 and vertex shaders can read only one distinct register from
                // some banks per instruction. Stage the second one through r#.
                if (Conflicts(source, sources.Take(i)))
                {
                    // Reuse the staged scalar across scales or the staged
                    // literal vector across all rows of a matrix product.
                    if (i == 1 && sources[0].Reg.Bank == Bank.Const &&
                        (op is Opcode.Mul or Opcode.Mad && sources[0].Reg.Index < uniformCount && source.Reg.Index >= uniformCount &&
                            args[0].All(l => l == args[0][0]) ||
                        op is Opcode.Dp3 or Opcode.Dp4 && sources[0].Reg.Index >= uniformCount))
                    {
                        sources[0] = Stage(args[0]);
                    }
                    else
                    {
                        source = Stage(args[i]);
                    }
                }

                sources[i] = subtract && i == 1 ? source with { Negate = !source.Negate } : source;
            }
            var dst = Temp();
            Emit(op, dst, Mask(width), sources);
            return Vector(dst, width);
        }

        private Lane[] Sample(int sampler, Lane[] uv, Lane[]? lod = null)
        {
            if (uv.Length != 2 || lod != null && (major < 3 || lod.Length != 1))
            {
                throw new InvalidDataException("D3D9 requires 2D coordinates and Shader Model 3 for explicit LOD.");
            }

            Source coord = lod != null ? Materialize([.. uv, Literal(0), lod[0]]) : Read(uv);
            if (coord.Swizzle != 0xe4 || coord.Reg.Bank == Bank.Const || coord.Negate || coord.Absolute)
            {
                coord = Materialize(uv);
            }

            if (lod == null && coord.Reg.Bank == Bank.Temp)
            {
                dependentSamples++;
            }

            Reg dst = Temp();
            Emit(lod == null ? Opcode.TexLd : Opcode.TexLdL, dst, 15, coord, new Source(new Reg(Bank.Sampler, sampler)));
            return Vector(dst, 4);
        }

        private readonly MathOps math;

        private Lane[] Complex(ScalarOp op, Lane[] value) =>
            expressions.Scalar(op, value, lanes => EmitComplex(op, lanes));

        private Lane[] EmitComplex(ScalarOp op, Lane[] value)
        {
            var opcode = op switch
            {
                ScalarOp.Reciprocal => Opcode.Rcp,
                ScalarOp.InverseSqrt => Opcode.Rsq,
                ScalarOp.Log2 => Opcode.Log,
                ScalarOp.Exp2 => Opcode.Exp,
                _ => throw new InvalidDataException("Unsupported D3D9 scalar instruction.")
            };
            // Each instruction is scalar. Keeping independent virtual
            // results lets a last-use MOV place it directly in a vector.
            var result = new Lane[value.Length];
            for (int i = 0; i < value.Length; i++)
            {
                Reg dst = Temp();
                Emit(opcode, dst, 1, Read([value[i]]));
                result[i] = new Lane(dst, 0);
            }
            return result;
        }

        private Lane[] Dot(Lane[] a, Lane[] b)
        {
            if (a.Length == 1)
            {
                return Alu(Opcode.Mul, a, b);
            }

            if (expressions.IsConstant(a) && expressions.IsConstant(b))
            {
                return Reduce(Opcode.Add, Alu(Opcode.Mul, a, b));
            }

            if (a.Length == 4)
            {
                return Alu(Opcode.Dp4, a, b);
            }

            if (a.Length == 3)
            {
                return Alu(Opcode.Dp3, a, b);
            }

            var product = Alu(Opcode.Mul, a, b);
            return Alu(Opcode.Add, [product[0]], [product[1]]);
        }

        private void LowerInstruction(ShaderModule module, Instruction instruction)
        {
            var op = NumericOps.FloatEquivalent(instruction.Op);
            int[] a = instruction.Args;
            if (a.Length >= 2 && directComparisons.GetValueOrDefault(a[1]) == instruction)
            {
                return;
            }

            if (op is Op.Label or Op.Return or Op.Branch or Op.BranchConditional or Op.LoopMerge or
                            Op.SelectionMerge or Op.Phi or Op.Switch || values.TryAlias(op, a) ||
                            values.TryMatrix(op, a, (x, y) => Alu(Opcode.Mul, x, y), (x, y) => Alu(Opcode.Add, x, y),
                                (vector, columns) => columns.Select(column => Dot(vector, column).Single()).ToArray()))
            {
                return;
            }

            if (op == Op.Store)
            {
                Store(a[0], values[a[1]]);
                return;
            }
            Lane[] Arg(int n) => values[a[n]];
            Lane[] result = op switch
            {
                Op.FAdd => Alu(Opcode.Add, Arg(2), Arg(3)),
                Op.FSub => Sub(Arg(2), Arg(3)),
                Op.FNegate => Negate(Arg(2)),
                Op.ConvertFToS or Op.ConvertFToU => math.ConvertToInteger(instruction, values),
                Op.FOrdEqual or Op.FOrdNotEqual or Op.FOrdLessThan or Op.FOrdGreaterThan or
                    Op.FOrdLessThanEqual or Op.FOrdGreaterThanEqual => Compare(op, Arg(2), Arg(3)),
                Op.LogicalNot => Sub(One, Arg(2)),
                Op.LogicalAnd => Alu(Opcode.Min, Arg(2), Arg(3)),
                Op.LogicalOr => Alu(Opcode.Max, Arg(2), Arg(3)),
                Op.Any => Reduce(Opcode.Max, Arg(2)),
                Op.All => Reduce(Opcode.Min, Arg(2)),
                Op.Select when directComparisons.TryGetValue(a[2], out var test) => Select(test, Arg(3), Arg(4)),
                Op.Select => Select(Arg(2), Arg(3), Arg(4)),
                Op.FMul or Op.VectorTimesScalar => math.Product(instruction, values),
                Op.FDiv or Op.FRem or Op.FMod => math.Divide(instruction, values),
                Op.Dot => Dot(Arg(2), Arg(3)),
                Op.ExtInst when a[2] == module.Glsl => math.Intrinsic(instruction, values),
                Op.ImageSampleImplicitLod when a.Length == 4 || a[4] == 0 => Sample(values.Samplers[a[2]], Arg(3)),
                Op.ImageSampleExplicitLod when a.Length == 6 && a[4] == 2 => Sample(values.Samplers[a[2]], Arg(3), Arg(5)),
                _ => throw new InvalidDataException($"Unsupported D3D9 SPIR-V Op{op}.")
            };
            values.Add(a[1], result);

        }
    }
}
