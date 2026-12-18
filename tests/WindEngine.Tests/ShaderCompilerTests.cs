using System.Runtime.InteropServices;
using WindEngine.Shaders.Compiler;
using WindEngine.Shaders.Compiler.Direct3D9;
using WindEngine.Shaders.Compiler.Gxm;
using WindEngine.Shaders.Compiler.Spirv;

internal static class ShaderCompilerTests
{
    // A fragment shader returning a constant float4, built without any native frontend.
    private static byte[] Fragment(int arithmetic = 0)
    {
        List<uint> words =
        [
            0x07230203, 0x00010000, 0, (uint)arithmetic + 13, 0,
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
        for (uint i = 0; i < arithmetic; i++)
        {
            words.AddRange([0x50083, 6, 13 + i, color, 9]); // FSub
            color = 13 + i;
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

        GxpCompiler.ValidateBinary(GxpCompiler.Compile(shader, ShaderStage.Fragment, []), ShaderStage.Fragment);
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
            var shader = Fragment(40);
            byte[] code = D3D9Compiler.Compile(shader, ShaderStage.Fragment, [], model);
            if (!code.AsSpan().SequenceEqual(D3D9Compiler.Compile(shader, ShaderStage.Fragment, [], model)))
                throw new Exception("D3D9 output was not deterministic.");
            var words = MemoryMarshal.Cast<byte, uint>(code.AsSpan());
            if (words[0] != (model == 2 ? 0xffff0200 : 0xffff0300) || words[1] != 0x05000051 ||
                words[2] != 0xa00f0000 || words[3] != 0x3f800000 || words[^1] != 0xffff ||
                words[^3] != 0x800f0800)
                throw new Exception("Unexpected pixel shader header, DEF, color register or END.");
            for (int i = 7; i < 7 + 40 * 4; i += 4)
                if (words[i] != 0x03000002 || words[i + 3] != 0xa1000000 || (words[i + 1] & 0x7ff) > 1)
                    throw new Exception("Expected ADD with negated c0.x and two reusable temporaries.");
            D3D9Compiler.ValidateBinary(code, ShaderStage.Fragment);
            Reject(() => D3D9Compiler.ValidateBinary(code, ShaderStage.Vertex));
            Reject(() => D3D9Compiler.ValidateBinary(code[..^4], ShaderStage.Fragment));
            code[7] = 15;
            Reject(() => D3D9Compiler.ValidateBinary(code, ShaderStage.Fragment));
        }
        Reject(() => D3D9Compiler.Compile(Fragment(65), ShaderStage.Fragment, [], 2));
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
