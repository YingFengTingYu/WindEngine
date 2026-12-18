namespace WindEngine.Shaders.Compiler
{
    internal static class VectorExpressions
    {
        // A projection is safe only when every use selects known components.
        // Unknown consumers (including phi nodes and stores) keep the full
        // result. Scan the entire module, not just the producer's basic block.
        private static void FindProjections(ShaderModule module)
        {
            static bool ComponentWise(Op op) => op is Op.FDiv or Op.FRem or Op.FMod or Op.ConvertFToS or Op.ConvertFToU;

            Dictionary<int, (int Width, List<int> Lanes)> uses = [];
            foreach (var inst in module.Instructions)
            {
                var a = inst.Args;
                if ((ComponentWise(inst.Op) || inst.Op == Op.ExtInst && a[2] == module.Glsl) &&
                    module.Widths.TryGetValue(a[0], out int width) && width is >= 2 and <= 4)
                {
                    uses[a[1]] = (width, []);
                }
            }
            if (uses.Count == 0)
            {
                return;
            }

            // Keep the first consumer's order. Packing zx as xz would
            // require extra MOVs on ps_2_0 and undo the saved ALU work.
            void Use(int id, int lane)
            {
                if (!uses.TryGetValue(id, out var use))
                {
                    return;
                }

                if ((uint)lane >= use.Width)
                {
                    uses.Remove(id);
                }
                else if (!use.Lanes.Contains(lane))
                {
                    use.Lanes.Add(lane);
                }
            }

            foreach (var inst in module.Instructions)
            {
                int[] a = inst.Args;
                if (inst.Op == Op.CompositeExtract && a.Length == 4)
                {
                    Use(a[2], a[3]);
                }
                else if (inst.Op == Op.VectorShuffle && uses.TryGetValue(a[2], out var source))
                {
                    // Selectors index the concatenation of the two inputs.
                    foreach (int index in a.AsSpan(4))
                    {
                        if (index == -1)
                        {
                            continue;
                        }

                        if (index < source.Width)
                        {
                            Use(a[2], index);
                        }
                        else
                        {
                            Use(a[3], index - source.Width);
                        }
                    }
                }
                else
                {
                    // Counting literal words as IDs can only inhibit a projection.
                    int start = inst.Op == Op.ExtInst ? 4 : ComponentWise(inst.Op) ? 2 : 0;
                    foreach (int word in a.AsSpan(start))
                    {
                        uses.Remove(word);
                    }
                }
            }
            foreach (var block in module.Blocks)
            {
                for (int i = 0; i < block.Instructions.Count; i++)
                {
                    var inst = block.Instructions[i];
                    if ((ComponentWise(inst.Op) || inst.Op == Op.ExtInst) &&
                        uses.TryGetValue(inst.Args[1], out var use) && use.Lanes.Count > 0 && use.Lanes.Count < use.Width)
                    {
                        block.Instructions[i] = inst with { Projection = new(use.Width, use.Lanes.ToArray()) };
                    }
                }
            }
        }

        internal static void GroupOperations(ShaderModule module)
        {
            FindProjections(module);
            foreach (var block in module.Blocks)
            {
                PairUnary(module, block.Instructions);
                if (module.FloatConstants.Count > 1)
                {
                    PairScales(module, block.Instructions);
                }
            }
        }

        // Products of a common scalar with different literal coefficients
        // can be evaluated together. All operands are available at the first
        // multiply, so no instruction in between needs to be reordered.
        private static void PairScales(ShaderModule module, List<Instruction> code)
        {
            Dictionary<int, int> pending = [];
            int count = 0;
            for (int i = 0; i < code.Count; i++)
            {
                var inst = code[i];
                var a = inst.Args;
                if (inst.Op == Op.FMul && module.Widths.GetValueOrDefault(a[0]) == 1 &&
                    module.FloatConstants.ContainsKey(a[3]) && !module.FloatConstants.ContainsKey(a[2]))
                {
                    if (pending.Remove(a[2], out int at) && code[at].Args[3] != a[3])
                    {
                        code[at] = code[at] with { Paired = inst };
                        continue;
                    }
                    pending.Add(a[2], count);
                }
                code[count++] = inst;
            }
            code.RemoveRange(count, code.Count - count);
        }

        // Sine and cosine share a polynomial. Float-to-integer conversions
        // of the same signedness also share one component-wise sequence.
        // Never cross loads, samples, control flow or an operand dependency.
        private static void PairUnary(ShaderModule module, List<Instruction> code)
        {
            int Width(Instruction inst) => inst.Projection?.Lanes.Length ?? module.Widths.GetValueOrDefault(inst.Args[0], 4);
            bool Candidate(Instruction inst) => inst.Paired == null &&
                (inst.Op is Op.ConvertFToS or Op.ConvertFToU ||
                inst.Op == Op.ExtInst && inst.Args.Length == 5 &&
                inst.Args[2] == module.Glsl && (GlslOp)inst.Args[3] is GlslOp.Sin or GlslOp.Cos);

            for (int i = 0; i < code.Count; i++)
            {
                var first = code[i];
                if (!Candidate(first) || Width(first) >= 4)
                {
                    continue;
                }

                HashSet<int> depends = [first.Args[1]];
                List<Instruction> before = [], after = [];
                for (int j = i + 1; j < code.Count; j++)
                {
                    var next = code[j];
                    if (next.Op == first.Op && Candidate(next))
                    {
                        if (depends.Contains(next.Args[first.Op == Op.ExtInst ? 4 : 2]) ||
                            Width(first) + Width(next) > 4)
                        {
                            break;
                        }

                        code.RemoveRange(i, j - i + 1);
                        code.InsertRange(i, [.. before, first with { Paired = next }, .. after]);
                        i = j - 1;
                        break;
                    }
                    if (next.Op is not (Op.FMul or Op.FAdd or Op.FSub or Op.FNegate or Op.VectorTimesScalar or
                        Op.CompositeExtract or Op.CompositeConstruct or Op.VectorShuffle or Op.CopyObject or
                        Op.ConvertSToF or Op.ConvertUToF))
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
