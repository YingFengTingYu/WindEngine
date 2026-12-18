using System.Runtime.InteropServices;
using WindEngine.Shaders.Compiler;
using WindEngine.Shaders.Compiler.Direct3D9;
using WindEngine.Shaders.Compiler.Gxm;
using WindEngine.Shaders.Compiler.Spirv;

internal static class ShaderCompilerTests
{
    // A fragment shader returning a constant or a varying, built without any native frontend.
    private static byte[] Fragment(int arithmetic = 0, bool liveInput = false)
    {
        List<uint> words =
        [
            0x07230203, 0x00010000, 0, (uint)arithmetic + 14, 0,
            0x20011, 1,                         // Shader
            0x3000e, 0, 1,                      // Logical GLSL450
            0x6000f, 4, 1, 0x6e69616d, 0, 2,    // main, output %2
            0x30010, 1, 7,                      // OriginUpperLeft
            0x40047, 2, 30, 0,                  // Location 0
            0x20013, 3, 0x30021, 4, 3,          // void, function type
            0x30016, 5, 32, 0x40017, 6, 5, 4,  // float, float4
            0x40020, 7, 3, 6, 0x4003b, 7, 2, 3,
            0x4002b, 5, 8, 0x3f800000,
            0x7002c, 6, 9, 8, 8, 8, 8,
            0x50036, 3, 1, 0, 4,
            0x200f8, 10
        ];
        uint color = 9;
        if (liveInput)
        {
            int entry = words.IndexOf(0x6000f);
            words[entry] = 0x7000f;
            words.Insert(entry + 6, 12);
            words.InsertRange(words.IndexOf(0x20013), [0x40047, 12, 30, 1]); // COLOR0
            words.InsertRange(words.IndexOf(0x50036), [0x40020, 11, 1, 6, 0x4003b, 11, 12, 1]);
            words.AddRange([0x4003d, 6, 13, 12]); // load float4
            color = 13;
        }
        for (uint i = 0; i < arithmetic; i++)
        {
            words.AddRange([0x50083, 6, 14 + i, color, 9]); // FSub
            color = 14 + i;
        }
        words.AddRange([0x3003e, 2, color, 0x100fd, 0x10038]);
        return MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(words)).ToArray();
    }

    public static void SharedPipeline()
    {
        var shader = Fragment();
        var module = SpirvReader.Read(shader, ShaderStage.Fragment);
        module.Blocks.Add(new BasicBlock(11) { Successors = [10] });
        ControlFlow.Prepare(module);
        if (module.Blocks.Count != 1 || module.Blocks[0].Label != 10)
            throw new Exception("Unreachable SPIR-V block survived optimization.");

        var intervals = new LiveIntervals(2);
        intervals.Touch(0, 0);
        intervals.Touch(0, 2);
        intervals.Touch(1, 3);
        intervals.Allocate("test", 1, out _);
        intervals.ExtendLoop(1, 4);
        Reject(() => intervals.Allocate("test", 1, out _));

        var arithmetic = new LiveIntervals(2);
        arithmetic.Touch(0, 0);
        arithmetic.Touch(0, 1);
        arithmetic.Touch(1, 1, afterReads: true);
        arithmetic.Allocate("in-place", 1, out _);
        arithmetic.ExtendLoop(1, 2);
        Reject(() => arithmetic.Allocate("loop", 1, out _));

        GxpCompiler.ValidateBinary(GxpCompiler.Compile(shader, ShaderStage.Fragment, []), ShaderStage.Fragment);
        var noStore = MemoryMarshal.Cast<byte, uint>(shader).ToArray().ToList();
        noStore.RemoveRange(noStore.IndexOf(0x3003e), 3);
        Reject(() => GxpCompiler.Compile(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(noStore)), ShaderStage.Fragment, []));
        Reject(() => GxpCompiler.Compile(shader, ShaderStage.Vertex, []));
        Reject(() => D3D9Compiler.Compile(shader, ShaderStage.Vertex, []));
        Reject(() => D3D9Compiler.Compile(shader[..^4], ShaderStage.Fragment, []));
        Reject(() => GxpCompiler.Compile(shader[..^1], ShaderStage.Fragment, []));
        shader[23] = 0x7f; // truncated instruction
        Reject(() => D3D9Compiler.Compile(shader, ShaderStage.Fragment, []));
    }

    public static void Bytecode()
    {
        foreach (int model in new[] { 2, 3 })
        {
            var shader = Fragment(40, liveInput: true);
            byte[] code = D3D9Compiler.Compile(shader, ShaderStage.Fragment, [], model);
            if (!code.AsSpan().SequenceEqual(D3D9Compiler.Compile(shader, ShaderStage.Fragment, [], model)))
                throw new Exception("D3D9 output was not deterministic.");
            var words = MemoryMarshal.Cast<byte, uint>(code.AsSpan());
            if (words[0] != (model == 2 ? 0xffff0200 : 0xffff0300) || words[1] != 0x05000051 ||
                words[2] != 0xa00f0000 || words[3] != 0x3f800000 || words[^1] != 0xffff ||
                words[7] != 0x0200001f)
                throw new Exception("Unexpected pixel shader header, DEF, DCL or END.");
            const int end = 10 + 40 * 4;
            for (int i = 10; i < end; i += 4)
            {
                bool writesColor = model == 3 && i == end - 4;
                uint dst = words[i + 1];
                if (words[i] != 0x03000002 || words[i + 3] != 0xa1000000 ||
                    (writesColor ? dst != 0x800f0800 : dst is not (0x800f0000 or 0x800f0001)))
                    throw new Exception("Expected ADD with negated c0.x and reusable temporaries.");
            }
            if (model == 2 ? words.Length != end + 4 || words[end] != 0x02000001 ||
                words[end + 1] != 0x800f0800 : words.Length != end + 1)
                throw new Exception("Only ps_2_0 requires a trailing MOV to oC0.");
            D3D9Compiler.ValidateBinary(code, ShaderStage.Fragment);
            Reject(() => D3D9Compiler.ValidateBinary(code, ShaderStage.Vertex));
            Reject(() => D3D9Compiler.ValidateBinary(code[..^4], ShaderStage.Fragment));
            code[7] = 15;
            Reject(() => D3D9Compiler.ValidateBinary(code, ShaderStage.Fragment));
        }
        Reject(() => D3D9Compiler.Compile(Fragment(65, liveInput: true), ShaderStage.Fragment, [], 2));
    }

    public static void Optimizations()
    {
        // 256 intermediary values would exceed both ps_2_0 and GXP limits.
        byte[] folded = Fragment(256);
        uint result = BitConverter.SingleToUInt32Bits(-255);
        foreach (int model in new[] { 2, 3 })
        {
            var code = D3D9Compiler.Compile(folded, ShaderStage.Fragment, [], model);
            var words = MemoryMarshal.Cast<byte, uint>(code.AsSpan());
            if (words[1] != 0x05000051 || !words[3..7].Contains(result) ||
                words[7] != 0x02000001 || words.Length != (model == 2 ? 14 : 11))
                throw new Exception("Constant folding should leave one DEF and only the required MOVs.");
        }
        var gxp = GxpCompiler.Compile(folded, ShaderStage.Fragment, []);
        var data = MemoryMarshal.Cast<byte, uint>(gxp.AsSpan());
        if (data[0x70 / 4] > 8 || !data.Contains(result) || data[0x3c / 4] > 3)
            throw new Exception("GXM retained unused intermediate constants or arithmetic.");

        // input * 0.5 + 0.5, with and without SPIR-V NoContraction.
        var source = MemoryMarshal.Cast<byte, uint>(Fragment(2, liveInput: true)).ToArray().ToList();
        source[source.IndexOf(0x3f800000)] = 0x3f000000;
        source[source.IndexOf(0x50083)] = 0x50085; // FMul
        source[source.IndexOf(0x50083)] = 0x50081; // FAdd
        foreach (bool precise in new[] { false, true })
        {
            if (precise) source.InsertRange(source.IndexOf(0x20013), [0x30047, 15, 42]);
            var shader = MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(source));
            foreach (int model in new[] { 2, 3 })
            {
                var code = D3D9Compiler.Compile(shader, ShaderStage.Fragment, [], model);
                var words = MemoryMarshal.Cast<byte, uint>(code.AsSpan());
                if (precise ? words[10] != 0x03000005 || words[14] != 0x03000002 : words[10] != 0x04000004)
                    throw new Exception("MAD contraction must respect the SPIR-V precision constraint.");
            }
        }
    }

    public static void VertexFetch()
    {
        // Pass the input xy through to position. Only the two FLOAT2 inputs
        // supply the missing (0, 1) via vertex fetch. COLOR0 has real zw.
        foreach (var (location, z, w) in new (uint, uint, uint)[]
            { (0, 0, 1), (1, 0, 1), (2, 0, 1), (0, 1, 1), (0, 0, 0) })
        {
            uint type = location == 2 ? 6u : 14u;
            uint[] words =
            [
                0x07230203, 0x00010000, 0, 17, 0, 0x20011, 1, 0x3000e, 0, 1,
                0x7000f, 0, 1, 0x6e69616d, 0, 2, 12,
                0x40047, 2, 11, 0, 0x40047, 12, 30, location,
                0x20013, 3, 0x30021, 4, 3, 0x30016, 5, 32, 0x40017, 6, 5, 4, 0x40017, 14, 5, 2,
                0x40020, 7, 3, 6, 0x4003b, 7, 2, 3, 0x40020, 11, 1, type, 0x4003b, 11, 12, 1,
                0x4002b, 5, 8, 0, 0x4002b, 5, 9, 0x3f800000,
                0x50036, 3, 1, 0, 4, 0x200f8, 10, 0x4003d, type, 13, 12,
                0x7004f, 14, 15, 13, 13, 0, 1, 0x60050, 6, 16, 15, 8 + z, 8 + w,
                0x3003e, 2, 16, 0x100fd, 0x10038
            ];
            foreach (int model in new[] { 2, 3 })
            {
                var code = D3D9Compiler.Compile(MemoryMarshal.AsBytes(words.AsSpan()), ShaderStage.Vertex, [], model);
                D3D9Compiler.ValidateBinary(code, ShaderStage.Vertex);
                var tokens = MemoryMarshal.Cast<byte, uint>(code.AsSpan());
                bool direct = tokens.Length == (model == 2 ? 8 : 11) &&
                    tokens[^4] == 0x02000001 && tokens[^2] == 0x90e40000 + location;
                if (direct != (location < 2 && z == 0 && w == 1))
                    throw new Exception("Vertex fetch must preserve explicit components and COLOR0.");
            }
        }
    }

    public static void UndefinedLanes()
    {
        var words = MemoryMarshal.Cast<byte, uint>(Fragment(liveInput: true)).ToArray().ToList();
        words[3] = 19;
        words.InsertRange(words.IndexOf(0x50036), [
            0x30001, 5, 14, 0x7002c, 6, 15, 14, 8, 8, 14, // undef, 1, 1, undef
            0x3002e, 6, 16 // null vector
        ]);
        words.InsertRange(words.IndexOf(0x3003e), [
            0x9004f, 6, 17, 13, 15, 2, uint.MaxValue, 4, 5,
            0x50081, 6, 18, 17, 16
        ]);
        words[^3] = 18;
        byte[] Bytes() => MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(words)).ToArray();
        var module = SpirvReader.Read(Bytes(), ShaderStage.Fragment);
        var values = new ShaderValues<int>();
        values.BindConstants(module, bits => bits);
        values.Add(13, [1, 2, 3, 4]);
        values.TryAlias(Op.VectorShuffle, module.Instructions.Single(x => x.Op == Op.VectorShuffle).Args);
        if (!values[17].SequenceEqual([3, 0, 0, 0x3f800000]) || values[16].Any(bit => bit != 0))
            throw new Exception("Undefined lanes must not overwrite defined ones.");
        GxpCompiler.ValidateBinary(GxpCompiler.Compile(Bytes(), ShaderStage.Fragment, []), ShaderStage.Fragment);
        foreach (int model in new[] { 2, 3 })
            D3D9Compiler.ValidateBinary(D3D9Compiler.Compile(Bytes(), ShaderStage.Fragment, [], model), ShaderStage.Fragment);

        int index = words.IndexOf(uint.MaxValue);
        words[index] = 8; // Only 0xffffffff is an undefined shuffle component.
        Reject(() => D3D9Compiler.Compile(Bytes(), ShaderStage.Fragment, []));
        Reject(() => GxpCompiler.Compile(Bytes(), ShaderStage.Fragment, []));
        words[index] = uint.MaxValue;
        words[words.IndexOf(0x30001) + 1] = 7; // pointer
        Reject(() => D3D9Compiler.Compile(Bytes(), ShaderStage.Fragment, []));
        Reject(() => GxpCompiler.Compile(Bytes(), ShaderStage.Fragment, []));
    }

    public static void ProjectedRoots()
    {
        foreach (bool full in new[] { false, true })
        {
            // sqrt(input).zxzx. A second consumer of the full result
            // prevents narrowing even when the shuffle appears first.
            var words = MemoryMarshal.Cast<byte, uint>(Fragment(liveInput: true)).ToArray().ToList();
            words[3] = 18;
            words.InsertRange(words.IndexOf(0x3000e), [0x6000b, 14, 0x4c534c47, 0x6474732e, 0x3035342e, 0]);
            words.InsertRange(words.IndexOf(0x3003e), [
                0x6000c, 6, 15, 14, 31, 13,
                0x9004f, 6, 16, 15, 15, 2, 0, 6, 4,
                0x50081, 6, 17, 16, full ? 15u : 13u
            ]);
            words[^3] = 17;
            var source = MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(words));
            foreach (int model in new[] { 2, 3 })
            {
                var code = D3D9Compiler.Compile(source, ShaderStage.Fragment, [], model);
                var tokens = MemoryMarshal.Cast<byte, uint>(code.AsSpan());
                int roots = full ? 4 : 2;
                if (tokens.Count(0x02000007u) != roots || tokens.Count(0x02000006u) != roots)
                    throw new Exception("Only live square roots should emit RSQ/RCP pairs.");
            }
            GxpCompiler.ValidateBinary(GxpCompiler.Compile(source, ShaderStage.Fragment, []), ShaderStage.Fragment);
        }
    }

    public static void ProjectedDivision()
    {
        foreach (uint remainder in new uint[] { 0x5008c, 0x5008d })
        {
            // Combine quotient.z and remainder.y from two float4 operands.
            // FRem and FMod both need the same two reciprocal instructions.
            var words = MemoryMarshal.Cast<byte, uint>(Fragment(liveInput: true)).ToArray().ToList();
            words[3] = 17;
            words.InsertRange(words.IndexOf(0x3003e), [
                0x50088, 6, 14, 9, 13,
                remainder, 6, 15, 9, 13,
                0x9004f, 6, 16, 14, 15, 2, 5, 5, 2
            ]);
            words[^3] = 16;
            var source = MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(words));
            foreach (int model in new[] { 2, 3 })
            {
                var code = D3D9Compiler.Compile(source, ShaderStage.Fragment, [], model);
                D3D9Compiler.ValidateBinary(code, ShaderStage.Fragment);
                if (MemoryMarshal.Cast<byte, uint>(code.AsSpan()).Count(0x02000006u) != 2)
                    throw new Exception("A two-source shuffle should retain only the selected reciprocals.");
            }
            GxpCompiler.ValidateBinary(GxpCompiler.Compile(source, ShaderStage.Fragment, []), ShaderStage.Fragment);
        }
    }

    public static void VectorMath()
    {
        foreach (bool chained in new[] { false, true })
        {
            // Pair sin(input.x) and cos(input.y), but never cos(sin(input.x)+1).
            var words = MemoryMarshal.Cast<byte, uint>(Fragment(liveInput: true)).ToArray().ToList();
            words[3] = 21;
            words.InsertRange(words.IndexOf(0x3000e), [0x6000b, 14, 0x4c534c47, 0x6474732e, 0x3035342e, 0]);
            words.InsertRange(words.IndexOf(0x3003e), [
                0x50051, 5, 15, 13, 0,
                0x6000c, 5, 16, 14, 13, 15,
                0x50081, 5, 17, 16, 8,
                0x50051, 5, 18, 13, 1,
                0x6000c, 5, 19, 14, 14, chained ? 17u : 18u,
                0x70050, 6, 20, 16, 17, 19, 8
            ]);
            words[^3] = 20;
            var source = MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(words));
            var program = SpirvReader.Read(source, ShaderStage.Fragment);
            if (program.Instructions.Any(inst => inst.Op == Op.ExtInst && inst.Paired != null) == chained)
                throw new Exception("Incorrect pairing of sine and cosine operands.");
            var code = D3D9Compiler.Compile(source, ShaderStage.Fragment, []);
            if (MemoryMarshal.Cast<byte, uint>(code.AsSpan()).Count(0x02000013u) != (chained ? 2 : 1))
                throw new Exception("Each polynomial should require one FRC.");
            GxpCompiler.ValidateBinary(GxpCompiler.Compile(source, ShaderStage.Fragment, []), ShaderStage.Fragment);
        }
    }

    // Emulate a one-ULP error in either direction without depending on a
    // particular GPU's RCP precision. This exercises the shared lowering.
    private sealed class RemainderMath(bool roundUp) : ShaderMath<float>
    {
        protected override float Literal(int bits) => BitConverter.Int32BitsToSingle(bits);
        protected override float[] Scalar(ScalarOp op, float[] value)
        {
            if (op != ScalarOp.Reciprocal) throw new NotSupportedException();
            float r = 1f / value[0];
            return [roundUp ? MathF.BitIncrement(r) : MathF.BitDecrement(r)];
        }
        protected override float[] Abs(float[] x) => [MathF.Abs(x[0])];
        protected override float[] Frac(float[] x) => [x[0] - MathF.Floor(x[0])];
        protected override float[] Add(float[] x, float[] y) => [x[0] + y[0]];
        protected override float[] Sub(float[] x, float[] y) => [x[0] - y[0]];
        protected override float[] Mul(float[] x, float[] y) => [x[0] * y[0]];
        protected override float[] SelectNegative(float[] test, float[] negative, float[] nonnegative) =>
            test[0] < 0 ? negative : nonnegative;
        protected override float[] Min(float[] x, float[] y) => throw new NotSupportedException();
        protected override float[] Max(float[] x, float[] y) => throw new NotSupportedException();
        protected override float[] Dot(float[] x, float[] y) => throw new NotSupportedException();
        protected override float[] Compare(Op op, float[] x, float[] y) => throw new NotSupportedException();
        protected override float[] Select(float[] condition, float[] yes, float[] no) => throw new NotSupportedException();
    }

    public static void RemainderBoundaries()
    {
        foreach (var math in new[] { new RemainderMath(false), new RemainderMath(true) })
        foreach (float divisor in new[] { .09375f, -.21875f, .75f, -.9375f })
        foreach (int multiple in new[] { -12, -5, -1, 1, 5, 12 })
        {
            float t = divisor * multiple;
            foreach (float x in new[] { t, MathF.BitIncrement(t), MathF.BitDecrement(t), t + divisor / 2 })
            {
                float rem = x % divisor;
                float mod = rem != 0 && MathF.Sign(rem) != MathF.Sign(divisor) ? rem + divisor : rem;
                if (math.Remainder([x], [divisor], true)[0] != rem || math.Remainder([x], [divisor], false)[0] != mod)
                    throw new Exception($"Incorrect OpFRem or OpFMod near {x} / {divisor}.");
            }
        }
    }

    public static void ShaderModel2Operands()
    {
        string[] legal = ["xxxx", "yyyy", "zzzz", "wwww", "xyzw", "yzxw", "zxyw", "wzyx"];
        for (int mask = 1; mask < 16; mask++)
        {
            for (int swizzle = 0; swizzle < 256; swizzle++)
            {
                string Pattern(int code) => new(Enumerable.Range(0, 4).Select(i => "xyzw"[code >> (2 * i) & 3]).ToArray());
                string desired = Pattern(swizzle);
                bool Matches(string p) => Enumerable.Range(0, 4).All(i => (mask & 1 << i) == 0 || p[i] == desired[i]);
                int result = D3D9Compiler.PixelSwizzle2(swizzle, mask);
                if (result < 0 ? legal.Any(Matches) : !legal.Contains(Pattern(result)) || !Matches(Pattern(result)))
                    throw new Exception($"Invalid ps_2_0 swizzle choice for {desired}, mask {mask}.");
            }
        }

        var passThrough = D3D9Compiler.Compile(Fragment(liveInput: true), ShaderStage.Fragment, [], 2);
        var instructions = MemoryMarshal.Cast<byte, uint>(passThrough.AsSpan());
        if (instructions.Length != 8 || instructions[4] != 0x02000001 ||
            instructions[5] != 0x800f0800 || instructions[6] != 0x90e40000)
            throw new Exception("Expected a single unmodified MOV from v0 to oC0.");

        var targets = MemoryMarshal.Cast<byte, uint>(Fragment()).ToArray().ToList();
        int entry = targets.IndexOf(0x6000f);
        targets[entry] = 0x7000f;
        targets.Insert(entry + 6, 11);
        int location = targets.IndexOf(0x20013);
        targets.InsertRange(location, [0x40047, 11, 30, 2]);
        targets.InsertRange(targets.IndexOf(0x50036), [0x4003b, 7, 11, 3]);
        targets.InsertRange(targets.IndexOf(0x100fd), [0x3003e, 11, 9]);
        byte[] MultipleOutputs(int model) => D3D9Compiler.Compile(
            MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(targets)), ShaderStage.Fragment, [], model);
        Reject(() => MultipleOutputs(2)); // oC1 missing
        D3D9Compiler.ValidateBinary(MultipleOutputs(3), ShaderStage.Fragment);
        targets[location + 3] = 1;
        D3D9Compiler.ValidateBinary(MultipleOutputs(2), ShaderStage.Fragment);

        // GLSL.std.450 Fma of three values in c0. SM2 must stage one in TEMP.
        var words = MemoryMarshal.Cast<byte, uint>(Fragment()).ToArray().ToList();
        words.InsertRange(words.IndexOf(0x3000e), [0x6000b, 11, 0x4c534c47, 0x6474732e, 0x3035342e, 0]);
        words.InsertRange(words.IndexOf(0x3003e), [0x8000c, 6, 12, 11, 50, 9, 9, 9]);
        words[^3] = 12;
        foreach (int model in new[] { 2, 3 })
        {
            byte[] code = D3D9Compiler.Compile(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(words)), ShaderStage.Fragment, [], model);
            var tokens = MemoryMarshal.Cast<byte, uint>(code.AsSpan());
            int mad = tokens.IndexOf(0x04000004u);
            if (mad < 0 || tokens.Slice(mad + 2, 3).ToArray().Count(src => src >> 28 == 10) != model)
                throw new Exception("Incorrect number of constant reads in MAD.");
        }
    }

    private static List<uint> SamplingFragment()
    {
        var source = MemoryMarshal.Cast<byte, uint>(Fragment(liveInput: true)).ToArray().ToList();
        source[3] = 36;
        int entry = source.IndexOf(0x7000f);
        source[entry] = 0x8000f;
        source.Insert(entry + 7, 17);
        source.InsertRange(source.IndexOf(0x20013), [0x40047, 17, 30, 0, 0x40047, 21, 33, 0]);
        source.InsertRange(source.IndexOf(0x50036), [
            0x20014, 14, 0x40017, 15, 5, 2, // bool, float2
            0x40020, 16, 1, 15, 0x4003b, 16, 17, 1, // UV
            0x90019, 18, 5, 1, 0, 0, 0, 1, 0, 0x3001b, 19, 18,
            0x40020, 20, 0, 19, 0x4003b, 20, 21, 0 // sampler2D
        ]);
        source.RemoveRange(source.Count - 5, 5);
        source.AddRange([0x4003d, 15, 22, 17, 0x4003d, 19, 23, 21, 0x50051, 5, 24, 13, 0]);
        return source;
    }

    public static void TextureDependencies()
    {
        static int[] Compile(int length, int chains = 1, bool computed = false, int model = 2)
        {
            var source = SamplingFragment();
            uint next = 25, sum = 0, start = 22;
            for (int chain = 0; chain < chains; chain++)
            {
                if (computed || chain > 0)
                {
                    source.AddRange([0x50081, 15, next, start, 22]); // offset the initial UV
                    start = next++;
                }
                uint uv = start, sample = 0;
                for (int i = 0; i < length; i++)
                {
                    if (i != 0)
                    {
                        source.AddRange([0x7004f, 15, next, sample, sample, 0, 1]); // previous sample.xy
                        uv = next++;
                    }
                    source.AddRange([0x50057, 6, next, 23, uv]);
                    sample = next++;
                }
                if (chain != 0)
                {
                    source.AddRange([0x50081, 6, next, sum, sample]);
                    sample = next++;
                }
                sum = sample;
            }
            source[3] = next;
            source.AddRange([0x3003e, 2, sum, 0x100fd, 0x10038]);
            var code = D3D9Compiler.Compile(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(source)), ShaderStage.Fragment, [], model);
            D3D9Compiler.ValidateBinary(code, ShaderStage.Fragment);
            var words = MemoryMarshal.Cast<byte, uint>(code.AsSpan());
            List<int> writes = [];
            for (int i = 1; i < words.Length - 1; i += 1 + (int)(words[i] >> 24 & 15))
            {
                if (words[i] == 0x03000042)
                    writes.Add((int)(words[i + 1] & 0x7ff));
            }
            if (writes.Count != length * chains)
                throw new Exception("Texture sampling chain changed length.");
            return writes.ToArray();
        }

        Compile(4);
        Compile(3, computed: true);
        Reject(() => Compile(5));
        Reject(() => Compile(4, computed: true));
        Compile(6, computed: true, model: 3);

        // The first read from t0 can write a fresh r# at order zero. All
        // remaining taps use computed coordinates and consume at least one
        // order per write, even if another value overwrote the register.
        int[] taps = Compile(1, 32);
        if (taps.Skip(1).GroupBy(r => r).Any(g => g.Count() > 3))
            throw new Exception("Independent texture reads formed a fourth-order dependency.");
        Compile(3, 10, computed: true);
    }

    public static void TextureGradients()
    {
        // Compare direct UV, dependent coordinates and explicit LOD in the
        // same branch. Changing a single selection hint must preserve legality.
        static uint[] Compile(bool computed, uint hint, bool lod = false, bool loop = false, int model = 3)
        {
            var source = SamplingFragment();
            if (loop)
                source.AddRange([0x200f9, 25, 0x200f8, 25, 0x700f5, 6, 26, 13, 10, 31, 30]);
            source.AddRange([0x500b8, 14, 27, 24, 8]);
            if (loop)
                source.AddRange([0x400f6, 32, 30, 0, 0x400fa, 27, 28, 32]);
            else
                source.AddRange([0x300f7, 32, hint, 0x400fa, 27, 28, 30]);
            source.AddRange([0x200f8, 28]);
            if (computed)
                source.AddRange([0x50085, 15, 29, 22, 22]); // uv * uv
            uint uv = computed ? 29u : 22u;
            if (lod)
                source.AddRange([0x70058, 6, 31, 23, uv, 2, 8]);
            else
                source.AddRange([0x50057, 6, 31, 23, uv]);
            if (loop)
                source.AddRange([0x200f9, 30, 0x200f8, 30, 0x200f9, 25, 0x200f8, 32, 0x3003e, 2, 26]);
            else
                source.AddRange([0x200f9, 32, 0x200f8, 30, 0x200f9, 32,
                    0x200f8, 32, 0x700f5, 6, 33, 31, 28, 13, 30, 0x3003e, 2, 33]);
            source.AddRange([0x100fd, 0x10038]);
            var code = D3D9Compiler.Compile(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(source)), ShaderStage.Fragment, [], model);
            D3D9Compiler.ValidateBinary(code, ShaderStage.Fragment);
            return MemoryMarshal.Cast<byte, uint>(code.AsSpan()).ToArray();
        }

        const uint ifLt = 0x02040029, cmp = 0x04000058, texLd = 0x03000042, texLdL = 0x0300005f;
        foreach (var shader in new[] { Compile(true, 0), Compile(false, 1), Compile(true, 2, model: 2) })
        {
            if (shader.Contains(ifLt) || !shader.Contains(cmp) || shader.Count(op => op == texLd) != 1)
                throw new Exception("Expected one unconditional implicit sample and a conditional selection.");
        }
        var direct = Compile(false, 2);
        var explicitLod = Compile(true, 2, lod: true);
        if (!direct.Contains(ifLt) || !direct.Contains(texLd) || !explicitLod.Contains(ifLt) || !explicitLod.Contains(texLdL))
            throw new Exception("Direct UV and explicit LOD can preserve an explicit branch.");
        for (int i = 1; i < direct.Length - 1; i += 1 + (int)(direct[i] >> 24 & 15))
        {
            if (direct[i] == 0x02000001 && direct[i + 1] == 0x800f0000 && direct[i + 2] == 0x80e40000)
                throw new Exception("Redundant move into the same physical register.");
        }
        Reject(() => Compile(true, 2));
        Reject(() => Compile(true, 0, loop: true));
        if (!Compile(true, 0, lod: true, loop: true).Contains(texLdL))
            throw new Exception("A dynamic loop should support explicit LOD.");
    }

    public static void RegisterPressure()
    {
        CheckPressure(7, width: 4);
        CheckPressure(13, width: 2);
        CheckPressure(13, width: 1);
    }

    private static void CheckPressure(int pairs, int width)
    {
        // Seven products fit SM2's 12 TEMP slots. Deferring all seven MULs
        // into the final sum keeps fourteen different input vectors live.
        var words = MemoryMarshal.Cast<byte, uint>(Fragment(liveInput: true)).ToArray().ToList();
        words.RemoveRange(words.Count - 5, 5);
        uint next = 14, input = 13, type = 6, one = 9;
        if (width == 1)
        {
            type = 5;
            one = 8;
            input = next++;
            words.AddRange([0x50051, 5, input, 13, 0]); // extract input.x
        }
        if (width == 2)
        {
            // Thirteen live pairs require sharing xy and wz in SM2 even
            // after undoing MAD contraction. Read both halves at the end.
            type = next++;
            one = next++;
            input = next++;
            words.InsertRange(words.IndexOf(0x50036), [0x40017, type, 5, 2, 0x5002c, type, one, 8, 8]);
            words.AddRange([0x7004f, type, input, 13, 13, 0, 1]);
        }
        uint value = input;
        List<uint> products = [];
        for (int i = 0; i < pairs; i++)
        {
            uint left = next++, right = next++, product = next++;
            words.AddRange([0x50083, type, left, value, one, 0x50083, type, right, left, one,
                0x50085, type, product, left, right]);
            products.Add(product);
            value = right;
        }
        uint sum = input;
        foreach (uint product in products)
        {
            words.AddRange([0x50081, type, next, sum, product]);
            sum = next++;
        }
        if (width != 4)
        {
            if (width == 1)
                words.AddRange([0x70050, 6, next, sum, sum, sum, sum]);
            else
                words.AddRange([0x50050, 6, next, sum, sum]);
            sum = next++;
        }
        words.AddRange([0x3003e, 2, sum, 0x100fd, 0x10038]);
        words[3] = next;
        var shader = MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(words));
        foreach (int model in new[] { 2, 3 })
        {
            var code = D3D9Compiler.Compile(shader, ShaderStage.Fragment, [], model);
            D3D9Compiler.ValidateBinary(code, ShaderStage.Fragment);
            if ((model == 3 || width == 1) && !MemoryMarshal.Cast<byte, uint>(code.AsSpan()).Contains(0x04000004u))
                throw new Exception("Sufficient registers should allow MAD contraction.");
        }
    }

    public static void SecondaryRegisters()
    {
        // 30 float4 uniforms leave room for literals and one secondary result.
        // The next uniform must move the calculation back into primary TEMP.
        static byte[] Compile(int count)
        {
            var words = MemoryMarshal.Cast<byte, uint>(Fragment()).ToArray().ToList();
            words[3] = 14;
            List<ShaderParameter> parameters = [];
            List<uint> names = [], offsets = [];
            for (int i = 0; i < count; i++)
            {
                parameters.Add(new($"U{i:D2}", ShaderParameterType.Vector4));
                uint name = (uint)('U' | ('0' + i / 10) << 8 | ('0' + i % 10) << 16);
                names.AddRange([0x40006, 11, (uint)i, name]);
                offsets.AddRange([0x50048, 11, (uint)i, 35, (uint)i * 16]);
            }
            words.InsertRange(words.IndexOf(0x40047), names);
            words.InsertRange(words.IndexOf(0x20013), [.. offsets, 0x30047, 11, 2, 0x40047, 13, 34, 0, 0x40047, 13, 33, 0]);
            words.InsertRange(words.IndexOf(0x50036),
                [(uint)(count + 2) << 16 | 30, 11, .. Enumerable.Repeat(6u, count), 0x40020, 12, 2, 11, 0x4003b, 12, 13, 2]);
            return GxpCompiler.Compile(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(words)), ShaderStage.Fragment, parameters);
        }

        foreach (int count in new[] { 30, 31 })
        {
            var shader = Compile(count);
            GxpCompiler.ValidateBinary(shader, ShaderStage.Fragment);
            var data = MemoryMarshal.Cast<byte, uint>(shader.AsSpan());
            if ((data[0x30 / 4] >> 16) != 128 || (data[0x44 / 4] == 0) != (count == 31) ||
                (data[0x34 / 4] == 0) != (count == 30))
                throw new Exception("GXM did not respect the secondary register budget.");
            data[(count == 30 ? 0x44 : 0x40) / 4] = uint.MaxValue;
            Reject(() => GxpCompiler.ValidateBinary(shader, ShaderStage.Fragment));
        }
        Reject(() => Compile(32));
    }

    public static void ReturnSelection()
    {
        // Return the input color or a constant without computing either arm.
        var source = MemoryMarshal.Cast<byte, uint>(Fragment(liveInput: true)).ToArray().ToList();
        source[3] = 19;
        source.InsertRange(source.IndexOf(0x50036), [0x20014, 14]); // bool
        source.RemoveRange(source.Count - 5, 5);
        source.AddRange([
            0x500b8, 14, 15, 8, 8, 0x300f7, 18, 0, 0x400fa, 15, 16, 17,
            0x200f8, 16, 0x3003e, 2, 13, 0x200f9, 18,
            0x200f8, 17, 0x3003e, 2, 9, 0x200f9, 18,
            0x200f8, 18, 0x100fd, 0x10038
        ]);
        foreach (bool dynamicBranch in new[] { false, true })
        {
            source[source.IndexOf(0x300f7) + 2] = dynamicBranch ? 2u : 0u; // DontFlatten
            var shader = MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(source));
            var module = SpirvReader.Read(shader, ShaderStage.Fragment);
            if ((module.Blocks.Count == 1) == dynamicBranch ||
                module.Instructions.Any(i => i.Op == Op.Select) == dynamicBranch)
                throw new Exception("Unexpected conditional return folding.");
            var code = D3D9Compiler.Compile(shader, ShaderStage.Fragment, []);
            var words = MemoryMarshal.Cast<byte, uint>(code.AsSpan());
            if (words.Contains(0x02040029u) != dynamicBranch || words.Contains(0x04000058u) == dynamicBranch)
                throw new Exception("Expected one IF_LT or a branchless CMP.");
            GxpCompiler.ValidateBinary(GxpCompiler.Compile(shader, ShaderStage.Fragment, []), ShaderStage.Fragment);
        }
    }

    public static void ControlFlowAndDiagnostics()
    {
        // A zero-trip loop with a float4 phi at the header. The false
        // successor is deliberately placed before the latch in the binary.
        uint[] words = MemoryMarshal.Cast<byte, uint>(Fragment()).ToArray();
        int function = Array.IndexOf(words, 0x50036u);
        uint[] loop =
        [
            .. words.AsSpan(0, function), 0x20014, 16, // %16 = bool
            .. words.AsSpan(function, words.Length - function - 5),
            0x200f9, 11,
            0x200f8, 11,
            0x700f5, 6, 12, 9, 10, 17, 14,
            0x500b8, 16, 13, 8, 8,
            0x400f6, 15, 14, 0,
            0x400fa, 13, 14, 15,
            0x200f8, 15, 0x3003e, 2, 12, 0x100fd,
            0x200f8, 14, 0x50081, 6, 17, 12, 9, 0x200f9, 11,
            0x10038
        ];
        loop[3] = 18;
        byte[] Bytes() => MemoryMarshal.AsBytes(loop.AsSpan()).ToArray();

        byte[] compiled = D3D9Compiler.Compile(Bytes(), ShaderStage.Fragment, []);
        D3D9Compiler.ValidateBinary(compiled, ShaderStage.Fragment);
        var tokens = MemoryMarshal.Cast<byte, uint>(compiled.AsSpan());
        if (!tokens.Contains(0x01000026u) || !tokens.Contains(0x00000027u))
            throw new Exception("Expected D3D9 REP and ENDREP.");
        tokens[tokens.IndexOf(0x00000027u)] = 43; // ENDIF instead of ENDREP
        Reject(() => D3D9Compiler.ValidateBinary(compiled, ShaderStage.Fragment));
        Reject(() => D3D9Compiler.Compile(Bytes(), ShaderStage.Fragment, [], 2));
        GxpCompiler.ValidateBinary(GxpCompiler.Compile(Bytes(), ShaderStage.Fragment, []), ShaderStage.Fragment);

        int phi = Array.IndexOf(loop, 0x700f5u);
        loop[phi + 6] = 10; // duplicate predecessor
        Reject(() => SpirvReader.Read(Bytes(), ShaderStage.Fragment));
        loop[phi + 6] = 14;
        loop[Array.IndexOf(loop, 0x400f6u) + 1] = 11; // self-merge
        Reject(() => SpirvReader.Read(Bytes(), ShaderStage.Fragment));
    }

    private static void Reject(Action action)
    {
        try { action(); }
        catch (InvalidDataException) { return; }
        throw new Exception("Invalid shader was accepted.");
    }
}
