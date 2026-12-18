namespace WindEngine.Shaders.Compiler
{
    // Values match USSE VCOMP op2. DX9 maps these to scalar RCP/RSQ/LOG/EXP.
    internal enum ScalarOp { Reciprocal, InverseSqrt, Log2, Exp2 }

    // Express GLSL.std.450 operations in terms of the small vector instruction
    // set available on both legacy targets. Backends own selection and swizzles.
    internal abstract class ShaderMath<T> where T : struct
    {
        protected abstract T Literal(int bits);
        protected virtual bool ProjectGeometry => true;
        protected abstract T[] Scalar(ScalarOp op, T[] value);
        protected abstract T[] Abs(T[] x);
        protected abstract T[] Frac(T[] x);
        protected abstract T[] Add(T[] x, T[] y);
        protected abstract T[] Sub(T[] x, T[] y);
        protected abstract T[] Mul(T[] x, T[] y);
        protected abstract T[] Min(T[] x, T[] y);
        protected abstract T[] Max(T[] x, T[] y);
        protected abstract T[] Dot(T[] x, T[] y);
        protected abstract T[] Compare(Op op, T[] x, T[] y);
        protected abstract T[] Select(T[] condition, T[] yes, T[] no);
        protected virtual T[] Mad(T[] x, T[] y, T[] z) => Add(Mul(x, y), z);

        protected virtual T[] SelectNegative(T[] test, T[] negative, T[] nonnegative) =>
            Select(Compare(Op.FOrdLessThan, test, Constant(0, test.Length)), negative, nonnegative);

        private T[] Constant(float value, int count = 1) =>
            Enumerable.Repeat(Literal(BitConverter.SingleToInt32Bits(value)), count).ToArray();
        protected virtual T[] Negate(T[] x) => Sub(Constant(0), x);
        private T[] Floor(T[] x) => Sub(x, Frac(x));
        protected virtual T[] Clamp(T[] x, T[] low, T[] high) => Min(Max(x, low), high);
        private T[] Sqrt(T[] x) => Scalar(ScalarOp.Reciprocal, Scalar(ScalarOp.InverseSqrt, x));
        private T[] Length(T[] x) => x.Length == 1 ? Abs(x) : Sqrt(Dot(x, x));

        internal T[] Product(Instruction instruction, ShaderValues<T> values)
        {
            int[] a = instruction.Args;
            if (instruction.Paired is not { } other)
            {
                return Mul(values[a[2]], values[a[3]]);
            }

            T[] x = values[a[2]], first = values[a[3]], second = values[other.Args[3]];
            if (x.Length != 1 || first.Length != 1 || second.Length != 1)
            {
                throw new InvalidDataException("Expected scalar SPIR-V multiplication operands.");
            }

            var pair = Mul(x, [first[0], second[0]]);
            values.Add(other.Args[1], [pair[1]]);
            return [pair[0]];
        }

        private static T[] Project(T[] value, VectorProjection? projection)
        {
            if (projection == null || value.Length == 1)
            {
                return value;
            }

            if (value.Length != projection.Width)
            {
                throw new InvalidDataException("Incompatible SPIR-V vector operand width.");
            }

            return projection.Lanes.Select(i => value[i]).ToArray();
        }

        private static T[] Expand(T[] result, VectorProjection? projection)
        {
            if (projection == null)
            {
                return result;
            }

            if (result.Length != projection.Lanes.Length)
            {
                throw new InvalidDataException("Incompatible SPIR-V vector result width.");
            }

            // Keep the original indices for extracts and shuffles.
            T[] expanded = new T[projection.Width];
            for (int i = 0; i < result.Length; i++)
            {
                expanded[projection.Lanes[i]] = result[i];
            }

            return expanded;
        }

        internal T[] Divide(Instruction instruction, ShaderValues<T> values)
        {
            var projection = instruction.Projection;
            T[] x = Project(values[instruction.Args[2]], projection);
            T[] y = Project(values[instruction.Args[3]], projection);
            var result = instruction.Op == Op.FDiv ? Mul(x, Scalar(ScalarOp.Reciprocal, y)) :
                Remainder(x, y, instruction.Op == Op.FRem);
            return Expand(result, projection);
        }

        internal T[] ConvertToInteger(Instruction instruction, ShaderValues<T> values)
        {
            T[] x = Project(values[instruction.Args[2]], instruction.Projection);
            bool signed = instruction.Op == Op.ConvertFToS;
            if (instruction.Paired is not { } other)
            {
                return Expand(Truncate(x, signed), instruction.Projection);
            }

            T[] y = Project(values[other.Args[2]], other.Projection);
            var pair = Truncate([.. x, .. y], signed);
            values.Add(other.Args[1], Expand(pair[x.Length..], other.Projection));
            return Expand(pair[..x.Length], instruction.Projection);
        }

        private T[] Truncate(T[] x, bool signed)
        {
            if (!signed)
            {
                return Floor(x);
            }

            T[] result = Floor(Abs(x));
            return SelectNegative(x, Negate(result), result);
        }

        internal T[] Remainder(T[] x, T[] y, bool signed)
        {
            // RCP is approximate. Truncating x * RCP(y) can turn an exact
            // multiple into a remainder almost as large as the divisor. Start
            // at the nearest multiple, then use the residual to choose the side.
            T[] quotient = Mul(x, Scalar(ScalarOp.Reciprocal, y));
            T[] nearest = Floor(Add(signed ? Abs(quotient) : quotient, Constant(0.5f)));
            if (signed)
            {
                // OpFRem takes the sign of the dividend.
                T[] divisor = Abs(y);
                T[] distance = Sub(Abs(x), Mul(nearest, divisor));
                T[] magnitude = SelectNegative(distance, Add(distance, divisor), distance);
                return SelectNegative(x, Negate(magnitude), magnitude);
            }

            // OpFMod takes the sign of the divisor.
            T[] residual = Sub(x, Mul(nearest, y));
            T[] relative = SelectNegative(y, Negate(residual), residual);
            return SelectNegative(relative, Add(residual, y), residual);
        }

        // Fold a periodic input to [-pi/2, pi/2]. The odd ninth-degree Taylor
        // polynomial has a truncation error below 4e-6 on this interval. As on
        // the GPU, the phase loses precision for very large float arguments.
        private T[] Sin(T[] angle, T[] offset)
        {
            T[] phase = Frac(Mad(angle, Constant(1 / MathF.Tau), offset));
            T[] x = Mad(Abs(Sub(phase, Constant(0.5f))), Constant(-MathF.Tau), Constant(MathF.PI / 2));
            T[] x2 = Mul(x, x);
            T[] p = Mad(x2, Constant(1f / 362880), Constant(-1f / 5040));
            p = Mad(x2, p, Constant(1f / 120));
            p = Mad(x2, p, Constant(-1f / 6));
            return Mul(x, Mad(x2, p, Constant(1)));
        }

        private T[] Tan(T[] angle)
        {
            // Evaluate sine and cosine in parallel in the same polynomial.
            if (angle.Length <= 2)
            {
                int n = angle.Length;
                var pair = Sin([.. angle, .. angle], [.. Constant(0.25f, n), .. Constant(0.5f, n)]);
                return Mul(pair[..n], Scalar(ScalarOp.Reciprocal, pair[n..]));
            }
            return Mul(Sin(angle, Constant(0.25f)), Scalar(ScalarOp.Reciprocal, Sin(angle, Constant(0.5f))));
        }

        private T[] Sign(T[] x)
        {
            T[] zero = Constant(0, x.Length);
            return Sub(Compare(Op.FOrdGreaterThan, x, zero), Compare(Op.FOrdLessThan, x, zero));
        }

        private T[] SmoothStep(T[] low, T[] high, T[] x)
        {
            T[] t = Clamp(Mul(Sub(x, low), Scalar(ScalarOp.Reciprocal, Sub(high, low))), Constant(0), Constant(1));
            return Mul(Mul(t, t), Mad(Constant(-2), t, Constant(3)));
        }

        private T[] Cross(T[] x, T[] y, int[]? components)
        {
            if (x.Length != 3 || y.Length != 3)
            {
                throw new InvalidDataException("Cross requires two float3 vectors.");
            }

            if (components != null)
            {
                T[] Part(T[] value, int shift) => components.Select(i => value[(i + shift) % 3]).ToArray();
                return Sub(Mul(Part(x, 1), Part(y, 2)), Mul(Part(x, 2), Part(y, 1)));
            }
            T[] Rotate(T[] v) => [v[1], v[2], v[0]];
            return Rotate(Sub(Mul(x, Rotate(y)), Mul(Rotate(x), y)));
        }

        private T[] Refract(T[] incident, T[] normal, T[] eta, T[] n)
        {
            T[] k = Sub(Constant(1), Mul(Mul(eta, eta), Sub(Constant(1), Mul(n, n))));
            T[] scale = Mad(eta, n, Sqrt(Max(Constant(0), k)));
            T[] result = Sub(Mul(eta, incident), Mul(scale, normal));
            return SelectNegative(k, Constant(0, result.Length), result);
        }

        internal T[] Intrinsic(Instruction instruction, ShaderValues<T> values)
        {
            int[] args = instruction.Args;
            var op = (GlslOp)args[3];
            if (instruction.Paired is { } paired)
            {
                T[] first = Project(values[args[4]], instruction.Projection);
                T[] second = Project(values[paired.Args[4]], paired.Projection);
                static float Phase(GlslOp operation) => operation == GlslOp.Sin ? 0.25f : 0.5f;
                var angles = Sin([.. first, .. second],
                    [.. Constant(Phase(op), first.Length), .. Constant(Phase((GlslOp)paired.Args[3]), second.Length)]);
                values.Add(paired.Args[1], Expand(angles[first.Length..], paired.Projection));
                return Expand(angles[..first.Length], instruction.Projection);
            }
            int operands = op switch
            {
                GlslOp.FClamp or GlslOp.SClamp or GlslOp.UClamp or GlslOp.FMix or GlslOp.Fma or
                GlslOp.SmoothStep or GlslOp.FaceForward or GlslOp.Refract => 3,
                GlslOp.FMin or GlslOp.SMin or GlslOp.UMin or GlslOp.FMax or GlslOp.SMax or GlslOp.UMax or
                GlslOp.Pow or GlslOp.Step or GlslOp.Distance or GlslOp.Cross or GlslOp.Reflect => 2,
                _ => 1
            };
            if (args.Length != 4 + operands)
            {
                throw new InvalidDataException($"Unsupported or malformed GLSL.std.450 operation {op}.");
            }

            // Keep complete vectors for reductions. Only the per-component
            // arithmetic that follows the reduction can be narrowed.
            // Reflect reuses both dot operands directly in the multiply and
            // subtraction. Splitting either one forces another vector copy.
            bool keepVector = op == GlslOp.Reflect ||
                !ProjectGeometry && op is GlslOp.Refract or GlslOp.FaceForward or GlslOp.Normalize;
            var projection = keepVector ? null : instruction.Projection;
            T[] original = values[args[4]];
            T[] x = Project(original, projection);
            T[] Y() => Project(values[args[5]], projection);
            T[] Z() => Project(values[args[6]], projection);
            T[] result = op switch
            {
                GlslOp.Trunc => Truncate(x, true),
                GlslOp.FAbs or GlslOp.SAbs => Abs(x),
                GlslOp.FSign or GlslOp.SSign => Sign(x),
                GlslOp.Floor => Floor(x),
                GlslOp.Ceil => Add(x, Frac(Negate(x))),
                GlslOp.Fract => Frac(x),
                GlslOp.Radians => Mul(x, Constant(MathF.PI / 180)),
                GlslOp.Degrees => Mul(x, Constant(180 / MathF.PI)),
                GlslOp.Sin => Sin(x, Constant(0.25f)),
                GlslOp.Cos => Sin(x, Constant(0.5f)),
                GlslOp.Tan => Tan(x),
                GlslOp.Pow => Scalar(ScalarOp.Exp2, Mul(Scalar(ScalarOp.Log2, x), Y())),
                GlslOp.Exp => Scalar(ScalarOp.Exp2, Mul(x, Constant(1 / MathF.Log(2)))),
                GlslOp.Log => Mul(Scalar(ScalarOp.Log2, x), Constant(MathF.Log(2))),
                GlslOp.Exp2 => Scalar(ScalarOp.Exp2, x),
                GlslOp.Log2 => Scalar(ScalarOp.Log2, x),
                GlslOp.Sqrt => Sqrt(x),
                GlslOp.InverseSqrt => Scalar(ScalarOp.InverseSqrt, x),
                GlslOp.FMin or GlslOp.SMin or GlslOp.UMin => Min(x, Y()),
                GlslOp.FMax or GlslOp.SMax or GlslOp.UMax => Max(x, Y()),
                GlslOp.FClamp or GlslOp.SClamp or GlslOp.UClamp => Clamp(x, Y(), Z()),
                GlslOp.FMix => Mad(Sub(Y(), x), Z(), x),
                GlslOp.Fma => Mad(x, Y(), Z()),
                GlslOp.Step => Compare(Op.FOrdGreaterThanEqual, Y(), x),
                GlslOp.SmoothStep => SmoothStep(x, Y(), Z()),
                GlslOp.Length => Length(x),
                GlslOp.Distance => Length(Sub(x, Y())),
                GlslOp.Cross => Cross(original, values[args[5]], projection?.Lanes),
                GlslOp.Normalize => Mul(x, Scalar(ScalarOp.InverseSqrt, Dot(original, original))),
                GlslOp.FaceForward => SelectNegative(Dot(values[args[6]], values[args[5]]), x, Negate(x)),
                GlslOp.Reflect => Sub(x, Mul(Mul(Constant(2), Dot(values[args[5]], original)), Y())),
                GlslOp.Refract => Refract(x, Y(), Z(), Dot(values[args[5]], original)),
                _ => throw new InvalidDataException($"Unsupported GLSL.std.450 operation {op}.")
            };
            return Expand(result, projection);
        }
    }
}
