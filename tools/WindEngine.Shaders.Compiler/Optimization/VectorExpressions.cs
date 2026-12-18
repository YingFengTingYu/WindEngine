namespace WindEngine.Shaders.Compiler
{
    internal static class VectorExpressions
    {
        // Sine and cosine share a polynomial, differing only in phase. Group
        // independent calls in one block. Never move loads, samples or control
        // flow, or pair an angle that consumes the earlier result.
        internal static void PairAngles(ShaderModule module, List<Instruction> code)
        {
            bool IsAngle(Instruction inst) => inst.PairedAngle == null && inst.Op == Op.ExtInst &&
                inst.Args.Length == 5 &&
                inst.Args[2] == module.Glsl && (GlslOp)inst.Args[3] is GlslOp.Sin or GlslOp.Cos;

            for (int i = 0; i < code.Count; i++)
            {
                var first = code[i];
                if (!IsAngle(first) || !module.Widths.TryGetValue(first.Args[0], out int width) || width >= 4)
                {
                    continue;
                }

                HashSet<int> depends = [first.Args[1]];
                List<Instruction> before = [], after = [];
                for (int j = i + 1; j < code.Count; j++)
                {
                    var next = code[j];
                    if (IsAngle(next))
                    {
                        if (depends.Contains(next.Args[4]) || !module.Widths.TryGetValue(next.Args[0], out int other) ||
                            width + other > 4)
                        {
                            break;
                        }

                        code.RemoveRange(i, j - i + 1);
                        code.InsertRange(i, [.. before, first with { PairedAngle = next }, .. after]);
                        i = j - 1;
                        break;
                    }
                    if (next.Op is not (Op.FMul or Op.FAdd or Op.FSub or Op.FNegate or Op.VectorTimesScalar or
                        Op.CompositeExtract or Op.CompositeConstruct or Op.VectorShuffle or Op.CopyObject))
                    {
                        break;
                    }

                    if (next.Args.Skip(2).Any(depends.Contains))
                    {
                        depends.Add(next.Args[1]);
                        after.Add(next);
                    }
                    else
                    {
                        before.Add(next);
                    }
                }
            }
        }
    }

    // The two emitters expand intrinsics and matrices after Slang has optimized
    // its IR. Keep value numbers for the resulting vectors, including swizzles.
    internal readonly record struct VectorKey<T>(int Count, T X, T Y, T Z, T W) where T : struct
    {
        internal VectorKey(T[] lanes) : this(lanes.Length, lanes[0],
            lanes.Length > 1 ? lanes[1] : default, lanes.Length > 2 ? lanes[2] : default,
            lanes.Length > 3 ? lanes[3] : default)
        { }
    }

    internal sealed class VectorExpressions<T> where T : struct
    {
        private readonly Dictionary<T, int> constants = [];
        private readonly Dictionary<(Op, VectorKey<T>, VectorKey<T>), T[]> results = [];
        private readonly Dictionary<(ScalarOp, T), T> scalars = [];

        internal T Literal(T lane, int bits)
        {
            constants[lane] = bits;
            return lane;
        }

        internal void BeginBlock()
        {
            results.Clear();
            scalars.Clear();
        }

        // RCP, RSQ, EXP and LOG operate on individual components. If the
        // operand was splatted, one scalar instruction serves all its lanes.
        internal T[] Scalar(ScalarOp op, T[] input, Func<T[], T[]> emit)
        {
            List<T> missing = [];
            foreach (T lane in input)
            {
                if (op is ScalarOp.Reciprocal or ScalarOp.InverseSqrt &&
                    constants.TryGetValue(lane, out int bits) && bits == 0x3f800000)
                {
                    scalars[(op, lane)] = lane;
                }

                if (!scalars.ContainsKey((op, lane)) && !missing.Contains(lane))
                {
                    missing.Add(lane);
                }
            }
            if (missing.Count > 0)
            {
                T[] output = emit(missing.ToArray());
                for (int i = 0; i < missing.Count; i++)
                {
                    scalars.Add((op, missing[i]), output[i]);
                }
            }
            return input.Select(lane => scalars[(op, lane)]).ToArray();
        }

        internal bool IsConstant(T[] lanes) => lanes.All(constants.ContainsKey);

        internal bool Is(T[] lanes, int bits) =>
            lanes.All(lane => constants.TryGetValue(lane, out int value) && value == bits);

        internal T[] Binary(Op op, T[] x, T[] y, Func<int, T> literal, Func<T[]> emit)
        {
            var key = (op, new VectorKey<T>(x), new VectorKey<T>(y));
            if (!results.TryGetValue(key, out var value))
            {
                value = Fold(op, x, y, literal) ?? emit();
                results.Add(key, value);
            }
            return value;
        }

        private T[]? Fold(Op op, T[] x, T[] y, Func<int, T> literal)
        {
            int width = Math.Max(x.Length, y.Length);
            if (width > 4 || x.Length != width && x.Length != 1 || y.Length != width && y.Length != 1)
            {
                throw new InvalidDataException("Incompatible vector arithmetic operands.");
            }

            // Keep signed zero, infinities and NaNs out of unsafe identities
            // such as 0*x or x-x. Never fold a denormal on the host.
            if (x.Length == width && (op == Op.FMul && Is(y, 0x3f800000) || op == Op.FSub && Is(y, 0)))
            {
                return x;
            }

            if (op == Op.FMul && y.Length == width && Is(x, 0x3f800000))
            {
                return y;
            }

            Span<int> bits = stackalloc int[4];
            for (int i = 0; i < width; i++)
            {
                if (!constants.TryGetValue(x[x.Length == 1 ? 0 : i], out int lhs) ||
                    !constants.TryGetValue(y[y.Length == 1 ? 0 : i], out int rhs))
                {
                    return null;
                }

                float a = BitConverter.Int32BitsToSingle(lhs), b = BitConverter.Int32BitsToSingle(rhs);
                if (!Exact(a) || !Exact(b))
                {
                    return null;
                }

                float result = op switch
                {
                    Op.FMul => a * b,
                    Op.FAdd => a + b,
                    Op.FSub => a - b,
                    _ => throw new InvalidOperationException("Unexpected foldable operation.")
                };
                if (!Exact(result))
                {
                    return null;
                }

                bits[i] = BitConverter.SingleToInt32Bits(result);
            }
            T[] folded = new T[width];
            for (int i = 0; i < width; i++)
            {
                folded[i] = literal(bits[i]);
            }

            return folded;

            static bool Exact(float v) => v == 0 || float.IsNormal(v);
        }
    }
}
