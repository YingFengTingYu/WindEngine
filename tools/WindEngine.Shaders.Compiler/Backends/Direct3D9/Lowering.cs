namespace WindEngine.Shaders.Compiler.Direct3D9
{
    public sealed partial class D3D9Compiler
    {
        private sealed class MathOps(D3D9Compiler shader) : ShaderMath<Lane>
        {
            protected override Lane Literal(int bits) => shader.Literal(bits);
            protected override Lane[] Scalar(ScalarOp op, Lane[] value) => shader.Complex(op, value);
            protected override Lane[] Compare(Op op, Lane[] x, Lane[] y) => shader.Compare(op, x, y);
            protected override Lane[] Select(Lane[] condition, Lane[] yes, Lane[] no) => shader.Select(condition, yes, no);
            protected override Lane[] Sub(Lane[] x, Lane[] y) => shader.Sub(x, y);
            protected override Lane[] Add(Lane[] x, Lane[] y) => shader.Alu(Opcode.Add, x, y);
            protected override Lane[] Mul(Lane[] x, Lane[] y) => shader.Alu(Opcode.Mul, x, y);
            protected override Lane[] Min(Lane[] x, Lane[] y) => shader.Alu(Opcode.Min, x, y);
            protected override Lane[] Max(Lane[] x, Lane[] y) => shader.Alu(Opcode.Max, x, y);
            protected override Lane[] Abs(Lane[] x) => shader.Alu(Opcode.Abs, x);
            protected override Lane[] Frac(Lane[] x) => shader.Alu(Opcode.Frc, x);
            protected override Lane[] Dot(Lane[] x, Lane[] y) => shader.Dot(x, y);
            protected override Lane[] Mad(Lane[] x, Lane[] y, Lane[] z) => shader.Alu(Opcode.Mad, x, y, z);
        }

        private static Lane[] Vector(Reg reg, int width) =>
            Enumerable.Range(0, width).Select(i => new Lane(reg, i)).ToArray();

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
            return new Source(lane.Reg, scalar ? lane.Component * 0x55 : swizzle);
        }

        private bool NeedsSplit(Source src) => !vertex && major == 2 &&
            src.Swizzle is not (0xe4 or 0x00 or 0x55 or 0xaa or 0xff);

        private void Move(Reg dst, Lane[] lanes)
        {
            int remaining = Mask(lanes.Length);
            while (remaining != 0)
            {
                int bit = remaining & -remaining;
                int mask = bit;
                Reg reg = lanes[System.Numerics.BitOperations.TrailingZeroCount((uint)bit)].Reg;
                for (int i = 0; i < lanes.Length; i++)
                {
                    if ((remaining & (1 << i)) != 0 && lanes[i].Reg == reg)
                    {
                        mask |= 1 << i;
                    }
                }

                var src = Swizzle(lanes, mask);
                if (NeedsSplit(src))
                {
                    mask = bit;
                    src = Swizzle(lanes, mask);
                }

                Emit(Opcode.Mov, dst, mask, src);
                remaining &= ~mask;
            }
        }

        private Source Materialize(Lane[] lanes)
        {
            var dst = Temp();
            Move(dst, lanes);
            return new Source(dst);
        }

        private Source Read(Lane[] lanes)
        {
            if (lanes.Any(l => l.Reg != lanes[0].Reg))
            {
                return Materialize(lanes);
            }

            Source source = Swizzle(lanes, Mask(lanes.Length));
            return NeedsSplit(source) ? Materialize(lanes) : source;
        }

        private Lane[] Alu(Opcode op, params Lane[][] args) => Arithmetic(op, args, false);

        // SUB is unavailable in SM2/3 pixel shaders. Use ADD with a negated second source.
        private Lane[] Sub(Lane[] x, Lane[] y) => Arithmetic(Opcode.Add, [x, y], true);

        private Lane[] Arithmetic(Opcode op, Lane[][] args, bool subtract)
        {
            int width = op is Opcode.Dp3 or Opcode.Dp4 ? 1 : args.Max(a => a.Length);
            Source[] sources = new Source[args.Length];
            for (int i = 0; i < args.Length; i++)
            {
                Source source = Read(args[i]);
                // SM2 and vertex shaders can read only one distinct register from
                // some banks per instruction. Stage the second one through r#.
                if (source.Reg.Bank is Bank.Const or Bank.Input or Bank.Texture &&
                    sources.Take(i).Any(s => s.Reg.Bank == source.Reg.Bank && s.Reg != source.Reg))
                {
                    source = Materialize(args[i].Length == 1 ? Enumerable.Repeat(args[i][0], width).ToArray() : args[i]);
                }

                sources[i] = subtract && i == 1 ? source with { Negate = true } : source;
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
            if (coord.Swizzle != 0xe4 || coord.Reg.Bank == Bank.Const)
            {
                coord = Materialize(uv);
            }

            Reg dst = Temp();
            Emit(lod == null ? Opcode.TexLd : Opcode.TexLdL, dst, 15, coord, new Source(new Reg(Bank.Sampler, sampler)));
            return Vector(dst, 4);
        }

        private readonly MathOps math;

        private Lane[] Complex(ScalarOp op, Lane[] value)
        {
            var opcode = op switch
            {
                ScalarOp.Reciprocal => Opcode.Rcp,
                ScalarOp.InverseSqrt => Opcode.Rsq,
                ScalarOp.Log2 => Opcode.Log,
                ScalarOp.Exp2 => Opcode.Exp,
                _ => throw new InvalidDataException("Unsupported D3D9 scalar instruction.")
            };
            Reg dst = Temp();
            for (int i = 0; i < value.Length; i++)
            {
                Emit(opcode, dst, 1 << i, Read([value[i]]));
            }

            return Vector(dst, value.Length);
        }

        private Lane[] Dot(Lane[] a, Lane[] b)
        {
            if (a.Length == 1)
            {
                return Alu(Opcode.Mul, a, b);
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
            if (op is Op.Label or Op.Return or Op.Branch or Op.BranchConditional or Op.LoopMerge or
                Op.SelectionMerge or Op.Phi or Op.Switch || values.TryAlias(op, a) ||
                values.TryMatrix(op, a, (x, y) => Alu(Opcode.Mul, x, y), (x, y) => Alu(Opcode.Add, x, y), Dot))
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
                Op.FNegate => Sub(Zero, Arg(2)),
                Op.ConvertFToS or Op.ConvertFToU => math.Truncate(Arg(2), op == Op.ConvertFToS),
                Op.FOrdEqual or Op.FOrdNotEqual or Op.FOrdLessThan or Op.FOrdGreaterThan or
                    Op.FOrdLessThanEqual or Op.FOrdGreaterThanEqual => Compare(op, Arg(2), Arg(3)),
                Op.LogicalNot => Sub(One, Arg(2)),
                Op.LogicalAnd => Alu(Opcode.Min, Arg(2), Arg(3)),
                Op.LogicalOr => Alu(Opcode.Max, Arg(2), Arg(3)),
                Op.Any => Reduce(Opcode.Max, Arg(2)),
                Op.All => Reduce(Opcode.Min, Arg(2)),
                Op.Select => Select(Arg(2), Arg(3), Arg(4)),
                Op.FMul or Op.VectorTimesScalar => Alu(Opcode.Mul, Arg(2), Arg(3)),
                Op.FRem or Op.FMod => math.Remainder(Arg(2), Arg(3), op == Op.FRem),
                Op.FDiv => Alu(Opcode.Mul, Arg(2), Complex(ScalarOp.Reciprocal, Arg(3))),
                Op.Dot => Dot(Arg(2), Arg(3)),
                Op.ExtInst when a[2] == module.Glsl => math.Intrinsic(a, values),
                Op.ImageSampleImplicitLod when a.Length == 4 || a[4] == 0 => Sample(values.Samplers[a[2]], Arg(3)),
                Op.ImageSampleExplicitLod when a.Length == 6 && a[4] == 2 => Sample(values.Samplers[a[2]], Arg(3), Arg(5)),
                _ => throw new InvalidDataException($"Unsupported D3D9 SPIR-V Op{op}.")
            };
            values.Add(a[1], result);

        }
    }
}
